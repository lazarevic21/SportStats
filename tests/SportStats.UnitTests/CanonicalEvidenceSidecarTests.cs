using System.Text.Json.Nodes;
using SportStats.ProviderValidation;
using Xunit;

namespace SportStats.UnitTests;

public sealed class CanonicalEvidenceSidecarTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);
    private static Guid Id(int value) => Guid.Parse($"00000000-0000-0000-0000-{value:D12}");
    private static SidecarDecision Unknown => new() { State = SidecarClaimState.Unknown, DecisionId = null, PolicyVersion = null, Rejection = null };
    private static SidecarDecision Claimed => Unknown with { State = SidecarClaimState.Verified, DecisionId = Id(900), PolicyVersion = "synthetic-v1" };

    [Fact]
    public void CompleteSyntheticFixtureBindingsRemainUntrustedAfterRoundTrip()
    {
        var (standings, matches, sidecar) = Example();
        var observations = new List<ObservationMatchV2>();
        var mappings = new List<SidecarFixtureMapping>();
        for (var home = 1; home <= 20; home++)
        for (var away = 1; away <= 20; away++)
        {
            if (home == away) continue;
            var sourceId = observations.Count + 1;
            observations.Add(matches.Matches![0] with { MatchId = sourceId, HomeTeamId = home, AwayTeamId = away });
            mappings.Add(sidecar.Fixtures[0] with { ProviderMatchId = sourceId, MatchId = Id(1000 + sourceId),
                ObservationId = Id(2000 + sourceId), ProviderHomeTeamId = home, ProviderAwayTeamId = away,
                HomeTeamId = Id(home), AwayTeamId = Id(away) });
        }
        matches = matches with { Matches = observations.ToArray(), ReportedCount = 380 };
        sidecar = sidecar with { Fixtures = mappings.ToArray(), MatchesDigest = ObservationArtifactV2Codec.ComputeDigest(matches) };
        var parsed = CanonicalEvidenceSidecarCodec.Parse(CanonicalEvidenceSidecarCodec.Serialize(sidecar));
        var result = CanonicalEvidenceSidecarValidator.Validate(parsed, standings, matches, Now);
        Assert.True(result.ContentBindingsMatch);
        Assert.Equal(SidecarClaimState.Unknown, result.State);
        Assert.Equal(new[] { "evidence_unknown", "independent_authority_unverified" }, result.Reasons);
        Assert.False(result.IndependentlyVerified);
        Assert.False(result.AuthorizesCanonicalCoverage);
        Assert.False(result.AuthorizesPublicRecentForm);
    }

    [Fact]
    public void MatchingDigestsAndVerifiedClaimsNeverEstablishAuthority()
    {
        var (standings, matches, sidecar) = Example();
        var result = CanonicalEvidenceSidecarValidator.Validate(sidecar, standings, matches, Now, "version-1");
        Assert.True(result.ContentBindingsMatch);
        Assert.False(result.IndependentlyVerified);
        Assert.False(result.AuthorizesCanonicalCoverage);
        Assert.False(result.AuthorizesPublicRecentForm);
        Assert.Equal(SidecarClaimState.Unknown, result.State);
        Assert.Contains("independent_authority_unverified", result.Reasons);
    }

    [Fact]
    public void MissingEvidenceRemainsUnknownAndIsNotSynthesized()
    {
        var (standings, matches, sidecar) = Example();
        sidecar = sidecar with { CanonicalCompetitionId = null, CanonicalSeasonId = null, MappingVersion = null,
            CanonicalVersion = null, SnapshotId = null, SnapshotVersion = null, ManifestId = null, ManifestVersion = null,
            CutoffUtc = null, Freshness = null, Teams = [], Fixtures = [], MappingAuthority = Unknown };
        var roundTrip = CanonicalEvidenceSidecarCodec.Parse(CanonicalEvidenceSidecarCodec.Serialize(sidecar));
        Assert.Null(roundTrip.CanonicalVersion);
        Assert.Null(roundTrip.CommitId);
        var result = CanonicalEvidenceSidecarValidator.Validate(roundTrip, standings, matches, Now);
        Assert.Equal(SidecarClaimState.Unknown, result.State);
        Assert.Contains("canonical_mapping_missing", result.Reasons);
        Assert.Contains("canonical_version_evidence_missing", result.Reasons);
        Assert.Contains("fixture_mapping_incomplete", result.Reasons);
        Assert.Contains("freshness_missing", result.Reasons);
    }

    [Fact]
    public void TamperingAndDigestReplacementAreDetected()
    {
        var (standings, matches, sidecar) = Example();
        var tampered = matches with { Matches = [matches.Matches![0] with { HomeGoals = Value("2") }] };
        var result = CanonicalEvidenceSidecarValidator.Validate(sidecar, standings, tampered, Now);
        Assert.False(result.ContentBindingsMatch);
        Assert.Contains("source_digest_mismatch", result.Reasons);
        result = CanonicalEvidenceSidecarValidator.Validate(sidecar with { StandingsDigest = new string('0', 64) }, standings, matches, Now);
        Assert.False(result.ContentBindingsMatch);
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("competitionId")]
    [InlineData("seasonId")]
    [InlineData("scope")]
    public void IncompatibleSourceIdentityIsRejected(string property)
    {
        var (_, _, sidecar) = Example();
        var node = JsonNode.Parse(CanonicalEvidenceSidecarCodec.Serialize(sidecar))!;
        node[property] = property.EndsWith("Id", StringComparison.Ordinal) ? JsonValue.Create(99) : JsonValue.Create("other");
        Assert.Throws<FormatException>(() => CanonicalEvidenceSidecarCodec.Parse(node.ToJsonString()));
    }

    [Theory]
    [InlineData("teamProvider")]
    [InlineData("teamCanonical")]
    [InlineData("fixtureProvider")]
    [InlineData("fixtureCanonical")]
    [InlineData("participant")]
    public void ConflictingMappingsFailClosed(string conflict)
    {
        var (standings, matches, sidecar) = Example();
        sidecar = conflict switch
        {
            "teamProvider" => sidecar with { Teams = [sidecar.Teams[0], sidecar.Teams[0]] },
            "teamCanonical" => sidecar with { Teams = [sidecar.Teams[0], sidecar.Teams[1] with { TeamId = sidecar.Teams[0].TeamId }] },
            "fixtureProvider" => sidecar with { Fixtures = [sidecar.Fixtures[0], sidecar.Fixtures[0]] },
            "fixtureCanonical" => sidecar with { Fixtures = [sidecar.Fixtures[0], sidecar.Fixtures[0] with { ProviderMatchId = 2 }] },
            _ => sidecar with { Fixtures = [sidecar.Fixtures[0] with { HomeTeamId = Id(99) }] }
        };
        var result = CanonicalEvidenceSidecarValidator.Validate(sidecar, standings, matches, Now);
        Assert.Equal(SidecarClaimState.Rejected, result.State);
        Assert.Contains(result.Reasons, reason => reason.EndsWith("mapping_conflict", StringComparison.Ordinal));
    }

    [Fact]
    public void VersionAndObservationConflictsAreRejected()
    {
        var (standings, matches, sidecar) = Example();
        var result = CanonicalEvidenceSidecarValidator.Validate(sidecar, standings, matches, Now, "version-2");
        Assert.Contains("canonical_version_mismatch", result.Reasons);
        result = CanonicalEvidenceSidecarValidator.Validate(sidecar with { Fixtures = [sidecar.Fixtures[0] with { CanonicalVersion = "other" }] }, standings, matches, Now);
        Assert.Contains("canonical_version_mismatch", result.Reasons);
        result = CanonicalEvidenceSidecarValidator.Validate(sidecar with { Fixtures = [sidecar.Fixtures[0] with { ObservedAtUtc = Now.AddMinutes(1) }] }, standings, matches, Now);
        Assert.Contains("evidence_timestamp_conflict", result.Reasons);
    }

    [Fact]
    public void MissingAndStaleFreshnessNeverUpgradesTrust()
    {
        var (standings, matches, sidecar) = Example();
        var missing = CanonicalEvidenceSidecarValidator.Validate(sidecar with { Freshness = null }, standings, matches, Now);
        Assert.Contains("freshness_missing", missing.Reasons);
        var stale = CanonicalEvidenceSidecarValidator.Validate(sidecar with { Freshness = sidecar.Freshness! with { ValidUntilUtc = Now.AddSeconds(-1) } }, standings, matches, Now);
        Assert.Contains("freshness_stale", stale.Reasons);
        Assert.False(stale.AuthorizesCanonicalCoverage);
        var future = CanonicalEvidenceSidecarValidator.Validate(sidecar with { Freshness = sidecar.Freshness! with { VerifiedAtUtc = Now.AddMinutes(1) } }, standings, matches, Now);
        Assert.Contains("freshness_timestamp_conflict", future.Reasons);
    }

    [Fact]
    public void SourceObservationCompatibilityAndPartialCoverageAreExplicit()
    {
        var (standings, matches, sidecar) = Example();
        var result = CanonicalEvidenceSidecarValidator.Validate(sidecar, standings, matches, Now);
        Assert.Contains("source_fixture_coverage_incomplete", result.Reasons);
        var wrongDates = matches with { SeasonEndDate = "2027-05-31" };
        result = CanonicalEvidenceSidecarValidator.Validate(sidecar, standings, wrongDates, Now);
        Assert.Contains("source_observation_incompatible", result.Reasons);
        var old = standings with { RequestStartedAtUtc = Now.AddMinutes(-6).ToString("O"), RetrievedAtUtc = Now.AddMinutes(-6).AddSeconds(1).ToString("O") };
        result = CanonicalEvidenceSidecarValidator.Validate(sidecar, old, matches, Now);
        Assert.Contains("source_observation_incompatible", result.Reasons);
        result = CanonicalEvidenceSidecarValidator.Validate(sidecar, standings, matches, Now.AddMinutes(-1));
        Assert.Contains("source_timestamp_conflict", result.Reasons);
    }

    [Fact]
    public void VerifiedFieldClaimsCannotConcealMissingSourceValues()
    {
        var (standings, matches, sidecar) = Example();
        matches = matches with { Matches = [matches.Matches![0] with { HomeGoals = Missing }] };
        var result = CanonicalEvidenceSidecarValidator.Validate(sidecar, standings, matches, Now);
        Assert.Contains("source_field_claim_conflict", result.Reasons);
    }

    [Fact]
    public void ExplicitNegativeEvidenceIsDistinctFromUnknown()
    {
        var (standings, matches, sidecar) = Example();
        var rejected = CanonicalEvidenceSidecarValidator.Validate(sidecar with { MappingAuthority = Unknown with { State = SidecarClaimState.Rejected, Rejection = SidecarRejection.Conflict } }, standings, matches, Now);
        Assert.Equal(SidecarClaimState.Rejected, rejected.State);
        Assert.Contains("evidence_rejected", rejected.Reasons);
        var invalidated = CanonicalEvidenceSidecarValidator.Validate(sidecar with { Invalidation = Unknown with { State = SidecarClaimState.Invalidated }, InvalidatedAtUtc = Now }, standings, matches, Now);
        Assert.Equal(SidecarClaimState.Invalidated, invalidated.State);
        Assert.Contains("evidence_invalidated", invalidated.Reasons);
    }

    [Fact]
    public void StrictParsingSuppressesUnknownDuplicateAndSensitiveDiagnostics()
    {
        var (_, _, sidecar) = Example();
        var json = CanonicalEvidenceSidecarCodec.Serialize(sidecar);
        foreach (var malformed in new[] { json.Replace("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1", StringComparison.Ordinal),
            json.Insert(1, "\"private-secret-marker\":\"private-secret-marker\","), "{\"private-secret-marker\":" })
        {
            var error = Assert.Throws<FormatException>(() => CanonicalEvidenceSidecarCodec.Parse(malformed));
            Assert.Equal("Invalid canonical evidence sidecar.", error.Message);
            Assert.Null(error.InnerException);
        }
    }

    [Fact]
    public void SerializationAndReasonsAreDeterministicAndCancellationIsObserved()
    {
        var (standings, matches, sidecar) = Example();
        Assert.Equal(CanonicalEvidenceSidecarCodec.Serialize(sidecar), CanonicalEvidenceSidecarCodec.Serialize(sidecar with { Teams = sidecar.Teams.Reverse().ToArray() }));
        var result = CanonicalEvidenceSidecarValidator.Validate(sidecar, standings, matches, Now);
        Assert.Equal(result.Reasons.Order(StringComparer.Ordinal), result.Reasons);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => CanonicalEvidenceSidecarValidator.Validate(sidecar, standings, matches, Now, cancellationToken: cancelled.Token));
    }

    private static FieldObservation Value(string value) => new() { State = "Value", Value = value, ReasonCode = null };
    private static FieldObservation Missing => new() { State = "Missing", Value = null, ReasonCode = null };

    private static (ObservationArtifactV2 Standings, ObservationArtifactV2 Matches, CanonicalEvidenceSidecar Sidecar) Example()
    {
        // Entirely synthetic claims. No UUID/version/time here represents real canonical evidence.
        var rows = Enumerable.Range(1, 20).Select(i => new ReconciliationStanding { TeamId = i, Position = i,
            Played = 0, Wins = 0, Draws = 0, Losses = 0, GoalsFor = 0, GoalsAgainst = 0, GoalDifference = 0, Points = 0 }).ToArray();
        var standings = new ObservationArtifactV2 { SchemaVersion = 2, Kind = "standings", Provider = "football-data.org", CompetitionCode = "PL",
            CompetitionId = 2021, SeasonId = 2502, QueryYear = 2026, SeasonStartDate = "2026-08-21", SeasonEndDate = "2027-05-30",
            TableType = "TOTAL", Scope = "REGULAR_SEASON", Stage = "REGULAR_SEASON", Group = null, SourceEndpoint = "competition-standings-season",
            ScopePolicy = "PL-2026-TOTAL-1", RequestStartedAtUtc = Now.AddSeconds(-2).ToString("O"), RetrievedAtUtc = Now.AddSeconds(-1).ToString("O"),
            ServerDateUtc = null, Standings = rows, Matches = null, ReportedCount = null, ReportedPlayed = null };
        var matches = standings with { Kind = "matches", SourceEndpoint = "competition-matches-season", Standings = null, ReportedCount = 1, ReportedPlayed = 0,
            Matches = [new() { MatchId = 1, HomeTeamId = 1, AwayTeamId = 2, Stage = "REGULAR_SEASON", Group = null,
                Kickoff = Value(Now.AddDays(1).ToString("O")), Status = Value("TIMED"), HomeGoals = Value("0"), AwayGoals = Value("0"),
                Duration = Value("REGULAR"), ProviderUpdated = Missing }] };
        var sidecar = new CanonicalEvidenceSidecar { SchemaVersion = 1, Provider = "football-data.org", CompetitionId = 2021, SeasonId = 2502,
            QueryYear = 2026, TableType = "TOTAL", Scope = "REGULAR_SEASON", Stage = "REGULAR_SEASON", Group = null,
            DigestSchema = CanonicalEvidenceSidecarCodec.DigestSchema, StandingsDigest = ObservationArtifactV2Codec.ComputeDigest(standings),
            MatchesDigest = ObservationArtifactV2Codec.ComputeDigest(matches), CanonicalCompetitionId = Id(100), CanonicalSeasonId = Id(101),
            MappingVersion = "mapping-1", CanonicalVersion = "version-1", SnapshotId = Id(102), SnapshotVersion = "snapshot-1",
            ManifestId = Id(103), ManifestVersion = "manifest-1", CutoffUtc = Now.AddSeconds(-1), CommitId = null, CommittedAtUtc = null,
            MappingAuthority = Claimed, SnapshotAuthority = Claimed, ManifestAuthority = Claimed, Invalidation = Unknown, InvalidatedAtUtc = null,
            Freshness = new() { Decision = Claimed, CanonicalVersion = "version-1", VerifiedAtUtc = Now.AddSeconds(-1), ValidUntilUtc = Now.AddMinutes(1) },
            Teams = Enumerable.Range(1, 20).Select(i => new SidecarTeamMapping { ProviderTeamId = i, TeamId = Id(i) }).ToArray(),
            Fixtures = [new() { ProviderMatchId = 1, MatchId = Id(104), ProviderHomeTeamId = 1, ProviderAwayTeamId = 2,
                HomeTeamId = Id(1), AwayTeamId = Id(2), ObservationId = Id(105), CanonicalVersion = "version-1", ObservedAtUtc = Now.AddSeconds(-1),
                Kickoff = Claimed, Status = Claimed, FullTimeScores = Claimed, Duration = Claimed }] };
        return (standings, matches, sidecar);
    }
}
