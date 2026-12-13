using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SportStats.Infrastructure.Persistence;

namespace SportStats.ReadOnlyIntegration;

internal interface IReadOnlySession : IAsyncDisposable
{
    Task OpenAsync(CancellationToken cancellationToken);
    SportStatsDbContext Context { get; }
    Task CompleteAsync(CancellationToken cancellationToken);
}

// The ordering is shared with synthetic tests. No reader receives a context before admission.
internal interface IReadOnlySessionOperations
{
    Task OpenConnectionAsync(CancellationToken cancellationToken);
    Task BeginReadOnlyAsync(CancellationToken cancellationToken);
    Task ConfigureTimeoutsAsync(CancellationToken cancellationToken);
    Task ValidateAsync(CancellationToken cancellationToken);
    Task RollbackAsync(CancellationToken cancellationToken);
}

internal sealed class ReadOnlySessionWorkflow(IReadOnlySessionOperations operations)
{
    internal bool IsReady { get; private set; }
    private bool started;

    internal async Task OpenAsync(CancellationToken cancellationToken)
    {
        if (started) throw new InvalidOperationException("Read-only session unavailable.");
        started = true;
        cancellationToken.ThrowIfCancellationRequested();
        await operations.OpenConnectionAsync(cancellationToken);
        await operations.BeginReadOnlyAsync(cancellationToken);
        await operations.ConfigureTimeoutsAsync(cancellationToken);
        await operations.ValidateAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        IsReady = true;
    }

    internal async Task CompleteAsync(CancellationToken cancellationToken)
    {
        if (!IsReady) throw new InvalidOperationException("Read-only session unavailable.");
        IsReady = false;
        await operations.ValidateAsync(cancellationToken);
        await operations.RollbackAsync(cancellationToken);
    }

    internal void Close() => IsReady = false;
}

internal sealed class NpgsqlReadOnlySession : IReadOnlySession, IReadOnlySessionOperations
{
    private readonly NpgsqlConnection connection;
    private readonly string expectedDatabase;
    private readonly string expectedRole;
    private readonly ReadOnlySessionWorkflow workflow;
    private NpgsqlTransaction? transaction;
    private SportStatsDbContext? context;

