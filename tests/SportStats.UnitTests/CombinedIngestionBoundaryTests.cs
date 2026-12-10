using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SportStats.Application.Football.Standings;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.CombinedIngestion;
using Xunit;

namespace SportStats.UnitTests;

public sealed class CombinedIngestionBoundaryTests
{
    [Fact]
    public async Task PublicWriterRejectsBeforeConnectionOrTrackingRegardlessOfValidInput()
    {
        var guard = new RejectConnection();
        using var context = new SportStatsDbContext(new DbContextOptionsBuilder<SportStatsDbContext>()
            .UseNpgsql("Host=offline.invalid;Database=synthetic;Username=synthetic").AddInterceptors(guard).Options);
        var fixture = new CombinedIngestionTestFixture();
        var writer = new EfCombinedIngestionWriter(context);
        var request = new SportStats.Application.Football.Ingestion.CombinedIngestionRequest(Guid.NewGuid(), Guid.NewGuid(),
            "synthetic-key", 0, fixture.MatchJson, fixture.Capture, fixture.StandingsJson, fixture.Capture);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => writer.ApplyAsync(request));
        Assert.Contains("disabled", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(EfCombinedIngestionWriter.ApplySafetyVerified);
        Assert.Equal(0, guard.Attempts);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Null(context.Database.CurrentTransaction);
        var row = new StandingRowResponse(1, new(Guid.NewGuid(), "Synthetic"));
        Assert.Equal("unavailable", row.RecentForm.Availability);
        Assert.Equal("match_coverage_unverified", row.RecentForm.Reason);
        Assert.Null(row.RecentForm.Results);
    }

    private sealed class RejectConnection : DbConnectionInterceptor
    {
        internal int Attempts { get; private set; }
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        {
            Attempts++;
            throw new InvalidOperationException("Offline test forbids connections.");
        }
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Attempts++;
            throw new InvalidOperationException("Offline test forbids connections.");
        }
    }
}
