using System.Text.Json.Nodes;
using SportStats.Application.Football.Standings;
using SportStats.ProviderValidation;
using Xunit;

namespace SportStats.UnitTests;

public sealed class EvidenceAdmissionTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);
    private const string Sensitive = "private-marker-never-emit";
    private static Guid Id(int value) => Guid.Parse($"00000000-0000-0000-0000-{value:D12}");
    private static SidecarDecision Unknown => new() { State = SidecarClaimState.Unknown, DecisionId = null, PolicyVersion = null, Rejection = null };
    private static SidecarDecision Claim => Unknown with { State = SidecarClaimState.Verified, DecisionId = Id(900), PolicyVersion = "synthetic-policy" };

    [Fact]
    public void CompleteContentBoundVerifiedClaimsRemainUnauthenticatedAndUnadmitted()
    {
        var (standings, matches, sidecar) = Example(complete: true);
        var result = Evaluate(standings, matches, sidecar);
        Assert.True(result.StructurallyValid);
        Assert.True(result.ContentBound);
        Assert.False(result.IndependentlyAuthenticated);
        Assert.False(result.CanonicallyCommitted);
        Assert.False(result.FreshAndComplete);
        Assert.False(result.Admitted);
        Assert.False(result.AuthorizesPublicRecentForm);
        Assert.Contains(result.Reasons, reason => reason.Contains("authority", StringComparison.Ordinal));
        var form = new StandingRowResponse(1, new(Id(1), "Synthetic Club")).RecentForm;
        Assert.Equal("unavailable", form.Availability);
        Assert.Equal("match_coverage_unverified", form.Reason);
        Assert.Null(form.Results);
    }

    [Theory]
    [InlineData("standings")]
    [InlineData("matches")]
    [InlineData("sidecar")]
    public void MalformedSchemaNeverEscapesRawDiagnostics(string input)
    {
        var (standings, matches, sidecar) = Example();
        var result = EvidenceAdmissionBoundary.Evaluate(input == "standings" ? "{\"" + Sensitive : ObservationArtifactV2Codec.Serialize(standings),
            input == "matches" ? "{\"" + Sensitive : ObservationArtifactV2Codec.Serialize(matches),
            input == "sidecar" ? "{\"" + Sensitive : CanonicalEvidenceSidecarCodec.Serialize(sidecar), Now);
        Assert.False(result.StructurallyValid);
        Assert.False(result.Admitted);
        Assert.DoesNotContain(Sensitive, string.Join(";", result.Reasons));
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("competitionId")]
    [InlineData("seasonId")]
    [InlineData("queryYear")]
    [InlineData("scope")]
    [InlineData("stage")]
    [InlineData("group")]
    [InlineData("schemaVersion")]
    public void IncorrectSourceProfileAndSchemaRejectWithoutContentBinding(string field)
    {
        var (standings, matches, sidecar) = Example();
        var node = JsonNode.Parse(ObservationArtifactV2Codec.Serialize(matches))!;
        node[field] = field is "competitionId" or "seasonId" or "queryYear" or "schemaVersion" ? JsonValue.Create(99) : JsonValue.Create(Sensitive);
        var result = EvidenceAdmissionBoundary.Evaluate(ObservationArtifactV2Codec.Serialize(standings), node.ToJsonString(),
            CanonicalEvidenceSidecarCodec.Serialize(sidecar), Now);
        Assert.False(result.StructurallyValid);
        Assert.False(result.ContentBound);
        Assert.False(result.Admitted);
        Assert.DoesNotContain(Sensitive, string.Join(";", result.Reasons));
    }

    [Fact]
    public void SourceTamperingAndFalseDigestAreContentFailures()
    {
        var (standings, matches, sidecar) = Example();
        matches = matches with { Matches = [matches.Matches![0] with { HomeGoals = Value("2") }, matches.Matches[1]] };
        var result = Evaluate(standings, matches, sidecar);
        Assert.True(result.StructurallyValid);
        Assert.False(result.ContentBound);
        Assert.Contains("source_digest_mismatch", result.Reasons);
        result = Evaluate(standings, matches, sidecar with { MatchesDigest = new string('0', 64) });
        Assert.False(result.ContentBound);
        Assert.False(result.Admitted);
    }

    [Fact]
    public void WholeSidecarBindingChangesWhenOnlyCanonicalClaimsAreTampered()
    {
        var (standings, matches, sidecar) = Example();
        var original = Evaluate(standings, matches, sidecar);
        var tampered = Evaluate(standings, matches, sidecar with { SnapshotVersion = "other-synthetic-snapshot" });
        Assert.True(original.ContentBound);
        Assert.True(tampered.ContentBound);
        Assert.NotNull(original.SidecarContentDigest);
        Assert.NotEqual(original.SidecarContentDigest, tampered.SidecarContentDigest);
        Assert.False(tampered.Admitted);
    }

    [Fact]
    public void MissingCanonicalMappingsRemainMissingEvenWhenSourceDigestsMatch()
    {
        var (standings, matches, sidecar) = Example();
        sidecar = sidecar with { CanonicalCompetitionId = null, CanonicalSeasonId = null, MappingVersion = null, Teams = [], Fixtures = [] };
        var result = Evaluate(standings, matches, sidecar);
        Assert.True(result.ContentBound);
        Assert.Contains("canonical_mapping_missing", result.Reasons);
        Assert.Contains("fixture_mapping_incomplete", result.Reasons);
        Assert.False(result.Admitted);
    }

    [Theory]
    [InlineData("providerTeam")]
    [InlineData("canonicalTeam")]
    [InlineData("providerFixture")]
    [InlineData("canonicalFixture")]
    [InlineData("participant")]
    [InlineData("observation")]
    public void AmbiguousAndConflictingMappingsCannotBeAdmitted(string conflict)
    {
        var (standings, matches, sidecar) = Example();
        sidecar = conflict switch
        {
            "providerTeam" => sidecar with { Teams = [sidecar.Teams[0], sidecar.Teams[0]] },
            "canonicalTeam" => sidecar with { Teams = [sidecar.Teams[0], sidecar.Teams[1] with { TeamId = sidecar.Teams[0].TeamId }] },
            "providerFixture" => sidecar with { Fixtures = [sidecar.Fixtures[0], sidecar.Fixtures[0]] },
            "canonicalFixture" => sidecar with { Fixtures = [sidecar.Fixtures[0], sidecar.Fixtures[1] with { MatchId = sidecar.Fixtures[0].MatchId }] },
            "participant" => sidecar with { Fixtures = [sidecar.Fixtures[0] with { HomeTeamId = Id(99) }, sidecar.Fixtures[1]] },
            _ => sidecar with { Fixtures = [sidecar.Fixtures[0], sidecar.Fixtures[1] with { ObservationId = sidecar.Fixtures[0].ObservationId }] }
        };
        var result = Evaluate(standings, matches, sidecar);
        Assert.Contains(result.Reasons, reason => reason.Contains("conflict", StringComparison.Ordinal));
        Assert.False(result.Admitted);
    }

    [Fact]
    public void VersionAndTimestampConflictsFailClosed()
    {
        var (standings, matches, sidecar) = Example();
        var result = Evaluate(standings, matches, sidecar with { Fixtures = [sidecar.Fixtures[0] with { CanonicalVersion = "other" }, sidecar.Fixtures[1]] });
        Assert.Contains("canonical_version_mismatch", result.Reasons);
        result = Evaluate(standings, matches, sidecar with { Fixtures = [sidecar.Fixtures[0] with { ObservedAtUtc = Now.AddSeconds(1) }, sidecar.Fixtures[1]] });
        Assert.Contains("evidence_timestamp_conflict", result.Reasons);
        Assert.False(result.Admitted);
    }

    [Theory]
    [InlineData(SidecarRejection.Superseded)]
    [InlineData(SidecarRejection.Conflict)]
    [InlineData(SidecarRejection.Retracted)]
    public void NegativeCorrectionClaimsCannotBeErasedByOtherVerifiedClaims(SidecarRejection rejection)
    {
        var (standings, matches, sidecar) = Example();
        sidecar = sidecar with { Fixtures = [sidecar.Fixtures[0] with { Status = Claim with { Rejection = rejection } }, sidecar.Fixtures[1]] };
        var result = Evaluate(standings, matches, sidecar);
        Assert.Contains("evidence_rejected", result.Reasons);
        Assert.False(result.Admitted);
        Assert.False(result.IndependentlyAuthenticated);
    }

    [Fact]
    public void MissingFreshnessAndInvalidationAreNeverFreshCompleteEvidence()
    {
        var (standings, matches, sidecar) = Example();
        var result = Evaluate(standings, matches, sidecar with { Freshness = null });
        Assert.Contains("freshness_missing", result.Reasons);
        Assert.False(result.FreshAndComplete);
        result = Evaluate(standings, matches, sidecar with { Invalidation = Unknown with { State = SidecarClaimState.Invalidated }, InvalidatedAtUtc = Now });
        Assert.Contains("evidence_invalidated", result.Reasons);
        Assert.False(result.Admitted);
    }

    [Fact]
    public void RejectionReasonsAreStableOrdinalSortedAndDeduplicatedAcrossInputOrder()
    {
        var (standings, matches, sidecar) = Example();
        sidecar = sidecar with { Freshness = null };
        var result = Evaluate(standings, matches, sidecar);
        var reversed = Evaluate(standings with { Standings = standings.Standings!.Reverse().ToArray() },
            matches with { Matches = matches.Matches!.Reverse().ToArray() },
            sidecar with { Teams = sidecar.Teams.Reverse().ToArray(), Fixtures = sidecar.Fixtures.Reverse().ToArray() });
        Assert.Equal(result.Reasons, reversed.Reasons);
        Assert.Equal(result.Reasons.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal), result.Reasons);
    }

    [Fact]
    public async Task V1WorkflowRemainsUsableAndAdmissionRejectsItsSchema()
    {
        var source = MatchResponseInspectorTests.FullSchedule().ToJsonString();
        var v1 = await ReconciliationArtifactCodec.FromMatchesAsync(source, Now.AddSeconds(-2), Now.AddSeconds(-1));
        var json = ReconciliationArtifactCodec.Serialize(v1);
        Assert.Equal(1, ReconciliationArtifactCodec.Parse(json).SchemaVersion);
        var (standings, _, sidecar) = Example();
        var result = EvidenceAdmissionBoundary.Evaluate(ObservationArtifactV2Codec.Serialize(standings), json, CanonicalEvidenceSidecarCodec.Serialize(sidecar), Now);
        Assert.False(result.StructurallyValid);
        Assert.False(result.Admitted);
    }

    [Fact]
    public void CancellationPreventsAdmissionWork()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => EvidenceAdmissionBoundary.Evaluate("", "", "", Now, cancellationToken: cancelled.Token));
    }

    [Theory]
    [InlineData("canonical", "canonical_version_mismatch")]
    [InlineData("snapshot", "snapshot_identity_mismatch")]
    [InlineData("snapshotVersion", "snapshot_version_mismatch")]
    [InlineData("manifest", "manifest_identity_mismatch")]
    [InlineData("manifestVersion", "manifest_version_mismatch")]
    public void ExpectedSnapshotAndVersionReferencesAreConstraintsNotAuthority(string mismatch, string reason)
    {
        var (standings, matches, sidecar) = Example();
        var context = mismatch switch
        {
            "canonical" => new EvidenceAdmissionExpectations { CanonicalVersion = "other" },
            "snapshot" => new EvidenceAdmissionExpectations { SnapshotId = Id(999) },
            "snapshotVersion" => new EvidenceAdmissionExpectations { SnapshotVersion = "other" },
            "manifest" => new EvidenceAdmissionExpectations { ManifestId = Id(999) },
            _ => new EvidenceAdmissionExpectations { ManifestVersion = "other" }
        };
        var result = Evaluate(standings, matches, sidecar, context);
        Assert.Contains(reason, result.Reasons);
        Assert.False(result.Admitted);
        Assert.False(result.IndependentlyAuthenticated);
    }

    [Theory]
    [InlineData("competition", "canonical_competition_mismatch")]
    [InlineData("season", "canonical_season_mismatch")]
    [InlineData("mapping", "mapping_version_mismatch")]
    [InlineData("cutoff", "cutoff_mismatch")]
    public void CanonicalIdentityMappingAndCutoffConstraintsMustMatch(string mismatch, string reason)
    {
        var (standings, matches, sidecar) = Example();
        var context = mismatch switch
        {
            "competition" => new EvidenceAdmissionExpectations { CanonicalCompetitionId = Id(999) },
            "season" => new EvidenceAdmissionExpectations { CanonicalSeasonId = Id(999) },
            "mapping" => new EvidenceAdmissionExpectations { MappingVersion = "other" },
            _ => new EvidenceAdmissionExpectations { CutoffUtc = Now.AddSeconds(-10) }
        };
        var result = Evaluate(standings, matches, sidecar, context);
        Assert.Contains(reason, result.Reasons);
        Assert.False(result.ClaimsConsistent);
        Assert.False(result.Admitted);
    }

    [Theory]
    [InlineData("competition")]
    [InlineData("season")]
    [InlineData("mapping")]
    [InlineData("cutoff")]
    public void InvalidConstraintTypesAndTokensFailWithSanitizedReasons(string invalid)
    {
        var (standings, matches, sidecar) = Example();
        var context = invalid switch
        {
            "competition" => new EvidenceAdmissionExpectations { CanonicalCompetitionId = Guid.Empty },
            "season" => new EvidenceAdmissionExpectations { CanonicalSeasonId = Guid.Empty },
            "mapping" => new EvidenceAdmissionExpectations { MappingVersion = Sensitive + "\n" },
            _ => new EvidenceAdmissionExpectations { CutoffUtc = Now.ToOffset(TimeSpan.FromHours(1)) }
        };
        var result = Evaluate(standings, matches, sidecar, context);
        Assert.Contains("invalid_expectation_context", result.Reasons);
        Assert.DoesNotContain(Sensitive, string.Join(";", result.Reasons));
        Assert.False(result.Admitted);
    }

    [Theory]
    [InlineData("missing", "observation_reference_incomplete")]
    [InlineData("wrong", "observation_reference_mismatch")]
    [InlineData("duplicate", "observation_reference_conflict")]
    public void ObservationReferenceSetsMustMatchExactly(string mismatch, string reason)
    {
        var (standings, matches, sidecar) = Example();
        var reference = new ExpectedObservationReference(1, sidecar.Fixtures[0].ObservationId!.Value);
        IReadOnlyList<ExpectedObservationReference> references = mismatch switch
        {
            "missing" => [reference],
            "wrong" => [reference, new(2, Id(999))],
            _ => [reference, reference]
        };
        var result = Evaluate(standings, matches, sidecar, new() { Observations = references });
        Assert.Contains(reason, result.Reasons);
        Assert.False(result.Admitted);
    }

    [Theory]
    [InlineData(ObservationCorrectionState.Superseded, "observation_superseded")]
    [InlineData(ObservationCorrectionState.Invalidated, "evidence_invalidated")]
    [InlineData(ObservationCorrectionState.Unresolved, "unresolved_correction")]
    public void CorrectionNoticesRejectAffectedObservationsWithoutTimestampPrecedence(ObservationCorrectionState state, string reason)
    {
        var (standings, matches, sidecar) = Example();
        var result = Evaluate(standings, matches, sidecar, new()
        {
            Corrections = [new(sidecar.Fixtures[0].ObservationId!.Value, state)]
        });
        Assert.Contains(reason, result.Reasons);
        Assert.False(result.Admitted);
        Assert.False(result.FreshAndComplete);
    }

    [Fact]
    public void EmptyCorrectionClaimsAndMatchingExpectedReferencesCannotSelfApproveEvidence()
    {
        var (standings, matches, sidecar) = Example(complete: true);
        var result = Evaluate(standings, matches, sidecar, new()
        {
            CanonicalCompetitionId = sidecar.CanonicalCompetitionId, CanonicalSeasonId = sidecar.CanonicalSeasonId,
            MappingVersion = sidecar.MappingVersion, CutoffUtc = sidecar.CutoffUtc,
            CanonicalVersion = sidecar.CanonicalVersion, SnapshotId = sidecar.SnapshotId, SnapshotVersion = sidecar.SnapshotVersion,
            ManifestId = sidecar.ManifestId, ManifestVersion = sidecar.ManifestVersion,
            Observations = sidecar.Fixtures.Select(f => new ExpectedObservationReference(f.ProviderMatchId, f.ObservationId!.Value)).ToArray(),
            Corrections = []
        });
        Assert.Contains("correction_history_unverified", result.Reasons);
        Assert.Contains("authority_verifier_unavailable", result.Reasons);
        Assert.True(result.ClaimsConsistent);
        Assert.False(result.Admitted);
        Assert.False(result.AdmissionEnabled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstraintEnumerationIsBoundedEvenWhenCollectionCountUnderreports(bool corrections)
    {
        var (standings, matches, sidecar) = Example();
        var refs = new Endless<ExpectedObservationReference>(new(1, Id(2001)));
        var notices = new Endless<ObservationCorrectionNotice>(new(Id(2001), ObservationCorrectionState.Unresolved));
        var result = Evaluate(standings, matches, sidecar, corrections
            ? new() { Corrections = notices } : new() { Observations = refs });
        Assert.Contains("invalid_expectation_context", result.Reasons);
        Assert.Equal(corrections ? EvidenceAdmissionBoundary.MaximumCorrectionNotices + 1 : EvidenceAdmissionBoundary.MaximumObservationReferences + 1,
            corrections ? notices.Yielded : refs.Yielded);
        Assert.False(result.Admitted);
    }

    [Fact]
    public void UnknownCorrectionReferencesRemainUnresolvedRatherThanBeingIgnored()
    {
        var (standings, matches, sidecar) = Example();
        var result = Evaluate(standings, matches, sidecar, new() { Corrections = [new(Id(999), ObservationCorrectionState.Superseded, Id(998))] });
        Assert.Contains("correction_reference_unresolved", result.Reasons);
        Assert.False(result.Admitted);
    }

    [Fact]
    public void ThrowingConstraintEnumeratorCannotExposeRawSensitiveDiagnostics()
    {
        var (standings, matches, sidecar) = Example();
        var result = Evaluate(standings, matches, sidecar, new()
        {
            Observations = new ThrowingList<ExpectedObservationReference>(new InvalidOperationException(Sensitive))
        });
        Assert.Contains("invalid_expectation_context", result.Reasons);
        Assert.DoesNotContain(Sensitive, string.Join(";", result.Reasons));
        Assert.False(result.Admitted);
    }

    [Fact]
    public void ConstraintEnumerationCancellationStillPropagates()
    {
        var (standings, matches, sidecar) = Example();
        var context = new EvidenceAdmissionExpectations
        {
            Corrections = new ThrowingList<ObservationCorrectionNotice>(new OperationCanceledException())
        };
        Assert.Throws<OperationCanceledException>(() => Evaluate(standings, matches, sidecar, context));
    }

    private static EvidenceAdmissionResult Evaluate(ObservationArtifactV2 standings, ObservationArtifactV2 matches, CanonicalEvidenceSidecar sidecar) =>
        EvidenceAdmissionBoundary.Evaluate(ObservationArtifactV2Codec.Serialize(standings), ObservationArtifactV2Codec.Serialize(matches), CanonicalEvidenceSidecarCodec.Serialize(sidecar), Now);

    private static EvidenceAdmissionResult Evaluate(ObservationArtifactV2 standings, ObservationArtifactV2 matches, CanonicalEvidenceSidecar sidecar, EvidenceAdmissionExpectations expectations) =>
        EvidenceAdmissionBoundary.Evaluate(ObservationArtifactV2Codec.Serialize(standings), ObservationArtifactV2Codec.Serialize(matches), CanonicalEvidenceSidecarCodec.Serialize(sidecar), Now, expectations);

    private static FieldObservation Value(string value) => new() { State = "Value", Value = value, ReasonCode = null };

    private static (ObservationArtifactV2 Standings, ObservationArtifactV2 Matches, CanonicalEvidenceSidecar Sidecar) Example(bool complete = false)
    {
        // Every identifier, version and authority claim below is synthetic test data.
        var rows = Enumerable.Range(1, 20).Select(i => new ReconciliationStanding { TeamId = i, Position = i,
            Played = 0, Wins = 0, Draws = 0, Losses = 0, GoalsFor = 0, GoalsAgainst = 0, GoalDifference = 0, Points = 0 }).ToArray();
        var standings = new ObservationArtifactV2 { SchemaVersion = 2, Kind = "standings", Provider = "football-data.org", CompetitionCode = "PL",
            CompetitionId = 2021, SeasonId = 2502, QueryYear = 2026, SeasonStartDate = "2026-08-21", SeasonEndDate = "2027-05-30",
            TableType = "TOTAL", Scope = "REGULAR_SEASON", Stage = "REGULAR_SEASON", Group = null, SourceEndpoint = "competition-standings-season",
            ScopePolicy = "PL-2026-TOTAL-1", RequestStartedAtUtc = Now.AddSeconds(-2).ToString("O"), RetrievedAtUtc = Now.AddSeconds(-1).ToString("O"),
            ServerDateUtc = null, Standings = rows, Matches = null, ReportedCount = null, ReportedPlayed = null };
        var observations = new List<ObservationMatchV2>();
        var mappings = new List<SidecarFixtureMapping>();
        for (var home = 1; home <= (complete ? 20 : 1); home++)
        for (var away = 1; away <= (complete ? 20 : 3); away++)
        {
            if (home == away) continue;
            var sourceId = observations.Count + 1;
            observations.Add(new() { MatchId = sourceId, HomeTeamId = home, AwayTeamId = away, Stage = "REGULAR_SEASON", Group = null,
                Kickoff = Value(Now.AddDays(1).ToString("O")), Status = Value("TIMED"), HomeGoals = Value("0"), AwayGoals = Value("0"),
                Duration = Value("REGULAR"), ProviderUpdated = new() { State = "Missing", Value = null, ReasonCode = null } });
            mappings.Add(new() { ProviderMatchId = sourceId, MatchId = Id(1000 + sourceId), ProviderHomeTeamId = home, ProviderAwayTeamId = away,
                HomeTeamId = Id(home), AwayTeamId = Id(away), ObservationId = Id(2000 + sourceId), CanonicalVersion = "version-1", ObservedAtUtc = Now.AddSeconds(-1),
                Kickoff = Claim, Status = Claim, FullTimeScores = Claim, Duration = Claim });
        }
        var matches = standings with { Kind = "matches", SourceEndpoint = "competition-matches-season", Standings = null,
            ReportedCount = observations.Count, ReportedPlayed = 0, Matches = observations.ToArray() };
        var sidecar = new CanonicalEvidenceSidecar { SchemaVersion = 1, Provider = "football-data.org", CompetitionId = 2021, SeasonId = 2502,
            QueryYear = 2026, TableType = "TOTAL", Scope = "REGULAR_SEASON", Stage = "REGULAR_SEASON", Group = null,
            DigestSchema = CanonicalEvidenceSidecarCodec.DigestSchema, StandingsDigest = ObservationArtifactV2Codec.ComputeDigest(standings),
            MatchesDigest = ObservationArtifactV2Codec.ComputeDigest(matches), CanonicalCompetitionId = Id(100), CanonicalSeasonId = Id(101),
            MappingVersion = "mapping-1", CanonicalVersion = "version-1", SnapshotId = Id(102), SnapshotVersion = "snapshot-1",
            ManifestId = Id(103), ManifestVersion = "manifest-1", CutoffUtc = Now.AddSeconds(-1), CommitId = null, CommittedAtUtc = null,
            MappingAuthority = Claim, SnapshotAuthority = Claim, ManifestAuthority = Claim, Invalidation = Unknown, InvalidatedAtUtc = null,
            Freshness = new() { Decision = Claim, CanonicalVersion = "version-1", VerifiedAtUtc = Now.AddSeconds(-1), ValidUntilUtc = Now.AddMinutes(1) },
            Teams = Enumerable.Range(1, 20).Select(i => new SidecarTeamMapping { ProviderTeamId = i, TeamId = Id(i) }).ToArray(), Fixtures = mappings.ToArray() };
        return (standings, matches, sidecar);
    }

    private sealed class Endless<T>(T value) : IReadOnlyList<T>
    {
        public int Yielded { get; private set; }
        public int Count => 1;
        public T this[int index] => value;
        public IEnumerator<T> GetEnumerator()
        {
            while (true) { Yielded++; yield return value; }
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ThrowingList<T>(Exception error) : IReadOnlyList<T>
    {
        public int Count => 1;
        public T this[int index] => throw error;
        public IEnumerator<T> GetEnumerator() => throw error;
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
