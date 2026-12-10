using System.Text.Json.Nodes;
using SportStats.ProviderValidation;
using Xunit;

namespace SportStats.UnitTests;

public sealed class MatchResponseInspectorTests
{
    private const string PrivateMarker = "private-provider-value-must-not-be-logged";

    [Fact]
    public async Task FinishedRegularMatchWithRealZeroScoresIsStructurallyUsableButDoesNotProveCoverage()
    {
        var output = new StringWriter();
        Assert.True(await Inspect(Payload(), output));
        Assert.Contains("coverage", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unverified", output.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("SCHEDULED")]
    [InlineData("TIMED")]
    [InlineData("POSTPONED")]
    [InlineData("CANCELLED")]
    [InlineData("SUSPENDED")]
    [InlineData("IN_PLAY")]
    [InlineData("PAUSED")]
    public async Task KnownNonfinishedMatchesAreExcludedWithoutInventingResults(string status)
    {
        var payload = Payload();
        Match(payload)["status"] = status;
        payload["resultSet"]!["played"] = 0;
        Match(payload)["score"]!["fullTime"]!["home"] = null;
        Match(payload)["score"]!["fullTime"]!["away"] = null;
        Assert.True(await Inspect(payload));
    }

    [Theory]
    [InlineData("AWARDED")]
    [InlineData("ABANDONED")]
    [InlineData("LIVE")]
    [InlineData(PrivateMarker)]
    public async Task UnsupportedStatusesDoNotBecomeFinishedAndAreNotEchoed(string status)
    {
        var payload = Payload();
        Match(payload)["status"] = status;
        var output = new StringWriter();
        Assert.False(await Inspect(payload, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Theory]
    [InlineData("home", true)]
    [InlineData("home", false)]
    [InlineData("away", true)]
    [InlineData("away", false)]
    public async Task MissingAndNullFinishedGoalsInvalidateEligibility(string field, bool missing)
    {
        var payload = Payload();
        var score = Match(payload)["score"]!["fullTime"]!.AsObject();
        if (missing) score.Remove(field);
        else score[field] = null;
        Assert.False(await Inspect(payload));
    }

    [Theory]
    [InlineData("score")]
    [InlineData("fullTime")]
    [InlineData("duration")]
    public async Task FinishedMatchesRequireScoreContainersAndRegularDuration(string field)
    {
        var payload = Payload();
        if (field == "score") Match(payload).Remove(field);
        else Match(payload)["score"]!.AsObject().Remove(field);
        Assert.False(await Inspect(payload));
    }

    [Fact]
    public async Task NegativeFractionalAndOverflowGoalsAreRejected()
    {
        foreach (var value in new JsonNode?[] { JsonValue.Create(-1), JsonValue.Create(1.5m), JsonValue.Create((long)int.MaxValue + 1) })
        {
            var payload = Payload();
            Match(payload)["score"]!["fullTime"]!["home"] = value;
            Assert.False(await Inspect(payload));
        }
    }

    [Theory]
    [InlineData("2026-09-01T12:00:00+01:00")]
    [InlineData("2026-09-01T12:00:00")]
    [InlineData(PrivateMarker)]
    public async Task NonUtcOrInvalidKickoffIsRejectedWithoutEcho(string kickoff)
    {
        var payload = Payload();
        Match(payload)["utcDate"] = kickoff;
        var output = new StringWriter();
        Assert.False(await Inspect(payload, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Fact]
    public async Task MissingKickoffCannotSilentlyDisappearFromRecentResults()
    {
        var payload = Payload();
        Match(payload).Remove("utcDate");
        Assert.False(await Inspect(payload));
    }

    [Fact]
    public async Task RootAndNestedCompetitionMustBothMatchPremierLeague()
    {
        var root = Payload();
        root["competition"]!["id"] = 2002;
        Assert.False(await Inspect(root));
        var nested = Payload();
        Match(nested)["competition"]!["code"] = PrivateMarker;
        var output = new StringWriter();
        Assert.False(await Inspect(nested, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Fact]
    public async Task ReturnedSeasonMustMatchSelectedYearAndKnownProviderIdentity()
    {
        var wrongId = Payload();
        Match(wrongId)["season"]!["id"] = 9999;
        Assert.False(await Inspect(wrongId));
        var wrongYear = Payload();
        Match(wrongYear)["season"]!["startDate"] = "2025-08-21";
        Assert.False(await Inspect(wrongYear));
        var wrongFilter = Payload();
        wrongFilter["filters"]!["season"] = "2025";
        Assert.False(await Inspect(wrongFilter));
    }

    [Fact]
    public async Task DuplicateIdsAndDuplicateDirectedFixturesAreRejected()
    {
        var duplicateId = Payload();
        duplicateId["matches"]![1]!["id"] = Match(duplicateId)["id"]!.DeepClone();
        Assert.False(await Inspect(duplicateId));
        var duplicatePair = Payload();
        var second = Match(duplicatePair).DeepClone().AsObject();
        second["id"] = 2;
        duplicatePair["matches"]![1] = second;
        Assert.False(await Inspect(duplicatePair));
    }

    [Fact]
    public async Task MissingAndSelfOpposingTeamRelationshipsAreRejected()
    {
        var missing = Payload();
        Match(missing).Remove("awayTeam");
        Assert.False(await Inspect(missing));
        var same = Payload();
        Match(same)["awayTeam"]!["id"] = 1;
        Assert.False(await Inspect(same));
    }

    [Theory]
    [InlineData("stage")]
    [InlineData("group")]
    public async Task UnverifiedScopeIsRejectedWithoutEcho(string field)
    {
        var payload = Payload();
        Match(payload)[field] = PrivateMarker;
        var output = new StringWriter();
        Assert.False(await Inspect(payload, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Fact]
    public async Task ResultCountMismatchIsNotAcceptedAsComplete()
    {
        var payload = Payload();
        payload["resultSet"]!["count"] = 379;
        Assert.False(await Inspect(payload));
    }

    [Fact]
    public async Task MissingSeasonFilterAndUnknownRestrictiveFilterAreRejected()
    {
        var missing = Payload();
        missing.Remove("filters");
        Assert.False(await Inspect(missing));
        var restricted = Payload();
        restricted["filters"]!["private-pagination-filter"] = PrivateMarker;
        var output = new StringWriter();
        Assert.False(await Inspect(restricted, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
        Assert.DoesNotContain("private-pagination-filter", output.ToString());
    }

    [Fact]
    public async Task ReportedPlayedMustMatchFinishedStatusCount()
    {
        var payload = Payload();
        payload["resultSet"]!["played"] = 0;
        Assert.False(await Inspect(payload));
    }

    [Fact]
    public async Task StandingsReconciliationUsesBothHomeAndAwayPerspectivesAndDraws()
    {
        var payload = FullSchedule();
        Finish(payload, 1, 2, 2, 1);
        Finish(payload, 2, 3, 0, 3);
        Finish(payload, 3, 1, 1, 1);
        payload["resultSet"]!["played"] = 3;
        var standings = Standings();
        SetTotals(standings, 1, 1, 1, 0, 3, 2);
        SetTotals(standings, 2, 0, 0, 2, 1, 5);
        SetTotals(standings, 3, 1, 1, 0, 4, 1);
        Assert.True(await MatchResponseInspector.InspectAsync(payload.ToJsonString(), 2026, new StringWriter(), standings.ToJsonString()));
        standings["standings"]![0]!["table"]![2]!["goalsFor"] = 3;
        standings["standings"]![0]!["table"]![2]!["goalDifference"] = 2;
        Assert.False(await MatchResponseInspector.InspectAsync(payload.ToJsonString(), 2026, new StringWriter(), standings.ToJsonString()));
    }

    [Fact]
    public async Task ValidatedStandingsContextReconcilesAllTwentyTeamsAndFinishedStatistics()
    {
        var payload = FullSchedule();
        var output = new StringWriter();
        Assert.True(await MatchResponseInspector.InspectAsync(payload.ToJsonString(), 2026, output, Standings().ToJsonString()));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
        Assert.Contains("unverified", output.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MissingFixturesAndTeamsAreDetectedAgainstStandingsContext()
    {
        var output = new StringWriter();
        var payload = Payload();
        payload["matches"] = new JsonArray(Match(payload).DeepClone());
        payload["resultSet"]!["count"] = 1;
        Assert.False(await MatchResponseInspector.InspectAsync(payload.ToJsonString(), 2026, output, Standings().ToJsonString()));
        Assert.Contains("coverage", output.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FinishedCountsMustAgreeWithCorrespondingStandingsContext()
    {
        var standings = Standings();
        var row = standings["standings"]![0]!["table"]![0]!;
        row["playedGames"] = 1;
        row["draw"] = 1;
        row["points"] = 1;
        Assert.False(await MatchResponseInspector.InspectAsync(FullSchedule().ToJsonString(), 2026, new StringWriter(), standings.ToJsonString()));
    }

    [Fact]
    public async Task StandingsTeamMembershipMustAgreeEvenWhenCountsMatch()
    {
        var standings = Standings();
        standings["standings"]![0]!["table"]![19]!["team"]!["id"] = 999;
        Assert.False(await MatchResponseInspector.InspectAsync(FullSchedule().ToJsonString(), 2026, new StringWriter(), standings.ToJsonString()));
    }

    [Fact]
    public async Task MatchLimitBoundsInspectionAndDiagnosticOutput()
    {
        var payload = FullSchedule();
        AddMatch(payload, Match(payload).DeepClone().AsObject());
        var output = new StringWriter();
        Assert.False(await Inspect(payload, output));
        Assert.True(output.ToString().Length < 5000);
    }

    [Fact]
    public async Task FullSeasonProducesOnlyBoundedAggregateDiagnostics()
    {
        var output = new StringWriter();
        Assert.True(await Inspect(FullSchedule(), output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
        Assert.True(output.ToString().Length < 10000);
        Assert.True(output.ToString().Split('\n').Length < 80);
    }

    [Theory]
    [InlineData("not-json-private-provider-value-must-not-be-logged")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"competition\":{},\"competition\":{}}")]
    public async Task MalformedPayloadAndDuplicatePropertiesFailWithoutRawOutput(string json)
    {
        var output = new StringWriter();
        Assert.False(await MatchResponseInspector.InspectAsync(json, 2026, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Fact]
    public async Task NestedDuplicateFieldsCannotOverrideScores()
    {
        var json = Payload().ToJsonString().Replace("\"home\":0", "\"home\":0,\"home\":2", StringComparison.Ordinal);
        Assert.False(await MatchResponseInspector.InspectAsync(json, 2026, new StringWriter()));
    }

    private static Task<bool> Inspect(JsonObject payload, StringWriter? output = null) =>
        MatchResponseInspector.InspectAsync(payload.ToJsonString(), 2026, output ?? new StringWriter());

    private static JsonObject Payload()
    {
        var payload = FullSchedule();
        Match(payload)["status"] = "FINISHED";
        payload["resultSet"]!["played"] = 1;
        return payload;
    }

    private static JsonObject Competition() => new() { ["id"] = 2021, ["code"] = "PL", ["name"] = PrivateMarker };
    private static JsonObject Season() => new() { ["id"] = 2502, ["startDate"] = "2026-08-21", ["endDate"] = "2027-05-30" };
    private static JsonObject Match(JsonObject payload) => payload["matches"]![0]!.AsObject();
    private static JsonObject CreateMatch(int id, int home, int away, string status) => new()
    {
        ["id"] = id, ["competition"] = Competition(), ["season"] = Season(),
        ["homeTeam"] = new JsonObject { ["id"] = home, ["name"] = PrivateMarker },
        ["awayTeam"] = new JsonObject { ["id"] = away, ["name"] = PrivateMarker },
        ["utcDate"] = "2026-09-01T12:00:00Z", ["status"] = status,
        ["stage"] = "REGULAR_SEASON", ["group"] = null,
        ["score"] = new JsonObject { ["duration"] = "REGULAR", ["fullTime"] = new JsonObject { ["home"] = 0, ["away"] = 0 } },
    };

    private static void AddMatch(JsonObject payload, JsonObject match)
    {
        var matches = payload["matches"]!.AsArray();
        matches.Add(match);
        payload["resultSet"]!["count"] = matches.Count;
    }

    internal static JsonObject FullSchedule()
    {
        var payload = new JsonObject
        {
            ["competition"] = Competition(), ["filters"] = new JsonObject { ["season"] = "2026" },
            ["resultSet"] = new JsonObject { ["count"] = 0, ["played"] = 0 }, ["matches"] = new JsonArray(),
        };
        var id = 1;
        for (var home = 1; home <= 20; home++)
            for (var away = 1; away <= 20; away++)
                if (home != away) AddMatch(payload, CreateMatch(id++, home, away, "SCHEDULED"));
        return payload;
    }

    private static void Finish(JsonObject payload, int home, int away, int homeGoals, int awayGoals)
    {
        var match = payload["matches"]!.AsArray().Single(item =>
            item!["homeTeam"]!["id"]!.GetValue<int>() == home && item["awayTeam"]!["id"]!.GetValue<int>() == away)!;
        match["status"] = "FINISHED";
        match["score"]!["fullTime"]!["home"] = homeGoals;
        match["score"]!["fullTime"]!["away"] = awayGoals;
    }

    private static void SetTotals(JsonObject standings, int team, int wins, int draws, int losses, int goalsFor, int goalsAgainst)
    {
        var row = standings["standings"]![0]!["table"]![team - 1]!;
        row["playedGames"] = wins + draws + losses;
        row["won"] = wins; row["draw"] = draws; row["lost"] = losses;
        row["goalsFor"] = goalsFor; row["goalsAgainst"] = goalsAgainst;
        row["goalDifference"] = goalsFor - goalsAgainst;
        row["points"] = wins * 3 + draws;
    }

    private static JsonObject Standings()
    {
        var rows = new JsonArray();
        for (var id = 1; id <= 20; id++) rows.Add(new JsonObject
        {
            ["position"] = id, ["team"] = new JsonObject { ["id"] = id, ["name"] = PrivateMarker },
            ["playedGames"] = 0, ["won"] = 0, ["draw"] = 0, ["lost"] = 0,
            ["goalsFor"] = 0, ["goalsAgainst"] = 0, ["goalDifference"] = 0, ["points"] = 0,
        });
        return new JsonObject
        {
            ["competition"] = Competition(), ["season"] = Season(),
            ["standings"] = new JsonArray(new JsonObject
            {
                ["type"] = "TOTAL", ["stage"] = "REGULAR_SEASON", ["group"] = null, ["table"] = rows,
            }),
        };
    }
}
