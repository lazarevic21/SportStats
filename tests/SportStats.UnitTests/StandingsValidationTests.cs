using System.Text.Json.Nodes;
using SportStats.Application.Football.Ingestion;
using SportStats.ProviderValidation;
using Xunit;

namespace SportStats.UnitTests;

public sealed class StandingsValidationTests
{
    // Deliberately synthetic, including adjusted points; no captured provider payload or credentials.
    private const string Valid = """
        {"competition":{"id":2021,"code":"PL"},
        "season":{"id":2502,"startDate":"2026-08-21","endDate":"2027-05-30"},
        "standings":[{"type":"TOTAL","stage":"REGULAR_SEASON","group":null,"table":[
        {"position":1,"team":{"id":57,"name":"Synthetic Club"},"playedGames":3,"won":1,"draw":1,"lost":1,
        "goalsFor":2,"goalsAgainst":4,"goalDifference":-2,"points":-1}]}]}
        """;

    [Fact]
    public async Task ValidOverallAcceptsAdjustedPointsAndNegativeGoalDifference() =>
        Assert.True(await Inspect(Valid));

    [Fact]
    public async Task TrueZeroStatisticsAreAvailableRatherThanMissing()
    {
        var payload = Parse();
        foreach (var field in new[] { "playedGames", "won", "draw", "lost", "goalsFor", "goalsAgainst", "goalDifference", "points" })
            Row(payload)[field] = 0;
        Assert.True(await Inspect(payload.ToJsonString()));
    }

    [Theory]
    [InlineData("position")]
    [InlineData("playedGames")]
    [InlineData("won")]
    [InlineData("draw")]
    [InlineData("lost")]
    [InlineData("goalsFor")]
    [InlineData("goalsAgainst")]
    [InlineData("goalDifference")]
    [InlineData("points")]
    public async Task MissingNullAndUnexpectedStatisticTypesAreRejected(string field)
    {
        var missing = Parse();
        Row(missing).Remove(field);
        var missingOutput = new StringWriter();
        Assert.False(await StandingsResponseInspector.InspectAsync(missing.ToJsonString(), 2026, missingOutput));
        Assert.Contains($"{field}: missing=1; null=0", missingOutput.ToString());
        var nullable = Parse();
        Row(nullable)[field] = null;
        var nullOutput = new StringWriter();
        Assert.False(await StandingsResponseInspector.InspectAsync(nullable.ToJsonString(), 2026, nullOutput));
        Assert.Contains($"{field}: missing=0; null=1", nullOutput.ToString());
        var wrongType = Parse();
        Row(wrongType)[field] = "untrusted-provider-value";
        var output = new StringWriter();
        Assert.False(await StandingsResponseInspector.InspectAsync(wrongType.ToJsonString(), 2026, output));
        Assert.Contains($"{field}: missing=0; null=0; unexpectedType=1", output.ToString());
        Assert.DoesNotContain("untrusted-provider-value", output.ToString());
    }

