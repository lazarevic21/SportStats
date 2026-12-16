using System.Data;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SportStats.Application.Football.Coverage;
using SportStats.Application.Football.IdentityResolution;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.InitialImport;
using SportStats.ControlledIngestion;
using SportStats.Domain.Football;
using SportStats.Infrastructure;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.CombinedIngestion;
using SportStats.Infrastructure.Persistence.InitialImport;
using Xunit;

namespace SportStats.UnitTests.ControlledIngestion;

/// <summary>K2: the public constructor keeps its sportstats_test/sportstats_app pin; the internal overload accepts only
/// sportstats_ingest_trial + sportstats_ingest. Every refusal happens before any connection is opened.</summary>
public sealed class InitialImportStoreTargetTests
{
    private const string Password = SyntheticCaptures.FakePassword;

    private static IdentityResolutionBatch Batch(string providerStatus = "TIMED", FootballMatchStatus status = FootballMatchStatus.Scheduled,
        int? home = null, int? away = null)
    {
        var competition = new NormalizedCompetition(new("football-data.org", "competition:PL", "2021"), "PL", "Premier League");
        var season = new NormalizedSeason(new("football-data.org", "competition:PL/season:2026", "2502"), 2026,
            "2026/27", new(2026, 8, 21), new(2027, 5, 30));
        var homeTeam = new NormalizedTeam(new("football-data.org", "competition:PL", "57"), "Home", null, null);
        var awayTeam = new NormalizedTeam(new("football-data.org", "competition:PL", "65"), "Away", null, null);
        NormalizedScoreField Score(int? value) => value is null ? new(ScoreFieldPresence.Null, null) : new(ScoreFieldPresence.Value, value);
        var match = new NormalizedMatch(new("football-data.org", "competition:PL/season:2026", "560542"), season,
            homeTeam.Identity, awayTeam.Identity, new(2026, 8, 21, 19, 0, 0, DateTimeKind.Utc), status, providerStatus, 1, Score(home), Score(away));
        return new InitialImportBundle(competition, season, [homeTeam, awayTeam], [match]).ToBatch(Guid.NewGuid());
    }

    private static (NpgsqlConnection Connection, SportStatsDbContext Context) Context(string database, string user,
        string extra = "Pooling=false;Enlist=false")
    {
        var connection = new NpgsqlConnection($"Host=127.0.0.1;Port=1;Database={database};Username={user};Password={Password};{extra}");
        return (connection, new SportStatsDbContext(new DbContextOptionsBuilder<SportStatsDbContext>().UseNpgsql(connection).Options));
    }

