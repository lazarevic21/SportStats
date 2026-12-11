using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SportStats.Application.Football.Ingestion;
using SportStats.Infrastructure.Persistence.Migrations;
using Npgsql;
using Xunit;

namespace SportStats.IntegrationTests;

[Collection("Rollback-only PostgreSQL")]
[Trait("Category", "PostgreSQLLive")]
public sealed class ExternalIdentityAuditPostgreSqlTests
{
    [GuardedPostgreSqlFact]
    public async Task ExistingIdentityKeysAreUniqueInAllFourTables()
    {
        await using var fixture = await PostgreSqlTestDatabaseFixture.OpenAsync(
            Environment.GetEnvironmentVariable("SPORTSTATS_TEST_CONNECTION_STRING"));
        Assert.Equal(new long[] { 0, 0, 0, 0 }, await fixture.AuditExternalIdentityDuplicatesAsync());
    }

    [GuardedPostgreSqlFact]
    public async Task StagedSafeguardRejectsIdenticalAndConflictingKeysOnActualSchemaCopies()
    {
        await using var fixture = await PostgreSqlTestDatabaseFixture.OpenAsync(
            Environment.GetEnvironmentVariable("SPORTSTATS_TEST_CONNECTION_STRING"));
        await fixture.VerifyStagedIdentitySafeguardAsync(false);
    }

    [GuardedPostgreSqlFact]
    public async Task EfMigrationSafeguardRejectsDuplicateKeysOnActualSchemaCopies()
    {
        await using var fixture = await PostgreSqlTestDatabaseFixture.OpenAsync(
            Environment.GetEnvironmentVariable("SPORTSTATS_TEST_CONNECTION_STRING"));
        await fixture.VerifyStagedIdentitySafeguardAsync(false, migrationSql: true);
    }

    [GuardedPostgreSqlFact]
    public async Task EfMigrationSafeguardRefusesLegacyDuplicatesWithoutRepair()
    {
        await using var fixture = await PostgreSqlTestDatabaseFixture.OpenAsync(
            Environment.GetEnvironmentVariable("SPORTSTATS_TEST_CONNECTION_STRING"));
        await fixture.VerifyStagedIdentitySafeguardAsync(true, migrationSql: true);
    }
    [GuardedPostgreSqlFact]
    public async Task StagedSafeguardRefusesLegacyDuplicatesWithoutRepair()
    {
        await using var fixture = await PostgreSqlTestDatabaseFixture.OpenAsync(
            Environment.GetEnvironmentVariable("SPORTSTATS_TEST_CONNECTION_STRING"));
        await fixture.VerifyStagedIdentitySafeguardAsync(true);
    }
}

public sealed partial class PostgreSqlTestDatabaseFixture
{
    private static readonly (string Table, string Target)[] IdentityAuditTables =
    [
        ("platform.competition_external_ids", "CompetitionId"), ("platform.season_external_ids", "SeasonId"),
        ("football.team_external_ids", "TeamId"), ("football.match_external_ids", "MatchId")
    ];

