using System.Text;
using SportStats.Infrastructure.Persistence;
using SportStats.ReadOnlyIntegration;
using Xunit;

namespace SportStats.ReadOnlyIntegration.OfflineTests;

public sealed class InProcessIsolationTests
{
    [Fact]
    public async Task HealthAndInvalidRequestsDoNotResolveSessionsAndAdmissionFailureIsSanitized()
    {
        // This configuration cannot resolve a database: every session is an entirely synthetic object.
        var configuration = HarnessConfiguration.CreateValidated("not-used", "synthetic", "synthetic");
        var calls = 0;
        var session = new RefusingSession();
        await using var transport = new InProcessReadOnlyApiTransport(configuration, () => { calls++; return session; });
        Assert.Equal(200, (await transport.SendAsync("/health", CancellationToken.None)).StatusCode);
        Assert.Equal(400, (await transport.SendAsync("/api/competitions?page=0", CancellationToken.None)).StatusCode);
        Assert.Equal(400, (await transport.SendAsync("/api/competitions/not-a-guid/seasons", CancellationToken.None)).StatusCode);
        Assert.Equal(0, calls);
        var failure = await transport.SendAsync("/api/competitions?page=1&pageSize=2", CancellationToken.None);
        Assert.Equal(500, failure.StatusCode);
        Assert.DoesNotContain("synthetic-private", Encoding.UTF8.GetString(failure.Body));
        Assert.Equal(1, calls);
        Assert.True(session.Disposed);
        Assert.False(session.ContextRequested);
        Assert.False(session.Completed);
    }

    private sealed class RefusingSession : IReadOnlySession
    {
        internal bool Disposed, ContextRequested, Completed;
        public SportStatsDbContext Context
        {
            get { ContextRequested = true; throw new InvalidOperationException("synthetic-private-context"); }
        }
        public Task OpenAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("synthetic-private-open");
        public Task CompleteAsync(CancellationToken cancellationToken) { Completed = true; throw new InvalidOperationException(); }
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }
}
