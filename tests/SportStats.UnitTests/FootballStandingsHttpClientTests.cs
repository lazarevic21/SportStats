using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Options;
using SportStats.Application.Football.Ingestion;
using SportStats.Infrastructure.FootballData;
using Xunit;

namespace SportStats.UnitTests;

public sealed class FootballStandingsHttpClientTests
{
    private const string Token = "synthetic-token-do-not-log";

    [Fact]
    public async Task ExplicitSeasonUsesDocumentedQueryAndPerRequestAuthentication()
    {
        var handler = new Handler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://api.football-data.org/v4/competitions/PL/standings?season=2026", request.RequestUri!.AbsoluteUri);
            Assert.Equal(Token, Assert.Single(request.Headers.GetValues("X-Auth-Token")));
            Assert.Null(request.Content);
            return new(HttpStatusCode.OK) { Content = new StringContent("{\"standings\":[]}") };
        });
        using var http = new HttpClient(handler);
        IFootballStandingsClient client = Client(http);
        var response = await client.GetStandingsAsync("PL", 2026);
        Assert.True(response.IsSuccess);
        Assert.Equal(200, response.Metadata!.StatusCode);
        Assert.False(http.DefaultRequestHeaders.Contains("X-Auth-Token"));
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(1999)]
    [InlineData(2101)]
    public void InvalidSeasonMakesNoRequest(int season)
    {
        var handler = new Handler(_ => throw new InvalidOperationException());
        using var http = new HttpClient(handler);
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = Client(http).GetStandingsAsync("PL", season); });
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("PL?season=2025")]
    [InlineData("PL/standings")]
    [InlineData("")]
    public async Task InvalidCompetitionMakesNoRequest(string competition)
    {
        var handler = new Handler(_ => throw new InvalidOperationException());
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<ArgumentException>(() => Client(http).GetStandingsAsync(competition, 2026));
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(401, FootballDataFailureKind.Unauthorized)]
    [InlineData(403, FootballDataFailureKind.Forbidden)]
    [InlineData(404, FootballDataFailureKind.NotFound)]
    [InlineData(429, FootballDataFailureKind.RateLimited)]
    [InlineData(500, FootballDataFailureKind.ProviderFailure)]
    public async Task ProviderFailuresAreSanitizedWithoutRetry(int status, FootballDataFailureKind kind)
    {
        var handler = new Handler(_ =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(Token) };
            if (status == 429) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(45));
            return response;
        });
        using var http = new HttpClient(handler);
        var result = await Client(http).GetStandingsAsync("PL", 2026);
        Assert.False(result.IsSuccess);
        Assert.Null(result.Json);
        Assert.Equal(kind, result.Failure!.Kind);
        Assert.Equal(status, result.Failure.StatusCode);
        Assert.DoesNotContain(Token, result.ToString());
        if (status == 429) Assert.Equal(TimeSpan.FromSeconds(45), result.Failure.RetryAfter);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task CancellationBeforeRequestDoesNotSend()
    {
        var handler = new Handler(_ => throw new InvalidOperationException());
        using var http = new HttpClient(handler);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(http).GetStandingsAsync("PL", 2026, cancellation.Token));
        Assert.Equal(0, handler.Calls);
    }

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
}
