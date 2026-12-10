using System.Collections;
using System.Globalization;
using System.Text.Json;
using SportStats.Application.Football.Standings;
using Xunit;

namespace SportStats.UnitTests;

public sealed class RecentFormCalculatorTests
{
    private static readonly Guid CompetitionId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid SeasonId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly RecentFormScope Scope = new(CompetitionId, SeasonId);
    private static readonly DateTime Cutoff = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
    private const string PrivateMarker = "private-provider-secret-must-not-be-echoed";

    [Theory]
    [InlineData(3, 1, "W", "L")]
    [InlineData(1, 3, "L", "W")]
    [InlineData(2, 2, "D", "D")]
    [InlineData(0, 0, "D", "D")]
    [InlineData(0, 1, "L", "W")]
    [InlineData(1, 0, "W", "L")]
    public void CalculatesHomeAndAwayPerspectiveWithoutChangingScores(int homeGoals, int awayGoals,
        string homeResult, string awayResult)
    {
        var input = Match() with { HomeGoals = homeGoals, AwayGoals = awayGoals };
        var result = Calculate([input]);
        AssertSucceeded(result);
        var home = Assert.Single(result.ResultsByTeam[Team(1)]);
        var away = Assert.Single(result.ResultsByTeam[Team(2)]);
        Assert.Equal(homeResult, home.Result);
        Assert.Equal(awayResult, away.Result);
        Assert.Equal(homeGoals, home.HomeGoals);
        Assert.Equal(awayGoals, home.AwayGoals);
        Assert.Equal(home.HomeGoals, away.HomeGoals);
        Assert.Equal(home.AwayGoals, away.AwayGoals);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void RetainsAllAvailableResultsWhenFewerThanFiveExist(int count)
    {
        var result = Calculate(Enumerable.Range(1, count).Select(index => Match(index)));
        AssertSucceeded(result);
        Assert.Equal(count, result.ResultsByTeam[Team(1)].Count);
        Assert.Empty(result.ResultsByTeam[Team(20)]);
    }

    [Fact]
    public void TakesNewestFiveAndPresentsThemOldestToNewest()
    {
        var matches = Enumerable.Range(1, 9).Select(index => Match(index)).Reverse().ToArray();
        var result = Calculate(matches);
        AssertSucceeded(result);
        Assert.Equal(Enumerable.Range(5, 5).Select(MatchId), result.ResultsByTeam[Team(1)].Select(item => item.MatchId));
        Assert.Equal(result.ResultsByTeam[Team(1)].OrderBy(item => item.KickoffUtc), result.ResultsByTeam[Team(1)]);
    }

    [Theory]
    [InlineData("SCHEDULED")]
    [InlineData("TIMED")]
    [InlineData("IN_PLAY")]
    [InlineData("PAUSED")]
    [InlineData("POSTPONED")]
    [InlineData("CANCELLED")]
    [InlineData("SUSPENDED")]
    public void KnownNonfinishedStatusesDoNotProduceResultsOrInventMissingValues(string status)
    {
        var input = Match() with { Status = status, HomeGoals = null, AwayGoals = null,
            KickoffUtc = null, ScoreDuration = null, ProvenanceVerified = false };
        var result = Calculate([input]);
        AssertSucceeded(result);
        Assert.All(result.ResultsByTeam.Values, Assert.Empty);
    }

    [Theory]
    [InlineData("AWARDED")]
    [InlineData("ABANDONED")]
    [InlineData("LIVE")]
    [InlineData("finished")]
    [InlineData(" FINISHED")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData(PrivateMarker)]
    public void UnknownStatusesFailTheBatchWithoutReturningOlderResultsOrRawDiagnostics(string? status)
    {
        var result = Calculate([Match(1), Match(2) with { Status = status }]);
        AssertFailed(result);
        Assert.DoesNotContain(PrivateMarker, result.Reason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingFinishedScoreFailsRatherThanBeingConvertedToZero(bool homeMissing)
    {
        var invalid = homeMissing ? Match(2) with { HomeGoals = null } : Match(2) with { AwayGoals = null };
        AssertFailed(Calculate([Match(1), invalid]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NegativeFinishedScoresFail(bool homeNegative)
    {
        var invalid = homeNegative ? Match() with { HomeGoals = -1 } : Match() with { AwayGoals = -1 };
        AssertFailed(Calculate([invalid]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("EXTRA_TIME")]
    [InlineData("PENALTY_SHOOTOUT")]
    [InlineData(PrivateMarker)]
    public void FinishedMatchesRequireVerifiedRegularDuration(string? duration)
    {
        var result = Calculate([Match() with { ScoreDuration = duration }]);
        AssertFailed(result);
        Assert.DoesNotContain(PrivateMarker, result.Reason);
    }

    [Fact]
    public void ProvenanceVerificationIsRequiredAndDefaultsToFalse()
    {
        var input = new RecentFormMatchCandidate(MatchId(1), "1", Scope, Team(1), Team(2),
            Match().KickoffUtc, "FINISHED", 1, 0);
        Assert.False(input.ProvenanceVerified);
        AssertFailed(Calculate([input]));
        AssertFailed(Calculate([Match(1), Match(2) with { ProvenanceVerified = false }]));
    }

    [Fact]
    public void OmittedScoreDurationCannotBeInferredFromProvenanceAssertion()
    {
        var input = new RecentFormMatchCandidate(MatchId(1), "1", Scope, Team(1), Team(2),
            Match().KickoffUtc, "FINISHED", 1, 0, ProvenanceVerified: true);
        Assert.Null(input.ScoreDuration);
        AssertFailed(Calculate([input]));
    }

    [Fact]
    public void UnusableOldMatchCannotSilentlyBeDiscardedEvenWhenFiveNewerResultsExist()
    {
        var matches = Enumerable.Range(1, 7).Select(index => Match(index)).ToArray();
        matches[0] = matches[0] with { HomeGoals = null };
        AssertFailed(Calculate(matches));
    }

    [Theory]
    [InlineData("competition")]
    [InlineData("season")]
    [InlineData("provider")]
    [InlineData("providerCompetition")]
    [InlineData("providerSeason")]
    [InlineData("queryYear")]
    [InlineData("tableType")]
    [InlineData("scope")]
    [InlineData("stage")]
    [InlineData("group")]
    public void OtherCompetitionSeasonProviderAndScopeCannotContaminateResults(string field)
    {
        var foreign = Match(2) with { Scope = DifferentScope(field), Status = PrivateMarker,
            HomeGoals = null, AwayGoals = null, ProvenanceVerified = false };
        var result = Calculate([foreign, Match(1)]);
        AssertSucceeded(result);
        Assert.Equal(MatchId(1), Assert.Single(result.ResultsByTeam[Team(1)]).MatchId);
    }

    [Fact]
    public void ForeignMatchesAreFilteredBeforeDuplicateChecks()
    {
        var original = Match();
        var foreign = original with { Scope = Scope with { SeasonId = Guid.NewGuid() } };
        var result = Calculate([original, foreign]);
        AssertSucceeded(result);
        Assert.Single(result.ResultsByTeam[Team(1)]);
    }

    [Theory]
    [InlineData("canonical")]
    [InlineData("provider")]
    [InlineData("fixture")]
    public void DuplicateIdentitiesAndConflictingFixturesFailTheWholeBatch(string field)
    {
        var first = Match(1);
        var second = field switch
        {
            "canonical" => Match(2) with { MatchId = first.MatchId },
            "provider" => Match(2) with { ProviderMatchId = first.ProviderMatchId },
            _ => Match(2) with { HomeTeamId = first.HomeTeamId, AwayTeamId = first.AwayTeamId },
        };
        AssertFailed(Calculate([first, second]));
        AssertFailed(Calculate([first, first]));
    }

    [Fact]
    public void DuplicateScheduledFixtureCannotBeSilentlyIgnored()
    {
        AssertFailed(Calculate([Match(), Match() with { Status = "TIMED" }]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("01")]
    [InlineData("+1")]
    [InlineData(" 1")]
    [InlineData("2147483648")]
    [InlineData(PrivateMarker)]
    public void ProviderMatchIdentityMustBeCanonicalPositiveIntegerWithoutLeakingInput(string providerMatchId)
    {
        var result = Calculate([Match() with { ProviderMatchId = providerMatchId }]);
        AssertFailed(result);
        Assert.DoesNotContain(PrivateMarker, result.Reason);
    }

    [Theory]
    [InlineData("emptyMatch")]
    [InlineData("emptyHome")]
    [InlineData("emptyAway")]
    [InlineData("sameTeam")]
    [InlineData("unknownHome")]
    [InlineData("unknownAway")]
    public void InvalidParticipantsAndCanonicalIdentityFail(string field)
    {
        var invalid = field switch
        {
            "emptyMatch" => Match() with { MatchId = Guid.Empty },
            "emptyHome" => Match() with { HomeTeamId = Guid.Empty },
            "emptyAway" => Match() with { AwayTeamId = Guid.Empty },
            "sameTeam" => Match() with { AwayTeamId = Team(1) },
            "unknownHome" => Match() with { HomeTeamId = Team(21) },
            _ => Match() with { AwayTeamId = Team(21) },
        };
        AssertFailed(Calculate([invalid]));
    }

    [Fact]
    public void MissingNonUtcAndFutureFinishedKickoffsFail()
    {
        AssertFailed(Calculate([Match() with { KickoffUtc = null }]));
        AssertFailed(Calculate([Match() with { KickoffUtc = DateTime.SpecifyKind(Match().KickoffUtc!.Value, DateTimeKind.Unspecified) }]));
        AssertFailed(Calculate([Match() with { KickoffUtc = DateTime.SpecifyKind(Match().KickoffUtc!.Value, DateTimeKind.Local) }]));
        AssertFailed(Calculate([Match() with { KickoffUtc = Cutoff.AddTicks(1) }]));
        AssertSucceeded(Calculate([Match() with { KickoffUtc = Cutoff }]));
    }

    [Fact]
    public void TimestampTiesUseGuidComparisonForBothSelectionAndPresentation()
    {
        var kickoff = new DateTime(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
        var matches = Enumerable.Range(1, 9).Select(index => Match(index) with { KickoffUtc = kickoff }).ToArray();
        var expected = matches.OrderByDescending(item => item.MatchId).Take(5).OrderBy(item => item.MatchId).Select(item => item.MatchId).ToArray();
        foreach (var input in new[] { matches, matches.Reverse().ToArray(), matches.Skip(4).Concat(matches.Take(4)).ToArray() })
        {
            var result = Calculate(input);
            AssertSucceeded(result);
            Assert.Equal(expected, result.ResultsByTeam[Team(1)].Select(item => item.MatchId));
        }
    }

    [Fact]
    public void CompleteTooltipMetadataAndExistingThreeFieldProjectionArePreserved()
    {
        var input = Match() with { HomeTeamId = Team(2), AwayTeamId = Team(1), HomeGoals = 5, AwayGoals = 2 };
        var result = Calculate([input]);
        AssertSucceeded(result);
        var item = Assert.Single(result.ResultsByTeam[Team(1)]);
        Assert.Equal(input.MatchId, item.MatchId);
        Assert.Equal(input.ProviderMatchId, item.ProviderMatchId);
        Assert.Equal(input.KickoffUtc, item.KickoffUtc);
        Assert.Equal(input.HomeTeamId, item.HomeTeamId);
        Assert.Equal(input.AwayTeamId, item.AwayTeamId);
        Assert.Equal(5, item.HomeGoals);
        Assert.Equal(2, item.AwayGoals);
        Assert.Equal("L", item.Result);
        var response = item.ToResponse();
        Assert.Equal(new StandingsFormResultResponse(input.MatchId, input.KickoffUtc!.Value, "L"), response);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(new[] { "matchId", "kickoffUtc", "result" }, json.RootElement.EnumerateObject().Select(property => property.Name));
    }

    [Fact]
    public void SuccessfulOfflineCalculationDoesNotChangePublicAvailabilityOrOfficialStatistics()
    {
        AssertSucceeded(Calculate([Match()]));
        var row = new StandingRowResponse(17, new(Team(1), "Synthetic"), 8, 3, 2, 3, 7, 9, -2, -4);
        Assert.Equal("unavailable", row.RecentForm.Availability);
        Assert.Equal("match_coverage_unverified", row.RecentForm.Reason);
        Assert.Null(row.RecentForm.Results);
        Assert.Equal(17, row.Position);
        Assert.Equal(-4, row.Points);
        Assert.Equal(-2, row.GoalDifference);
    }

    [Fact]
    public void ResultsAreReadOnlySnapshotsIndependentOfMutableInputCollections()
    {
        var matches = new List<RecentFormMatchCandidate> { Match() };
        var teams = Teams().ToList();
        var result = Calculate(matches, teams);
        AssertSucceeded(result);
        matches.Clear();
        teams.Clear();
        Assert.Single(result.ResultsByTeam[Team(1)]);
        Assert.Equal(20, result.ResultsByTeam.Count);
        if (result.ResultsByTeam is IDictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>> dictionary)
            Assert.Throws<NotSupportedException>(() => { dictionary[Team(1)] = Array.Empty<CalculatedRecentFormResult>(); });
        if (result.ResultsByTeam[Team(1)] is IList<CalculatedRecentFormResult> list)
            Assert.Throws<NotSupportedException>(() => { list.Clear(); });
    }

    [Fact]
    public void FullSeasonInputIsEnumeratedOnceAndOutputIsBoundedToFivePerTeam()
    {
        var input = new OnceEnumerable<RecentFormMatchCandidate>(FullSeason());
        var membership = new OnceEnumerable<Guid>(Teams());
        var result = Calculate(input, membership);
        AssertSucceeded(result);
        Assert.Equal(1, input.Enumerations);
        Assert.Equal(1, membership.Enumerations);
        Assert.Equal(380, input.ObservedCount);
        Assert.Equal(20, result.ResultsByTeam.Count);
        Assert.All(result.ResultsByTeam.Values, items => Assert.Equal(5, items.Count));
        Assert.Equal(100, result.ResultsByTeam.Values.Sum(items => items.Count));
    }

    [Fact]
    public void MatchAndMembershipBoundsRejectOversizeInputWithoutPartialResults()
    {
        var input = new OnceEnumerable<RecentFormMatchCandidate>(FullSeason().Append(Match(381) with
        { Scope = Scope with { SeasonId = Guid.NewGuid() } }));
        AssertFailed(Calculate(input));
        Assert.Equal(381, input.ObservedCount);
        AssertFailed(Calculate([], Enumerable.Range(1, 21).Select(Team)));
    }

    [Fact]
    public void MembershipRequiresUniqueNonemptyKnownTeams()
    {
        AssertFailed(Calculate([], []));
        AssertFailed(Calculate([], [Team(1), Team(1)]));
        AssertFailed(Calculate([], [Guid.Empty]));
    }

    [Fact]
    public void NullInputsAndInvalidRequestScopeFailWithoutThrowingRawValues()
    {
        AssertFailed(RecentFormCalculator.Calculate(null, Teams(), [], Cutoff));
        AssertFailed(RecentFormCalculator.Calculate(Scope, null, [], Cutoff));
        AssertFailed(RecentFormCalculator.Calculate(Scope, Teams(), null, Cutoff));
        AssertFailed(Calculate([null!]));
        AssertFailed(Calculate([Match() with { Scope = null! }]));
        AssertFailed(Calculate([], scope: Scope with { CompetitionId = Guid.Empty }));
        AssertFailed(Calculate([], scope: Scope with { SeasonId = Guid.Empty }));
        var result = Calculate([], scope: Scope with { ProviderKey = PrivateMarker });
        AssertFailed(result);
        Assert.DoesNotContain(PrivateMarker, result.Reason);
        AssertFailed(Calculate([], cutoff: DateTime.SpecifyKind(Cutoff, DateTimeKind.Unspecified)));
    }

    [Fact]
    public void PrecancelledCalculationDoesNotEnumerateInputs()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var matches = new OnceEnumerable<RecentFormMatchCandidate>([Match()]);
        var teams = new OnceEnumerable<Guid>(Teams());
        Assert.ThrowsAny<OperationCanceledException>(() =>
            RecentFormCalculator.Calculate(Scope, teams, matches, Cutoff, cancellation.Token));
        Assert.Equal(0, matches.Enumerations);
        Assert.Equal(0, teams.Enumerations);
    }

    [Fact]
    public void CancellationDuringEnumerationDoesNotReturnPartialResults()
    {
        using var cancellation = new CancellationTokenSource();
        IEnumerable<RecentFormMatchCandidate> Inputs()
        {
            yield return Match(1);
            cancellation.Cancel();
            yield return Match(2);
        }
        Assert.ThrowsAny<OperationCanceledException>(() =>
            RecentFormCalculator.Calculate(Scope, Teams(), Inputs(), Cutoff, cancellation.Token));
    }

    private static void AssertSucceeded(RecentFormCalculation result) => Assert.True(result.Succeeded, result.Reason);
    private static void AssertFailed(RecentFormCalculation result)
    {
        Assert.False(result.Succeeded);
        Assert.Empty(result.ResultsByTeam);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    private static RecentFormCalculation Calculate(IEnumerable<RecentFormMatchCandidate> matches,
        IEnumerable<Guid>? teams = null, RecentFormScope? scope = null, DateTime? cutoff = null) =>
        RecentFormCalculator.Calculate(scope ?? Scope, teams ?? Teams(), matches, cutoff ?? Cutoff);

    private static Guid Team(int index) => Guid.Parse($"00000000-0000-0000-0000-{index:D12}");
    private static Guid MatchId(int index) => Guid.Parse($"10000000-0000-0000-0000-{index:D12}");
    private static IEnumerable<Guid> Teams() => Enumerable.Range(1, 20).Select(Team);
    private static RecentFormMatchCandidate Match(int index = 1) => new(MatchId(index), index.ToString(CultureInfo.InvariantCulture),
        Scope, Team(1), Team((index - 1) % 19 + 2), new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc).AddHours(index),
        "FINISHED", 1, 0, ScoreDuration: "REGULAR", ProvenanceVerified: true);

    private static RecentFormScope DifferentScope(string field) => field switch
    {
        "competition" => Scope with { CompetitionId = Guid.NewGuid() },
        "season" => Scope with { SeasonId = Guid.NewGuid() },
        "provider" => Scope with { ProviderKey = PrivateMarker },
        "providerCompetition" => Scope with { ProviderCompetitionId = "2002" },
        "providerSeason" => Scope with { ProviderSeasonId = "2499" },
        "queryYear" => Scope with { QueryYear = 2025 },
        "tableType" => Scope with { TableType = "HOME" },
        "scope" => Scope with { Scope = "PLAYOFFS" },
        "stage" => Scope with { Stage = "GROUP_STAGE" },
        _ => Scope with { Group = "GROUP_A" },
    };

    private static IEnumerable<RecentFormMatchCandidate> FullSeason()
    {
        var index = 0;
        foreach (var home in Teams())
            foreach (var away in Teams())
                if (home != away)
                {
                    index++;
                    yield return Match(index) with { HomeTeamId = home, AwayTeamId = away,
                        KickoffUtc = Cutoff.AddMinutes(-381 + index) };
                }
    }

    private sealed class OnceEnumerable<T>(IEnumerable<T> source) : IEnumerable<T>
    {
        public int Enumerations { get; private set; }
        public int ObservedCount { get; private set; }
        public IEnumerator<T> GetEnumerator()
        {
            Enumerations++;
            if (Enumerations != 1) throw new InvalidOperationException("Inputs must be enumerated once.");
            foreach (var value in source) { ObservedCount++; yield return value; }
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