    [Theory]
    [InlineData("sportstats_test", "sportstats_app")]
    [InlineData("sportstats_commit_probe", "sportstats_ingest")]
    [InlineData("sportstats_ingest_trial", "sportstats_app")]
    [InlineData("sportstats_ingest_trial", "sportstats_trial_reader")]
    [InlineData("sportstats_test", "sportstats_ingest")]
    [InlineData("sportstats_dev", "sportstats_ingest")]
    public async Task InternalOverloadRefusesEveryOtherTargetBeforeConnecting(string database, string user)
    {
        var (connection, context) = Context(database, user);
        await using (context)
        {
            var store = new EfInitialImportStore(context, InitialImportTarget.TrialIngest);
            var preview = await Assert.ThrowsAsync<InvalidOperationException>(() => store.PreviewAsync(Batch()));
            var sport = await Assert.ThrowsAsync<InvalidOperationException>(() => store.ResolveFootballSportIdAsync());
            var apply = await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplyForSafetyVerificationAsync(Batch()));
            Assert.All(new[] { preview, sport, apply }, e => Assert.DoesNotContain(Password, e.ToString()));
            Assert.Equal(ConnectionState.Closed, connection.State);
        }
    }

    [Theory]
    [InlineData("Pooling=true;Enlist=false")]
    [InlineData("Pooling=false;Enlist=true")]
    public async Task InternalOverloadRefusesPoolingOrEnlistOnTheAllowlistedPair(string extra)
    {
        var (connection, context) = Context("sportstats_ingest_trial", "sportstats_ingest", extra);
        await using (context)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EfInitialImportStore(context, InitialImportTarget.TrialIngest).PreviewAsync(Batch()));
            Assert.Equal(ConnectionState.Closed, connection.State);
        }
    }

    [Fact]
    public void InternalOverloadRefusesAnyUndefinedTarget()
    {
        var (_, context) = Context("sportstats_ingest_trial", "sportstats_ingest");
        using (context)
        {
            Assert.Throws<InvalidOperationException>(() => new EfInitialImportStore(context, (InitialImportTarget)2));
            Assert.Throws<InvalidOperationException>(() => new EfInitialImportStore(context, (InitialImportTarget)0));
        }
        Assert.False(InitialImportTargets.IsAllowlisted((InitialImportTarget)2));
        Assert.Equal(("sportstats_ingest_trial", "sportstats_ingest"), InitialImportTargets.Pair(InitialImportTarget.TrialIngest));
    }

    [Theory]
    [InlineData("sportstats_ingest_trial", "sportstats_ingest")]
    [InlineData("sportstats_commit_probe", "sportstats_ingest")]
    public async Task PublicConstructorStillRefusesBothP5TargetsBeforeConnecting(string database, string user)
    {
        var (connection, context) = Context(database, user);
        await using (context)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new EfInitialImportStore(context).PreviewAsync(Batch()));
            Assert.Contains("sportstats_test", error.Message);
            Assert.Equal(ConnectionState.Closed, connection.State);
        }
    }

    [Fact]
    public async Task ApplyStillThrowsOnEveryConstructor()
    {
        Assert.False(EfInitialImportStore.ApplySafetyVerified);
        var (connection, context) = Context("sportstats_ingest_trial", "sportstats_ingest");
        await using (context)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EfInitialImportStore(context, InitialImportTarget.TrialIngest).ApplyAsync(Batch()));
            Assert.Contains("disabled", error.Message);
            error = await Assert.ThrowsAsync<InvalidOperationException>(() => new EfInitialImportStore(context).ApplyAsync(Batch()));
            Assert.Contains("disabled", error.Message);
            Assert.Equal(ConnectionState.Closed, connection.State);
        }
    }

    // I1 in the store: a valid batch passes validation and reaches the target check (which refuses here, before
    // connecting); an invalid one returns a failure result without reaching it.
    [Theory]
    [InlineData("SCHEDULED", FootballMatchStatus.Scheduled)]
    [InlineData("TIMED", FootballMatchStatus.Scheduled)]
    [InlineData("POSTPONED", FootballMatchStatus.Postponed)]
    public async Task StoreAcceptsNonFinishedStatusesWithNullScores(string providerStatus, FootballMatchStatus status)
    {
        var (connection, context) = Context("sportstats_test", "sportstats_dev_user");
        await using (context)
        {
            var publicStore = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EfInitialImportStore(context).PreviewAsync(Batch(providerStatus, status)));
            Assert.Equal(PublicTargetRefusal, publicStore.Message);
            var internalStore = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EfInitialImportStore(context, InitialImportTarget.TrialIngest).PreviewAsync(Batch(providerStatus, status)));
            Assert.Equal("Importer requires the explicit nonpooled allowlisted target configuration.", internalStore.Message);
            Assert.Equal(ConnectionState.Closed, connection.State);
        }
    }

    private const string PublicTargetRefusal = "Importer requires explicit nonpooled sportstats_test application-role configuration.";

    [Fact]
    public async Task StoreAcceptsFinishedWithBothScores()
    {
        var (_, context) = Context("sportstats_test", "sportstats_dev_user");
        await using (context)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EfInitialImportStore(context).PreviewAsync(Batch("FINISHED", FootballMatchStatus.Finished, 0, 2)));
            Assert.Equal(PublicTargetRefusal, error.Message);
        }
    }

    [Theory]
    [InlineData("SCHEDULED", FootballMatchStatus.Scheduled, 1, 0)]
    [InlineData("POSTPONED", FootballMatchStatus.Postponed, 0, 0)]
    [InlineData("POSTPONED", FootballMatchStatus.Scheduled, null, null)]
    [InlineData("SCHEDULED", FootballMatchStatus.Postponed, null, null)]
    [InlineData("SUSPENDED", FootballMatchStatus.Suspended, null, null)]
    [InlineData("CANCELLED", FootballMatchStatus.Cancelled, null, null)]
    [InlineData("IN_PLAY", FootballMatchStatus.Live, null, null)]
    [InlineData("FINISHED", FootballMatchStatus.Finished, null, null)]
    [InlineData("FINISHED", FootballMatchStatus.Finished, 1, null)]
    [InlineData("FINISHED", FootballMatchStatus.Scheduled, 1, 0)]
    [InlineData("SCHEDULED", FootballMatchStatus.Scheduled, 1, null)]
    [InlineData("SCHEDULED", FootballMatchStatus.Scheduled, null, 0)]
    [InlineData("TIMED", FootballMatchStatus.Scheduled, 0, 0)]
    [InlineData("POSTPONED", FootballMatchStatus.Postponed, null, 1)]
    [InlineData("AWARDED", FootballMatchStatus.Unknown, null, null)]
    public async Task StoreRejectsOtherStatusScoreCombinationsWithoutConnecting(string providerStatus, FootballMatchStatus status, int? home, int? away)
    {
        var (connection, context) = Context("sportstats_test", "sportstats_app");
        await using (context)
        {
            var result = await new EfInitialImportStore(context).PreviewAsync(Batch(providerStatus, status, home, away));
            var conflict = Assert.Single(result.Conflicts);
            Assert.Equal((IdentityResolutionFailureCode.InvalidInput, "Matches[0]", "Unsupported status, score, kickoff or matchday."),
                (conflict.Code, conflict.Field, conflict.Detail));
            Assert.Equal(ConnectionState.Closed, connection.State);
        }
    }
}

