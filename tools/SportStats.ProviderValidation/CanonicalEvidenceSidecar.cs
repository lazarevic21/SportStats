using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SportStats.ProviderValidation;

/// <summary>All states in a sidecar are untrusted claims, including Verified.</summary>
public enum SidecarClaimState { Unknown, Verified, Rejected, Invalidated }
public enum SidecarRejection { Unverified, Unsupported, Conflict, Retracted, Superseded }

public sealed record SidecarDecision
{
    public required SidecarClaimState State { get; init; }
    public required Guid? DecisionId { get; init; }
    public required string? PolicyVersion { get; init; }
    public required SidecarRejection? Rejection { get; init; }
}

public sealed record SidecarTeamMapping
{
    public required int ProviderTeamId { get; init; }
    public required Guid TeamId { get; init; }
}

public sealed record SidecarFixtureMapping
{
    public required int ProviderMatchId { get; init; }
    public required Guid MatchId { get; init; }
    public required int ProviderHomeTeamId { get; init; }
    public required int ProviderAwayTeamId { get; init; }
    public required Guid HomeTeamId { get; init; }
    public required Guid AwayTeamId { get; init; }
    public required Guid? ObservationId { get; init; }
    public required string? CanonicalVersion { get; init; }
    public required DateTimeOffset? ObservedAtUtc { get; init; }
    public required SidecarDecision Kickoff { get; init; }
    public required SidecarDecision Status { get; init; }
    public required SidecarDecision FullTimeScores { get; init; }
    public required SidecarDecision Duration { get; init; }
}

public sealed record SidecarFreshness
{
    public required SidecarDecision Decision { get; init; }
    public required string? CanonicalVersion { get; init; }
    public required DateTimeOffset? VerifiedAtUtc { get; init; }
    public required DateTimeOffset? ValidUntilUtc { get; init; }
}

/// <summary>Untrusted transport schema. No parsing or digest check authenticates these claims.</summary>
public sealed record CanonicalEvidenceSidecar
{
    public required int SchemaVersion { get; init; }
    public required string Provider { get; init; }
    public required int CompetitionId { get; init; }
    public required int SeasonId { get; init; }
    public required int QueryYear { get; init; }
    public required string TableType { get; init; }
    public required string Scope { get; init; }
    public required string Stage { get; init; }
    public required string? Group { get; init; }
    public required string DigestSchema { get; init; }
    public required string StandingsDigest { get; init; }
    public required string MatchesDigest { get; init; }
    public required Guid? CanonicalCompetitionId { get; init; }
    public required Guid? CanonicalSeasonId { get; init; }
    public required string? MappingVersion { get; init; }
    public required string? CanonicalVersion { get; init; }
    public required Guid? SnapshotId { get; init; }
    public required string? SnapshotVersion { get; init; }
    public required Guid? ManifestId { get; init; }
    public required string? ManifestVersion { get; init; }
    public required DateTimeOffset? CutoffUtc { get; init; }
    public required string? CommitId { get; init; }
    public required DateTimeOffset? CommittedAtUtc { get; init; }
    public required SidecarDecision MappingAuthority { get; init; }
    public required SidecarDecision SnapshotAuthority { get; init; }
    public required SidecarDecision ManifestAuthority { get; init; }
    public required SidecarFreshness? Freshness { get; init; }
    public required SidecarDecision Invalidation { get; init; }
    public required DateTimeOffset? InvalidatedAtUtc { get; init; }
    public required SidecarTeamMapping[] Teams { get; init; }
    public required SidecarFixtureMapping[] Fixtures { get; init; }
}

