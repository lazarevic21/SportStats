using SportStats.Application.Football.Coverage;
using SportStats.Application.Football.Standings;
using Xunit;

namespace SportStats.UnitTests;

public sealed class CoverageCheckpointTests
{
    private static readonly DateTime Now = new(2026, 10, 27, 12, 0, 0, DateTimeKind.Utc);
    private static Guid Id(int value) => Guid.Parse($"00000000-0000-0000-0000-{value:D12}");

    [Fact]
    public void PremierLeagueProfileValidatesSynthetic380FixtureManifestWith80Finished()
    {
        var profile = CoverageProfile.PremierLeague2026(Id(1000), Id(1001));
        var participants = Enumerable.Range(1, 20).Select(i => new ParticipantMapping(i.ToString(), Id(i))).ToArray();
        var fixtures = (from home in participants from away in participants where home.TeamId != away.TeamId
            select (home, away)).Select((pair, index) => new FixtureIdentity((index + 1).ToString(), Id(2000 + index),
                pair.home.ProviderTeamId, pair.away.ProviderTeamId, pair.home.TeamId, pair.away.TeamId)).ToArray();
        var observations = fixtures.Select((fixture, index) => new CanonicalMatchEvidence(profile.Scope, fixture,
            index < 80 ? Now.AddDays(-1) : Now.AddDays(1), index < 80 ? "FINISHED" : "TIMED",
            index < 80 ? 0 : null, index < 80 ? 0 : null, index < 80 ? "REGULAR" : null,
            new(Id(3000 + index), "synthetic-season-matches", null, null, "synthetic-v1", Now.AddMinutes(-1), null,
                EvidenceState.Verified, true, true, true, true))).ToArray();
        var rows = participants.Select(team =>
        {
            var played = fixtures.Take(80).Count(f => f.HomeTeamId == team.TeamId || f.AwayTeamId == team.TeamId);
            return new StandingStatistics(team.TeamId, played, 0, played, 0, 0, 0, 0);
        }).ToArray();
        var result = CoverageValidator.Validate(new(profile,
            new(Id(4000), profile.Scope, "synthetic-v1", EvidenceState.Verified, participants, fixtures),
            new(Id(4001), profile.Scope, "synthetic-v1", Now.AddMinutes(-2), EvidenceState.Verified, rows),
            observations, new("synthetic-v1", Now.AddMinutes(-1), EvidenceState.Verified, Id(4002)),
            "synthetic-v1", Now));
        Assert.True(result.EligibleForAtomicCommit);
        Assert.Equal(20, result.Teams.Count);
        Assert.Equal(160, result.Teams.Sum(team => team.Played));
        Assert.False(result.AuthorizesPublicRecentForm);
    }

    [Fact]
    public void CompleteVerifiedEvidenceIsOnlyEligibleForFutureAtomicCommit()
    {
        var request = Valid();
        var result = CoverageValidator.Validate(request);
        Assert.True(result.EligibleForAtomicCommit);
        Assert.Empty(result.Reasons);
        Assert.Equal(request.Snapshot.SnapshotId, result.SnapshotId);
        Assert.Equal(request.Manifest.ManifestId, result.ManifestId);
        Assert.Equal(request.Snapshot.CutoffUtc, result.CutoffUtc);
        Assert.All(result.Teams, team => Assert.True(team.MatchesStanding));
        Assert.False(result.AuthorizesPublicRecentForm);
        var row = new StandingRowResponse(1, new(Id(1), "Synthetic"));
        Assert.Equal("unavailable", row.RecentForm.Availability);
        Assert.Equal("match_coverage_unverified", row.RecentForm.Reason);
        Assert.Null(row.RecentForm.Results);
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("providerCompetition")]
    [InlineData("providerSeason")]
    [InlineData("year")]
    [InlineData("canonicalCompetition")]
    [InlineData("canonicalSeason")]
    [InlineData("table")]
    [InlineData("scope")]
    [InlineData("stage")]
    [InlineData("group")]
    public void ExactSourceSeasonAndStandingsScopeAreRequired(string field)
    {
        var request = Valid();
        var scope = request.Profile.Scope;
        var wrong = field switch
        {
            "provider" => scope with { ProviderKey = "other" },
            "providerCompetition" => scope with { ProviderCompetitionId = "99" },
            "providerSeason" => scope with { ProviderSeasonId = "99" },
            "year" => scope with { QueryYear = 2025 },
            "canonicalCompetition" => scope with { CompetitionId = Id(99) },
            "canonicalSeason" => scope with { SeasonId = Id(99) },
            "table" => scope with { TableType = "HOME" },
            "scope" => scope with { Scope = "PLAYOFFS" },
            "stage" => scope with { Stage = "GROUP_STAGE" },
            _ => scope with { Group = "GROUP_A" }
        };
        Failed(request with { Snapshot = request.Snapshot with { Scope = wrong } });
        Failed(request with { Manifest = request.Manifest with { Scope = wrong } });
        Failed(request with { Observations = [request.Observations[0] with { Scope = wrong }, request.Observations[1]] });
    }