/// <summary>The trial marker is verified on the same context before the sport lookup, the bootstrap preview, C1, C2 and C3.
/// The verifier here refuses, so no test opens a connection; the connection string names a closed loopback port.</summary>
public sealed class TrialDatabaseOrderTests
{
    private const string Connection = "Host=127.0.0.1;Port=1;Database=sportstats_ingest_trial;Username=sportstats_ingest;Password="
        + SyntheticCaptures.FakePassword + ";Pooling=false;Enlist=false;Timeout=1";

    [Theory]
    [InlineData("verify")]
    [InlineData("read-scope")]
    [InlineData("resolve-sport")]
    [InlineData("preview-bootstrap")]
    [InlineData("find-batch")]
    [InlineData("apply-bootstrap")]
    [InlineData("insert-state")]
    [InlineData("execute")]
    public async Task EveryActionVerifiesTheTargetFirst(string action)
    {
        var verified = 0;
        ITrialDatabase database = new EfTrialDatabase(Connection, (context, _) =>
        {
            verified++;
            Assert.Equal(ConnectionState.Closed, context.Database.GetDbConnection().State);
            return Task.FromException(new TargetRefusedException(TargetConfiguration.IdentityRefused));
        });
        // An empty batch is invalid, so reaching the store first would give a different outcome than the refusal.
        var batch = new IdentityResolutionBatch([], [], [], []);
        var now = SyntheticCaptures.Start;
        Task Act() => action switch
        {
            "verify" => database.VerifyTargetAsync(CancellationToken.None),
            "read-scope" => database.ReadScopeAsync(CancellationToken.None),
            "resolve-sport" => database.ResolveFootballSportIdAsync(CancellationToken.None),
            "preview-bootstrap" => database.PreviewBootstrapAsync(batch, CancellationToken.None),
            "find-batch" => database.FindBatchReadOnlyAsync(Guid.NewGuid(), "k", CancellationToken.None),
            "apply-bootstrap" => database.ApplyBootstrapAsync(batch, CancellationToken.None),
            "insert-state" => database.InsertStateAsync(Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None),
            _ => database.ExecuteAsync(new(Guid.NewGuid(), Guid.NewGuid(), "k", 0, "{}", new(now, now), "{}", new(now, now)), null!, CancellationToken.None)
        };
        await Assert.ThrowsAsync<TargetRefusedException>(Act);
        Assert.Equal(1, verified);
    }