    [Theory]
    [InlineData("not-json-private-marker")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"competition\":{},\"competition\":{}}")]
    public async Task MalformedOrDuplicateRootPropertiesFailWithoutRawPayload(string json)
    {
        var output = new StringWriter();
        Assert.False(await StandingsResponseInspector.InspectAsync(json, 2026, output));
        Assert.DoesNotContain("private-marker", output.ToString());
    }

    [Theory]
    [InlineData("HOME")]
    [InlineData("AWAY")]
    [InlineData("OVERALL")]
    [InlineData("untrusted-provider-value")]
    public async Task MissingProviderTotalTableFails(string type)
    {
        var payload = Parse();
        Table(payload)["type"] = type;
        var output = new StringWriter();
        Assert.False(await StandingsResponseInspector.InspectAsync(payload.ToJsonString(), 2026, output));
        Assert.DoesNotContain("untrusted-provider-value", output.ToString());
    }

    [Fact]
    public async Task WrongSeasonFails()
    {
        Assert.False(await StandingsResponseInspector.InspectAsync(Valid, 2025, new StringWriter()));
        var payload = Parse();
        payload["season"]!["endDate"] = "2025-05-01";
        Assert.False(await Inspect(payload.ToJsonString()));
    }

    [Fact]
    public async Task WrongCompetitionFails()
    {
        var payload = Parse();
        payload["competition"]!["code"] = "BL1";
        Assert.False(await Inspect(payload.ToJsonString()));
        payload = Parse();
        payload["competition"]!["id"] = 2002;
        Assert.False(await Inspect(payload.ToJsonString()));
    }

    [Theory]
    [InlineData("stage")]
    [InlineData("group")]
    public async Task UntrustedTableScopeIsNotEchoed(string field)
    {
        var payload = Parse();
        Table(payload)[field] = "private-provider-marker";
        var output = new StringWriter();
        Assert.False(await StandingsResponseInspector.InspectAsync(payload.ToJsonString(), 2026, output));
        Assert.DoesNotContain("private-provider-marker", output.ToString());
    }

    [Fact]
    public async Task EmptyOrAmbiguousOverallTableFails()
    {
        var payload = Parse();
        Table(payload)["table"] = new JsonArray();
        Assert.False(await Inspect(payload.ToJsonString()));
        payload = Parse();
        payload["standings"]!.AsArray().Add(Table(payload).DeepClone());
        Assert.False(await Inspect(payload.ToJsonString()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DuplicateRankOrTeamFails(bool duplicateRank)
    {
        var payload = Parse();
        var second = Row(payload).DeepClone().AsObject();
        if (duplicateRank) second["team"]!["id"] = 65;
        else second["position"] = 2;
        Table(payload)["table"]!.AsArray().Add(second);
        Assert.False(await Inspect(payload.ToJsonString()));
    }

    [Fact]
    public async Task ArithmeticInconsistencyFailsButPointsAreNotRecomputed()
    {
        var payload = Parse();
        Row(payload)["playedGames"] = 4;
        Assert.False(await Inspect(payload.ToJsonString()));
        payload = Parse();
        Row(payload)["goalDifference"] = 2;
        Assert.False(await Inspect(payload.ToJsonString()));
    }

    [Fact]
    public async Task NestedDuplicatePropertiesAreRejected()
    {
        var json = Valid.Replace("\"points\":-1", "\"points\":-1,\"points\":4");
        Assert.False(await Inspect(json));
    }

    [Theory]
    [InlineData("playedGames", -1)]
    [InlineData("position", 0)]
    [InlineData("goalsFor", -1)]
    public async Task InvalidNumericRangesAreRejected(string field, int value)
    {
        var payload = Parse();
        Row(payload)[field] = value;
        Assert.False(await Inspect(payload.ToJsonString()));
    }

    [Fact]
    public async Task DecimalAndOverflowNumbersAreNotAcceptedAsIntegers()
    {
        var payload = Parse();
        Row(payload)["points"] = 1.5m;
        Assert.False(await Inspect(payload.ToJsonString()));
        Row(payload)["points"] = (long)int.MaxValue + 1;
        Assert.False(await Inspect(payload.ToJsonString()));
    }

    [Fact]
    public async Task TableInspectionHasBoundedDiagnosticOutput()
    {
        var payload = Parse();
        var tables = payload["standings"]!.AsArray();
        for (var i = 0; i < 32; i++) tables.Add(Table(payload).DeepClone());
        var output = new StringWriter();
        Assert.False(await StandingsResponseInspector.InspectAsync(payload.ToJsonString(), 2026, output));
        Assert.True(output.ToString().Length < 2000);
    }

    [Fact]
    public async Task RowInspectionHasBoundedDiagnosticOutput()
    {
        var payload = Parse();
        var rows = Table(payload)["table"]!.AsArray();
        for (var i = 0; i < 1000; i++) rows.Add(Row(payload).DeepClone());
        var output = new StringWriter();
        Assert.False(await StandingsResponseInspector.InspectAsync(payload.ToJsonString(), 2026, output));
        Assert.True(output.ToString().Length < 2000);
    }

    [Theory]
    [InlineData("type")]
    [InlineData("stage")]
    public async Task UnknownSupplementalScopesFailWithoutEchoingRawValues(string field)
    {
        var payload = Parse();
        var extra = Table(payload).DeepClone().AsObject();
        extra["type"] = "HOME";
        extra[field] = "private-provider-marker";
        payload["standings"]!.AsArray().Add(extra);
        var output = new StringWriter();
        Assert.False(await StandingsResponseInspector.InspectAsync(payload.ToJsonString(), 2026, output));
        Assert.DoesNotContain("private-provider-marker", output.ToString());
    }

    [Fact]
    public async Task NamesNeverLeaveTheInMemoryPayload()
    {
        var payload = Parse();
        Row(payload)["team"]!["name"] = "private-provider-marker";
        var output = new StringWriter();
        Assert.True(await StandingsResponseInspector.InspectAsync(payload.ToJsonString(), 2026, output));
        Assert.DoesNotContain("private-provider-marker", output.ToString());
    }

    [Fact]
    public void StandingsOptionsRequireExplicitSeasonAndRejectAmbiguousModes()
    {
        Assert.True(ValidationOptions.TryParse(["--live", "--standings", "--competition", "PL", "--season", "2026"], out var selected));
        Assert.Equal(2026, selected.Season);
        Assert.True(selected.Standings);
        Assert.False(ValidationOptions.TryParse(["--live", "--standings"], out _));
        Assert.False(ValidationOptions.TryParse(["--live", "--season", "2026"], out _));
        Assert.False(ValidationOptions.TryParse(["--live", "--standings", "--season", "2026", "--compare"], out _));
        Assert.False(ValidationOptions.TryParse(["--live", "--standings", "--season", "2026", "--year", "2026"], out _));
        Assert.False(ValidationOptions.TryParse(["--live", "--standings", "--season", "2026", "--competition", "BL1"], out _));
    }

    [Fact]
    public async Task NoLiveOptInMakesNoRequest()
    {
        var client = new FakeClient();
        Assert.Equal(2, await new StandingsValidationRunner(client).RunAsync(new(false, Standings: true, Season: 2026), new StringWriter()));
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task RunnerMakesExactlyOneExplicitSeasonRequestAndRecordsSafeMetadata()
    {
        var client = new FakeClient { Response = new(Valid, null) { Metadata = new(200, null, Valid.Length) } };
        var output = new StringWriter();
        Assert.Equal(0, await new StandingsValidationRunner(client).RunAsync(Options(), output));
        Assert.Equal(1, client.Calls);
        Assert.Equal("PL", client.Competition);
        Assert.Equal(2026, client.Season);
        Assert.Contains("query=season=2026", output.ToString());
        Assert.Contains("retrievedAtUtc=", output.ToString());
        Assert.Contains("HTTP=200", output.ToString());
        Assert.DoesNotContain("Synthetic Club", output.ToString());
    }

    [Theory]
    [InlineData(FootballDataFailureKind.Unauthorized, 401)]
    [InlineData(FootballDataFailureKind.Forbidden, 403)]
    [InlineData(FootballDataFailureKind.NotFound, 404)]
    [InlineData(FootballDataFailureKind.RateLimited, 429)]
    [InlineData(FootballDataFailureKind.ProviderFailure, 503)]
    public async Task ProviderFailuresStopWithoutRetry(FootballDataFailureKind kind, int status)
    {
        var client = new FakeClient { Response = new(null, new(kind, status, TimeSpan.FromSeconds(30))) };
        var output = new StringWriter();
        Assert.Equal(1, await new StandingsValidationRunner(client).RunAsync(Options(), output));
        Assert.Equal(1, client.Calls);
        Assert.Contains($"HTTP={status}", output.ToString());
        Assert.Contains("retryAfterSeconds=30", output.ToString());
    }

    [Fact]
    public async Task CancellationPreventsRequest()
    {
        var client = new FakeClient();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new StandingsValidationRunner(client).RunAsync(Options(), new StringWriter(), cancellation.Token));
        Assert.Equal(0, client.Calls);
    }

    private static ValidationOptions Options() => new(true, Standings: true, Season: 2026);
    private static JsonObject Parse() => JsonNode.Parse(Valid)!.AsObject();
    private static JsonObject Table(JsonObject payload) => payload["standings"]![0]!.AsObject();
    private static JsonObject Row(JsonObject payload) => Table(payload)["table"]![0]!.AsObject();
    private static Task<bool> Inspect(string json) => StandingsResponseInspector.InspectAsync(json, 2026, new StringWriter());

    private sealed class FakeClient : IFootballStandingsClient
    {
        public FootballDataResponse Response { get; init; } = new(Valid, null);
        public int Calls { get; private set; }
        public string? Competition { get; private set; }
        public int Season { get; private set; }
        public Task<FootballDataResponse> GetStandingsAsync(string competitionCode, int season, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            Competition = competitionCode;
            Season = season;
            return Task.FromResult(Response);
        }
    }
}