    [Fact]
    public void CompleteIdentityManifestCannotBeInferredFromObservedCount()
    {
        var request = Valid();
        Failed(request with { Manifest = request.Manifest with { Fixtures = [request.Manifest.Fixtures[0]] } });
        Failed(request with { Manifest = request.Manifest with { Fixtures = [request.Manifest.Fixtures[0], request.Manifest.Fixtures[0]] } });
        Failed(request with { Manifest = request.Manifest with { Participants = [request.Manifest.Participants[0]] } });
        Failed(request with { Manifest = request.Manifest with { Participants = [request.Manifest.Participants[0], request.Manifest.Participants[0]] } });
        Failed(request with { Observations = [request.Observations[0]] });
        Failed(request with { Observations = [request.Observations[0], request.Observations[0]] });
    }

    [Theory]
    [InlineData("score")]
    [InlineData("status")]
    [InlineData("missingScore")]
    [InlineData("duration")]
    [InlineData("mapping")]
    public void ConflictingOrUnresolvedMatchEvidenceFailsClosed(string field)
    {
        var request = Valid();
        var first = request.Observations[0];
        var wrong = field switch
        {
            "score" => first with { HomeGoals = 4 },
            "status" => first with { Status = "TIMED" },
            "missingScore" => first with { AwayGoals = null },
            "duration" => first with { Duration = "EXTRA_TIME" },
            _ => first with { Identity = first.Identity with { ProviderHomeTeamId = "99" } }
        };
        Failed(request with { Observations = [wrong, request.Observations[1]] });
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("kickoff")]
    [InlineData("status")]
    [InlineData("score")]
    [InlineData("duration")]
    [InlineData("unverified")]
    [InlineData("rejected")]
    [InlineData("invalidated")]
    public void IdentityMappingAndSuccessfulArithmeticDoNotVerifyCurrentFields(string field)
    {
        var request = Valid();
        var first = request.Observations[0];
        var provenance = first.Provenance!;
        var wrong = field switch
        {
            "missing" => null,
            "kickoff" => provenance with { KickoffVerified = false },
            "status" => provenance with { StatusVerified = false },
            "score" => provenance with { FullTimeScoreVerified = false },
            "duration" => provenance with { DurationVerified = false },
            "unverified" => provenance with { State = EvidenceState.Unverified },
            "rejected" => provenance with { State = EvidenceState.Rejected },
            _ => provenance with { State = EvidenceState.Invalidated }
        };
        Failed(request with { Observations = [first with { Provenance = wrong }, request.Observations[1]] });
    }

    [Theory]
    [InlineData(EvidenceState.Unverified)]
    [InlineData(EvidenceState.Rejected)]
    [InlineData(EvidenceState.Invalidated)]
    public void EveryEvidenceBoundaryRequiresExplicitVerification(EvidenceState state)
    {
        var request = Valid();
        Failed(request with { Manifest = request.Manifest with { State = state } });
        Failed(request with { Snapshot = request.Snapshot with { State = state } });
        Failed(request with { Freshness = request.Freshness with { State = state } });
    }

    [Fact]
    public void RetrievalTimestampsCannotSubstituteForCanonicalFreshness()
    {
        var request = Valid();
        Failed(request with { Freshness = request.Freshness with { VerifiedAtUtc = Now.AddMinutes(-6) } });
        Failed(request with { Freshness = request.Freshness with { VerifiedAtUtc = Now.AddSeconds(1) } });
        // Old transport timestamps neither prove nor disprove a separate exact-version verification.
        Assert.True(CoverageValidator.Validate(request with { Observations = [request.Observations[0] with
        { Provenance = request.Observations[0].Provenance! with { RetrievedAtUtc = Now.AddDays(-1) } }, request.Observations[1]] }).EligibleForAtomicCommit);
        Failed(request with { Observations = [request.Observations[0] with
        { Provenance = request.Observations[0].Provenance! with { RetrievedAtUtc = Now } }, request.Observations[1]] });
    }

    [Fact]
    public void CorrectionsInvalidatePriorVersionAndRequireAtomicVersionAgreement()
    {
        var request = Valid();
        Failed(request with { Invalidated = true });
        Failed(request with { CurrentCanonicalVersion = "corrected-v2" });
        Failed(request with { Manifest = request.Manifest with { CanonicalVersion = "corrected-v2" } });
        Failed(request with { Snapshot = request.Snapshot with { CanonicalVersion = "corrected-v2" } });
        Failed(request with { Freshness = request.Freshness with { CanonicalVersion = "corrected-v2" } });
        Failed(request with { Observations = [request.Observations[0] with
        { Provenance = request.Observations[0].Provenance! with { CanonicalVersion = "corrected-v2", SupersedesObservationId = Id(77) } }, request.Observations[1]] });
    }

