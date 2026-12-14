using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SportStats.Infrastructure.Persistence;
using Xunit;

namespace SportStats.IntegrationTests;

/// <summary>
/// P5-3 commit probe (docs/recent-form-priority-5-controlled-capture-plan.md, "P5-3 plan"). A separate fixture from
/// <see cref="PostgreSqlTestDatabaseFixture"/>, which stays unchanged. It accepts exactly database
/// <c>sportstats_commit_probe</c> as role <c>sportstats_ingest</c>, with its own opt-in and connection variables,
/// pooling and enlist explicitly off, checked in the connection string and again on the server. Unlike the
/// rollback-only fixture it COMMITS synthetic data; nothing it commits can be deleted (no role has DELETE, R10).
/// </summary>
internal static class CommitProbeDatabase
{
    internal const string Database = "sportstats_commit_probe";
    internal const string Role = "sportstats_ingest";
    internal const string Marker = "sportstats-p5-disposable:sportstats_commit_probe";
    internal const string OptInVariable = "SPORTSTATS_RUN_COMMIT_PROBE";
    internal const string ConnectionVariable = "SPORTSTATS_PROBE_CONNECTION_STRING";
    internal const string Category = "PostgreSQLCommitProbe";
    internal const string ApplicationName = "sportstats-p5-commit-probe";

    // Value-free messages: never echo a connection string, host, user or provider diagnostic.
    private const string ConfigurationRefused = "Explicit valid sportstats_commit_probe ingest-role configuration is required.";
    private const string IdentityRefused = "Commit-probe database identity verification failed.";

    // Read-only catalog query. pg_shdescription and pg_auth_members are readable by every role.
    internal const string ServerIdentitySql = """
        SELECT pg_catalog.current_database(), current_user, session_user,
               r.rolsuper, r.rolcreatedb, r.rolcreaterole, r.rolbypassrls, r.rolreplication,
               EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m WHERE m.member = r.oid),
               pg_catalog.shobj_description(d.oid, 'pg_database'), pg_catalog.current_setting('role')
        FROM pg_catalog.pg_roles r
        JOIN pg_catalog.pg_database d ON d.datname = pg_catalog.current_database()
        WHERE r.rolname = current_user
        """;

    internal static string? SkipReasonFor(string? optIn) =>
        optIn == "1" ? null : "The P5-3 commit probe commits to sportstats_commit_probe and requires its own explicit opt-in.";

    internal static void ValidateOptIn(string? optIn)
    {
        if (optIn != "1") throw new InvalidOperationException("The P5-3 commit probe requires its explicit opt-in.");
    }

    internal static NpgsqlConnectionStringBuilder ValidateConfiguration(string? value)
    {
        NpgsqlConnectionStringBuilder settings;
        try
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException();
            settings = new NpgsqlConnectionStringBuilder(value);
        }
        catch
        {
            throw new InvalidOperationException(ConfigurationRefused);
        }
        if (!string.Equals(settings.Database, Database, StringComparison.Ordinal)
            || !string.Equals(settings.Username, Role, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(settings.Host) || settings.Host.Contains(',', StringComparison.Ordinal)
            // Pooling and enlist must be switched off by the operator, not silently corrected here.
            || settings.Pooling || settings.Enlist
            // No startup options (for example "-c role=..."), no search_path override.
            || !string.IsNullOrEmpty(settings.Options) || !string.IsNullOrEmpty(settings.SearchPath))
            throw new InvalidOperationException(ConfigurationRefused);
        settings.IncludeErrorDetail = false;
        settings.LogParameters = false;
        settings.PersistSecurityInfo = false;
        settings.ApplicationName = ApplicationName;
        return settings;
    }

    internal static void VerifyServerIdentity(string? database, string? currentUser, string? sessionUser, bool superuser,
        bool createDb, bool createRole, bool bypassRls, bool replication, bool memberOfAnyRole, string? marker, string? roleSetting = "none")
    {
        if (!string.Equals(database, Database, StringComparison.Ordinal)
            || !string.Equals(currentUser, Role, StringComparison.Ordinal)
            || !string.Equals(sessionUser, Role, StringComparison.Ordinal)
            || superuser || createDb || createRole || bypassRls || replication || memberOfAnyRole
            || !string.Equals(marker, Marker, StringComparison.Ordinal)
            // No SET ROLE in effect (also catches a role set through PGOPTIONS).
            || !string.Equals(roleSetting, "none", StringComparison.Ordinal))
            throw new InvalidOperationException(IdentityRefused);
    }

