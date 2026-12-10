using SportStats.Domain.Platform;

namespace SportStats.Domain.Football;

public enum SourceFieldPresence { Missing, Null, Value, Unsupported }
public enum IngestionBatchOutcome { Recorded, Published, InvalidationOnly }
public enum MatchVersionDisposition { Observed, Retracted }

internal static class CanonicalPersistenceGuard
{
    internal static readonly string[] Stages = ["REGULAR_SEASON", "GROUP_STAGE", "LAST_16", "QUARTER_FINALS", "SEMI_FINALS", "FINAL", "THIRD_PLACE", "QUALIFICATION", "PRELIMINARY_ROUND", "PLAYOFFS"];
    internal static string Text(string value, string name) => !string.IsNullOrWhiteSpace(value)
        ? value : throw new ArgumentException("A value is required.", name);
    internal static string Text(string value, string name, int maxBytes) => TextByteBounds.Within(Text(value, name), maxBytes)
        ? value : throw new ArgumentException($"The value exceeds {maxBytes} UTF-8 bytes.", name);
}

/// <summary>Null group is encoded separately from every real group, including the empty string.</summary>
public sealed record FootballIngestionScope(string ProviderKey, string TableType, string Stage, string? Group, string Scope = "REGULAR_SEASON")
{
    public string GroupKey => Group is null ? "N" : "V" + Group;
}

/// <summary>Sanitized bounded observation custody; a digest is not authority evidence.</summary>
public sealed record FootballSourceCapture(string Observation, string Encoding, string Digest,
    DateTime StartedAtUtc, DateTime CompletedAtUtc, string? ProviderRevision = null);

public sealed class FootballSeasonIngestionState
{
    private FootballSeasonIngestionState() { }
    public FootballSeasonIngestionState(Guid id, Season season, FootballIngestionScope scope, long generation = 0,
        Guid? currentCheckpointId = null, Guid? manifestBaselineId = null)
    {
        DomainGuard.Football(season);
        Id = DomainGuard.Id(id, nameof(id)); SeasonId = season.Id; CompetitionId = season.CompetitionId;
        ProviderKey = CanonicalPersistenceGuard.Text(scope.ProviderKey, nameof(scope), TextByteBounds.ProviderKey);
        TableType = CanonicalPersistenceGuard.Text(scope.TableType, nameof(scope), TextByteBounds.ScopeToken); Stage = CanonicalPersistenceGuard.Text(scope.Stage, nameof(scope), TextByteBounds.ScopeToken); GroupKey = scope.GroupKey; Scope = CanonicalPersistenceGuard.Text(scope.Scope, nameof(scope), TextByteBounds.ScopeToken);
        if (TableType is not ("TOTAL" or "HOME" or "AWAY") || !CanonicalPersistenceGuard.Stages.Contains(Stage, StringComparer.Ordinal) || Scope != "REGULAR_SEASON") throw new ArgumentException("Unsupported ingestion table scope.", nameof(scope));
        if (scope.Group is not null && !TextByteBounds.Within(scope.Group, TextByteBounds.Group)) throw new ArgumentException($"The group exceeds {TextByteBounds.Group} UTF-8 bytes.", nameof(scope));
        if (generation < 0) throw new ArgumentOutOfRangeException(nameof(generation));
        Generation = generation; CurrentCheckpointId = currentCheckpointId; ManifestBaselineId = manifestBaselineId;
    }
    public Guid Id { get; private set; }
    public Guid CompetitionId { get; private set; }
    public Guid SeasonId { get; private set; }
    public string ProviderKey { get; private set; } = null!;
    public string TableType { get; private set; } = null!;
    public string Scope { get; private set; } = null!;
    public string Stage { get; private set; } = null!;
    public string GroupKey { get; private set; } = null!;
    public long Generation { get; private set; }
    public Guid? CurrentCheckpointId { get; private set; }
    public Guid? ManifestBaselineId { get; private set; }

