using System.Text;
using System.Text.Json;
using SportStats.ReadOnlyIntegration;
using Xunit;

namespace SportStats.ReadOnlyIntegration.OfflineTests;

// Every transport in this suite is a synthetic object: no host, sockets or Npgsql session is created.
public sealed class HarnessRunnerTests
{
    private const string Id = "11111111-1111-1111-1111-111111111111";
    private const string SportId = "22222222-2222-2222-2222-222222222222";
    private const string SeasonId = "33333333-3333-3333-3333-333333333333";
    private const string Competition = "{\"id\":\"" + Id + "\",\"code\":\"league\",\"name\":\"League\",\"sportId\":\"" + SportId + "\",\"sportCode\":\"sport\",\"sportName\":\"Sport\"}";
    private const string Season = "{\"id\":\"" + SeasonId + "\",\"competitionId\":\"" + Id + "\",\"key\":\"2026\",\"startDate\":null,\"endDate\":\"2026-12-31\"}";
    private static string Page(string items) => "{\"items\":[" + items + "],\"page\":1,\"pageSize\":2,\"hasNextPage\":false}";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefusedOrThrowingGateNeverConstructsTransport(bool throws)
    {
        var calls = 0;
        var report = await ReadOnlyApiHarness.RunAsync(() => throws ? throw new Exception("private") : false,
            () => { calls++; throw new Exception("private"); });
        Assert.Equal(HarnessStatus.Refused, report.Status);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task PreCanceledRunNeverConstructsTransport()
    {
        var calls = 0;
        var report = await ReadOnlyApiHarness.RunAsync(() => true, () => { calls++; throw new Exception(); }, new CancellationToken(true));
        Assert.Equal(HarnessStatus.TimedOut, report.Status);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(false, false, 1, 1, 1)]
    [InlineData(true, false, 2, 0, 0)]
    [InlineData(false, true, 2, 1, 0)]
    public async Task ValidSyntheticPagesProduceBoundedSanitizedReports(bool emptyCompetitions, bool emptySeasons, int expected, int competitions, int seasons)
    {
        var transport = new FakeTransport(Page(emptyCompetitions ? "" : Competition), Page(emptySeasons ? "" : Season));
        var report = await ReadOnlyApiHarness.RunAsync(() => true, () => transport);
        Assert.Equal((HarnessStatus)expected, report.Status);
        Assert.Equal(competitions, report.CompetitionCount);
        Assert.Equal(seasons, report.SeasonCount);
        Assert.True(transport.Disposed);
        Assert.Equal(emptyCompetitions ? 4 : 5, transport.Paths.Count);
        Assert.All(transport.Tokens, token => Assert.True(token.CanBeCanceled));
    }

    [Theory]
    [InlineData("private-secret malformed")]
    [InlineData("{\"items\":[],\"page\":1,\"pageSize\":2,\"hasNextPage\":true}")]
    [InlineData("{\"items\":[],\"page\":1,\"pageSize\":2,\"hasNextPage\":false,\"private\":\"secret\"}")]
    [InlineData("{\"items\":[],\"page\":1,\"page\":1,\"pageSize\":2,\"hasNextPage\":false}")]
    public async Task MalformedRepliesFailWithoutReflectingPrivateData(string payload)
    {
        var report = await ReadOnlyApiHarness.RunAsync(() => true, () => new FakeTransport(payload, Page(Season)));
        Assert.Equal(new HarnessReport(HarnessStatus.Failed), report);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(report));
    }

    [Fact]
    public async Task OversizeResponseIsRejected() => Assert.Equal(HarnessStatus.Failed,
        (await ReadOnlyApiHarness.RunAsync(() => true, () => new FakeTransport(new string('x', ReadOnlyApiHarness.MaximumResponseBytes + 1), Page(Season)))).Status);

    [Fact]
    public async Task MoreThanTwoRowsIsRejected() => Assert.Equal(HarnessStatus.Failed,
        (await ReadOnlyApiHarness.RunAsync(() => true, () => new FakeTransport(Page(string.Join(',', Competition, Competition, Competition)), Page(Season)))).Status);

    [Fact]
    public async Task DuplicateCompetitionIdsAreRejected() => Assert.Equal(HarnessStatus.Failed,
        (await ReadOnlyApiHarness.RunAsync(() => true, () => new FakeTransport(Page(Competition + "," + Competition), Page(Season)))).Status);

    [Fact]
    public async Task CleanupFailureOverridesApparentSuccess()
    {
        var transport = new FakeTransport(Page(Competition), Page(Season)) { CleanupFails = true };
        Assert.Equal(HarnessStatus.Failed, (await ReadOnlyApiHarness.RunAsync(() => true, () => transport)).Status);
    }

    [Fact]
    public async Task CallerCancellationBoundsUncooperativeRequest()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var transport = new FakeTransport(Page(Competition), Page(Season)) { Hang = true };
        var report = await ReadOnlyApiHarness.RunAsync(() => true, () => transport, deadline.Token).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(HarnessStatus.TimedOut, report.Status);
        Assert.True(transport.Disposed);
    }

    [Fact]
    public async Task FactoryExceptionIsSanitized() => Assert.Equal(new HarnessReport(HarnessStatus.Failed),
        await ReadOnlyApiHarness.RunAsync(() => true, () => throw new Exception("private connection secret")));

    private sealed class FakeTransport(string competitions, string seasons) : IReadOnlyApiTransport
    {
        internal bool Disposed, CleanupFails, Hang;
        internal List<string> Paths { get; } = [];
        internal List<CancellationToken> Tokens { get; } = [];
        public Task<HarnessHttpReply> SendAsync(string path, CancellationToken cancellationToken)
        {
            Paths.Add(path); Tokens.Add(cancellationToken);
            if (Hang) return new TaskCompletionSource<HarnessHttpReply>().Task;
            var status = path.Contains("page=0") || path.Contains("not-a-guid") ? 400 : 200;
            var body = path == "/health" ? "{\"status\":\"Healthy\"}" : status == 400 ? "{}" : path.Contains("/seasons") ? seasons : competitions;
            return Task.FromResult(new HarnessHttpReply(status, Encoding.UTF8.GetBytes(body)));
        }
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return CleanupFails ? ValueTask.FromException(new Exception("private cleanup secret")) : ValueTask.CompletedTask;
        }
    }
}