    public async Task VerifyStagedIdentitySafeguardAsync(bool legacyDuplicates, CancellationToken token = default, bool migrationSql = false)
    {
        ValidateLiveOptIn(Environment.GetEnvironmentVariable("SPORTSTATS_RUN_POSTGRES_TESTS"));
        await VerifyOwnedSessionAsync(token);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30)); token = deadline.Token;
        // Only TEMP copies are modified; permanent schema and data stay untouched.
        // EF still owns the transaction and its existing NeverCommitInterceptor stays installed.
        foreach (var subject in IdentityAuditTables)
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);
            var pgTransaction = (NpgsqlTransaction)transaction.GetDbTransaction();
            async Task Execute(string sql)
            {
                await using var command = new NpgsqlCommand(sql, connection, pgTransaction);
                await command.ExecuteNonQueryAsync(token);
            }
            try
            {
                using var stream = typeof(ExternalIdentityAuditPostgreSqlTests).Assembly.GetManifestResourceStream("ExternalIdentityUniqueness.sql")!;
                using var reader = new StreamReader(stream);
                var script = string.Join('\n', (await reader.ReadToEndAsync(token)).Split('\n')
                    .Where(line => line.Trim() is not "BEGIN;" and not "COMMIT;"));
                if (migrationSql)
                {
                    // Execute the real migration operations, keeping the fixture-owned rollback transaction.
                    // No migration runner or history update is allowed against permanent tables here.
                    script = string.Join('\n', context.GetService<IMigrationsSqlGenerator>()
                        .Generate(new ExternalIdentityUniqueness().UpOperations)
                        .Select(command => command.CommandText));
                }
                foreach (var table in IdentityAuditTables)
                {
                    var temp = "pg_temp." + table.Table.Split('.')[1];
                    // EXCLUDING INDEXES: the copy must look like the schema before ExternalIdentityUniqueness, so the
                    // unique UX_*_identity index can only come from the script under test, not from the copy.
                    await Execute($"CREATE TEMP TABLE {table.Table.Split('.')[1]} (LIKE {table.Table} INCLUDING ALL EXCLUDING INDEXES) ON COMMIT DROP");
                    script = script.Replace(table.Table, temp, StringComparison.Ordinal);
                }
                var tempSubject = "pg_temp." + subject.Table.Split('.')[1];
                async Task Insert(string provider, string scope, string externalId, Guid target)
                {
                    await using var command = new NpgsqlCommand($"""
                        INSERT INTO {tempSubject} ("Id", "ProviderKey", "IdentityScope", "ExternalId", "{subject.Target}")
                        VALUES ($1, $2, $3, $4, $5)
                        """, connection, pgTransaction);
                    command.Parameters.AddWithValue(Guid.NewGuid()); command.Parameters.AddWithValue(provider);
                    command.Parameters.AddWithValue(scope); command.Parameters.AddWithValue(externalId); command.Parameters.AddWithValue(target);
                    await command.ExecuteNonQueryAsync(token);
                }
                var target = Guid.NewGuid();
                await Insert("fixture", "scope", "key", target);
                if (legacyDuplicates)
                {
                    await Insert("fixture", "scope", "key", target);
                    await Insert("fixture", "scope", "key", Guid.NewGuid());
                    await Execute("SAVEPOINT duplicate_audit");
                    var failure = await Assert.ThrowsAsync<PostgresException>(() => Execute(script));
                    Assert.Equal(PostgresErrorCodes.RaiseException, failure.SqlState);
                    await Execute("ROLLBACK TO SAVEPOINT duplicate_audit");
                    await using var preserved = new NpgsqlCommand($"SELECT count(*) FROM {tempSubject}", connection, pgTransaction);
                    Assert.Equal(3L, (long)(await preserved.ExecuteScalarAsync(token))!);
                    await using var indexes = new NpgsqlCommand("SELECT count(*) FROM pg_catalog.pg_class WHERE relnamespace = pg_my_temp_schema() AND relname LIKE 'UX_%_identity'", connection, pgTransaction);
                    Assert.Equal(0L, (long)(await indexes.ExecuteScalarAsync(token))!);
                }
                else
                {
                    await Execute(script);
                    foreach (var conflictingTarget in new[] { target, Guid.NewGuid() })
                    {
                        await Execute("SAVEPOINT identity_conflict");
                        var failure = await Assert.ThrowsAsync<PostgresException>(() => Insert("fixture", "scope", "key", conflictingTarget));
                        Assert.Equal(PostgresErrorCodes.UniqueViolation, failure.SqlState);
                        await Execute("ROLLBACK TO SAVEPOINT identity_conflict");
                    }
                    await Insert("other-provider", "scope", "key", target);
                    await Insert("fixture", "other-scope", "key", target);
                    await Insert("fixture", "scope", "alias", target);
                }
            }
            finally
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try { await transaction.RollbackAsync(cleanup.Token); }
                catch { unusable = true; await connection.CloseAsync(); throw new InvalidOperationException("Temporary identity safeguard cleanup failed."); }
            }
        }
    }

    public async Task<long[]> AuditExternalIdentityDuplicatesAsync(CancellationToken token = default)
    {
        ValidateLiveOptIn(Environment.GetEnvironmentVariable("SPORTSTATS_RUN_POSTGRES_TESTS"));
        await VerifyOwnedSessionAsync(token);
        await using var transaction = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token);
        try
        {
            await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection,
                (NpgsqlTransaction)transaction.GetDbTransaction()))
                await readOnly.ExecuteNonQueryAsync(token);
            var counts = new List<long>();
            foreach (var table in new[] { "platform.competition_external_ids", "platform.season_external_ids", "football.team_external_ids", "football.match_external_ids" })
            {
                // Table identifiers are compile-time constants; no row identities or credentials leave this audit.
                await using var command = new NpgsqlCommand($"""
                    SELECT count(*) FROM (
                        SELECT "ProviderKey", "IdentityScope", "ExternalId" FROM {table}
                        GROUP BY "ProviderKey", "IdentityScope", "ExternalId" HAVING count(*) > 1
                    ) AS duplicate_keys
                    """, connection, (NpgsqlTransaction)transaction.GetDbTransaction());
                counts.Add((long)(await command.ExecuteScalarAsync(token))!);
            }
            return counts.ToArray();
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await transaction.RollbackAsync(cleanup.Token); }
            catch { unusable = true; await connection.CloseAsync(); throw new InvalidOperationException("Read-only identity audit cleanup failed."); }
        }
    }

    /// <summary>Since migration ExternalIdentityUniqueness, the database itself refuses duplicate or ambiguous
    /// external identity mappings. Inside a savepoint of the caller's fixture-owned transaction, this tries one
    /// mapping that reuses <paramref name="identity"/> for <paramref name="conflictingTarget"/>. It returns true
    /// only if the insert fails with 23505 on the expected <c>UX_*_identity</c> index and the identity still
    /// has exactly one mapping, the one pointing at <paramref name="existingTarget"/>. The savepoint is always
    /// rolled back, so the transaction stays usable and is rolled back by the caller as before.</summary>
    private async Task<bool> DatabaseRejectsConflictingMappingAsync(IDbContextTransaction transaction, bool teamMapping,
        ProviderIdentity identity, Guid existingTarget, Guid conflictingTarget, CancellationToken token)
    {
        const string savepoint = "identity_uniqueness_probe";
        // Table identifiers are compile-time constants; all values are parameters.
        FormattableString insert;
        if (teamMapping)
            insert = $"INSERT INTO football.team_external_ids (\"Id\", \"ProviderKey\", \"IdentityScope\", \"ExternalId\", \"TeamId\") VALUES ({Guid.NewGuid()}, {identity.ProviderKey}, {identity.IdentityScope}, {identity.ExternalId}, {conflictingTarget})";
        else
            insert = $"INSERT INTO football.match_external_ids (\"Id\", \"ProviderKey\", \"IdentityScope\", \"ExternalId\", \"MatchId\") VALUES ({Guid.NewGuid()}, {identity.ProviderKey}, {identity.IdentityScope}, {identity.ExternalId}, {conflictingTarget})";
        var expectedIndex = teamMapping ? "UX_team_external_ids_identity" : "UX_match_external_ids_identity";
        var rejected = false;
        await transaction.CreateSavepointAsync(savepoint, token);
        try { await context.Database.ExecuteSqlInterpolatedAsync(insert, token); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation && e.ConstraintName == expectedIndex) { rejected = true; }
        finally { await transaction.RollbackToSavepointAsync(savepoint, token); await transaction.ReleaseSavepointAsync(savepoint, token); }
        var targets = teamMapping
            ? await context.FootballTeamExternalIdentities.AsNoTracking().Where(m => m.ProviderKey == identity.ProviderKey &&
                m.IdentityScope == identity.IdentityScope && m.ExternalId == identity.ExternalId).Select(m => m.TeamId).ToListAsync(token)
            : await context.FootballMatchExternalIdentities.AsNoTracking().Where(m => m.ProviderKey == identity.ProviderKey &&
                m.IdentityScope == identity.IdentityScope && m.ExternalId == identity.ExternalId).Select(m => m.MatchId).ToListAsync(token);
        return rejected && targets.Count == 1 && targets[0] == existingTarget;
    }
}