    /// <summary>Pure state transition. Its caller must own the scope lock and approved outer transaction.</summary>
    public void Advance(long expectedGeneration, FootballCoverageCheckpoint? checkpoint, Guid? manifestBaselineId)
    {
        if (expectedGeneration != Generation) throw new InvalidOperationException("The ingestion generation changed.");
        var next = checked(Generation + 1);
        if (checkpoint is not null && (checkpoint.StateId != Id || checkpoint.SeasonId != SeasonId
            || checkpoint.ProviderKey != ProviderKey || checkpoint.Generation != next
            || checkpoint.TableType != TableType || checkpoint.Scope != Scope || checkpoint.Stage != Stage
            || checkpoint.GroupKey != GroupKey || checkpoint.InvalidatedAtUtc is not null
            || !checkpoint.Complete || !checkpoint.Reconciled))
            throw new ArgumentException("The current checkpoint must be an eligible successor in this scope.", nameof(checkpoint));
        if (manifestBaselineId == Guid.Empty) throw new ArgumentException("A baseline identity must be nonempty.", nameof(manifestBaselineId));
        if (ManifestBaselineId.HasValue && manifestBaselineId != ManifestBaselineId)
            throw new InvalidOperationException("Manifest replacement requires a separately approved revision workflow.");
        Generation = next;
        CurrentCheckpointId = checkpoint?.Id;
        ManifestBaselineId = manifestBaselineId;
    }
}

