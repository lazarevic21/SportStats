using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SportStats.Application.Football.Ingestion;
using SportStats.Infrastructure.FootballData;
using SportStats.ProviderValidation;
using Xunit;

namespace SportStats.UnitTests;

public sealed class SeasonMatchesValidationTests
{
    private const string Token = "synthetic-secret-never-log";
    private static ValidationOptions Selected(bool live = true) => new(live, Matches: true, Season: 2026);

    [Fact]
    public async Task TransportSelectsSeasonWithOneAuthenticatedGet()
    {
        var handler = new Handler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://api.football-data.org/v4/competitions/PL/matches?season=2026", request.RequestUri!.AbsoluteUri);
            Assert.Equal(Token, Assert.Single(request.Headers.GetValues("X-Auth-Token")));
            Assert.Null(request.Content);
            return new(HttpStatusCode.OK) { Content = new StringContent("{\"matches\":[]}") };
        });
        using var http = new HttpClient(handler);
        IFootballSeasonMatchesClient client = Client(http);
        var response = await client.GetMatchesAsync("PL", 2026);
        Assert.True(response.IsSuccess);
        Assert.Equal(1, handler.Calls);
        Assert.False(http.DefaultRequestHeaders.Contains("X-Auth-Token"));
    }

    [Theory]
    [InlineData(1999)]
    [InlineData(2101)]
    public void InvalidYearDoesNotRequest(int year)
    {
        var handler = new Handler(_ => throw new InvalidOperationException());
        using var http = new HttpClient(handler);
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = Client(http).GetMatchesAsync("PL", year); });
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("PL?season=2025")]
    [InlineData("PL/matches")]
    public async Task InvalidCompetitionDoesNotRequest(string code)
    {
        var handler = new Handler(_ => throw new InvalidOperationException());
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<ArgumentException>(() => Client(http).GetMatchesAsync(code, 2026));
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(401, FootballDataFailureKind.Unauthorized)]
    [InlineData(403, FootballDataFailureKind.Forbidden)]
    [InlineData(404, FootballDataFailureKind.NotFound)]
    [InlineData(429, FootballDataFailureKind.RateLimited)]
    [InlineData(500, FootballDataFailureKind.ProviderFailure)]
    public async Task FailuresAreSanitizedAndNeverRetried(int status, FootballDataFailureKind kind)
    {
        var handler = new Handler(_ =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(Token) };
            if (status == 429) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(45));
            return response;
        });
        using var http = new HttpClient(handler);
        var output = new StringWriter();
        Assert.Equal(1, await new MatchValidationRunner(Client(http)).RunAsync(Selected(), output));
        Assert.Equal(1, handler.Calls);
        Assert.Contains(kind.ToString(), output.ToString());
        Assert.DoesNotContain(Token, output.ToString());
        Assert.DoesNotContain("X-Auth-Token", output.ToString());
        if (status == 429) Assert.Contains("retryAfterSeconds=45", output.ToString());
    }

    [Fact]
    public async Task MissingLiveAndInvalidOptionsMakeNoRequest()
    {
        var client = new FakeClient();
        var runner = new MatchValidationRunner(client);
        Assert.Equal(2, await runner.RunAsync(Selected(false), new StringWriter()));
        Assert.Equal(2, await runner.RunAsync(Selected() with { Season = null }, new StringWriter()));
        Assert.Equal(2, await runner.RunAsync(Selected() with { Standings = true }, new StringWriter()));
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task CancellationBeforeRunnerDoesNotRequest()
    {
        var client = new FakeClient();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new MatchValidationRunner(client).RunAsync(Selected(), new StringWriter(), cancellation.Token));
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task CancellationBeforeTransportDoesNotRequest()
    {
        var handler = new Handler(_ => throw new InvalidOperationException());
        using var http = new HttpClient(handler);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(http).GetMatchesAsync("PL", 2026, cancellation.Token));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task InvalidMissingOrOversizeContextStopsBeforeRequest()
    {
        var client = new FakeClient();
        var runner = new MatchValidationRunner(client);
        Assert.Equal(2, await runner.RunAsync(Selected() with { StandingsContext = "offline.json" }, new StringWriter()));
        Assert.Equal(2, await runner.RunAsync(Selected(), new StringWriter(), standingsContextJson: "{\"secret\":\"" + Token + "\"}"));
        Assert.Equal(2, await runner.RunAsync(Selected(), new StringWriter(), standingsContextJson: new string('a', MatchValidationRunner.MaximumContextBytes + 1)));
        Assert.Equal(0, client.Calls);
    }

    [Theory]
    [InlineData(2503, 20)]
    [InlineData(2502, 19)]
    public async Task WrongStandingsProfileStopsBeforeSpendingQuota(int seasonId, int teamCount)
    {
        var context = JsonSerializer.Serialize(new
        {
            competition = new { id = 2021, code = "PL" },
            season = new { id = seasonId, startDate = "2026-08-21", endDate = "2027-05-30" },
            standings = new[] { new { type = "TOTAL", stage = "REGULAR_SEASON", group = (string?)null,
                table = Enumerable.Range(1, teamCount).Select(id => new { position = id, team = new { id, name = "Synthetic" },
                    playedGames = 0, won = 0, draw = 0, lost = 0, goalsFor = 0, goalsAgainst = 0, goalDifference = 0, points = 0 }) } }
        });
        Assert.True(await StandingsResponseInspector.InspectAsync(context, 2026, TextWriter.Null));
        var client = new FakeClient();
        Assert.Equal(2, await new MatchValidationRunner(client).RunAsync(Selected(), new StringWriter(), standingsContextJson: context));
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task RunnerUsesExactSelectedProfileAndDoesNotClaimCoverage()
    {
        var client = new FakeClient();
        var output = new StringWriter();
        Assert.Equal(1, await new MatchValidationRunner(client).RunAsync(Selected(), output));
        Assert.Equal(1, client.Calls);
        Assert.Equal(("PL", 2026), client.Selection);
        Assert.Contains("query=season=2026", output.ToString());
        Assert.Contains("Recent Form remains unavailable", output.ToString());
        Assert.DoesNotContain(Token, output.ToString());
    }

    [Fact]
    public async Task RunnerAcceptsStructurallyValidScheduleButKeepsCoverageUnverified()
    {
        var client = new FakeClient(MatchResponseInspectorTests.FullSchedule().ToJsonString());
        var output = new StringWriter();
        Assert.Equal(0, await new MatchValidationRunner(client).RunAsync(Selected(), output));
        Assert.Equal(1, client.Calls);
        Assert.Equal(("PL", 2026), client.Selection);
        Assert.Contains("observation diagnostics passed", output.ToString());
        Assert.Contains("counts alone do not establish completeness", output.ToString());
    }

    [Fact]
    public void ParsesSeasonMatchesAndOptionalOfflineContext()
    {
        Assert.True(ValidationOptions.TryParse(["--live", "--matches", "--competition", "PL", "--season", "2026", "--standings-context", "offline.json"], out var options));
        Assert.True(options.Matches);
        Assert.Equal(2026, options.Season);
        Assert.Equal("offline.json", options.StandingsContext);
        Assert.True(ValidationOptions.TryParse(["--matches", "--season", "2026"], out var offline));
        Assert.False(offline.Live);
    }

    [Theory]
    [InlineData("--live --matches")]
    [InlineData("--live --matches --season 2026 --standings")]
    [InlineData("--live --matches --season 2026 --year 2026")]
    [InlineData("--live --matches --season 2026 --compare")]
    [InlineData("--live --matches --season 2026 --competition BL1")]
    [InlineData("--live --matches --season 2026 --matches")]
    [InlineData("--live --matches --season 2025")]
    [InlineData("--live --standings --season 2026 --standings-context offline.json")]
    [InlineData("--live --standings-context offline.json")]
    public void RejectsAmbiguousOrUnsupportedOptions(string args) =>
        Assert.False(ValidationOptions.TryParse(args.Split(' '), out _));

    private static FootballDataClient Client(HttpClient http) => new(http,
        Options.Create(new FootballDataOptions { ApiToken = Token }));

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(send(request));
        }
    }

    private sealed class FakeClient(string? json = null) : IFootballSeasonMatchesClient
    {
        public int Calls { get; private set; }
        public (string Competition, int Season) Selection { get; private set; }
        public Task<FootballDataResponse> GetMatchesAsync(string competitionCode, int season, CancellationToken cancellationToken = default)
        {
            Calls++;
            Selection = (competitionCode, season);
            return Task.FromResult(new FootballDataResponse(json ?? "{\"private-marker\":\"" + Token + "\"}", null));
        }
    }
}