    private static readonly CombinedIngestionResult Published = new(CombinedIngestionDisposition.Published, Guid.NewGuid(), "k", 1);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACloseFailureAfterAResultKeepsTheResult(bool fails)
    {
        var run = await EfTrialDatabase.RunThenCloseAsync(() => Task.FromResult(Published),
            () => fails ? ValueTask.FromException(new InvalidOperationException("close")) : ValueTask.CompletedTask);
        Assert.Equal(new CombinedRun(Published, fails), run);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailureBeforeTheResultIsKeptAndTheConnectionIsStillClosed(bool closeFails)
    {
        var closed = 0;
        var error = await Assert.ThrowsAsync<TimeoutException>(() => EfTrialDatabase.RunThenCloseAsync(
            () => Task.FromException<CombinedIngestionResult>(new TimeoutException("first")),
            () => { closed++; return closeFails ? ValueTask.FromException(new InvalidOperationException("close")) : ValueTask.CompletedTask; }));
        Assert.Equal("first", error.Message);
        Assert.Equal(1, closed);
    }
}

/// <summary>Reader SQL against the reader's grants: the external-id tables, season_teams, season_ingestion_state,
/// ingestion_batches and catalog views only. Never teams or matches.</summary>
public sealed class ReaderQueryTests
{
    private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    internal static string[] Relations(string sql) => Regex.Matches(sql, "\\b(?:FROM|JOIN)\\s+([\\w.\"]+)", RegexOptions.IgnoreCase)
        .Select(x => x.Groups[1].Value.Replace("\"", "")).ToArray();

    [Fact]
    public void TheScopeSeasonQueryTouchesOnlyTablesTheIngestLoginMaySelect()
    {
        using var context = new SportStatsDbContext(new DbContextOptionsBuilder<SportStatsDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=x;Username=x").Options);
        var sql = EfTrialDatabase.SeasonQuery(context, Guid.NewGuid(), Guid.NewGuid()).ToQueryString();
        Assert.Equal(["football.season_teams", "platform.competitions", "platform.seasons", "platform.sports"],
            Relations(sql).Distinct().Order(StringComparer.Ordinal));
        // The whole statement: the order of the columns is the order of the record, and C3 depends on both filters.
        Assert.Equal("SELECT s.\"StartDate\", s.\"EndDate\", c.\"Code\", s0.\"Code\", ( SELECT count(*)::int FROM football.season_teams AS s1 "
            + "WHERE s1.\"SeasonId\" = s.\"Id\") FROM platform.seasons AS s INNER JOIN platform.competitions AS c ON s.\"CompetitionId\" = c.\"Id\" "
            + "INNER JOIN platform.sports AS s0 ON c.\"SportId\" = s0.\"Id\" WHERE s.\"Id\" = @seasonId AND s.\"CompetitionId\" = @competitionId",
            Regex.Replace(sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..], "\\s+", " ").Trim());
    }