public sealed class FootballIngestionBatch
{
    private FootballIngestionBatch() { }
    public FootballIngestionBatch(Guid id, FootballSeasonIngestionState state, string idempotencyKey,
        string profile, string providerCompetitionId, string providerSeasonId, string policyVersion,
        FootballSourceCapture matches, FootballSourceCapture standings, long baselineGeneration,
        long finalGeneration, IngestionBatchOutcome outcome, DateTime? verifiedAtUtc = null, string? requestFingerprint = null)
    {
        Id = DomainGuard.Id(id, nameof(id)); StateId = state.Id; SeasonId = state.SeasonId; ProviderKey = state.ProviderKey;
        TableType = state.TableType; Scope = state.Scope; Stage = state.Stage; GroupKey = state.GroupKey;
        IdempotencyKey = CanonicalPersistenceGuard.Text(idempotencyKey, nameof(idempotencyKey), TextByteBounds.IdempotencyKey); Profile = CanonicalPersistenceGuard.Text(profile, nameof(profile));
        ProviderCompetitionId = CanonicalPersistenceGuard.Text(providerCompetitionId, nameof(providerCompetitionId)); ProviderSeasonId = CanonicalPersistenceGuard.Text(providerSeasonId, nameof(providerSeasonId));
        PolicyVersion = CanonicalPersistenceGuard.Text(policyVersion, nameof(policyVersion));
        ValidateCapture(matches); ValidateCapture(standings);
        MatchObservation = matches.Observation; MatchEncoding = matches.Encoding; MatchDigest = matches.Digest;
        MatchCaptureStartedAtUtc = matches.StartedAtUtc; MatchCaptureCompletedAtUtc = matches.CompletedAtUtc; MatchProviderRevision = matches.ProviderRevision;
        StandingsObservation = standings.Observation; StandingsEncoding = standings.Encoding; StandingsDigest = standings.Digest;
        StandingsCaptureStartedAtUtc = standings.StartedAtUtc; StandingsCaptureCompletedAtUtc = standings.CompletedAtUtc; StandingsProviderRevision = standings.ProviderRevision;
        if (baselineGeneration < 0 || finalGeneration < baselineGeneration || !Enum.IsDefined(outcome)) throw new ArgumentException("Invalid batch generation or outcome.");
        BaselineGeneration = baselineGeneration; FinalGeneration = finalGeneration; Outcome = outcome;
        VerifiedAtUtc = verifiedAtUtc.HasValue ? DomainGuard.Utc(verifiedAtUtc.Value, nameof(verifiedAtUtc)) : null;
        if (requestFingerprint is not null && (requestFingerprint.Length != 64
            || requestFingerprint.Any(c => c is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))))
            throw new ArgumentException("A request fingerprint must be a lowercase SHA-256 digest.", nameof(requestFingerprint));
        RequestFingerprint = requestFingerprint;
    }
    private static void ValidateCapture(FootballSourceCapture capture)
    {
        ArgumentNullException.ThrowIfNull(capture);
        if (string.IsNullOrWhiteSpace(capture.Observation) || System.Text.Encoding.UTF8.GetByteCount(capture.Observation) > 4_194_304 || string.IsNullOrWhiteSpace(capture.Encoding) || string.IsNullOrWhiteSpace(capture.Digest)) throw new ArgumentException("A bounded sanitized observation and encoding/digest are required.");
        DomainGuard.Utc(capture.StartedAtUtc, nameof(capture)); DomainGuard.Utc(capture.CompletedAtUtc, nameof(capture));
        if (capture.CompletedAtUtc < capture.StartedAtUtc) throw new ArgumentException("Capture interval is reversed.");
    }
    public Guid Id { get; private set; }
    public Guid StateId { get; private set; }
    public Guid SeasonId { get; private set; }
    public string ProviderKey { get; private set; } = null!;
    public string IdempotencyKey { get; private set; } = null!;
    public string Stage { get; private set; } = null!;
    public string TableType { get; private set; } = null!;
    public string Scope { get; private set; } = null!;
    public string GroupKey { get; private set; } = null!;
    public string Profile { get; private set; } = null!;
    public string ProviderCompetitionId { get; private set; } = null!;
    public string ProviderSeasonId { get; private set; } = null!;
    public string PolicyVersion { get; private set; } = null!;
    public string MatchObservation { get; private set; } = null!;
    public string MatchEncoding { get; private set; } = null!;
    public string MatchDigest { get; private set; } = null!;
    public DateTime MatchCaptureStartedAtUtc { get; private set; }
    public DateTime MatchCaptureCompletedAtUtc { get; private set; }
    public string? MatchProviderRevision { get; private set; }
    public string StandingsObservation { get; private set; } = null!;
    public string StandingsEncoding { get; private set; } = null!;
    public string StandingsDigest { get; private set; } = null!;
    public DateTime StandingsCaptureStartedAtUtc { get; private set; }
    public DateTime StandingsCaptureCompletedAtUtc { get; private set; }
    public string? StandingsProviderRevision { get; private set; }
    public long BaselineGeneration { get; private set; }
    public long FinalGeneration { get; private set; }
    public IngestionBatchOutcome Outcome { get; private set; }
    public DateTime? VerifiedAtUtc { get; private set; }
    public string? RequestFingerprint { get; private set; }
}

public sealed record MatchVersionFields(DateTime? KickoffUtc, SourceFieldPresence KickoffPresence,
    FootballMatchStatus? Status, SourceFieldPresence StatusPresence, int? HomeGoals, SourceFieldPresence HomeGoalsPresence,
    int? AwayGoals, SourceFieldPresence AwayGoalsPresence, string? Duration, SourceFieldPresence DurationPresence,
    string? Stage, SourceFieldPresence StagePresence, string? Group, SourceFieldPresence GroupPresence);

