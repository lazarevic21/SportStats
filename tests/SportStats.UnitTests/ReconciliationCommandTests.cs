using System.Text.Json.Nodes;
using SportStats.Application.Football.Ingestion;
using SportStats.ProviderValidation;
using Xunit;

namespace SportStats.UnitTests;

public sealed class ReconciliationCommandTests
{
    private const string PrivateMarker = "private-credential-provider-name-path-marker";
    private static readonly DateTimeOffset Observed = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OfflineModeRequiresBothArtifactsAndNoLiveAuthorization()
    {
        Assert.True(ValidationOptions.TryParse(["--reconcile", "--standings-artifact", "standings.json", "--matches-artifact", "matches.json"], out var options));
        Assert.True(options.Reconcile);
        Assert.False(options.Live);
        Assert.Equal("standings.json", options.StandingsArtifact);
        Assert.Equal("matches.json", options.MatchesArtifact);
    }

    [Theory]
    [InlineData("--reconcile")]
    [InlineData("--reconcile --standings-artifact s.json")]
    [InlineData("--reconcile --matches-artifact m.json")]
    [InlineData("--reconcile --standings-artifact s.json --matches-artifact m.json --live")]
    [InlineData("--reconcile --standings-artifact s.json --matches-artifact m.json --matches")]
    [InlineData("--reconcile --standings-artifact s.json --matches-artifact m.json --standings")]
    [InlineData("--reconcile --standings-artifact s.json --matches-artifact m.json --compare")]
    [InlineData("--reconcile --standings-artifact s.json --matches-artifact m.json --year 2026")]
    [InlineData("--reconcile --standings-artifact s.json --matches-artifact m.json --season 2026")]
    [InlineData("--reconcile --standings-artifact s.json --matches-artifact m.json --standings-context c.json")]
    [InlineData("--reconcile --standings-artifact s.json --matches-artifact m.json --artifact-output o.json")]
    [InlineData("--reconcile --standings-artifact s.json --matches-artifact m.json --spacing-seconds 7")]
    [InlineData("--reconcile --standings-artifact s.json --matches-artifact m.json --reconcile")]
    [InlineData("--standings-artifact s.json --matches-artifact m.json")]
    [InlineData("--live --matches --season 2026 --standings-artifact s.json")]
    [InlineData("--live --artifact-output o.json")]
    [InlineData("--live --standings --season 2025 --artifact-output o.json")]
    public void AmbiguousOrIncompleteModesFailParsing(string args) =>
        Assert.False(ValidationOptions.TryParse(args.Split(' '), out _));