    [Fact]
    public void EveryReaderQueryTouchesOnlyGrantedTables()
    {
        using var context = new SportStatsDbContext(new DbContextOptionsBuilder<SportStatsDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=x;Username=x").Options);
        var queries = new ReaderQueries(context);
        var methods = typeof(ReaderQueries).GetMethods(Declared);
        Assert.All(methods, x => Assert.True(typeof(IQueryable).IsAssignableFrom(x.ReturnType), x.Name));
        var touched = methods.SelectMany(method => Relations(((IQueryable)method.Invoke(queries, method.GetParameters()
            .Select(x => x.ParameterType == typeof(Guid) ? (object)Guid.NewGuid() : "k").ToArray())!).ToQueryString())).ToArray();
        Assert.Equal(new[]
        {
            "football.checkpoint_matches", "football.coverage_checkpoints",
            "football.ingestion_batches", "football.match_external_ids", "football.match_versions", "football.season_ingestion_state",
            "football.season_ingestion_state", "football.season_teams",
            "football.team_external_ids", "platform.competition_external_ids", "platform.season_external_ids"
        }, touched.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "pg_catalog.pg_auth_members", "pg_catalog.pg_database", "pg_catalog.pg_roles" },
            Relations(TargetConfiguration.ServerIdentitySql).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheReaderReadsOnlyThroughReaderQueries()
    {
        // A context-typed callback would bypass the check above.
        var read = Assert.Single(typeof(EfReaderDatabase).GetMethods(Declared), x => x.Name == "ReadOnlyAsync");
        Assert.Equal(typeof(ReaderQueries), read.GetParameters()[0].ParameterType.GetGenericArguments()[0]);
        // The one wider callback adds only the internal Recent Form reader (E1), never the context.
        var wider = Assert.Single(typeof(EfReaderDatabase).GetMethods(Declared), x => x.Name == "ReadOnlyWithReaderAsync");
        Assert.Equal([typeof(ReaderQueries), typeof(SportStats.Infrastructure.Persistence.Standings.EfRecentFormReader), typeof(CancellationToken)],
            wider.GetParameters()[0].ParameterType.GetGenericArguments()[..3]);
    }
}

/// <summary>The public gates and the API's DI stay as they were; the tool's types are never registered.</summary>
public sealed class ControlledIngestionGateTests
{
    [Fact]
    public void PublicGatesStillReportUnverified()
    {
        Assert.False(EfCombinedIngestionWriter.ApplySafetyVerified);
        Assert.False(SportStats.Infrastructure.Persistence.Standings.EfRecentFormReader.ReadSafetyVerified);
        Assert.False(EfInitialImportStore.ApplySafetyVerified);
    }

    [Fact]
    public async Task PublicCombinedWriterStillThrowsBeforeConnecting()
    {
        using var connection = new NpgsqlConnection();
        await using var context = new SportStatsDbContext(new DbContextOptionsBuilder<SportStatsDbContext>().UseNpgsql(connection).Options);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => new EfCombinedIngestionWriter(context).ApplyAsync(
            new CombinedIngestionRequest(Guid.NewGuid(), Guid.NewGuid(), "k", 0, "{}", new(DateTime.UtcNow, DateTime.UtcNow), "{}",
                new(DateTime.UtcNow, DateTime.UtcNow))));
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    [Fact]
    public void InfrastructureRegistrationNeverRegistersWriterSessionStoreOrToolTypes()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection().Build());
        var forbidden = new[]
        {
            typeof(EfCombinedIngestionWriter), typeof(EfCombinedIngestionSession), typeof(EfInitialImportStore), typeof(IInitialImportStore),
            typeof(ITrialDatabase), typeof(EfTrialDatabase), typeof(IReaderDatabase), typeof(EfReaderDatabase), typeof(ControlledIngestionRunner)
        };
        Assert.DoesNotContain(services, d => forbidden.Contains(d.ServiceType) || forbidden.Contains(d.ImplementationType));
        Assert.DoesNotContain(services, d => d.ServiceType.Assembly == typeof(ControlledIngestionRunner).Assembly
            || d.ImplementationType?.Assembly == typeof(ControlledIngestionRunner).Assembly);
    }
}

/// <summary>C1: CoverageValidator is unchanged; these pin the behaviour P5 relies on.</summary>
public sealed class CoverageValidatorRegressionTests
{
    private static CoverageValidation Validate(string secondStatus)
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var scope = new CoverageScope("football-data.org", "2021", "2502", 2026, Guid.NewGuid(), Guid.NewGuid(), "TOTAL", "REGULAR_SEASON", "REGULAR_SEASON", null);
        var profile = new CoverageProfile(scope, 2, 2, 1, TimeSpan.FromMinutes(5));
        var now = new DateTime(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);
        var fixtures = new[] { new FixtureIdentity("1", Guid.NewGuid(), "10", "20", a, b), new FixtureIdentity("2", Guid.NewGuid(), "20", "10", b, a) };
        MatchProvenance Provenance() => new(Guid.NewGuid(), "competition-matches-season", null, null, "v1", now.AddMinutes(-1), null,
            EvidenceState.Verified, true, true, true, true);
        var observations = new[]
        {
            new CanonicalMatchEvidence(scope, fixtures[0], now.AddDays(-3), "FINISHED", 1, 0, "REGULAR", Provenance()),
            new CanonicalMatchEvidence(scope, fixtures[1], now.AddDays(3), secondStatus, null, null, null, Provenance())
        };
        var rows = new[] { new StandingStatistics(a, 1, 1, 0, 0, 1, 0, 1), new StandingStatistics(b, 1, 0, 0, 1, 0, 1, -1) };
        return CoverageValidator.Validate(new(profile, new(Guid.NewGuid(), scope, "v1", EvidenceState.Verified,
                [new("10", a), new("20", b)], fixtures), new(Guid.NewGuid(), scope, "v1", now.AddMinutes(-1), EvidenceState.Verified, rows),
            observations, new("v1", now, EvidenceState.Verified, Guid.NewGuid()), "v1", now));
    }

    [Fact]
    public void ScheduledFixtureWithNullGoalsIsEligible() => Assert.True(Validate("SCHEDULED").EligibleForAtomicCommit);

    [Fact]
    public void PostponedFixtureIsEligibleAndExcludedFromResults()
    {
        var validation = Validate("POSTPONED");
        Assert.True(validation.EligibleForAtomicCommit);
        Assert.All(validation.Teams, team => Assert.Equal(1, team.Played));
    }
}