    internal NpgsqlReadOnlySession(string connectionString, string expectedDatabase, string expectedRole)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = false, Enlist = false, Timeout = 5, CommandTimeout = 5,
            IncludeErrorDetail = false, LogParameters = false, Multiplexing = false
        };
        connection = new NpgsqlConnection(builder.ConnectionString);
        this.expectedDatabase = expectedDatabase;
        this.expectedRole = expectedRole;
        workflow = new ReadOnlySessionWorkflow(this);
    }

    public SportStatsDbContext Context => workflow.IsReady && context is not null
        ? context : throw new InvalidOperationException("Read-only session unavailable.");

    public async Task OpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            await workflow.OpenAsync(cancellationToken);
            var options = new DbContextOptionsBuilder<SportStatsDbContext>()
                .UseNpgsql(connection, postgres => postgres.CommandTimeout(5))
                .UseLoggerFactory(NullLoggerFactory.Instance)
                .EnableSensitiveDataLogging(false).EnableDetailedErrors(false).Options;
            context = new SportStatsDbContext(options);
            await context.Database.UseTransactionAsync(transaction!, cancellationToken);
        }
        catch (OperationCanceledException) { workflow.Close(); throw new OperationCanceledException(cancellationToken); }
        catch { workflow.Close(); throw new InvalidOperationException("Read-only session refused."); }
    }

    public async Task CompleteAsync(CancellationToken cancellationToken)
    {
        try { await workflow.CompleteAsync(cancellationToken); }
        catch (OperationCanceledException) { throw new OperationCanceledException(cancellationToken); }
        catch { throw new InvalidOperationException("Read-only session refused."); }
    }

    async Task IReadOnlySessionOperations.OpenConnectionAsync(CancellationToken cancellationToken) =>
        await connection.OpenAsync(cancellationToken);

    async Task IReadOnlySessionOperations.BeginReadOnlyAsync(CancellationToken cancellationToken)
    {
        transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync("SET TRANSACTION READ ONLY", cancellationToken);
    }

    Task IReadOnlySessionOperations.ConfigureTimeoutsAsync(CancellationToken cancellationToken) => ExecuteAsync(
        "SET LOCAL statement_timeout = '5s'; SET LOCAL lock_timeout = '1s'; SET LOCAL idle_in_transaction_session_timeout = '5s'", cancellationToken);

    async Task IReadOnlySessionOperations.ValidateAsync(CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(ValidationSql, connection, transaction) { CommandTimeout = 5 };
        command.Parameters.AddWithValue("database", expectedDatabase);
        command.Parameters.AddWithValue("role", expectedRole);
        if (await command.ExecuteScalarAsync(cancellationToken) is not true)
            throw new InvalidOperationException("Read-only session refused.");
    }

    async Task IReadOnlySessionOperations.RollbackAsync(CancellationToken cancellationToken)
    {
        if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
    }

    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 5 };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        workflow.Close();
        var failed = false;
        // Dispose the non-pooled connection even if rollback fails; never commit.
        try
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            if (transaction is not null && transaction.Connection is not null)
                await transaction.RollbackAsync(cleanup.Token);
        }
        catch { failed = true; }
        finally
        {
            try { if (context is not null) await context.DisposeAsync(); }
            catch { failed = true; }
            try { await connection.DisposeAsync(); }
            catch { failed = true; }
        }
        if (failed) throw new InvalidOperationException("Read-only session cleanup failed.");
    }

    internal const string ValidationSql = """
        SELECT current_setting('transaction_read_only') = 'on'
          AND current_setting('server_version_num')::integer BETWEEN 180000 AND 189999
          AND current_database() = @database AND current_user = @role AND session_user = @role
          AND EXISTS (SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname = current_user
            AND r.rolcanlogin AND NOT (r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls))
          AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m JOIN pg_catalog.pg_roles r ON r.oid = m.member WHERE r.rolname = current_user)
          AND NOT has_database_privilege(current_database(), 'CREATE')
          AND NOT has_database_privilege(current_database(), 'TEMP')
          AND has_database_privilege(current_database(), 'CONNECT')
          AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d JOIN pg_catalog.pg_roles r ON r.oid = d.datdba WHERE d.datname = current_database() AND r.rolname = current_user)
          AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n JOIN pg_catalog.pg_roles r ON r.oid = n.nspowner WHERE r.rolname = current_user)
          AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_roles r ON r.oid = c.relowner WHERE r.rolname = current_user)
          AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n WHERE left(n.nspname, 3) <> 'pg_' AND n.nspname <> 'information_schema' AND has_schema_privilege(n.oid, 'CREATE'))
          AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE left(n.nspname, 3) <> 'pg_' AND n.nspname <> 'information_schema' AND c.relkind IN ('r','p','v','m','f')
            AND (has_table_privilege(c.oid, 'INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN')
              OR has_any_column_privilege(c.oid, 'INSERT,UPDATE,REFERENCES')))
          AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE left(n.nspname, 3) <> 'pg_' AND n.nspname <> 'information_schema' AND c.relkind = 'S'
            AND has_sequence_privilege(c.oid, 'USAGE,UPDATE'))
          AND has_schema_privilege('platform', 'USAGE')
          AND has_table_privilege('platform.sports', 'SELECT')
          AND has_table_privilege('platform.competitions', 'SELECT')
          AND has_table_privilege('platform.seasons', 'SELECT')
          AND (SELECT count(*) = 3 FROM pg_catalog.pg_class c
            JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'platform' AND c.relname IN ('sports','competitions','seasons')
              AND c.relkind IN ('r','p'))
        """;
}
