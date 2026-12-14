using System.Globalization;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.CombinedIngestion;
using SportStats.Infrastructure.Persistence.InitialImport;
using SportStats.Infrastructure.Persistence.Standings;
using Xunit;
using Xunit.Abstractions;

namespace SportStats.IntegrationTests;

/// <summary>
/// P5-3 live commit probe. COMMITS synthetic data to sportstats_commit_probe as sportstats_ingest; single-shot (R10).
/// Category PostgreSQLCommitProbe only: never PostgreSQLLive; excluded by the filter Category!=PostgreSQLCommitProbe, skipped without
/// SPORTSTATS_RUN_COMMIT_PROBE=1, and the fixture refuses every target except the probe database and role.
/// </summary>
[Collection("P5-3 commit probe")]
[Trait("Category", CommitProbeDatabase.Category)]
public sealed class CommitProbePostgreSqlTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    [CommitProbeFact]
    public async Task SingleShotChainClosesTheFourCommitGaps()
    {
        using var timeout = new CancellationTokenSource(Timeout);
        var run = await CommitProbeChain.RunAsync(Environment.GetEnvironmentVariable(CommitProbeDatabase.OptInVariable),
            Environment.GetEnvironmentVariable(CommitProbeDatabase.ConnectionVariable), timeout.Token);
        output.WriteLine(run.Evidence.ToString());
        output.WriteLine($"checks={run.ChecksRun} failed={run.Failures.Count}");
        Assert.Empty(run.Failures);
        Assert.Equal(ExpectedChecks, run.ChecksRun);
    }

    /// <summary>Every check of the chain; a skipped step would lower the count.</summary>
    internal const int ExpectedChecks = 28;
}

/// <summary>Offline guards for the P5-3 fixture. No database, no network.</summary>
public sealed class CommitProbeFixtureGuardTests
{
    private const string Valid = "Host=127.0.0.1;Port=55432;Database=sportstats_commit_probe;Username=sportstats_ingest;Password=fake-pw-for-guard-tests;Pooling=false;Enlist=false";

    private static string With(string key, string value)
    {
        var parts = Valid.Split(';').Where(p => !p.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)).ToList();
        if (value.Length > 0) parts.Add(key + "=" + value);
        return string.Join(';', parts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("true")]
    [InlineData("yes")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("11")]
    public void MissingOrInexactOptInIsRefused(string? value)
    {
        Assert.Throws<InvalidOperationException>(() => CommitProbeDatabase.ValidateOptIn(value));
        Assert.NotNull(CommitProbeDatabase.SkipReasonFor(value));
    }

    [Fact]
    public void ExactOptInIsAccepted()
    {
        CommitProbeDatabase.ValidateOptIn("1");
        Assert.Null(CommitProbeDatabase.SkipReasonFor("1"));
    }

    [Fact]
    public void TheProbeUsesItsOwnVariablesNotTheLiveSuites()
    {
        Assert.Equal("SPORTSTATS_RUN_COMMIT_PROBE", CommitProbeDatabase.OptInVariable);
        Assert.Equal("SPORTSTATS_PROBE_CONNECTION_STRING", CommitProbeDatabase.ConnectionVariable);
        Assert.NotEqual("SPORTSTATS_RUN_POSTGRES_TESTS", CommitProbeDatabase.OptInVariable);
        Assert.NotEqual("SPORTSTATS_TEST_CONNECTION_STRING", CommitProbeDatabase.ConnectionVariable);
    }

    [Theory]
    [InlineData("sportstats_test")]
    [InlineData("sportstats_ingest_trial")]
    [InlineData("postgres")]
    [InlineData("template1")]
    [InlineData("Sportstats_Commit_Probe")]
    [InlineData("SPORTSTATS_COMMIT_PROBE")]
    [InlineData("sportstats_commit_probe_x")]
    [InlineData("sportstats_commit_probe2")]
    [InlineData("")]
    public void EveryOtherDatabaseIsRefused(string database) =>
        AssertRefused(With("Database", database));