public static class CanonicalEvidenceSidecarCodec
{
    public const int MaximumBytes = 4 * 1024 * 1024;
    public const string DigestSchema = "SS-PROVIDER-OBS/2";
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static CanonicalEvidenceSidecar Parse(string json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw Invalid();
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            if (Duplicates(document.RootElement)) throw Invalid();
            var value = JsonSerializer.Deserialize<CanonicalEvidenceSidecar>(json, Options) ?? throw Invalid();
            ValidateSchema(value);
            return value;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or FormatException)
        { throw Invalid(); }
    }

    public static string Serialize(CanonicalEvidenceSidecar value)
    {
        ValidateSchema(value);
        // Explicit record declaration order and ordinal/numeric collection order define this schema encoding.
        var json = JsonSerializer.Serialize(value with
        {
            Teams = value.Teams.OrderBy(x => x.ProviderTeamId).ToArray(),
            Fixtures = value.Fixtures.OrderBy(x => x.ProviderMatchId).ToArray()
        }, Options);
        if (Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw Invalid();
        return json;
    }

    internal static void ValidateSchema(CanonicalEvidenceSidecar value)
    {
        if (value is null || value.SchemaVersion != 1 || value.Provider != "football-data.org"
            || value.CompetitionId != 2021 || value.SeasonId != 2502 || value.QueryYear != 2026
            || value.TableType != "TOTAL" || value.Scope != "REGULAR_SEASON"
            || value.Stage != "REGULAR_SEASON" || value.Group is not null
            || value.DigestSchema != DigestSchema || !Digest(value.StandingsDigest) || !Digest(value.MatchesDigest)
            || value.Teams is null || value.Teams.Length > 20 || value.Fixtures is null || value.Fixtures.Length > 380
            || !Id(value.CanonicalCompetitionId) || !Id(value.CanonicalSeasonId) || !Id(value.SnapshotId) || !Id(value.ManifestId)
            || !OptionalToken(value.MappingVersion) || !OptionalToken(value.CanonicalVersion)
            || !OptionalToken(value.SnapshotVersion) || !OptionalToken(value.ManifestVersion) || !OptionalToken(value.CommitId)
            || !Utc(value.CutoffUtc) || !Utc(value.CommittedAtUtc) || !Utc(value.InvalidatedAtUtc)) throw Invalid();
        Decision(value.MappingAuthority); Decision(value.SnapshotAuthority); Decision(value.ManifestAuthority); Decision(value.Invalidation);
        if (value.Freshness is not null)
        {
            Decision(value.Freshness.Decision);
            if (!OptionalToken(value.Freshness.CanonicalVersion) || !Utc(value.Freshness.VerifiedAtUtc) || !Utc(value.Freshness.ValidUntilUtc)) throw Invalid();
        }
        foreach (var team in value.Teams)
            if (team is null || team.ProviderTeamId <= 0 || team.TeamId == Guid.Empty) throw Invalid();
        foreach (var fixture in value.Fixtures)
        {
            if (fixture is null || fixture.ProviderMatchId <= 0 || fixture.MatchId == Guid.Empty
                || fixture.ProviderHomeTeamId <= 0 || fixture.ProviderAwayTeamId <= 0
                || fixture.ProviderHomeTeamId == fixture.ProviderAwayTeamId || fixture.HomeTeamId == Guid.Empty
                || fixture.AwayTeamId == Guid.Empty || fixture.HomeTeamId == fixture.AwayTeamId
                || !Id(fixture.ObservationId) || !OptionalToken(fixture.CanonicalVersion) || !Utc(fixture.ObservedAtUtc)) throw Invalid();
            Decision(fixture.Kickoff); Decision(fixture.Status); Decision(fixture.FullTimeScores); Decision(fixture.Duration);
        }
    }

    private static void Decision(SidecarDecision? value)
    {
        if (value is null || !Enum.IsDefined(value.State) || !Id(value.DecisionId) || !OptionalToken(value.PolicyVersion)
            || value.Rejection is not null && !Enum.IsDefined(value.Rejection.Value)) throw Invalid();
    }
    private static bool Digest(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static bool Id(Guid? value) => value is null || value != Guid.Empty;
    private static bool Utc(DateTimeOffset? value) => value is null || value.Value.Offset == TimeSpan.Zero;
    private static bool OptionalToken(string? value) => value is null || value is { Length: > 0 and <= 128 }
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');
    private static bool Duplicates(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
                if (!names.Add(property.Name) || Duplicates(property.Value)) return true;
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) if (Duplicates(item)) return true;
        return false;
    }
    private static FormatException Invalid() => new("Invalid canonical evidence sidecar.");
}

/// <summary>Consistency and content equality only. Authority always remains independently unverified.</summary>
public sealed record SidecarValidation(SidecarClaimState State, bool ContentBindingsMatch, IReadOnlyList<string> Reasons)
{
    public bool IndependentlyVerified => false;
    public bool AuthorizesCanonicalCoverage => false;
    public bool AuthorizesPublicRecentForm => false;
}