    internal static async Task VerifyServerIdentityAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        CancellationToken token)
    {
        await using var command = new NpgsqlCommand(ServerIdentitySql, connection, transaction) { CommandTimeout = 30 };
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new InvalidOperationException(IdentityRefused);
        VerifyServerIdentity(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3),
            reader.GetBoolean(4), reader.GetBoolean(5), reader.GetBoolean(6), reader.GetBoolean(7), reader.GetBoolean(8),
            reader.IsDBNull(9) ? null : reader.GetString(9), reader.IsDBNull(10) ? null : reader.GetString(10));
        if (await reader.ReadAsync(token)) throw new InvalidOperationException(IdentityRefused);
    }

    /// <summary>Opens one new, verified, non-pooled session. Requires the opt-in every time.</summary>
    internal static async Task<CommitProbeConnection> OpenAsync(string? optIn, string? connectionString, CancellationToken token)
    {
        ValidateOptIn(optIn);
        var settings = ValidateConfiguration(connectionString);
        var connection = new NpgsqlConnection(settings.ConnectionString);
        try
        {
            await connection.OpenAsync(token);
            await VerifyServerIdentityAsync(connection, null, token);
            return new CommitProbeConnection(connection);
        }
        catch (OperationCanceledException)
        {
            await connection.DisposeAsync();
            // Replaced, not rethrown: a provider exception may carry an inner exception naming the endpoint.
            throw new OperationCanceledException("Commit-probe connection was cancelled.");
        }
        catch
        {
            await connection.DisposeAsync();
            throw new InvalidOperationException("Commit-probe connection or identity verification failed.");
        }
    }

    /// <summary>The probe may write only these relations: the synthetic seed and the combined writer's tables.</summary>
    internal static readonly IReadOnlyList<string> InsertTables =
    [
        "platform.competitions", "platform.competition_external_ids", "platform.seasons", "platform.season_external_ids",
        "football.teams", "football.team_external_ids", "football.season_teams", "football.matches",
        "football.match_external_ids", "football.season_ingestion_state", "football.ingestion_batches",
        "football.match_versions", "football.coverage_checkpoints", "football.checkpoint_matches",
        "football.standing_snapshots", "football.standing_rows"
    ];

    internal static readonly IReadOnlyList<string> UpdateTables = ["football.season_ingestion_state", "football.coverage_checkpoints"];

    internal static bool IsSelect(string commandText)
    {
        var sql = commandText.TrimStart();
        return sql.Length > 6 && sql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) && char.IsWhiteSpace(sql[6])
            && !sql.Contains(';', StringComparison.Ordinal);
    }

    internal static bool IsApprovedProbeWrite(string commandText)
    {
        var sql = commandText.Replace("\"", "", StringComparison.Ordinal).TrimStart();
        // One statement per command (MaxBatchSize 1); a trailing terminator is all EF adds.
        var body = sql.TrimEnd().TrimEnd(';');
        if (body.Contains(';', StringComparison.Ordinal)) return false;
        return InsertTables.Any(t => sql.StartsWith("INSERT INTO " + t + " ", StringComparison.OrdinalIgnoreCase))
            || UpdateTables.Any(t => sql.StartsWith("UPDATE " + t + " ", StringComparison.OrdinalIgnoreCase));
    }

    internal static DbContextOptions<SportStatsDbContext> WriterOptions(NpgsqlConnection connection) =>
        new DbContextOptionsBuilder<SportStatsDbContext>()
            .UseNpgsql(connection, postgres => postgres.MaxBatchSize(1))
            .AddInterceptors(new RefuseReopeningInterceptor(), new StatementInterceptor(readOnly: false))
            .EnableSensitiveDataLogging(false).EnableDetailedErrors(false).Options;

    internal static DbContextOptions<SportStatsDbContext> ReadOnlyOptions(NpgsqlConnection connection) =>
        new DbContextOptionsBuilder<SportStatsDbContext>()
            .UseNpgsql(connection, postgres => postgres.MaxBatchSize(1))
            .AddInterceptors(new RefuseReopeningInterceptor(), new StatementInterceptor(readOnly: true))
            .EnableSensitiveDataLogging(false).EnableDetailedErrors(false).Options;

    /// <summary>EF must never open or reopen a probe connection; only <see cref="OpenAsync"/> opens and verifies.</summary>
    private sealed class RefuseReopeningInterceptor : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result) => throw new InvalidOperationException("Probe sessions are opened and verified only by the fixture.");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Probe sessions are opened and verified only by the fixture.");
    }

    /// <summary>Client-side allow-list, in addition to the server grants: SELECT, or the approved INSERT/UPDATE set.</summary>
    private sealed class StatementInterceptor(bool readOnly) : DbCommandInterceptor
    {
        private void Check(DbCommand command)
        {
            if (IsSelect(command.CommandText)) return;
            if (!readOnly && IsApprovedProbeWrite(command.CommandText)) return;
            throw new InvalidOperationException(readOnly ? "Probe lookups must not write." : "Probe write outside the approved set.");
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result) { Check(command); return result; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) { Check(command); return ValueTask.FromResult(result); }
        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result) { Check(command); return result; }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) { Check(command); return ValueTask.FromResult(result); }
        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<object> result) { Check(command); return result; }
        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<object> result, CancellationToken cancellationToken = default) { Check(command); return ValueTask.FromResult(result); }
    }
}

