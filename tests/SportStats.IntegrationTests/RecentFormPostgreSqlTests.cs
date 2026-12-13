using SportStats.Application.Football.Ingestion;
using Xunit;
using Xunit.Abstractions;

namespace SportStats.IntegrationTests;

/// <summary>
/// Priority 4 runtime verification (docs/recent-form-priority-4-runtime-verification-plan.md). Synthetic data only,
/// never committed; the operator runs these with Category=PostgreSQLLive (P4-4). They prove mechanics on PostgreSQL,
/// not that any source is trustworthy, and they do not enable the writer, the reader or public Recent Form.
/// </summary>
[Collection("Rollback-only PostgreSQL")]
[Trait("Category", "PostgreSQLLive")]
public sealed class RecentFormPostgreSqlTests(ITestOutputHelper output)
{
    private static async Task<RecentFormScenarioObservation> Run(Func<PostgreSqlTestDatabaseFixture, Task<RecentFormScenarioObservation>> scenario)
    {
        await using var fixture = await PostgreSqlTestDatabaseFixture.OpenAsync(
            Environment.GetEnvironmentVariable("SPORTSTATS_TEST_CONNECTION_STRING"));
        return await scenario(fixture);
    }

    private void Accept(RecentFormScenarioObservation observed, int minimumChecks)
    {
        output.WriteLine($"disposition={observed.Disposition} reason={observed.Reason} exception={observed.Exception} checks={observed.ChecksRun}");
        if (observed.Evidence is not null) output.WriteLine(observed.Evidence);
        Assert.Empty(observed.FailedChecks);
        Assert.True(observed.ChecksRun >= minimumChecks, $"Only {observed.ChecksRun} checks ran.");
        Assert.True(observed.TrackingEmpty);
        Assert.True(observed.AllFixtureRowsRolledBack);
    }

    [GuardedPostgreSqlFact]
    public async Task ConstraintsRejectMismatchedRowsAndPrivilegeAbsenceHolds()
    {
        var observed = await Run(f => f.RunRecentFormScenarioAsync(RecentFormScenario.Constraints));
        Assert.Equal(CombinedIngestionDisposition.Published, observed.Disposition);
        Assert.True(observed.ProbeReached);
        Accept(observed, 29);
    }

    [GuardedPostgreSqlFact]
    public async Task PublicationIsCompleteInItsTransactionAndInvisibleElsewhere()
    {
        var observed = await Run(f => f.RunRecentFormScenarioAsync(RecentFormScenario.Publication));
        Assert.Equal(CombinedIngestionDisposition.Published, observed.Disposition);
        Assert.True(observed.ProbeReached);
        Accept(observed, 10);
    }

    [GuardedPostgreSqlTheory]
    [InlineData(RecentFormFaultPoint.AfterStaging, false)]
    [InlineData(RecentFormFaultPoint.AfterFirstSave, false)]
    [InlineData(RecentFormFaultPoint.AfterInvalidationUpdate, false)]
    [InlineData(RecentFormFaultPoint.AfterPointerSave, false)]
    [InlineData(RecentFormFaultPoint.AfterStaging, true)]
    [InlineData(RecentFormFaultPoint.AfterFirstSave, true)]
    [InlineData(RecentFormFaultPoint.AfterInvalidationUpdate, true)]
    [InlineData(RecentFormFaultPoint.AfterPointerSave, true)]
    public async Task FaultAtEachStepLeavesNothingPartialAndRollsBack(RecentFormFaultPoint point, bool cancel)
    {
        var observed = await Run(f => f.RunRecentFormFaultScenarioAsync(point, cancel));
        Assert.Null(observed.Disposition);
        Assert.Equal(cancel ? nameof(OperationCanceledException) : "InjectedRecentFormFault", observed.Exception);
        Assert.False(observed.ProbeReached);
        Accept(observed, 4);
    }

    [GuardedPostgreSqlFact]
    public async Task SecondSessionBlocksOnTheScopeAndTimesOutWithinItsBoundedWait()
    {
        var observed = await Run(f => f.RunRecentFormScenarioAsync(RecentFormScenario.LockTimeout));
        Assert.Equal(CombinedIngestionDisposition.Published, observed.Disposition);
        Accept(observed, 5);
    }

    [GuardedPostgreSqlFact]
    public async Task SecondSessionContinuesAfterTheHolderRollsBackAndSeesNothingOfIt()
    {
        var observed = await Run(f => f.RunRecentFormScenarioAsync(RecentFormScenario.LockWaitThenContinue));
        Assert.Equal(CombinedIngestionDisposition.Published, observed.Disposition);
        Accept(observed, 5);
    }

    [GuardedPostgreSqlFact]
    public async Task CapturedBaselineBehindTheStoredGenerationIsRejectedAsStale()
    {
        var observed = await Run(f => f.RunRecentFormScenarioAsync(RecentFormScenario.StaleBaseline));
        Assert.Equal(CombinedIngestionDisposition.StaleGeneration, observed.Disposition);
        Assert.Equal("recapture_required", observed.Reason);
        Assert.False(observed.ProbeReached);
        Accept(observed, 2);
    }