    [Theory]
    [InlineData("--standings")]
    [InlineData("--matches")]
    public void SelectedModesAllowExplicitSanitizedArtifactOutput(string mode)
    {
        Assert.True(ValidationOptions.TryParse(["--live", mode, "--season", "2026", "--artifact-output", "observation.json"], out var options));
        Assert.Equal("observation.json", options.ArtifactOutput);
        Assert.False(options.Reconcile);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SuccessfulObservationExportsOnlySanitizedFields(bool standings)
    {
        using var files = new TemporaryFiles();
        var client = new Client(standings ? StandingsJson() : MatchResponseInspectorTests.FullSchedule().ToJsonString());
        var output = new StringWriter();
        Assert.Equal(0, await Run(client, Options(standings, files.Output), output));
        Assert.Equal(1, client.Calls);
        var artifact = await File.ReadAllTextAsync(files.Output);
        Assert.DoesNotContain(PrivateMarker, artifact);
        Assert.DoesNotContain("private-provider-value", artifact);
        Assert.DoesNotContain("X-Auth-Token", artifact);
        Assert.DoesNotContain("name", artifact, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PrivateMarker, output.ToString());
        Assert.DoesNotContain(files.Output, output.ToString());
        Assert.Contains("sanitized", output.ToString());
        // The serialized output must itself pass the strict offline artifact parser.
        _ = ReconciliationArtifactCodec.Parse(artifact);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExistingFileStopsBeforeRequestAndIsNotOverwritten(bool standings)
    {
        using var files = new TemporaryFiles();
        await File.WriteAllTextAsync(files.Output, PrivateMarker);
        var client = new Client(StandingsJson());
        var output = new StringWriter();
        Assert.Equal(2, await Run(client, Options(standings, files.Output), output));
        Assert.Equal(0, client.Calls);
        Assert.Equal(PrivateMarker, await File.ReadAllTextAsync(files.Output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
        Assert.DoesNotContain(files.Output, output.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingParentDirectoryStopsBeforeRequest(bool standings)
    {
        using var files = new TemporaryFiles();
        var client = new Client(StandingsJson());
        Assert.Equal(2, await Run(client, Options(standings, Path.Combine(files.Directory, "missing", "observation.json")), new StringWriter()));
        Assert.Equal(0, client.Calls);
        Assert.False(File.Exists(files.Output));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OmittedLiveNeverWritesArtifactOrRequests(bool standings)
    {
        using var files = new TemporaryFiles();
        var client = new Client(StandingsJson());
        Assert.Equal(2, await Run(client, Options(standings, files.Output) with { Live = false }, new StringWriter()));
        Assert.Equal(0, client.Calls);
        Assert.False(File.Exists(files.Output));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidResponseNeverWritesArtifact(bool standings)
    {
        using var files = new TemporaryFiles();
        var client = new Client("{\"private\":\"" + PrivateMarker + "\"}");
        var output = new StringWriter();
        Assert.Equal(1, await Run(client, Options(standings, files.Output), output));
        Assert.Equal(1, client.Calls);
        Assert.False(File.Exists(files.Output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationBeforeRequestDoesNotCreateOutput(bool standings)
    {
        using var files = new TemporaryFiles();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var client = new Client(StandingsJson());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Run(client, Options(standings, files.Output), new StringWriter(), cancellation.Token));
        Assert.Equal(0, client.Calls);
        Assert.False(File.Exists(files.Output));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OutputCreatedDuringRequestIsNotOverwritten(bool standings)
    {
        using var files = new TemporaryFiles();
        var client = new Client(standings ? StandingsJson() : MatchResponseInspectorTests.FullSchedule().ToJsonString(),
            () => File.WriteAllText(files.Output, PrivateMarker));
        var output = new StringWriter();
        Assert.Equal(1, await Run(client, Options(standings, files.Output), output));
        Assert.Equal(1, client.Calls);
        Assert.Equal(PrivateMarker, await File.ReadAllTextAsync(files.Output));
        Assert.DoesNotContain(PrivateMarker, output.ToString());
        Assert.DoesNotContain(files.Output, output.ToString());
    }

    private static ValidationOptions Options(bool standings, string path) => new(true,
        Standings: standings, Matches: !standings, Season: 2026, ArtifactOutput: path);

    private static Task<int> Run(Client client, ValidationOptions options, TextWriter output, CancellationToken cancellationToken = default) =>
        options.Standings
            ? new StandingsValidationRunner(client, new FixedClock()).RunAsync(options, output, cancellationToken)
            : new MatchValidationRunner(client, new FixedClock()).RunAsync(options, output, cancellationToken);

    private static string StandingsJson()
    {
        var rows = new JsonArray();
        for (var id = 1; id <= 20; id++) rows.Add(new JsonObject
        {
            ["position"] = id, ["team"] = new JsonObject { ["id"] = id, ["name"] = PrivateMarker },
            ["playedGames"] = 0, ["won"] = 0, ["draw"] = 0, ["lost"] = 0, ["goalsFor"] = 0,
            ["goalsAgainst"] = 0, ["goalDifference"] = 0, ["points"] = id == 1 ? -3 : 0,
        });
        return new JsonObject
        {
            ["competition"] = new JsonObject { ["id"] = 2021, ["code"] = "PL", ["name"] = PrivateMarker },
            ["season"] = new JsonObject { ["id"] = 2502, ["startDate"] = "2026-08-21", ["endDate"] = "2027-05-30" },
            ["standings"] = new JsonArray(new JsonObject
            {
                ["type"] = "TOTAL", ["stage"] = "REGULAR_SEASON", ["group"] = null, ["table"] = rows,
            }),
        }.ToJsonString();
    }

    private sealed class Client(string json, Action? onRequest = null) : IFootballSeasonMatchesClient, IFootballStandingsClient
    {
        public int Calls { get; private set; }
        public Task<FootballDataResponse> GetMatchesAsync(string competitionCode, int season, CancellationToken cancellationToken = default) => Get();
        public Task<FootballDataResponse> GetStandingsAsync(string competitionCode, int season, CancellationToken cancellationToken = default) => Get();
        private Task<FootballDataResponse> Get()
        {
            Calls++;
            onRequest?.Invoke();
            return Task.FromResult(new FootballDataResponse(json, null) { Metadata = new(200, Observed, json.Length) });
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Observed;
    }

    private sealed class TemporaryFiles : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "sportstats-reconciliation-" + Guid.NewGuid().ToString("N"));
        public string Output => Path.Combine(Directory, PrivateMarker + ".json");
        public TemporaryFiles() => System.IO.Directory.CreateDirectory(Directory);
        public void Dispose()
        {
            if (File.Exists(Output)) File.Delete(Output);
            System.IO.Directory.Delete(Directory);
        }
    }
}