    [Theory]
    [InlineData("sportstats_app")]
    [InlineData("sportstats_test")]
    [InlineData("sportstats_trial_reader")]
    [InlineData("postgres")]
    [InlineData("SPORTSTATS_INGEST")]
    [InlineData("sportstats_ingest2")]
    [InlineData("")]
    public void EveryOtherUserIsRefused(string user) =>
        AssertRefused(With("Username", user));

    [Theory]
    [InlineData("Pooling", "")]
    [InlineData("Pooling", "true")]
    [InlineData("Enlist", "")]
    [InlineData("Enlist", "true")]
    public void PoolingOrEnlistNotExplicitlyOffIsRefused(string key, string value) =>
        AssertRefused(With(key, value));

    [Theory]
    [InlineData("Host", "")]
    [InlineData("Host", "127.0.0.1,127.0.0.2")]
    [InlineData("Options", "-c role=sportstats_test")]
    [InlineData("Search Path", "public")]
    public void HostListsStartupOptionsAndSearchPathAreRefused(string key, string value) =>
        AssertRefused(With(key, value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a connection string")]
    [InlineData("Host=127.0.0.1;Database=sportstats_commit_probe;Username=sportstats_ingest;Pooling=false;Enlist=false;Unknown Key=1")]
    public void MissingOrMalformedConfigurationIsRefused(string? value) =>
        AssertRefused(value);

    [Fact]
    public void ExactTargetIsAcceptedAndHardened()
    {
        var settings = CommitProbeDatabase.ValidateConfiguration(Valid);
        Assert.Equal("sportstats_commit_probe", settings.Database);
        Assert.Equal("sportstats_ingest", settings.Username);
        Assert.False(settings.Pooling);
        Assert.False(settings.Enlist);
        Assert.False(settings.IncludeErrorDetail);
        Assert.False(settings.LogParameters);
        Assert.False(settings.PersistSecurityInfo);
        Assert.Equal(CommitProbeDatabase.ApplicationName, settings.ApplicationName);
    }

    [Fact]
    public async Task OpenRefusesWithoutOptInBeforeAnyConnection()
    {
        // Valid target but no opt-in: refused before a connection object is even created.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CommitProbeDatabase.OpenAsync(null, Valid, CancellationToken.None));
        Assert.DoesNotContain("fake-pw-for-guard-tests", error.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CommitProbeDatabase.OpenAsync("1", With("Database", "sportstats_test"), CancellationToken.None));
    }

    private static void AssertRefused(string? value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => CommitProbeDatabase.ValidateConfiguration(value));
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("fake-pw-for-guard-tests", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Host=", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    public static TheoryData<string?, string?, string?, bool, bool, bool, bool, bool, bool, string?> WrongServerIdentities() => new()
    {
        { "sportstats_test", "sportstats_ingest", "sportstats_ingest", false, false, false, false, false, false, CommitProbeDatabase.Marker },
        { "sportstats_ingest_trial", "sportstats_ingest", "sportstats_ingest", false, false, false, false, false, false, CommitProbeDatabase.Marker },
        { "sportstats_commit_probe", "sportstats_app", "sportstats_app", false, false, false, false, false, false, CommitProbeDatabase.Marker },
        { "sportstats_commit_probe", "sportstats_test", "sportstats_ingest", false, false, false, false, false, false, CommitProbeDatabase.Marker },
        { "sportstats_commit_probe", "sportstats_ingest", "sportstats_test", false, false, false, false, false, false, CommitProbeDatabase.Marker },
        { "sportstats_commit_probe", "sportstats_ingest", "sportstats_ingest", true, false, false, false, false, false, CommitProbeDatabase.Marker },
        { "sportstats_commit_probe", "sportstats_ingest", "sportstats_ingest", false, true, false, false, false, false, CommitProbeDatabase.Marker },
        { "sportstats_commit_probe", "sportstats_ingest", "sportstats_ingest", false, false, true, false, false, false, CommitProbeDatabase.Marker },
        { "sportstats_commit_probe", "sportstats_ingest", "sportstats_ingest", false, false, false, true, false, false, CommitProbeDatabase.Marker },
        { "sportstats_commit_probe", "sportstats_ingest", "sportstats_ingest", false, false, false, false, true, false, CommitProbeDatabase.Marker },
        { "sportstats_commit_probe", "sportstats_ingest", "sportstats_ingest", false, false, false, false, false, true, CommitProbeDatabase.Marker },
        { "sportstats_commit_probe", "sportstats_ingest", "sportstats_ingest", false, false, false, false, false, false, null },
        { "sportstats_commit_probe", "sportstats_ingest", "sportstats_ingest", false, false, false, false, false, false, "sportstats-p5-disposable:sportstats_ingest_trial" },
        { null, null, null, false, false, false, false, false, false, null },
    };

    [Theory]
    [MemberData(nameof(WrongServerIdentities))]
    public void WrongServerIdentityIsRefused(string? database, string? currentUser, string? sessionUser, bool superuser, bool createDb,
        bool createRole, bool bypassRls, bool replication, bool member, string? marker) =>
        Assert.Throws<InvalidOperationException>(() => CommitProbeDatabase.VerifyServerIdentity(database, currentUser, sessionUser,
            superuser, createDb, createRole, bypassRls, replication, member, marker));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sportstats_test")]
    [InlineData("sportstats_ingest")]
    [InlineData("NONE")]
    public void AnyRoleSettingOtherThanNoneIsRefused(string? roleSetting) =>
        Assert.Throws<InvalidOperationException>(() => CommitProbeDatabase.VerifyServerIdentity("sportstats_commit_probe",
            "sportstats_ingest", "sportstats_ingest", false, false, false, false, false, false, CommitProbeDatabase.Marker, roleSetting));

    [Fact]
    public void ExactServerIdentityIsAccepted() =>
        CommitProbeDatabase.VerifyServerIdentity("sportstats_commit_probe", "sportstats_ingest", "sportstats_ingest",
            false, false, false, false, false, false, CommitProbeDatabase.Marker);

    [Theory]
    [InlineData("INSERT INTO platform.competitions (\"Id\") VALUES (@p0)")]
    [InlineData("INSERT INTO football.match_external_ids (\"Id\") VALUES (@p0);")]
    [InlineData("INSERT INTO \"football\".\"season_ingestion_state\" (\"Id\") VALUES (@p0)")]
    [InlineData("UPDATE football.season_ingestion_state SET \"Generation\" = @p0 WHERE \"Id\" = @p1")]
    [InlineData("UPDATE football.coverage_checkpoints AS c SET \"InvalidatedAtUtc\" = @p0")]
    public void ApprovedProbeWritesAreAllowed(string sql) => Assert.True(CommitProbeDatabase.IsApprovedProbeWrite(sql));

    [Theory]
    [InlineData("DELETE FROM football.ingestion_batches")]
    [InlineData("TRUNCATE football.match_versions")]
    [InlineData("INSERT INTO platform.sports (\"Id\") VALUES (@p0)")]
    [InlineData("INSERT INTO platform.\"__EFMigrationsHistory\" VALUES ('x', 'y')")]
    [InlineData("UPDATE football.match_versions SET \"HomeGoals\" = 1")]
    [InlineData("UPDATE platform.competitions SET \"Code\" = 'PL'")]
    [InlineData("INSERT INTO football.ingestion_batches (\"Id\") VALUES (@p0); DELETE FROM football.ingestion_batches")]
    [InlineData("INSERT INTO football.match_versions_shadow (\"Id\") VALUES (@p0)")]
    [InlineData("WITH x AS (DELETE FROM football.match_versions RETURNING 1) SELECT 1")]
    [InlineData("SET ROLE sportstats_test")]
    [InlineData("ALTER TABLE football.match_versions DROP CONSTRAINT x")]
    public void EveryOtherWriteIsRefused(string sql) => Assert.False(CommitProbeDatabase.IsApprovedProbeWrite(sql));

    [Theory]
    [InlineData("SELECT 1", true)]
    [InlineData("SELECT\n f.\"Id\" FROM football.season_ingestion_state AS f", true)]
    [InlineData("WITH x AS (DELETE FROM football.match_versions RETURNING 1) SELECT 1", false)]
    [InlineData("SELECT 1; DELETE FROM football.ingestion_batches", false)]
    [InlineData("SELECTx", false)]
    [InlineData("INSERT INTO platform.competitions (\"Id\") VALUES (@p0)", false)]
    public void LookupsAdmitOnlyPlainSelect(string sql, bool expected) => Assert.Equal(expected, CommitProbeDatabase.IsSelect(sql));

    [Fact]
    public void ProbeCategoryIsSeparateFromTheLiveAndOfflineSuites()
    {
        Assert.Equal("PostgreSQLCommitProbe", CommitProbeDatabase.Category);
        var data = typeof(CommitProbePostgreSqlTests).GetCustomAttributesData()
            .Where(a => a.AttributeType == typeof(TraitAttribute))
            .Select(a => ((string)a.ConstructorArguments[0].Value!, (string)a.ConstructorArguments[1].Value!)).ToArray();
        Assert.Equal([("Category", "PostgreSQLCommitProbe")], data);
        var collection = typeof(CommitProbePostgreSqlTests).GetCustomAttributesData().Single(a => a.AttributeType == typeof(CollectionAttribute));
        Assert.Equal("P5-3 commit probe", collection.ConstructorArguments[0].Value);
        var method = typeof(CommitProbePostgreSqlTests).GetMethod(nameof(CommitProbePostgreSqlTests.SingleShotChainClosesTheFourCommitGaps))!;
        Assert.NotNull(method.GetCustomAttribute<CommitProbeFactAttribute>());
        Assert.Null(method.GetCustomAttribute<GuardedPostgreSqlFactAttribute>());
    }
}

/// <summary>Offline: the public gates the probe must not open stay closed, and the probe's offline mechanics hold.</summary>
/// Runs in its own non-parallel collection: these tests run the full 380-match operation several times, and that CPU load
/// overlapping the parallel WebApplicationFactory startup-failure tests made a timing race there more likely.
[Collection("P5-3 commit probe offline")]
public sealed class CommitProbeOfflineTests
{
    private static RecentFormSyntheticScope Scope() => new(new Sport("football", "Football"));

    [Fact]
    public async Task PublicGatesStillThrow()
    {
        Assert.False(EfCombinedIngestionWriter.ApplySafetyVerified);
        Assert.False(EfRecentFormReader.ReadSafetyVerified);
        Assert.False(EfInitialImportStore.ApplySafetyVerified);
        var scope = Scope();
        await using var context = new SportStatsDbContext(new DbContextOptionsBuilder<SportStatsDbContext>()
            .UseNpgsql("Host=invalid.invalid;Database=none;Username=none").Options);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EfCombinedIngestionWriter(context).ApplyAsync(CommitProbeChain.Publication(scope).Request));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EfRecentFormReader(context).ReadAsync(new StandingsPageRequest(scope.Season.Id, 1, 20)));
        // The public InitialImport apply refuses before it reads its argument or touches the target.
        await Assert.ThrowsAsync<InvalidOperationException>(() => new EfInitialImportStore(context).ApplyAsync(null!));
    }

    [Fact]
    public async Task ExpectedFingerprintEqualsTheOperationsStoredFingerprint()
    {
        var scope = Scope();
        var (request, evidence) = CommitProbeChain.Publication(scope);
        var capture = new PostgreSqlTestDatabaseFixture.StageCaptureSession(scope);
        var result = await CombinedIngestionOperation.ExecuteAsync(capture, request, evidence);
        Assert.Equal(CombinedIngestionDisposition.Published, result.Disposition);
        Assert.Equal(capture.Stage!.Batch.RequestFingerprint, CommitProbeLookup.ExpectedFingerprint(request, evidence));
        Assert.NotEqual(CommitProbeLookup.ExpectedFingerprint(request, evidence),
            CommitProbeLookup.ExpectedFingerprint(CommitProbeChain.Stale(scope).Request, evidence));
    }

    [Fact]
    public async Task SecondGenerationWithUnchangedFieldsPublishesAndSupersedesTheFirst()
    {
        var scope = Scope();
        var (session, first) = await SecondGenerationAsync(scope);
        var (request, evidence) = CommitProbeChain.SecondPublication(scope);
        var result = await CombinedIngestionOperation.ExecuteAsync(session, request, evidence);
        Assert.Equal(CombinedIngestionDisposition.Published, result.Disposition);
        Assert.Equal(2, result.Generation);
        Assert.Equal(380, session.Stage!.Versions.Count);
        Assert.All(session.Stage.Versions, v => Assert.NotNull(v.PredecessorId));
        Assert.Equal(first.Checkpoint!.Id, session.Stage.Checkpoint!.ManifestBaselineId);
        Assert.Equal("superseded_by_reconciled_capture", session.Finalization!.Reason);
        Assert.Equal(first.Checkpoint.Id, session.Finalization.ManifestBaselineId);
        Assert.Equal(CommitProbeLookup.ExpectedFingerprint(request, evidence), session.Stage.Batch.RequestFingerprint);
    }

    [Fact]
    public async Task StaleBaselineAfterTheFirstPublicationIsRejectedWithoutStaging()
    {
        var scope = Scope();
        var (session, _) = await SecondGenerationAsync(scope);
        var (request, evidence) = CommitProbeChain.Stale(scope);
        var result = await CombinedIngestionOperation.ExecuteAsync(session, request, evidence);
        Assert.Equal(CombinedIngestionDisposition.StaleGeneration, result.Disposition);
        Assert.Equal("recapture_required", result.Reason);
        Assert.Null(session.Stage);
        Assert.Equal(0, session.Commits);
    }

    [Fact]
    public async Task LostResponseSeamCommitsOnceAndTheCallerSeesCommitUnknown()
    {
        var scope = Scope();
        var (inner, _) = await SecondGenerationAsync(scope);
        var seam = new LostCommitResponseSession(inner);
        var (request, evidence) = CommitProbeChain.SecondPublication(scope);
        var result = await CombinedIngestionOperation.ExecuteAsync(seam, request, evidence);
        Assert.Equal(CombinedIngestionDisposition.CommitUnknown, result.Disposition);
        Assert.Equal("authoritative_batch_lookup_required", result.Reason);
        Assert.Null(result.Generation);
        Assert.Equal(1, seam.CommitCalls);
        Assert.True(seam.RealCommitReturned);
        Assert.Equal(1, inner.Commits);
        Assert.Equal(CommitProbeLookup.ExpectedFingerprint(request, evidence), seam.StagedFingerprint);
    }

    [Fact]
    public async Task LostResponseSeamWithAFailingRollbackStillReportsCommitUnknown()
    {
        var scope = Scope();
        var (inner, _) = await SecondGenerationAsync(scope);
        inner.FailRollbackAfterCommit = true;
        var seam = new LostCommitResponseSession(inner);
        var (request, evidence) = CommitProbeChain.SecondPublication(scope);
        var result = await CombinedIngestionOperation.ExecuteAsync(seam, request, evidence);
        Assert.Equal(CombinedIngestionDisposition.CommitUnknown, result.Disposition);
        Assert.Equal("authoritative_batch_lookup_required", result.Reason);
        Assert.True(seam.RollbackAfterCommitFailed);
        Assert.Equal(1, inner.Commits);
    }

    [Fact]
    public void LookupClassificationHasExactlyOneOutcome()
    {
        var state = Guid.NewGuid();
        var batch = Guid.NewGuid();
        var fingerprint = new string('a', 64);
        CommitProbeBatchRow Row(Guid id, string key = "k", string? fp = null) =>
            new(id, state, key, fp ?? fingerprint, 1, 2, IngestionBatchOutcome.Published);
        Assert.Equal(CommitProbeLookupOutcome.NotCommitted, CommitProbeLookup.Classify([], state, batch, "k", fingerprint));
        Assert.Equal(CommitProbeLookupOutcome.Committed, CommitProbeLookup.Classify([Row(batch)], state, batch, "k", fingerprint));
        Assert.Equal(CommitProbeLookupOutcome.Conflict, CommitProbeLookup.Classify([Row(batch, fp: new string('b', 64))], state, batch, "k", fingerprint));
        Assert.Equal(CommitProbeLookupOutcome.Conflict, CommitProbeLookup.Classify([Row(Guid.NewGuid())], state, batch, "k", fingerprint));
        Assert.Equal(CommitProbeLookupOutcome.Conflict, CommitProbeLookup.Classify([Row(batch, key: "other")], state, batch, "k", fingerprint));
        Assert.Equal(CommitProbeLookupOutcome.Conflict, CommitProbeLookup.Classify([Row(batch), Row(Guid.NewGuid())], state, batch, "k", fingerprint));
        Assert.Equal(CommitProbeLookupOutcome.Conflict, CommitProbeLookup.Classify(
            [new CommitProbeBatchRow(batch, Guid.NewGuid(), "k", fingerprint, 1, 2, IngestionBatchOutcome.Published)], state, batch, "k", fingerprint));
    }

    [Fact]
    public void ChainKeysAndBatchesAreDistinct()
    {
        string[] keys = [CommitProbeChain.PublicationKey, CommitProbeChain.StaleKey, CommitProbeChain.LostResponseKey, CommitProbeChain.NeverSentKey];
        int[] batches = [CommitProbeChain.PublicationBatch, CommitProbeChain.StaleBatch, CommitProbeChain.LostResponseBatch, CommitProbeChain.NeverSentBatch];
        Assert.Equal(4, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(4, batches.Distinct().Count());
    }

    /// <summary>The state after a committed generation-1 publication, as the database would present it.</summary>
    private static async Task<(SecondGenerationSession Session, CombinedIngestionStage First)> SecondGenerationAsync(RecentFormSyntheticScope scope)
    {
        var prior = await PostgreSqlTestDatabaseFixture.CapturePriorPublicationAsync(scope, CancellationToken.None);
        var checkpoint = prior.Stage.Checkpoint!;
        var state = new FootballSeasonIngestionState(scope.StateId, scope.Season, RecentFormSyntheticScope.IngestionScope, 1,
            checkpoint.Id, checkpoint.Id);
        return (new SecondGenerationSession(scope, state, prior.Stage), prior.Stage);
    }

    /// <summary>In-memory session after generation 1: predecessors, manifest members and the current checkpoint.</summary>
    private sealed class SecondGenerationSession(RecentFormSyntheticScope scope, FootballSeasonIngestionState state,
        CombinedIngestionStage first) : ICombinedIngestionSession
    {
        public CombinedIngestionStage? Stage { get; private set; }
        public CombinedIngestionFinalization? Finalization { get; private set; }
        public int Commits { get; private set; }
        public bool FailRollbackAfterCommit { get; set; }
        public Task BeginAsync(CancellationToken token) => Task.CompletedTask;
        public Task<FootballSeasonIngestionState?> LockStateAsync(Guid stateId, CancellationToken token) =>
            Task.FromResult<FootballSeasonIngestionState?>(stateId == scope.StateId ? state : null);
        public Task<FootballIngestionBatch?> FindBatchAsync(Guid stateId, string idempotencyKey, CancellationToken token) =>
            Task.FromResult<FootballIngestionBatch?>(idempotencyKey == first.Batch.IdempotencyKey ? first.Batch : null);
        public Task<CombinedIngestionReadSet> RereadIdentityAsync(FootballSeasonIngestionState s, SourcePreservingMatches matches,
            CancellationToken token)
        {
            var previous = first.Versions.ToDictionary(v => v.MatchId);
            return Task.FromResult(new CombinedIngestionReadSet(scope.Season,
                scope.Participants.Select((p, i) => new CombinedParticipantMapping((i + 1).ToString(CultureInfo.InvariantCulture), p)).ToArray(),
                scope.Fixtures.Select((f, i) => new CombinedMatchMapping(f.ProviderMatchId, scope.Matches[i], previous[f.MatchId].Id,
                    previous[f.MatchId])).ToArray(),
                first.Membership, first.Checkpoint));
        }
        public Task StageAsync(CombinedIngestionStage stage, CancellationToken token) { Stage = stage; return Task.CompletedTask; }
        public Task SaveAsync(CancellationToken token) => Task.CompletedTask;
        public Task FinalizeAsync(FootballSeasonIngestionState s, CombinedIngestionFinalization finalization, CancellationToken token)
        {
            Finalization = finalization;
            return Task.CompletedTask;
        }
        public Task CommitAsync(CancellationToken token) { Commits++; return Task.CompletedTask; }
        public Task RollbackAsync(CancellationToken token) => FailRollbackAfterCommit && Commits > 0
            ? throw new InvalidOperationException("The transaction has already completed.")
            : Task.CompletedTask;
        public void ClearTracking() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
