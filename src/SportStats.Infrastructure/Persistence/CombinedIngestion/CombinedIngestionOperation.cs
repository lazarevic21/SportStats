using System.Globalization;
using System.Text.Json;
using System.Runtime.ExceptionServices;
using SportStats.Application.Football.Coverage;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;

namespace SportStats.Infrastructure.Persistence.CombinedIngestion;

/// <summary>No production authority adapter or caller exists. This internal seam permits offline lifecycle tests.
/// It does not authenticate ApprovedEvidence; enabling a caller requires separately approved policies.</summary>
internal static class CombinedIngestionOperation
{
    internal static string CanonicalVersion(Guid stateId, long generation) => $"state:{stateId:N}:generation:{generation}";
    internal static CombinedIngestionCapture PrepareCapture(CombinedIngestionRequest request) => CombinedIngestionCapturePreparation.Prepare(request);

    internal static async Task<CombinedIngestionResult> ExecuteAsync(ICombinedIngestionSession session,
        CombinedIngestionRequest request, CombinedIngestionApprovedEvidence? approved,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        CombinedIngestionResult Result(CombinedIngestionDisposition disposition, string? reason = null,
            long? generation = null, Guid? checkpoint = null) => new(disposition, request.BatchId,
                request.IdempotencyKey, generation, checkpoint, reason);
        // No caller-controlled public flag reaches this seam; null represents unauthenticated input.
        if (approved is null) return Result(CombinedIngestionDisposition.Rejected, "source_authority_unavailable");
        CombinedIngestionCapture captured;
        string fingerprint;
        try
        {
            approved = Freeze(approved);
            captured = PrepareCapture(request);
            ValidateSource(captured);
            ValidateApproval(request, approved);
            if (approved.Coverage.Freshness.VerifiedAtUtc < captured.MatchesCapture.CompletedAtUtc
                || approved.Coverage.Freshness.VerifiedAtUtc < captured.StandingsCapture.CompletedAtUtc)
                throw new ArgumentException("Verification must cover both completed captures.");
            fingerprint = CombinedIngestionCapturePreparation.Digest(JsonSerializer.Serialize(new
            {
                request.StateId, request.BatchId, request.IdempotencyKey, request.BaselineGeneration,
                captured.MatchesCapture, captured.StandingsCapture, Approval = approved
            }));
        }
        catch (Exception error) when (error is ArgumentException or FormatException or InvalidOperationException or OverflowException or JsonException)
        { return Result(CombinedIngestionDisposition.Rejected, "malformed_or_unbound_source"); }

        var beginAttempted = false;
        var commitAttempted = false;
        var committed = false;
        Exception? originalFailure = null;
        CombinedIngestionResult? result = null;
        try
        {
            beginAttempted = true;
            await session.BeginAsync(cancellationToken);
            var state = await session.LockStateAsync(request.StateId, cancellationToken);
            if (state is null) throw Reject("ingestion_state_missing");
            var existing = await session.FindBatchAsync(state.Id, request.IdempotencyKey, cancellationToken);
            if (existing is not null)
            {
                if (existing.RequestFingerprint != fingerprint) throw Reject("idempotency_conflict");
                result = Result(CombinedIngestionDisposition.AlreadyApplied, generation: existing.FinalGeneration);
            }
            else
            {
                ValidateState(state, approved.Coverage.Profile.Scope);
                if (state.Generation != request.BaselineGeneration)
                    result = Result(CombinedIngestionDisposition.StaleGeneration, "recapture_required", state.Generation);
                else
                {
                    var readSet = await session.RereadIdentityAsync(state, captured.Matches, cancellationToken);
                    var adverse = ValidAdverse(state, request, captured, approved, readSet.CurrentCheckpoint);
                    if (approved.Adverse is not null && !adverse) throw Reject("adverse_evidence_unbound");
                    // Correction closure is unresolved: bound adverse evidence always invalidates only.
                    // A failed/partial replacement must never prevent that independent safety outcome.
                    var stage = adverse ? InvalidationStage(state, request, captured, approved, fingerprint)
                        : BuildPublication(state, request, captured, approved, readSet, fingerprint, cancellationToken);
                    var lifecycleReason = adverse ? approved.Adverse!.Reason : "superseded_by_reconciled_capture";
                    await session.StageAsync(stage, cancellationToken);
                    await session.SaveAsync(cancellationToken);
                    await session.FinalizeAsync(state, new(state.Generation, stage.Batch.FinalGeneration,
                        stage.Checkpoint?.Id, state.ManifestBaselineId ?? stage.Checkpoint?.Id,
                        approved.Coverage.Freshness.VerifiedAtUtc, lifecycleReason), cancellationToken);
                    await session.SaveAsync(cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    commitAttempted = true;
                    await session.CommitAsync(cancellationToken);
                    committed = true;
                    result = Result(stage.Checkpoint is null ? CombinedIngestionDisposition.InvalidationOnly
                        : CombinedIngestionDisposition.Published, generation: stage.Batch.FinalGeneration,
                        checkpoint: stage.Checkpoint?.Id);
                }
            }
        }
        catch (CombinedIngestionRejectedException rejected)
        {
            result = Result(CombinedIngestionDisposition.Rejected, rejected.Code);
        }
        catch (ArgumentException) when (!commitAttempted)
        {
            result = Result(CombinedIngestionDisposition.Rejected, "replacement_contract_invalid");
        }
        catch (Exception failure)
        {
            originalFailure = failure;
            if (commitAttempted) result = Result(CombinedIngestionDisposition.CommitUnknown, "authoritative_batch_lookup_required");
        }
        // Rollback and disposal are attempted even when BEGIN lost its response. Use a separate
        // bounded cleanup token; request cancellation must not cancel the cleanup itself.
        var cleanupFailed = false;
        if (beginAttempted && !committed)
        {
            try { await Rollback(session); }
            catch (Exception) { cleanupFailed = true; }
        }
        try
        {
            try { session.ClearTracking(); }
            finally { await session.DisposeAsync(); }
        }
        catch (Exception) { cleanupFailed = true; }
        if (cleanupFailed) return Result(commitAttempted ? CombinedIngestionDisposition.CommitUnknown
            : CombinedIngestionDisposition.CleanupUnknown, "authoritative_batch_lookup_required");
        if (originalFailure is not null && !commitAttempted) ExceptionDispatchInfo.Capture(originalFailure).Throw();
        return result ?? Result(CombinedIngestionDisposition.CleanupUnknown, "outcome_unconfirmed");
    }

    private static CombinedIngestionApprovedEvidence Freeze(CombinedIngestionApprovedEvidence evidence)
    {
        var c = evidence.Coverage ?? throw Reject("coverage_missing");
        if (c.Manifest?.Participants is null || c.Manifest.Fixtures is null || c.Snapshot?.Rows is null || c.Observations is null
            || c.Manifest.Participants.Count > 20 || c.Manifest.Fixtures.Count > 380 || c.Snapshot.Rows.Count > 20 || c.Observations.Count > 380)
            throw new ArgumentException("Coverage bounds are invalid.");
        return evidence with { Coverage = c with
        {
            Manifest = c.Manifest with { Participants = Array.AsReadOnly(c.Manifest.Participants.Take(21).ToArray()),
                Fixtures = Array.AsReadOnly(c.Manifest.Fixtures.Take(381).ToArray()) },
            Snapshot = c.Snapshot with { Rows = Array.AsReadOnly(c.Snapshot.Rows.Take(21).ToArray()) },
            Observations = Array.AsReadOnly(c.Observations.Take(381).ToArray())
        }};
    }

    private static void ValidateApproval(CombinedIngestionRequest request, CombinedIngestionApprovedEvidence evidence)
    {
        var c = evidence.Coverage;
        var scope = c.Profile?.Scope ?? throw new ArgumentException("Coverage profile is required.");
        if (scope.ProviderKey != FootballDataStandingsProfile.ProviderKey || scope.ProviderCompetitionId != "2021"
            || scope.ProviderSeasonId != "2502" || scope.QueryYear != 2026 || scope.TableType != "TOTAL"
            || scope.Scope != "REGULAR_SEASON" || scope.Stage != "REGULAR_SEASON" || scope.Group is not null
            || c.Profile!.ExpectedTeams != 20 || c.Profile.ExpectedFixtures != 380 || c.Profile.FixturesPerDirectedPair != 1
            || string.IsNullOrWhiteSpace(evidence.PolicyVersion) || string.IsNullOrWhiteSpace(evidence.ManifestVersion)
            || string.IsNullOrWhiteSpace(evidence.CutoffMeaning) || c.Freshness is null
            || c.Manifest.State != EvidenceState.Verified || c.Snapshot.State != EvidenceState.Verified
            || c.Freshness.State != EvidenceState.Verified || c.Observations.Any(o => o?.Provenance?.State != EvidenceState.Verified)
            || c.Freshness.VerifiedAtUtc.Kind != DateTimeKind.Utc || evidence.ExpiresAtUtc.Kind != DateTimeKind.Utc
            || evidence.ExpiresAtUtc <= c.Freshness.VerifiedAtUtc || c.Snapshot.SnapshotId == Guid.Empty
            || c.Manifest.ManifestId == Guid.Empty || c.CurrentCanonicalVersion != CanonicalVersion(request.StateId, checked(request.BaselineGeneration + 1)))
            throw new ArgumentException("Unbound ingestion policy or profile.");
    }

    private static void ValidateSource(CombinedIngestionCapture source)
    {
        foreach (var match in source.Matches.Matches)
        {
            if (match.KickoffUtc.Presence != SourceFieldPresence.Value || match.Status.Presence != SourceFieldPresence.Value
                || match.Stage.Value != "REGULAR_SEASON" || match.Group.Presence != SourceFieldPresence.Null
                || match.HomeGoals.Presence == SourceFieldPresence.Unsupported || match.AwayGoals.Presence == SourceFieldPresence.Unsupported
                || match.Duration.Presence == SourceFieldPresence.Unsupported || match.ProviderUpdatedAtUtc.Presence == SourceFieldPresence.Unsupported
                || match.Status.Value == "FINISHED" && !match.HasCompleteFinishedFields)
                throw new ArgumentException("Source bundle is structurally incomplete or unsupported.");
        }
    }

    private static void ValidateState(FootballSeasonIngestionState state, CoverageScope scope)
    {
        if (state.CompetitionId != scope.CompetitionId || state.SeasonId != scope.SeasonId || state.ProviderKey != scope.ProviderKey
            || state.TableType != scope.TableType || state.Scope != scope.Scope || state.Stage != scope.Stage || state.GroupKey != "N")
            throw Reject("state_scope_mismatch");
    }

    private static bool ValidAdverse(FootballSeasonIngestionState state, CombinedIngestionRequest request, CombinedIngestionCapture captured,
        CombinedIngestionApprovedEvidence approved, FootballCoverageCheckpoint? current)
    {
        var a = approved.Adverse;
        return a is not null && current is not null && current.InvalidatedAtUtc is null
            && current.Id == state.CurrentCheckpointId && current.StateId == state.Id && current.SeasonId == state.SeasonId
            && current.ProviderKey == state.ProviderKey && current.Generation == state.Generation
            && a.StateId == request.StateId && a.BaselineGeneration == request.BaselineGeneration
            && a.CheckpointId == current.Id && a.MatchDigest == captured.MatchesCapture.Digest
            && a.StandingsDigest == captured.StandingsCapture.Digest && a.PolicyVersion == approved.PolicyVersion
            && !string.IsNullOrWhiteSpace(a.Reason) && a.Reason.Length <= 128;
    }

    private static CombinedIngestionStage BuildPublication(FootballSeasonIngestionState state, CombinedIngestionRequest request,
        CombinedIngestionCapture captured, CombinedIngestionApprovedEvidence approved, CombinedIngestionReadSet read,
        string fingerprint, CancellationToken token)
    {
        var coverage = approved.Coverage;
        // An invalidation-only commit deliberately retains old versions and the manifest.
        // Matching those old fields cannot close the adverse evidence or restore availability.
        if (state.CurrentCheckpointId is null && (state.Generation > 0 || state.ManifestBaselineId is not null))
            throw Reject("correction_policy_unresolved");
        if (read.Season is null || read.Season.Id != state.SeasonId || read.Season.CompetitionId != state.CompetitionId
            || read.Participants.Count != 20 || read.Matches.Count != 380 || captured.Matches.Matches.Count != 380
            || read.Participants.Select(p => p.ProviderTeamId).Distinct(StringComparer.Ordinal).Count() != 20
            || read.Participants.Select(p => p.Participant.TeamId).Distinct().Count() != 20
            || read.Participants.Any(p => p.Participant.SeasonId != state.SeasonId)
            || read.Matches.Select(p => p.ProviderMatchId).Distinct(StringComparer.Ordinal).Count() != 380
            || read.Matches.Select(p => p.Match.Id).Distinct().Count() != 380)
            throw Reject("canonical_mappings_incomplete_or_conflicting");
        if (state.CurrentCheckpointId != read.CurrentCheckpoint?.Id) throw Reject("current_checkpoint_mismatch");
        var teams = read.Participants.ToDictionary(p => p.ProviderTeamId, p => p.Participant, StringComparer.Ordinal);
        var mappings = read.Matches.ToDictionary(p => p.ProviderMatchId, StringComparer.Ordinal);
        if (coverage.Manifest.Fixtures.Any(f => f is null) || coverage.Observations.Any(o => o?.Identity is null)
            || coverage.Manifest.Participants.Any(p => p is null)
            || coverage.Manifest.Fixtures.Select(f => f.ProviderMatchId).Distinct(StringComparer.Ordinal).Count() != coverage.Manifest.Fixtures.Count
            || coverage.Observations.Select(o => o.Identity.ProviderMatchId).Distinct(StringComparer.Ordinal).Count() != coverage.Observations.Count
            || coverage.Manifest.Participants.Select(p => p.ProviderTeamId).Distinct(StringComparer.Ordinal).Count() != coverage.Manifest.Participants.Count)
            throw Reject("coverage_identity_conflict");
        var fixtures = coverage.Manifest.Fixtures.ToDictionary(f => f.ProviderMatchId, StringComparer.Ordinal);
        var observations = coverage.Observations.ToDictionary(o => o.Identity.ProviderMatchId, StringComparer.Ordinal);
        if (fixtures.Count != 380 || observations.Count != 380) throw Reject("fixture_coverage_incomplete");
        var participants = coverage.Manifest.Participants.ToDictionary(p => p.ProviderTeamId, p => p.TeamId, StringComparer.Ordinal);
        if (participants.Count != 20 || teams.Any(p => !participants.TryGetValue(p.Key, out var id) || id != p.Value.TeamId))
            throw Reject("participant_evidence_mismatch");
        if (state.ManifestBaselineId is not null && (read.ManifestMembers.Count != 380
            || read.ManifestMembers.Select(m => m.MatchId).Distinct().Count() != 380
            || read.ManifestMembers.Any(m => !fixtures.TryGetValue(m.ProviderMatchId, out var f) || m.StateId != state.Id
                || m.CheckpointId != state.ManifestBaselineId || f.MatchId != m.MatchId || f.HomeTeamId != m.HomeTeamId
                || f.AwayTeamId != m.AwayTeamId || m.IdentityScope != FootballDataStandingsProfile.SeasonScope)))
            throw Reject("manifest_revision_policy_unresolved");
        var prepared = StandingsImportPreparation.Create(captured.Standings, read.Season, teams);
        var snapshot = new FootballStandingSnapshot(coverage.Snapshot.SnapshotId, read.Season, state.ProviderKey,
            prepared.Snapshot.RetrievedAtUtc, state.TableType, state.Scope, state.Stage, null, "2021", "2502", 2026);
        var rows = captured.Standings.Rows.Select(r => new FootballStandingRow(snapshot, teams[r.ProviderTeamId], r.Position,
            r.Played, r.Wins, r.Draws, r.Losses, r.GoalsFor, r.GoalsAgainst, r.GoalDifference, r.Points)).ToArray();
        var actualRows = rows.Select(r => new StandingStatistics(r.TeamId, r.Played!.Value, r.Wins!.Value, r.Draws!.Value,
            r.Losses!.Value, r.GoalsFor!.Value, r.GoalsAgainst!.Value, r.GoalDifference!.Value)).OrderBy(r => r.TeamId).ToArray();
        if (!actualRows.SequenceEqual(coverage.Snapshot.Rows.OrderBy(r => r.TeamId))) throw Reject("standings_evidence_mismatch");
        var batch = Batch(state, request, captured, approved, fingerprint, IngestionBatchOutcome.Published);
        var versions = new List<FootballMatchVersion>(380);
        for (var i = 0; i < captured.Matches.Matches.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var source = captured.Matches.Matches[i];
            if (!mappings.TryGetValue(source.Identity.ExternalId, out var mapping) || !fixtures.TryGetValue(source.Identity.ExternalId, out var fixture)
                || !observations.TryGetValue(source.Identity.ExternalId, out var observation)
                || !teams.TryGetValue(source.HomeTeam.ExternalId, out var home) || !teams.TryGetValue(source.AwayTeam.ExternalId, out var away)
                || mapping.Match.SeasonId != state.SeasonId || mapping.Match.HomeTeamId != home.TeamId || mapping.Match.AwayTeamId != away.TeamId
                || fixture.MatchId != mapping.Match.Id || fixture.HomeTeamId != home.TeamId || fixture.AwayTeamId != away.TeamId
                || fixture.ProviderHomeTeamId != source.HomeTeam.ExternalId || fixture.ProviderAwayTeamId != source.AwayTeam.ExternalId
                || observation.Identity != fixture || observation.Scope != coverage.Profile.Scope)
                throw Reject("fixture_identity_conflict");
            var fields = Fields(source);
            BindObservation(observation, source, fields, captured.Matches);
            var previous = mapping.PreviousVersion;
            if ((mapping.PredecessorId is null) != (previous is null)
                || previous is not null && (previous.Id != mapping.PredecessorId || previous.MatchId != mapping.Match.Id
                    || previous.StateId != state.Id || previous.SeasonId != state.SeasonId || previous.ProviderKey != state.ProviderKey
                    || previous.IdentityScope != source.Identity.IdentityScope || previous.ProviderMatchId != source.Identity.ExternalId
                    || previous.HomeTeamId != home.TeamId || previous.AwayTeamId != away.TeamId || previous.Generation > state.Generation)
                || observation.Provenance!.SupersedesObservationId is not null
                    && observation.Provenance.SupersedesObservationId != mapping.PredecessorId)
                throw Reject("predecessor_evidence_missing");
            if (previous is not null && (previous.Disposition != MatchVersionDisposition.Observed || !SameFields(previous, fields)))
                throw Reject("correction_policy_unresolved");
            versions.Add(new(observation.Provenance!.ObservationId, batch, mapping.Match, source.Identity.IdentityScope,
                source.Identity.ExternalId, i, fields, mapping.PredecessorId));
        }
        var validation = CoverageValidator.Validate(coverage, token);
        if (!validation.EligibleForAtomicCommit) throw Reject("coverage_not_eligible");
        var checkpoint = new FootballCoverageCheckpoint(coverage.Manifest.ManifestId, batch, snapshot, state.Generation,
            approved.ManifestVersion, coverage.Snapshot.CutoffUtc, approved.CutoffMeaning, coverage.Freshness.VerifiedAtUtc,
            approved.ExpiresAtUtc, 380, true, true, state.ManifestBaselineId);
        return new(batch, versions.AsReadOnly(), new(snapshot, Array.AsReadOnly(rows)), checkpoint,
            Array.AsReadOnly(versions.Select(v => new FootballCheckpointMatch(checkpoint, v)).ToArray()));
    }

    private static void BindObservation(CanonicalMatchEvidence evidence, SourcePreservingMatch source,
        MatchVersionFields fields, SourcePreservingMatches capture)
    {
        var p = evidence.Provenance;
        if (p is null || p.SourceIdentity != capture.Source.Endpoint || p.RetrievedAtUtc != capture.Capture.RetrievedAtUtc
            || p.ProviderObservationId != capture.Capture.ProviderObservationId || p.ProviderRevisionId != capture.Capture.ProviderRevisionId
            || p.ProviderUpdatedAtUtc != Date(source.ProviderUpdatedAtUtc) || evidence.KickoffUtc != fields.KickoffUtc
            || evidence.Status != source.Status.Value || evidence.HomeGoals != fields.HomeGoals || evidence.AwayGoals != fields.AwayGoals
            || evidence.Duration != fields.Duration) throw Reject("source_evidence_mismatch");
    }

    private static MatchVersionFields Fields(SourcePreservingMatch s) => new(Date(s.KickoffUtc), s.KickoffUtc.Presence,
        s.Status.Value switch { "FINISHED" => FootballMatchStatus.Finished, "SCHEDULED" or "TIMED" => FootballMatchStatus.Scheduled,
            "IN_PLAY" or "PAUSED" => FootballMatchStatus.Live, "POSTPONED" => FootballMatchStatus.Postponed,
            "CANCELLED" => FootballMatchStatus.Cancelled, "SUSPENDED" => FootballMatchStatus.Suspended, _ => null },
        s.Status.Presence, Number(s.HomeGoals), s.HomeGoals.Presence, Number(s.AwayGoals), s.AwayGoals.Presence,
        s.Duration.Value, s.Duration.Presence, s.Stage.Value, s.Stage.Presence, s.Group.Value, s.Group.Presence);
    private static int? Number(SourceObservedField f) => f.Value is null ? null : int.Parse(f.Value, CultureInfo.InvariantCulture);
    private static DateTime? Date(SourceObservedField f) => f.Value is null ? null : DateTime.Parse(f.Value,
        CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    private static bool SameFields(FootballMatchVersion v, MatchVersionFields f) => v.KickoffUtc == f.KickoffUtc
        && v.KickoffPresence == f.KickoffPresence && v.Status == f.Status && v.StatusPresence == f.StatusPresence
        && v.HomeGoals == f.HomeGoals && v.HomeGoalsPresence == f.HomeGoalsPresence && v.AwayGoals == f.AwayGoals
        && v.AwayGoalsPresence == f.AwayGoalsPresence && v.Duration == f.Duration && v.DurationPresence == f.DurationPresence
        && v.Stage == f.Stage && v.StagePresence == f.StagePresence && v.Group == f.Group && v.GroupPresence == f.GroupPresence;
    private static CombinedIngestionStage InvalidationStage(FootballSeasonIngestionState state, CombinedIngestionRequest request,
        CombinedIngestionCapture captured, CombinedIngestionApprovedEvidence approved, string fingerprint) =>
        new(Batch(state, request, captured, approved, fingerprint, IngestionBatchOutcome.InvalidationOnly),
            Array.Empty<FootballMatchVersion>(), null, null, Array.Empty<FootballCheckpointMatch>());
    private static FootballIngestionBatch Batch(FootballSeasonIngestionState state, CombinedIngestionRequest request,
        CombinedIngestionCapture captured, CombinedIngestionApprovedEvidence approved, string fingerprint, IngestionBatchOutcome outcome) =>
        new(request.BatchId, state, request.IdempotencyKey, "PL-2026-TOTAL-1", "2021", "2502", approved.PolicyVersion,
            captured.MatchesCapture, captured.StandingsCapture, state.Generation, checked(state.Generation + 1), outcome,
            approved.Coverage.Freshness.VerifiedAtUtc, fingerprint);
    private static async Task Rollback(ICombinedIngestionSession session)
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await session.RollbackAsync(cleanup.Token);
    }
    private static CombinedIngestionRejectedException Reject(string code) => new(code);
    private sealed class CombinedIngestionRejectedException(string code) : ArgumentException("Combined ingestion rejected.")
    { internal string Code { get; } = code; }
}