/// <summary>Append-only domain contract. EF rejects tracked updates; privileged SQL immutability needs separate runtime controls.</summary>
public sealed class FootballMatchVersion
{
    private FootballMatchVersion() { }
    public FootballMatchVersion(Guid id, FootballIngestionBatch batch, FootballMatch match, string identityScope,
        string providerMatchId, int observationIndex, MatchVersionFields fields, Guid? predecessorId = null,
        MatchVersionDisposition disposition = MatchVersionDisposition.Observed)
    {
        if (match.SeasonId != batch.SeasonId) throw new ArgumentException("Match and batch season must agree.");
        Id = DomainGuard.Id(id, nameof(id)); BatchId = batch.Id; StateId = batch.StateId; SeasonId = batch.SeasonId; ProviderKey = batch.ProviderKey;
        MatchId = match.Id; HomeTeamId = match.HomeTeamId; AwayTeamId = match.AwayTeamId;
        IdentityScope = CanonicalPersistenceGuard.Text(identityScope, nameof(identityScope), TextByteBounds.IdentityScope); ProviderMatchId = CanonicalPersistenceGuard.Text(providerMatchId, nameof(providerMatchId), TextByteBounds.ProviderMatchId);
        if (observationIndex < 0) throw new ArgumentOutOfRangeException(nameof(observationIndex)); ObservationIndex = observationIndex;
        Check(fields.KickoffPresence, fields.KickoffUtc); Check(fields.StatusPresence, fields.Status); Check(fields.HomeGoalsPresence, fields.HomeGoals); Check(fields.AwayGoalsPresence, fields.AwayGoals);
        Check(fields.DurationPresence, fields.Duration); Check(fields.StagePresence, fields.Stage); Check(fields.GroupPresence, fields.Group);
        if (fields.KickoffUtc.HasValue) DomainGuard.Utc(fields.KickoffUtc.Value, nameof(fields));
        if (fields.HomeGoals < 0 || fields.AwayGoals < 0 || fields.Status.HasValue && !Enum.IsDefined(fields.Status.Value)) throw new ArgumentException("Invalid match field value.");
        if (fields.Duration is not null && fields.Duration is not ("REGULAR" or "EXTRA_TIME" or "PENALTY_SHOOTOUT")
            || fields.Stage is not null && !CanonicalPersistenceGuard.Stages.Contains(fields.Stage, StringComparer.Ordinal)) throw new ArgumentException("Unsupported normalized match field value; retain unsupported source presence without a value.", nameof(fields));
        if (fields.Status == FootballMatchStatus.Finished && (fields.KickoffUtc is null || fields.HomeGoals is null || fields.AwayGoals is null || fields.Duration != "REGULAR")) throw new ArgumentException("Finished versions require complete full-time evidence.");
        if (predecessorId == id || !Enum.IsDefined(disposition)) throw new ArgumentException("Invalid version lineage.");
        KickoffUtc = fields.KickoffUtc; KickoffPresence = fields.KickoffPresence; Status = fields.Status; StatusPresence = fields.StatusPresence;
        HomeGoals = fields.HomeGoals; HomeGoalsPresence = fields.HomeGoalsPresence; AwayGoals = fields.AwayGoals; AwayGoalsPresence = fields.AwayGoalsPresence;
        Duration = fields.Duration; DurationPresence = fields.DurationPresence; Stage = fields.Stage; StagePresence = fields.StagePresence; Group = fields.Group; GroupPresence = fields.GroupPresence;
        Generation = batch.FinalGeneration; PolicyVersion = batch.PolicyVersion; PredecessorId = predecessorId; Disposition = disposition;
    }
    private static void Check(SourceFieldPresence presence, object? value)
    {
        if (!Enum.IsDefined(presence) || (presence == SourceFieldPresence.Value) != (value is not null)) throw new ArgumentException("Field presence and value must agree.");
    }
    public Guid Id { get; private set; }
    public Guid StateId { get; private set; }
    public Guid SeasonId { get; private set; }
    public string ProviderKey { get; private set; } = null!;
    public Guid BatchId { get; private set; }
    public Guid MatchId { get; private set; }
    public Guid HomeTeamId { get; private set; }
    public Guid AwayTeamId { get; private set; }
    public string IdentityScope { get; private set; } = null!;
    public string ProviderMatchId { get; private set; } = null!;
    public int ObservationIndex { get; private set; }
    public long Generation { get; private set; }
    public string PolicyVersion { get; private set; } = null!;
    public Guid? PredecessorId { get; private set; }
    public MatchVersionDisposition Disposition { get; private set; }
    public DateTime? KickoffUtc { get; private set; }
    public SourceFieldPresence KickoffPresence { get; private set; }
    public FootballMatchStatus? Status { get; private set; }
    public SourceFieldPresence StatusPresence { get; private set; }
    public int? HomeGoals { get; private set; }
    public SourceFieldPresence HomeGoalsPresence { get; private set; }
    public int? AwayGoals { get; private set; }
    public SourceFieldPresence AwayGoalsPresence { get; private set; }
    public string? Duration { get; private set; }
    public SourceFieldPresence DurationPresence { get; private set; }
    public string? Stage { get; private set; }
    public SourceFieldPresence StagePresence { get; private set; }
    public string? Group { get; private set; }
    public SourceFieldPresence GroupPresence { get; private set; }
}