    [Fact]
    public void DiagnosticsAreDeterministicSanitizedAndIndependentOfObservationOrder()
    {
        const string marker = "private-provider-secret-must-not-be-echoed";
        var request = Valid();
        var observations = request.Observations.Select(item => item with { Status = marker,
            Provenance = item.Provenance! with { State = EvidenceState.Rejected, RejectionCode = marker } }).ToArray();
        var first = CoverageValidator.Validate(request with { Observations = observations });
        var second = CoverageValidator.Validate(request with { Observations = observations.Reverse().ToArray() });
        Assert.False(first.EligibleForAtomicCommit);
        Assert.Equal(first.Reasons, second.Reasons);
        Assert.Equal(first.Reasons.Order(StringComparer.Ordinal), first.Reasons);
        Assert.All(first.Reasons, reason => Assert.DoesNotContain(marker, reason));
        var invalidVersion = CoverageValidator.Validate(request with { CurrentCanonicalVersion = "private secret / raw" });
        Assert.False(invalidVersion.EligibleForAtomicCommit);
        Assert.Null(invalidVersion.CanonicalVersion);
    }

    [Fact]
    public void CancellationBeforeValidationDoesNotEnumerateInputs()
    {
        var request = Valid();
        var participants = new UnderreportedList<ParticipantMapping>(request.Manifest.Participants[0]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => CoverageValidator.Validate(request with
        { Manifest = request.Manifest with { Participants = participants } }, cancellation.Token));
        Assert.Equal(0, participants.Yielded);
    }

    [Fact]
    public void CancellationDuringSnapshotStopsEnumeration()
    {
        var request = Valid();
        using var cancellation = new CancellationTokenSource();
        var participants = new UnderreportedList<ParticipantMapping>(request.Manifest.Participants[0], cancellation.Cancel);
        Assert.Throws<OperationCanceledException>(() => CoverageValidator.Validate(request with
        { Manifest = request.Manifest with { Participants = participants } }, cancellation.Token));
        Assert.Equal(1, participants.Yielded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnderreportedCollectionCountCannotBypassEnumerationBounds(bool fixtureCollection)
    {
        var request = Valid();
        var participants = new UnderreportedList<ParticipantMapping>(request.Manifest.Participants[0]);
        var fixtures = new UnderreportedList<FixtureIdentity>(request.Manifest.Fixtures[0]);
        var result = CoverageValidator.Validate(request with
        {
            Manifest = fixtureCollection ? request.Manifest with { Fixtures = fixtures }
                : request.Manifest with { Participants = participants }
        });
        Assert.Equal(CoverageState.Rejected, result.State);
        Assert.Contains("invalid_bounds", result.Reasons);
        Assert.False(result.EligibleForAtomicCommit);
        Assert.Equal(fixtureCollection ? CoverageValidator.MaximumFixtures + 1 : CoverageValidator.MaximumTeams + 1,
            fixtureCollection ? fixtures.Yielded : participants.Yielded);
    }

    private sealed class UnderreportedList<T>(T value, Action? beforeYield = null) : IReadOnlyList<T>
    {
        public int Count => 1;
        public T this[int index] => value;
        public int Yielded { get; private set; }
        public IEnumerator<T> GetEnumerator()
        {
            while (true)
            {
                beforeYield?.Invoke();
                Yielded++;
                yield return value;
            }
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static void Failed(CoverageRequest request)
    {
        var result = CoverageValidator.Validate(request);
        Assert.False(result.EligibleForAtomicCommit);
        Assert.False(result.AuthorizesPublicRecentForm);
        Assert.NotEmpty(result.Reasons);
    }

    private static CoverageRequest Valid()
    {
        var scope = new CoverageScope("football-data.org", "2021", "2502", 2026, Id(10), Id(11),
            "TOTAL", "REGULAR_SEASON", "REGULAR_SEASON", null);
        FixtureIdentity[] fixtures = [new("101", Id(21), "1", "2", Id(1), Id(2)),
            new("102", Id(22), "2", "1", Id(2), Id(1))];
        var matches = fixtures.Select((fixture, index) => new CanonicalMatchEvidence(scope, fixture,
            Now.AddDays(-2 + index), "FINISHED", 1, 0, "REGULAR",
            new(Id(31 + index), "season-matches", null, null, "v1", Now.AddMinutes(-1), null,
                EvidenceState.Verified, true, true, true, true))).ToArray();
        return new(new(scope, 2, 2, 1, TimeSpan.FromMinutes(5)),
            new(Id(40), scope, "v1", EvidenceState.Verified,
                [new("1", Id(1)), new("2", Id(2))], fixtures),
            new(Id(41), scope, "v1", Now.AddMinutes(-2), EvidenceState.Verified,
                [new(Id(1), 2, 1, 0, 1, 1, 1, 0), new(Id(2), 2, 1, 0, 1, 1, 1, 0)]),
            matches, new("v1", Now.AddMinutes(-1), EvidenceState.Verified, Id(42)), "v1", Now);
    }
}