/// <summary>One verified probe session. It never hands out the raw connection outside this test assembly's helpers.</summary>
internal sealed class CommitProbeConnection : IAsyncDisposable
{
    private readonly NpgsqlConnection connection;
    private readonly string original;

    internal CommitProbeConnection(NpgsqlConnection connection)
    {
        this.connection = connection;
        original = connection.ConnectionString;
    }

    private void RequireUnchanged()
    {
        if (connection.State != ConnectionState.Open || !string.Equals(connection.ConnectionString, original, StringComparison.Ordinal))
            throw new InvalidOperationException("The probe session is closed or changed; open a new verified session.");
    }

    internal async Task VerifyAsync(NpgsqlTransaction? transaction, CancellationToken token)
    {
        RequireUnchanged();
        await CommitProbeDatabase.VerifyServerIdentityAsync(connection, transaction, token);
    }

    /// <summary>A writer context on this session: SELECT plus the approved INSERT/UPDATE set. It never opens a connection.</summary>
    internal async Task<SportStatsDbContext> WriterContextAsync(CancellationToken token)
    {
        await VerifyAsync(null, token);
        return new SportStatsDbContext(CommitProbeDatabase.WriterOptions(connection));
    }

    /// <summary>
    /// Runs <paramref name="read"/> in a <c>READ ONLY</c> transaction on this session and always rolls it back
    /// (departure 1: the reader role has nothing on the probe, so lookups use sportstats_ingest read-only).
    /// </summary>
    internal async Task<T> ReadOnlyAsync<T>(Func<SportStatsDbContext, CancellationToken, Task<T>> read, CancellationToken token)
    {
        RequireUnchanged();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        try
        {
            await using (var set = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction) { CommandTimeout = 30 })
                await set.ExecuteNonQueryAsync(token);
            await using (var check = new NpgsqlCommand("SELECT pg_catalog.current_setting('transaction_read_only')", connection, transaction) { CommandTimeout = 30 })
                if (await check.ExecuteScalarAsync(token) is not "on")
                    throw new InvalidOperationException("The probe lookup transaction is not read-only.");
            await CommitProbeDatabase.VerifyServerIdentityAsync(connection, transaction, token);
            await using var context = new SportStatsDbContext(CommitProbeDatabase.ReadOnlyOptions(connection));
            await context.Database.UseTransactionAsync(transaction, token);
            return await read(context, token);
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await transaction.RollbackAsync(cleanup.Token);
        }
    }

    /// <summary>Number of other open sessions of the probe role on this server (pg_stat_activity, readable by all).</summary>
    internal Task<long> OtherProbeSessionsAsync(CancellationToken token) => ReadOnlyAsync(async (context, t) =>
    {
        var connectionForCount = (NpgsqlConnection)context.Database.GetDbConnection();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_catalog.pg_stat_activity WHERE usename = current_user AND datname = pg_catalog.current_database() AND pid <> pg_catalog.pg_backend_pid()",
            connectionForCount, (NpgsqlTransaction)context.Database.CurrentTransaction!.GetDbTransaction()) { CommandTimeout = 30 };
        return (long)(await command.ExecuteScalarAsync(t))!;
    }, token);

    public ValueTask DisposeAsync() => connection.DisposeAsync();
}

/// <summary>Skipped unless SPORTSTATS_RUN_COMMIT_PROBE is exactly 1. Exclude it with Category!=PostgreSQLCommitProbe; an unfiltered
/// run or the older filter Category!=PostgreSQLLive discovers it (then skipped without the opt-in).</summary>
public sealed class CommitProbeFactAttribute : FactAttribute
{
    public CommitProbeFactAttribute()
    {
        var skip = CommitProbeDatabase.SkipReasonFor(Environment.GetEnvironmentVariable(CommitProbeDatabase.OptInVariable));
        if (skip is not null) Skip = skip;
    }
}

[CollectionDefinition("P5-3 commit probe", DisableParallelization = true)]
public sealed class CommitProbeCollection { }

[CollectionDefinition("P5-3 commit probe offline", DisableParallelization = true)]
public sealed class CommitProbeOfflineCollection { }