public sealed class FootballCoverageCheckpoint
{
    private FootballCoverageCheckpoint() { }
    public FootballCoverageCheckpoint(Guid id, FootballIngestionBatch batch, FootballStandingSnapshot snapshot,
        long mappingGeneration, string manifestVersion, DateTime cutoffUtc, string cutoffMeaning,
        DateTime verifiedAtUtc, DateTime expiresAtUtc, int expectedMatchCount, bool complete, bool reconciled,
        Guid? manifestBaselineId = null, DateTime? invalidatedAtUtc = null, string? invalidationReason = null, Guid? successorId = null)
    {
        Id = DomainGuard.Id(id, nameof(id));
        if (snapshot.SeasonId != batch.SeasonId || snapshot.ProviderKey != batch.ProviderKey || snapshot.TableType != batch.TableType || snapshot.Scope != batch.Scope || snapshot.Stage != batch.Stage || (snapshot.Group is null ? "N" : "V" + snapshot.Group) != batch.GroupKey || snapshot.ProviderCompetitionId != batch.ProviderCompetitionId || snapshot.ProviderSeasonId != batch.ProviderSeasonId) throw new ArgumentException("Snapshot and batch scope must agree.");
        if (mappingGeneration < 0 || expectedMatchCount < 0) throw new ArgumentOutOfRangeException(nameof(mappingGeneration));
        StateId = batch.StateId; SeasonId = batch.SeasonId; ProviderKey = batch.ProviderKey; BatchId = batch.Id; SnapshotId = snapshot.Id; Generation = batch.FinalGeneration;
        TableType = snapshot.TableType; Scope = snapshot.Scope; Stage = snapshot.Stage; Group = snapshot.Group; GroupKey = batch.GroupKey; StageKey = snapshot.StageKey;
        MappingGeneration = mappingGeneration; ManifestVersion = CanonicalPersistenceGuard.Text(manifestVersion, nameof(manifestVersion)); ManifestBaselineId = manifestBaselineId;
        PolicyVersion = batch.PolicyVersion; CutoffUtc = DomainGuard.Utc(cutoffUtc, nameof(cutoffUtc)); CutoffMeaning = CanonicalPersistenceGuard.Text(cutoffMeaning, nameof(cutoffMeaning));
        VerifiedAtUtc = DomainGuard.Utc(verifiedAtUtc, nameof(verifiedAtUtc)); ExpiresAtUtc = DomainGuard.Utc(expiresAtUtc, nameof(expiresAtUtc));
        if (expiresAtUtc < verifiedAtUtc || (invalidatedAtUtc.HasValue != (invalidationReason is not null)) || invalidationReason is not null && string.IsNullOrWhiteSpace(invalidationReason) || successorId == id || successorId.HasValue && !invalidatedAtUtc.HasValue) throw new ArgumentException("Invalid checkpoint lifecycle metadata.");
        InvalidatedAtUtc = invalidatedAtUtc.HasValue ? DomainGuard.Utc(invalidatedAtUtc.Value, nameof(invalidatedAtUtc)) : null;
        InvalidationReason = invalidationReason; SuccessorId = successorId; ExpectedMatchCount = expectedMatchCount; Complete = complete; Reconciled = reconciled;
    }
    public Guid Id { get; private set; }
    public Guid StateId { get; private set; }
    public Guid SeasonId { get; private set; }
    public string ProviderKey { get; private set; } = null!;
    public Guid BatchId { get; private set; }
    public Guid SnapshotId { get; private set; }
    public string TableType { get; private set; } = null!;
    public string Scope { get; private set; } = null!;
    public string? Stage { get; private set; }
    public string StageKey { get; private set; } = null!;
    public string? Group { get; private set; }
    public string GroupKey { get; private set; } = null!;
    public long Generation { get; private set; }
    public long MappingGeneration { get; private set; }
    public string ManifestVersion { get; private set; } = null!;
    public Guid? ManifestBaselineId { get; private set; }
    public string PolicyVersion { get; private set; } = null!;
    public DateTime CutoffUtc { get; private set; }
    public string CutoffMeaning { get; private set; } = null!;
    public DateTime VerifiedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public int ExpectedMatchCount { get; private set; }
    public bool Complete { get; private set; }
    public bool Reconciled { get; private set; }
    public DateTime? InvalidatedAtUtc { get; private set; }
    public string? InvalidationReason { get; private set; }
    public Guid? SuccessorId { get; private set; }