public static class CanonicalEvidenceSidecarValidator
{
    public static SidecarValidation Validate(CanonicalEvidenceSidecar sidecar, ObservationArtifactV2 standings,
        ObservationArtifactV2 matches, DateTimeOffset evaluatedAtUtc, string? expectedCanonicalVersion = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reasons = new SortedSet<string>(StringComparer.Ordinal) { "independent_authority_unverified" };
        var invalidated = false;
        var rejected = false;
        SidecarValidation Result(bool binding) => new(invalidated ? SidecarClaimState.Invalidated
            : rejected ? SidecarClaimState.Rejected : SidecarClaimState.Unknown, binding, Array.AsReadOnly(reasons.ToArray()));
        void Fail(string code) { reasons.Add(code); rejected = true; }
        try
        {
            if (sidecar is null || sidecar.Teams is null || sidecar.Teams.Length > 20
                || sidecar.Fixtures is null || sidecar.Fixtures.Length > 380) throw new FormatException();
            // Bind and inspect the same snapshot, even if a typed caller later mutates its arrays.
            sidecar = sidecar with { Teams = sidecar.Teams.ToArray(), Fixtures = sidecar.Fixtures.ToArray() };
            CanonicalEvidenceSidecarCodec.ValidateSchema(sidecar);
        }
        catch (FormatException) { Fail("invalid_sidecar_schema"); return Result(false); }
        string standingsDigest, matchesDigest;
        try
        {
            standings = Snapshot(standings);
            matches = Snapshot(matches);
            standingsDigest = ObservationArtifactV2Codec.ComputeDigest(standings);
            matchesDigest = ObservationArtifactV2Codec.ComputeDigest(matches);
        }
        catch (Exception error) when (error is FormatException or ArgumentException or InvalidOperationException)
        { Fail("invalid_source_artifact"); return Result(false); }
        var bindings = sidecar.StandingsDigest == standingsDigest && sidecar.MatchesDigest == matchesDigest;
        if (!bindings) Fail("source_digest_mismatch");
        if (standings.Kind != "standings" || matches.Kind != "matches") Fail("source_kind_mismatch");
        var captureStart = new[] { SourceTime(standings.RequestStartedAtUtc), SourceTime(matches.RequestStartedAtUtc) }.Min();
        var captureEnd = new[] { SourceTime(standings.RetrievedAtUtc), SourceTime(matches.RetrievedAtUtc) }.Max();
        if (standings.SeasonStartDate != matches.SeasonStartDate || standings.SeasonEndDate != matches.SeasonEndDate
            || captureEnd - captureStart > TimeSpan.FromMinutes(5)) Fail("source_observation_incompatible");
        if (captureEnd > evaluatedAtUtc) Fail("source_timestamp_conflict");
        if ((matches.Matches?.Length ?? 0) != 380) reasons.Add("source_fixture_coverage_incomplete");
        foreach (var artifact in new[] { standings, matches })
            if (artifact.Provider != sidecar.Provider || artifact.CompetitionId != sidecar.CompetitionId
                || artifact.SeasonId != sidecar.SeasonId || artifact.QueryYear != sidecar.QueryYear
                || artifact.TableType != sidecar.TableType || artifact.Scope != sidecar.Scope
                || artifact.Stage != sidecar.Stage || artifact.Group != sidecar.Group) Fail("source_scope_mismatch");
        if (evaluatedAtUtc.Offset != TimeSpan.Zero) Fail("invalid_evaluation_time");
        if (sidecar.CanonicalCompetitionId is null || sidecar.CanonicalSeasonId is null || sidecar.MappingVersion is null)
            reasons.Add("canonical_mapping_missing");
        if (sidecar.CanonicalVersion is null || sidecar.SnapshotId is null || sidecar.SnapshotVersion is null
            || sidecar.ManifestId is null || sidecar.ManifestVersion is null || sidecar.CutoffUtc is null)
            reasons.Add("canonical_version_evidence_missing");
        if (expectedCanonicalVersion is not null && sidecar.CanonicalVersion != expectedCanonicalVersion) Fail("canonical_version_mismatch");
        if (sidecar.CutoffUtc > evaluatedAtUtc || sidecar.CommittedAtUtc > evaluatedAtUtc
            || sidecar.InvalidatedAtUtc > evaluatedAtUtc || sidecar.CommittedAtUtc < sidecar.CutoffUtc) Fail("evidence_timestamp_conflict");
        if ((sidecar.CommitId is null) != (sidecar.CommittedAtUtc is null)) Fail("commit_metadata_incomplete");
        CheckDecision(sidecar.MappingAuthority); CheckDecision(sidecar.SnapshotAuthority); CheckDecision(sidecar.ManifestAuthority);
        CheckDecision(sidecar.Invalidation);
        if (sidecar.InvalidatedAtUtc is not null) { invalidated = true; reasons.Add("evidence_invalidated"); }
        var teams = new Dictionary<int, Guid>();
        var canonicalTeams = new HashSet<Guid>();
        foreach (var team in sidecar.Teams)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!teams.TryAdd(team.ProviderTeamId, team.TeamId) || !canonicalTeams.Add(team.TeamId)) Fail("team_mapping_conflict");
        }
        var sourceTeams = (standings.Standings ?? []).Select(x => x.TeamId).ToHashSet();
        if (!sourceTeams.SetEquals(teams.Keys)) reasons.Add("team_mapping_incomplete");
        var fixtures = new Dictionary<int, SidecarFixtureMapping>();
        var canonicalMatches = new HashSet<Guid>();
        var observationIds = new HashSet<Guid>();
        foreach (var fixture in sidecar.Fixtures)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!fixtures.TryAdd(fixture.ProviderMatchId, fixture) || !canonicalMatches.Add(fixture.MatchId)) Fail("fixture_mapping_conflict");
            if (!teams.TryGetValue(fixture.ProviderHomeTeamId, out var home) || home != fixture.HomeTeamId
                || !teams.TryGetValue(fixture.ProviderAwayTeamId, out var away) || away != fixture.AwayTeamId) Fail("participant_mapping_conflict");
            if (fixture.CanonicalVersion is null || fixture.ObservationId is null || fixture.ObservedAtUtc is null) reasons.Add("fixture_provenance_missing");
            if (fixture.CanonicalVersion is not null && fixture.CanonicalVersion != sidecar.CanonicalVersion) Fail("canonical_version_mismatch");
            if (fixture.ObservationId is Guid observation && !observationIds.Add(observation)) Fail("observation_identity_conflict");
            if (fixture.ObservedAtUtc > evaluatedAtUtc || fixture.ObservedAtUtc > sidecar.CommittedAtUtc
                || fixture.ObservedAtUtc is not null && fixture.ObservedAtUtc != SourceTime(matches.RetrievedAtUtc)) Fail("evidence_timestamp_conflict");
            CheckDecision(fixture.Kickoff); CheckDecision(fixture.Status); CheckDecision(fixture.FullTimeScores); CheckDecision(fixture.Duration);
        }
        foreach (var fixture in matches.Matches ?? [])
            if (!fixtures.TryGetValue(fixture.MatchId, out var mapping)) reasons.Add("fixture_mapping_incomplete");
            else
            {
                if (mapping.ProviderHomeTeamId != fixture.HomeTeamId || mapping.ProviderAwayTeamId != fixture.AwayTeamId) Fail("participant_mapping_conflict");
                CheckSourceField(mapping.Kickoff, fixture.Kickoff); CheckSourceField(mapping.Status, fixture.Status);
                CheckSourceField(mapping.FullTimeScores, fixture.HomeGoals); CheckSourceField(mapping.FullTimeScores, fixture.AwayGoals);
                CheckSourceField(mapping.Duration, fixture.Duration);
                if (fixture.Status is { State: "Value", Value: "FINISHED" } && fixture.Kickoff is { State: "Value", Value: not null }
                    && SourceTime(fixture.Kickoff.Value) > sidecar.CutoffUtc) Fail("finished_cutoff_conflict");
            }
        if (fixtures.Count != (matches.Matches?.Length ?? 0)) reasons.Add("fixture_mapping_incomplete");
        if (sidecar.Freshness is null) reasons.Add("freshness_missing");
        else
        {
            var freshness = sidecar.Freshness;
            CheckDecision(freshness.Decision);
            if (freshness.CanonicalVersion != sidecar.CanonicalVersion) Fail("freshness_version_mismatch");
            if (freshness.VerifiedAtUtc is null || freshness.ValidUntilUtc is null) reasons.Add("freshness_missing");
            if (freshness.VerifiedAtUtc > evaluatedAtUtc || freshness.ValidUntilUtc < freshness.VerifiedAtUtc
                || freshness.VerifiedAtUtc < sidecar.CutoffUtc || freshness.VerifiedAtUtc < sidecar.CommittedAtUtc
                || freshness.VerifiedAtUtc < captureEnd) Fail("freshness_timestamp_conflict");
            if (freshness.ValidUntilUtc < evaluatedAtUtc) reasons.Add("freshness_stale");
        }
        return Result(bindings);

        void CheckSourceField(SidecarDecision decision, FieldObservation field)
        {
            if (decision.State == SidecarClaimState.Verified && field.State != "Value") Fail("source_field_claim_conflict");
        }

        void CheckDecision(SidecarDecision decision)
        {
            if (decision.State == SidecarClaimState.Invalidated) { invalidated = true; reasons.Add("evidence_invalidated"); }
            else if (decision.State == SidecarClaimState.Rejected || decision.Rejection is not null) Fail("evidence_rejected");
            else if (decision.State == SidecarClaimState.Unknown) reasons.Add("evidence_unknown");
            else if (decision.DecisionId is null || decision.PolicyVersion is null) reasons.Add("verification_claim_incomplete");
            // Even a complete Verified claim remains untrusted without independent authority validation.
        }
    }

    private static ObservationArtifactV2 Snapshot(ObservationArtifactV2 artifact)
    {
        if (artifact is null || artifact.Standings?.Length > 20 || artifact.Matches?.Length > 380)
            throw new FormatException();
        return artifact with { Standings = artifact.Standings?.ToArray(), Matches = artifact.Matches?.ToArray() };
    }

    private static DateTimeOffset SourceTime(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.None);
}