    [GuardedPostgreSqlFact]
    public async Task IdenticalRetryReturnsTheStoredBatch()
    {
        var observed = await Run(f => f.RunRecentFormScenarioAsync(RecentFormScenario.AlreadyApplied));
        Assert.Equal(CombinedIngestionDisposition.AlreadyApplied, observed.Disposition);
        Assert.False(observed.ProbeReached);
        Accept(observed, 2);
    }

    [GuardedPostgreSqlFact]
    public async Task SameKeyWithDifferentCaptureIsRejected()
    {
        var observed = await Run(f => f.RunRecentFormScenarioAsync(RecentFormScenario.IdempotencyConflict));
        Assert.Equal(CombinedIngestionDisposition.Rejected, observed.Disposition);
        Assert.Equal("idempotency_conflict", observed.Reason);
        Assert.False(observed.ProbeReached);
        Accept(observed, 2);
    }

    [GuardedPostgreSqlFact]
    public async Task AuthenticatedAdverseEvidenceInvalidatesOnlyAndBlocksReading()
    {
        var observed = await Run(f => f.RunRecentFormScenarioAsync(RecentFormScenario.InvalidationOnly));
        Assert.Equal(CombinedIngestionDisposition.InvalidationOnly, observed.Disposition);
        Assert.True(observed.ProbeReached);
        Accept(observed, 9);
    }

    [GuardedPostgreSqlFact]
    public async Task ReaderMatchesTheOfflineCalculatorInOneStatement()
    {
        var observed = await Run(f => f.RunRecentFormScenarioAsync(RecentFormScenario.ReaderParity));
        Assert.Equal(CombinedIngestionDisposition.Published, observed.Disposition);
        Assert.True(observed.ProbeReached);
        Accept(observed, 15);
    }

    [GuardedPostgreSqlFact]
    public async Task ReaderRefusesIncompleteCheckpointsAndUncoveredStandings()
    {
        var observed = await Run(f => f.RunRecentFormScenarioAsync(RecentFormScenario.ReaderRejections));
        Assert.Equal(CombinedIngestionDisposition.Published, observed.Disposition);
        Assert.True(observed.ProbeReached);
        Accept(observed, 6);
    }
}

public sealed class GuardedPostgreSqlTheoryAttribute : TheoryAttribute
{
    public GuardedPostgreSqlTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("SPORTSTATS_RUN_POSTGRES_TESTS") != "1")
            Skip = "Live PostgreSQL writes require explicit approval and opt-in.";
    }
}

/// <summary>Offline: the P4 write allow-list admits exactly the writer's tables and its two column-level updates.</summary>
public sealed class RecentFormFixtureGuardTests
{
    [Theory]
    [InlineData("INSERT INTO football.season_ingestion_state (\"Id\") VALUES (@p0)")]
    [InlineData("INSERT INTO football.ingestion_batches (\"Id\") VALUES (@p0)")]
    [InlineData("INSERT INTO football.match_versions (\"Id\") VALUES (@p0)")]
    [InlineData("INSERT INTO football.coverage_checkpoints (\"Id\") VALUES (@p0)")]
    [InlineData("INSERT INTO football.checkpoint_matches (\"CheckpointId\") VALUES (@p0)")]
    [InlineData("INSERT INTO football.standing_snapshots (\"Id\") VALUES (@p0)")]
    [InlineData("INSERT INTO football.standing_rows (\"Id\") VALUES (@p0)")]
    [InlineData("UPDATE football.season_ingestion_state SET \"Generation\" = @p0 WHERE \"Id\" = @p1")]
    [InlineData("UPDATE football.coverage_checkpoints AS c SET \"InvalidatedAtUtc\" = @p0")]
    public void ApprovesTheWriterStatements(string sql) =>
        Assert.True(PostgreSqlTestDatabaseFixture.IsApprovedRecentFormWrite(sql));

    [Theory]
    [InlineData("UPDATE football.match_versions SET \"HomeGoals\" = 1")]
    [InlineData("UPDATE football.ingestion_batches SET \"Outcome\" = 1")]
    [InlineData("UPDATE football.checkpoint_matches SET \"MatchId\" = @p0")]
    [InlineData("UPDATE platform.competitions SET \"Code\" = 'PL'")]
    [InlineData("DELETE FROM football.coverage_checkpoints")]
    [InlineData("TRUNCATE football.match_versions")]
    [InlineData("INSERT INTO platform.\"__EFMigrationsHistory\" VALUES ('x', 'y')")]
    [InlineData("INSERT INTO football.match_versions_shadow (\"Id\") VALUES (@p0)")]
    [InlineData("ALTER TABLE football.match_versions DROP CONSTRAINT x")]
    [InlineData("WITH x AS (DELETE FROM football.match_versions RETURNING 1) SELECT 1")]
    public void RefusesEverythingElse(string sql) =>
        Assert.False(PostgreSqlTestDatabaseFixture.IsApprovedRecentFormWrite(sql));
}
