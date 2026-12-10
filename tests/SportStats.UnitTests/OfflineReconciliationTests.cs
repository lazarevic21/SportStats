using System.Text;
using System.Text.Json.Nodes;
using SportStats.ProviderValidation;
using Xunit;

namespace SportStats.UnitTests;

public sealed class OfflineReconciliationTests
{
    private const string PrivateMarker = "private-token-header-provider-value";

    [Fact]
    public async Task EightyFinishedAndThreeHundredTimedFixturesReconcileAllSevenStatistics()
    {
        var (standings, matches) = Fixtures();
        var output = new StringWriter();
        Assert.Equal(0, await Inspect(standings, matches, output));
        Assert.Contains("unavailable", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unverified", output.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("played")]
    [InlineData("wins")]
    [InlineData("draws")]
    [InlineData("losses")]
    [InlineData("goalsFor")]
    [InlineData("goalsAgainst")]
    [InlineData("goalDifference")]
    public async Task EveryRequiredTeamStatisticMustAgree(string field)
    {
        var (standings, matches) = Fixtures();
        Row(standings)[field] = Row(standings)[field]!.GetValue<int>() + 1;
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Fact]
    public async Task AdjustedNegativePointsAndArbitraryOfficialRankArePreserved()
    {
        var (standings, matches) = Fixtures();
        Row(standings)["points"] = -19;
        Assert.Equal(20, Row(standings)["position"]!.GetValue<int>());
        var before = standings.ToJsonString();
        Assert.Equal(0, await Inspect(standings, matches));
        Assert.Equal(before, standings.ToJsonString());
        var roundTrip = JsonNode.Parse(ReconciliationArtifactCodec.Serialize(ReconciliationArtifactCodec.Parse(before)))!;
        Assert.Equal(-19, roundTrip["standings"]![0]!["points"]!.GetValue<int>());
        Assert.Equal(20, roundTrip["standings"]![0]!["position"]!.GetValue<int>());
    }

    [Fact]
    public async Task MissingAndUnexpectedTeamsCannotBeHiddenByEqualCardinality()
    {
        var (standings, matches) = Fixtures();
        standings["standings"]![19]!["teamId"] = 999;
        Assert.Equal(1, await Inspect(standings, matches));
        (standings, matches) = Fixtures();
        standings["standings"]!.AsArray().RemoveAt(19);
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Fact]
    public async Task DuplicateTeamOrRankIsRejected()
    {
        foreach (var field in new[] { "teamId", "position" })
        {
            var (standings, matches) = Fixtures();
            standings["standings"]![1]![field] = Row(standings)[field]!.DeepClone();
            Assert.Equal(1, await Inspect(standings, matches));
        }
    }

    [Theory]
    [InlineData("reportedCount")]
    [InlineData("reportedPlayed")]
    public async Task ReportedMatchCountsMustMatchObservedFixturesAndFinishedStatuses(string field)
    {
        var (standings, matches) = Fixtures();
        matches[field] = matches[field]!.GetValue<int>() - 1;
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Fact]
    public async Task MissingFixtureIsNotAcceptedEvenWhenReportedCountIsAdjusted()
    {
        var (standings, matches) = Fixtures();
        matches["matches"]!.AsArray().RemoveAt(379);
        matches["reportedCount"] = 379;
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Fact]
    public async Task DuplicateMatchIdsAndDirectedFixturesAreRejected()
    {
        var (standings, matches) = Fixtures();
        matches["matches"]![1]!["matchId"] = FirstMatch(matches)["matchId"]!.DeepClone();
        Assert.Equal(1, await Inspect(standings, matches));
        (standings, matches) = Fixtures();
        matches["matches"]![1]!["homeTeamId"] = FirstMatch(matches)["homeTeamId"]!.DeepClone();
        matches["matches"]![1]!["awayTeamId"] = FirstMatch(matches)["awayTeamId"]!.DeepClone();
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Theory]
    [InlineData("homeGoals", true)]
    [InlineData("homeGoals", false)]
    [InlineData("awayGoals", true)]
    [InlineData("awayGoals", false)]
    public async Task MissingOrNullFinishedGoalsNeverBecomeZero(string field, bool missing)
    {
        var (standings, matches) = Fixtures();
        if (missing) FirstMatch(matches).Remove(field);
        else FirstMatch(matches)[field] = null;
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1.5)]
    [InlineData(2147483648d)]
    public async Task UnusableFinishedGoalsAreRejected(double goals)
    {
        var (standings, matches) = Fixtures();
        FirstMatch(matches)["homeGoals"] = goals;
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Theory]
    [InlineData("AWARDED")]
    [InlineData("ABANDONED")]
    [InlineData(PrivateMarker)]
    public async Task UnsupportedStatusesAreRejectedWithoutEchoingTheirContents(string status)
    {
        var (standings, matches) = Fixtures();
        FirstMatch(matches)["status"] = status;
        var output = new StringWriter();
        Assert.Equal(1, await Inspect(standings, matches, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Theory]
    [InlineData("SCHEDULED")]
    [InlineData("POSTPONED")]
    [InlineData("CANCELLED")]
    [InlineData("SUSPENDED")]
    [InlineData("IN_PLAY")]
    [InlineData("PAUSED")]
    public async Task KnownNonfinishedStatusesDoNotBecomeCompletedResults(string status)
    {
        var (standings, matches) = Fixtures();
        matches["matches"]![80]!["status"] = status;
        Assert.Equal(0, await Inspect(standings, matches));
    }

    [Theory]
    [InlineData("competitionId", 2002)]
    [InlineData("seasonId", 9999)]
    [InlineData("queryYear", 2025)]
    [InlineData("schemaVersion", 999)]
    public async Task ArtifactProfileMustMatchPremierLeague2026(string field, int value)
    {
        var (standings, matches) = Fixtures();
        matches[field] = value;
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("competitionCode")]
    [InlineData("kind")]
    public async Task UntrustedIdentityLabelsAreNeverEchoed(string field)
    {
        var (standings, matches) = Fixtures();
        matches[field] = PrivateMarker;
        var output = new StringWriter();
        Assert.Equal(1, await Inspect(standings, matches, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Fact]
    public async Task DifferentSeasonDateRangesAreNotComparable()
    {
        var (standings, matches) = Fixtures();
        matches["seasonStartDate"] = "2026-08-22";
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Theory]
    [InlineData("stage")]
    [InlineData("group")]
    [InlineData("duration")]
    public async Task UnverifiedFinishedScopeOrScoreDurationFails(string field)
    {
        var (standings, matches) = Fixtures();
        FirstMatch(matches)[field] = PrivateMarker;
        var output = new StringWriter();
        Assert.Equal(1, await Inspect(standings, matches, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Fact]
    public async Task IdenticalOrMissingParticipantsFail()
    {
        var (standings, matches) = Fixtures();
        FirstMatch(matches)["awayTeamId"] = FirstMatch(matches)["homeTeamId"]!.DeepClone();
        Assert.Equal(1, await Inspect(standings, matches));
        (standings, matches) = Fixtures();
        FirstMatch(matches).Remove("homeTeamId");
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Fact]
    public async Task HistoricalObservationsExactlyFiveMinutesApartRemainComparable()
    {
        var (standings, matches) = Fixtures();
        matches["requestStartedAtUtc"] = "2026-10-26T12:04:40Z";
        matches["retrievedAtUtc"] = "2026-10-26T12:05:00Z";
        Assert.Equal(0, await Inspect(standings, matches));
    }

    [Fact]
    public async Task ObservationWindowIncludesRequestDurationsRatherThanOnlyCompletionTimes()
    {
        var (standings, matches) = Fixtures();
        standings["requestStartedAtUtc"] = "2026-10-26T11:59:59Z";
        matches["requestStartedAtUtc"] = "2026-10-26T12:04:40Z";
        matches["retrievedAtUtc"] = "2026-10-26T12:05:00Z";
        var output = new StringWriter();
        Assert.Equal(1, await Inspect(standings, matches, output));
        Assert.Contains("cannot safely compare", output.ToString());
        Assert.DoesNotContain("statistics:", output.ToString());
    }

    [Theory]
    [InlineData("requestStartedAtUtc", "2026-10-26T12:00:51Z")]
    [InlineData("requestStartedAtUtc", "2026-10-26T12:00:30")]
    [InlineData("retrievedAtUtc", "2026-10-26T13:00:50+01:00")]
    [InlineData("retrievedAtUtc", PrivateMarker)]
    public async Task ReversedNonUtcOrInvalidCaptureTimesAreRejected(string field, string value)
    {
        var (standings, matches) = Fixtures();
        matches[field] = value;
        var output = new StringWriter();
        Assert.Equal(1, await Inspect(standings, matches, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Fact]
    public async Task MissingCaptureTimeCannotBeInferredFromFilesystemMetadata()
    {
        var (standings, matches) = Fixtures();
        standings.Remove("retrievedAtUtc");
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Fact]
    public async Task HeaderDateSkewIsCheckedWithoutTreatingItAsProviderRevision()
    {
        var (standings, matches) = Fixtures();
        matches["serverDateUtc"] = "2026-10-26T12:05:50Z";
        Assert.Equal(0, await Inspect(standings, matches));
        matches["serverDateUtc"] = "2026-10-26T12:05:51Z";
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Fact]
    public async Task FinishedKickoffCannotFollowTheMatchObservation()
    {
        var (standings, matches) = Fixtures();
        FirstMatch(matches)["kickoffUtc"] = "2026-10-27T12:00:00Z";
        Assert.Equal(1, await Inspect(standings, matches));
    }

    [Fact]
    public async Task UnknownPropertiesAndNestedDuplicateFieldsCannotConcealCredentialsOrOverrideScores()
    {
        var (standings, matches) = Fixtures();
        matches["authenticationHeader"] = PrivateMarker;
        var output = new StringWriter();
        Assert.Equal(1, await Inspect(standings, matches, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
        (_, matches) = Fixtures();
        var duplicate = matches.ToJsonString().Replace("\"homeGoals\":0", "\"homeGoals\":0,\"homeGoals\":2", StringComparison.Ordinal);
        Assert.Equal(1, await new OfflineReconciliationRunner().InspectAsync(standings.ToJsonString(), duplicate, new StringWriter()));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("not-json-private-token-header-provider-value")]
    public async Task MalformedArtifactsFailWithoutRawInputInDiagnostics(string json)
    {
        var (standings, _) = Fixtures();
        var output = new StringWriter();
        Assert.Equal(1, await new OfflineReconciliationRunner().InspectAsync(standings.ToJsonString(), json, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Fact]
    public async Task ExcessFixtureCountAndDiagnosticOutputAreBounded()
    {
        var (standings, matches) = Fixtures();
        matches["matches"]!.AsArray().Add(FirstMatch(matches).DeepClone());
        matches["reportedCount"] = 381;
        var output = new StringWriter();
        Assert.Equal(1, await Inspect(standings, matches, output));
        Assert.True(output.ToString().Length < 10000);
        (_, matches) = Fixtures();
        output = new StringWriter();
        Assert.Equal(0, await Inspect(standings, matches, output));
        Assert.True(output.ToString().Length < 10000);
    }

    [Fact]
    public async Task OversizeArtifactsAreRejectedBeforeDeserialization()
    {
        var (standings, _) = Fixtures();
        Assert.Equal(1, await new OfflineReconciliationRunner().InspectAsync(standings.ToJsonString(), new string(' ', ReconciliationArtifactCodec.MaximumBytes + 1), new StringWriter()));
    }

    [Fact]
    public async Task PrecancelledOfflineOperationDoesNotReadFiles()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new OfflineReconciliationRunner().RunAsync("not-present-standings.json", "not-present-matches.json", new StringWriter(), cancellation.Token));
    }

    [Fact]
    public async Task OfflineFilesCanBeReconciledWithoutAnyProviderOrDatabaseServices()
    {
        var (standings, matches) = Fixtures();
        var standingsPath = Path.Combine(Path.GetTempPath(), $"sportstats-standings-{Guid.NewGuid():N}.json");
        var matchesPath = Path.Combine(Path.GetTempPath(), $"sportstats-matches-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(standingsPath, standings.ToJsonString(), new UTF8Encoding(true));
            await File.WriteAllTextAsync(matchesPath, matches.ToJsonString(), new UTF8Encoding(false));
            Assert.Equal(0, await new OfflineReconciliationRunner().RunAsync(standingsPath, matchesPath, new StringWriter()));
        }
        finally
        {
            File.Delete(standingsPath);
            File.Delete(matchesPath);
        }
    }

    [Fact]
    public async Task SanitizedExporterDropsNamesExtrasAndUntrustedNonfinishedDuration()
    {
        var provider = MatchResponseInspectorTests.FullSchedule();
        provider["authenticationHeader"] = PrivateMarker;
        provider["matches"]![0]!["score"]!["duration"] = PrivateMarker;
        provider["matches"]![0]!["homeTeam"]!["name"] = PrivateMarker;
        var started = DateTimeOffset.Parse("2026-10-26T12:00:00Z");
        var artifact = await ReconciliationArtifactCodec.FromMatchesAsync(provider.ToJsonString(), started, started.AddSeconds(20));
        var sanitized = ReconciliationArtifactCodec.Serialize(artifact);
        Assert.DoesNotContain(PrivateMarker, sanitized);
        Assert.DoesNotContain("name", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("authenticationHeader", sanitized);
        var json = JsonNode.Parse(sanitized)!;
        Assert.Null(json["matches"]![0]!["duration"]);
        json["matches"]![0]!["duration"] = PrivateMarker;
        Assert.Throws<FormatException>(() => ReconciliationArtifactCodec.Parse(json.ToJsonString()));
    }

    [Theory]
    [InlineData(@"\\private-token-header-provider-value\share\artifact.json")]
    [InlineData("//private-token-header-provider-value/share/artifact.json")]
    [InlineData(@"\\?\C:\private-token-header-provider-value.json")]
    public async Task NetworkAndDeviceNamespacesAreRejectedBeforeFileAccess(string path)
    {
        var output = new StringWriter();
        Assert.Equal(1, await new OfflineReconciliationRunner().RunAsync(path, path, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
        var (standings, _) = Fixtures();
        var artifact = ReconciliationArtifactCodec.Parse(standings.ToJsonString());
        await Assert.ThrowsAsync<FormatException>(() => ReconciliationArtifactCodec.WriteNewAsync(path, artifact));
    }

    [Theory]
    [InlineData(@"C:\artifact.json:private-token-header-provider-value")]
    [InlineData(@"C:\NUL.json")]
    [InlineData(@"C:\COM1.json")]
    public async Task WindowsAlternateStreamsAndReservedDevicesAreRejectedBeforeFileAccess(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        var output = new StringWriter();
        Assert.Equal(1, await new OfflineReconciliationRunner().RunAsync(path, path, output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Fact]
    public void DirectSerializerValidatesUntrustedDtoLabelsBeforeTheyCanBeWritten()
    {
        var (standings, _) = Fixtures();
        var artifact = ReconciliationArtifactCodec.Parse(standings.ToJsonString());
        var error = Assert.Throws<FormatException>(() => ReconciliationArtifactCodec.Serialize(artifact with { Provider = PrivateMarker }));
        Assert.DoesNotContain(PrivateMarker, error.Message);
    }

    private static Task<int> Inspect(JsonObject standings, JsonObject matches, StringWriter? output = null) =>
        new OfflineReconciliationRunner().InspectAsync(standings.ToJsonString(), matches.ToJsonString(), output ?? new StringWriter());

    private static JsonObject Row(JsonObject standings) => standings["standings"]![0]!.AsObject();
    private static JsonObject FirstMatch(JsonObject matches) => matches["matches"]![0]!.AsObject();

    private static JsonObject Envelope(string kind, string started, string retrieved) => new()
    {
        ["schemaVersion"] = 1, ["kind"] = kind, ["provider"] = "football-data.org",
        ["competitionCode"] = "PL", ["competitionId"] = 2021, ["queryYear"] = 2026, ["seasonId"] = 2502,
        ["seasonStartDate"] = "2026-08-21", ["seasonEndDate"] = "2027-05-30",
        ["tableType"] = "TOTAL", ["stage"] = "REGULAR_SEASON", ["group"] = null,
        ["requestStartedAtUtc"] = started, ["retrievedAtUtc"] = retrieved,
    };

    private static (JsonObject Standings, JsonObject Matches) Fixtures()
    {
        var standings = Envelope("standings", "2026-10-26T12:00:00Z", "2026-10-26T12:00:20Z");
        var matches = Envelope("matches", "2026-10-26T12:00:30Z", "2026-10-26T12:00:50Z");
        var rows = new JsonArray();
        for (var team = 1; team <= 20; team++) rows.Add(new JsonObject
        {
            ["teamId"] = team, ["position"] = 21 - team, ["played"] = 0, ["wins"] = 0, ["draws"] = 0,
            ["losses"] = 0, ["goalsFor"] = 0, ["goalsAgainst"] = 0, ["goalDifference"] = 0, ["points"] = team - 7,
        });
        standings["standings"] = rows;
        var fixtures = new JsonArray();
        var id = 0;
        for (var home = 1; home <= 20; home++)
            for (var away = 1; away <= 20; away++)
            {
                if (home == away) continue;
                id++;
                var finished = id <= 80;
                var homeGoals = (id - 1) % 4;
                var awayGoals = (id - 1) % 3;
                fixtures.Add(new JsonObject
                {
                    ["matchId"] = id, ["homeTeamId"] = home, ["awayTeamId"] = away,
                    ["kickoffUtc"] = finished ? "2026-09-01T12:00:00Z" : "2026-11-01T12:00:00Z",
                    ["status"] = finished ? "FINISHED" : "TIMED", ["stage"] = "REGULAR_SEASON", ["group"] = null,
                    ["duration"] = "REGULAR", ["homeGoals"] = finished ? homeGoals : null,
                    ["awayGoals"] = finished ? awayGoals : null,
                });
                if (!finished) continue;
                AddResult(rows[home - 1]!.AsObject(), homeGoals, awayGoals);
                AddResult(rows[away - 1]!.AsObject(), awayGoals, homeGoals);
            }
        matches["matches"] = fixtures;
        matches["reportedCount"] = 380;
        matches["reportedPlayed"] = 80;
        return (standings, matches);
    }

    private static void AddResult(JsonObject row, int scored, int conceded)
    {
        Increment(row, "played", 1);
        Increment(row, scored > conceded ? "wins" : scored == conceded ? "draws" : "losses", 1);
        Increment(row, "goalsFor", scored);
        Increment(row, "goalsAgainst", conceded);
        Increment(row, "goalDifference", scored - conceded);
    }

    private static void Increment(JsonObject row, string field, int value) => row[field] = row[field]!.GetValue<int>() + value;
}