    /// <summary>Stores an already authorized invalidation; this method does not authenticate evidence.</summary>
    public void Invalidate(DateTime atUtc, string reason, FootballCoverageCheckpoint? successor = null)
    {
        DomainGuard.Utc(atUtc, nameof(atUtc));
        CanonicalPersistenceGuard.Text(reason, nameof(reason));
        if (atUtc < VerifiedAtUtc) throw new ArgumentException("Invalidation cannot precede verification.", nameof(atUtc));
        if (successor is not null && (successor.Id == Id || successor.StateId != StateId
            || successor.SeasonId != SeasonId || successor.ProviderKey != ProviderKey
            || successor.Generation <= Generation || successor.InvalidatedAtUtc is not null))
            throw new ArgumentException("A successor must be a newer checkpoint in the same scope.", nameof(successor));
        if (InvalidatedAtUtc.HasValue)
        {
            if (InvalidatedAtUtc != atUtc || InvalidationReason != reason || SuccessorId != successor?.Id)
                throw new InvalidOperationException("An existing invalidation must not be rewritten.");
            return;
        }
        InvalidatedAtUtc = atUtc;
        InvalidationReason = reason;
        SuccessorId = successor?.Id;
    }
}

/// <summary>Every expected fixture is retained, including unfinished fixtures. Completeness is an aggregate writer invariant.</summary>
public sealed class FootballCheckpointMatch
{
    private FootballCheckpointMatch() { }
    public FootballCheckpointMatch(FootballCoverageCheckpoint checkpoint, FootballMatchVersion version)
    {
        if (checkpoint.StateId != version.StateId || checkpoint.SeasonId != version.SeasonId || checkpoint.ProviderKey != version.ProviderKey || version.Generation > checkpoint.Generation) throw new ArgumentException("Membership scope and version generation must agree.");
        CheckpointId = checkpoint.Id; StateId = checkpoint.StateId; SeasonId = checkpoint.SeasonId; ProviderKey = checkpoint.ProviderKey;
        CheckpointGeneration = checkpoint.Generation; VersionGeneration = version.Generation;
        MatchId = version.MatchId; MatchVersionId = version.Id; HomeTeamId = version.HomeTeamId; AwayTeamId = version.AwayTeamId; IdentityScope = version.IdentityScope; ProviderMatchId = version.ProviderMatchId;
    }
    public Guid CheckpointId { get; private set; }
    public long CheckpointGeneration { get; private set; }
    public long VersionGeneration { get; private set; }
    public Guid StateId { get; private set; }
    public Guid SeasonId { get; private set; }
    public string ProviderKey { get; private set; } = null!;
    public Guid MatchId { get; private set; }
    public Guid MatchVersionId { get; private set; }
    public Guid HomeTeamId { get; private set; }
    public Guid AwayTeamId { get; private set; }
    public string IdentityScope { get; private set; } = null!;
    public string ProviderMatchId { get; private set; } = null!;
}
