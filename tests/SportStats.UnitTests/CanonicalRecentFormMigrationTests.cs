using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.Migrations;
using Xunit;

namespace SportStats.UnitTests;

/// <summary>Offline operation/SQL review guards, not PostgreSQL enforcement or execution evidence.</summary>
public sealed class CanonicalRecentFormMigrationTests
{
    private static readonly string[] NewTables =
        ["checkpoint_matches", "coverage_checkpoints", "ingestion_batches", "match_versions", "season_ingestion_state"];

    [Fact]
    public void ForwardOperationsAreAdditiveAndCreateOnlyTheFiveCanonicalTables()
    {
        var operations = new CanonicalRecentFormPersistence().UpOperations;
        Assert.All(operations, operation => Assert.True(operation is AddColumnOperation or AlterColumnOperation
            or SqlOperation or AddUniqueConstraintOperation or CreateTableOperation or CreateIndexOperation
            or AddCheckConstraintOperation or AddForeignKeyOperation, operation.GetType().Name));
        var tables = operations.OfType<CreateTableOperation>().ToArray();
        Assert.Equal(NewTables, tables.Select(table => table.Name).Order());
        Assert.All(tables, table => Assert.Equal("football", table.Schema));
        Assert.All(tables, table => Assert.NotNull(table.PrimaryKey));
        Assert.All(operations.OfType<SqlOperation>(), operation =>
        {
            Assert.False(operation.SuppressTransaction);
            Assert.DoesNotMatch(new Regex(@"\b(DELETE|INSERT|MERGE|TRUNCATE|DROP|GRANT|REVOKE)\b", RegexOptions.IgnoreCase), operation.Sql);
        });
        Assert.All(operations.OfType<AddColumnOperation>(), column =>
        {
            Assert.Equal("standing_snapshots", column.Table);
            Assert.Contains(column.Name, new[] { "StageKey", "GroupKey" });
        });
        Assert.All(operations.OfType<AlterColumnOperation>(), column =>
        {
            Assert.Equal("standing_snapshots", column.Table);
            Assert.Contains(column.Name, new[] { "StageKey", "GroupKey" });
        });
    }

    [Theory]
    [InlineData("Stage")]
    [InlineData("Group")]
    public void ScopeKeysAreBackfilledBeforeRequiredAndScopeConstraints(string source)
    {
        var operations = new CanonicalRecentFormPersistence().UpOperations.ToList();
        var column = source + "Key";
        var add = Assert.Single(operations.OfType<AddColumnOperation>(), operation => operation.Name == column);
        Assert.True(add.IsNullable);
        Assert.Null(add.DefaultValue);
        Assert.Null(add.DefaultValueSql);
        var backfill = Assert.Single(operations.OfType<SqlOperation>(), operation =>
            operation.Sql.Contains($"CASE WHEN \"{source}\" IS NULL THEN 'N' ELSE 'V' || \"{source}\" END", StringComparison.Ordinal));
        Assert.Contains("UPDATE football.standing_snapshots", backfill.Sql);
        Assert.Contains($"\"{column}\"", backfill.Sql);
        Assert.DoesNotContain("COALESCE", backfill.Sql, StringComparison.OrdinalIgnoreCase);
        var required = Assert.Single(operations.OfType<AlterColumnOperation>(), operation => operation.Name == column);
        Assert.False(required.IsNullable);
        Assert.Null(required.DefaultValue);
        Assert.Null(required.DefaultValueSql);
        Assert.True(operations.IndexOf(add) < operations.IndexOf(backfill));
        Assert.True(operations.IndexOf(backfill) < operations.IndexOf(required));
        var scope = Assert.Single(operations.OfType<AddCheckConstraintOperation>(), operation => operation.Table == "standing_snapshots");
        Assert.True(operations.IndexOf(required) < operations.IndexOf(scope));
        var key = Assert.Single(operations.OfType<AddUniqueConstraintOperation>(), operation => operation.Table == "standing_snapshots");
        Assert.True(operations.IndexOf(required) < operations.IndexOf(key));
    }

    [Fact]
    public void WaitLimitsPrecedeDdlAndBackfillKeepsEmptyStringsWithoutRewritingSourceScope()
    {
        var operations = new CanonicalRecentFormPersistence().UpOperations.ToList();
        var limits = Assert.IsType<SqlOperation>(operations[0]);
        Assert.Contains("SET LOCAL lock_timeout", limits.Sql, StringComparison.Ordinal);
        Assert.Contains("SET LOCAL statement_timeout", limits.Sql, StringComparison.Ordinal);
        var backfill = Assert.Single(operations.OfType<SqlOperation>(), operation =>
            operation.Sql.Contains("UPDATE football.standing_snapshots", StringComparison.Ordinal));
        foreach (var collapsing in new[] { "NULLIF", "TRIM", "''", "COALESCE" })
            Assert.DoesNotContain(collapsing, backfill.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(new Regex("(SET|,)\\s*\"(Stage|Group)\"\\s*="), backfill.Sql);
        var wideKey = Assert.Single(operations.OfType<AddUniqueConstraintOperation>(), key => key.Table == "standing_snapshots");
        Assert.True(operations.IndexOf(backfill) < operations.IndexOf(wideKey));
    }

    [Fact]
    public void AllForeignKeysReferenceAvailableTablesAndKeepRestrictiveEvidenceRetention()
    {
        var available = new InitialCreate().UpOperations.OfType<CreateTableOperation>()
            .Select(table => (table.Schema, table.Name)).ToHashSet();
        foreach (var operation in new CanonicalRecentFormPersistence().UpOperations)
        {
            if (operation is CreateTableOperation table)
            {
                Assert.True(available.Add((table.Schema, table.Name)));
                foreach (var foreignKey in table.ForeignKeys)
                {
                    Assert.Contains((foreignKey.PrincipalSchema, foreignKey.PrincipalTable), available);
                    Assert.Equal(ReferentialAction.Restrict, foreignKey.OnDelete);
                }
            }
            else if (operation is AddForeignKeyOperation foreignKey)
            {
                Assert.Contains((foreignKey.Schema, foreignKey.Table), available);
                Assert.Contains((foreignKey.PrincipalSchema, foreignKey.PrincipalTable), available);
                Assert.Equal(ReferentialAction.Restrict, foreignKey.OnDelete);
            }
        }
        var membership = Table("checkpoint_matches");
        Assert.Equal(new[] { "CheckpointId", "MatchId" }, membership.PrimaryKey!.Columns);
        var foreignKeys = ForeignKeys().ToArray();
        Assert.Contains(foreignKeys, fk => fk.Table == "checkpoint_matches" && fk.PrincipalTable == "match_versions"
            && fk.Columns.SequenceEqual(new[] { "MatchVersionId", "StateId", "SeasonId", "ProviderKey", "MatchId", "HomeTeamId", "AwayTeamId", "IdentityScope", "ProviderMatchId", "VersionGeneration" })
            && fk.PrincipalColumns!.Last() == "Generation");
        Assert.Contains(foreignKeys, fk => fk.Table == "season_ingestion_state" && fk.PrincipalTable == "coverage_checkpoints"
            && fk.Columns.SequenceEqual(new[] { "CurrentCheckpointId", "Id", "SeasonId", "ProviderKey", "Generation" }));
        Assert.Contains(foreignKeys, fk => fk.Table == "coverage_checkpoints" && fk.PrincipalTable == "standing_snapshots"
            && fk.Columns.SequenceEqual(new[] { "SnapshotId", "SeasonId", "ProviderKey", "TableType", "Scope", "StageKey", "GroupKey" }));
    }

    [Fact]
    public void UpFollowsRuntimeReadinessDependencyOrderAndDefersOnlyCheckpointPointerForeignKeys()
    {
        var operations = new CanonicalRecentFormPersistence().UpOperations.ToList();
        int At(MigrationOperation operation) => operations.IndexOf(operation);

        var addKeys = operations.OfType<AddColumnOperation>().Where(column => column.Table == "standing_snapshots").ToArray();
        Assert.Equal(new[] { "GroupKey", "StageKey" }, addKeys.Select(column => column.Name).Order());
        var backfill = Assert.Single(operations.OfType<SqlOperation>(), operation =>
            operation.Sql.Contains("UPDATE football.standing_snapshots", StringComparison.Ordinal));
        var requireKeys = operations.OfType<AlterColumnOperation>().Where(column => column.Table == "standing_snapshots").ToArray();
        Assert.Equal(new[] { "GroupKey", "StageKey" }, requireKeys.Select(column => column.Name).Order());
        var encoding = Assert.Single(operations.OfType<AddCheckConstraintOperation>(), check => check.Name == "CK_standing_snapshots_scope_keys");
        Assert.Equal("standing_snapshots", encoding.Table);
        var wideKey = Assert.Single(operations.OfType<AddUniqueConstraintOperation>(), key => key.Table == "standing_snapshots");
        var seasonsKey = Assert.Single(operations.OfType<AddUniqueConstraintOperation>(), key => key.Table == "seasons");
        var matchesKey = Assert.Single(operations.OfType<AddUniqueConstraintOperation>(), key => key.Table == "matches");
        var tables = operations.OfType<CreateTableOperation>().ToArray();

        Assert.All(addKeys, add => Assert.True(At(add) < At(backfill), add.Name));
        Assert.All(requireKeys, required => Assert.True(At(backfill) < At(required), required.Name));
        Assert.All(requireKeys, required => Assert.True(At(required) < At(encoding), required.Name));
        Assert.True(At(encoding) < At(wideKey), "Scope-key encoding check must precede the wide standing_snapshots key.");
        Assert.True(At(wideKey) < At(seasonsKey));
        Assert.True(At(wideKey) < At(matchesKey));
        Assert.True(Math.Max(At(seasonsKey), At(matchesKey)) < At(tables[0]), "Principal keys must exist before the first new table.");

        Assert.Equal(
            new[] { "season_ingestion_state", "ingestion_batches", "match_versions", "coverage_checkpoints", "checkpoint_matches" },
            tables.Select(table => table.Name));
        var created = tables.Select((table, order) => (table.Name, order)).ToDictionary(entry => entry.Name, entry => entry.order);
        Assert.DoesNotContain(tables[0].ForeignKeys, fk => fk.PrincipalTable == "coverage_checkpoints");
        foreach (var table in tables)
            foreach (var fk in table.ForeignKeys.Where(fk => created.ContainsKey(fk.PrincipalTable)))
                Assert.True(created[fk.PrincipalTable] <= created[table.Name], $"{fk.Name}: {fk.PrincipalTable} must be created before {table.Name}.");

        var deferred = operations.OfType<AddForeignKeyOperation>().ToArray();
        Assert.Equal(
            new[] { "FK_season_ingestion_state_coverage_checkpoints_CurrentCheckpoi~", "FK_season_ingestion_state_coverage_checkpoints_ManifestBaselin~" },
            deferred.Select(fk => fk.Name).Order(StringComparer.Ordinal));
        Assert.All(deferred, fk =>
        {
            Assert.Equal("season_ingestion_state", fk.Table);
            Assert.Equal("coverage_checkpoints", fk.PrincipalTable);
        });
        Assert.Equal<MigrationOperation>(deferred, operations.TakeLast(2));
        var lastStructural = operations.Where(operation => operation is CreateTableOperation or CreateIndexOperation).Max(At);
        Assert.All(deferred, fk => Assert.True(lastStructural < At(fk), fk.Name));
    }

    [Fact]
    public void CanonicalChecksPreserveExplicitNullGuardsAndMembershipGenerationBounds()
    {
        var versions = Table("match_versions");
        var finished = Assert.Single(versions.CheckConstraints, check => check.Name == "CK_match_versions_finished").Sql;
        foreach (var value in new[] { "KickoffUtc", "HomeGoals", "AwayGoals", "Duration" })
            Assert.Contains($"\"{value}\" IS NOT NULL", finished);
        Assert.Contains("\"Duration\" = 'REGULAR'", finished);
        foreach (var presence in new[] { "KickoffPresence", "StatusPresence", "HomeGoalsPresence", "AwayGoalsPresence", "DurationPresence", "StagePresence", "GroupPresence" })
            Assert.Contains(versions.CheckConstraints, check => check.Name == "CK_match_versions_" + presence && check.Sql.Contains("IS NOT NULL", StringComparison.Ordinal));
        var membership = Assert.Single(Table("checkpoint_matches").CheckConstraints, check => check.Name == "CK_checkpoint_matches_generations").Sql;
        Assert.Contains("\"VersionGeneration\" >= 0", membership);
        Assert.Contains("\"VersionGeneration\" <= \"CheckpointGeneration\"", membership);
        var lifecycle = Assert.Single(Table("coverage_checkpoints").CheckConstraints, check => check.Name == "CK_coverage_checkpoints_lifecycle").Sql;
        Assert.Contains("\"InvalidationReason\" IS NOT NULL", lifecycle);
        Assert.Contains("\"InvalidatedAtUtc\" IS NOT NULL", lifecycle);
        Assert.Contains(Table("ingestion_batches").CheckConstraints, check => check.Name == "CK_ingestion_batches_request_fingerprint");
    }

    [Fact]
    public void ScopedUniquenessAndActualLookupIndexesArePreservedWithoutSpeculativeTeamHistoryIndexes()
    {
        var indexes = new CanonicalRecentFormPersistence().UpOperations.OfType<CreateIndexOperation>().ToArray();
        foreach (var (table, columns) in new (string, string[])[]
        {
            ("ingestion_batches", ["StateId", "IdempotencyKey"]),
            ("checkpoint_matches", ["CheckpointId", "ProviderKey", "IdentityScope", "ProviderMatchId"]),
            ("coverage_checkpoints", ["StateId", "Generation"]),
            ("match_versions", ["BatchId", "MatchId"]),
            ("match_versions", ["BatchId", "ObservationIndex"]),
            ("match_versions", ["BatchId", "IdentityScope", "ProviderMatchId"])
        })
            Assert.Contains(indexes, index => index.Table == table && index.IsUnique && index.Columns.SequenceEqual(columns));
        Assert.Contains(indexes, index => index.Table == "match_versions" && index.Columns.SequenceEqual(new[] { "StateId", "MatchId", "Generation" }));
        Assert.DoesNotContain(indexes, index => index.Columns.Contains("KickoffUtc"));
        Assert.DoesNotContain(indexes, index => !NewTables.Contains(index.Table));
    }

    [Fact]
    public void GeneratedScriptIsOfflineTransactionalAndRecordsHistoryAfterAllForwardOperations()
    {
        var guard = new RejectConnection();
        var options = new DbContextOptionsBuilder<SportStatsDbContext>()
            .UseNpgsql(provider => provider.MigrationsHistoryTable("__EFMigrationsHistory", "platform"))
            .AddInterceptors(guard).Options;
        using var context = new SportStatsDbContext(options);
        Assert.Null(context.Database.GetConnectionString());
        var migrations = context.GetService<IMigrationsAssembly>().Migrations;
        var previous = Assert.Single(migrations, migration => migration.Value.AsType() == typeof(CompleteStandingsStatistics)).Key;
        var target = Assert.Single(migrations, migration => migration.Value.AsType() == typeof(CanonicalRecentFormPersistence)).Key;
        var sql = context.GetService<IMigrator>().GenerateScript(previous, target);
        Assert.Single(Regex.Matches(sql, "START TRANSACTION;"));
        Assert.Single(Regex.Matches(sql, "COMMIT;"));
        Assert.DoesNotMatch(new Regex(@"^\s*(DROP|TRUNCATE|DELETE|GRANT|REVOKE)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline), sql);
        Assert.DoesNotContain("conenforced", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CONCURRENTLY", sql, StringComparison.OrdinalIgnoreCase);
        var history = sql.IndexOf("INSERT INTO platform.\"__EFMigrationsHistory\"", StringComparison.Ordinal);
        Assert.True(history > sql.LastIndexOf("ADD CONSTRAINT", StringComparison.Ordinal));
        Assert.True(history > sql.LastIndexOf("CREATE INDEX", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("COMMIT;", StringComparison.Ordinal) > history);
        Assert.Contains(target, sql);
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void DowngradeIsExplicitlyLimitedToNewEvidenceTablesScopeKeysAndSupportingConstraints()
    {
        var operations = new CanonicalRecentFormPersistence().DownOperations;
        Assert.All(operations, operation => Assert.True(operation is DropForeignKeyOperation or DropTableOperation
            or DropUniqueConstraintOperation or DropCheckConstraintOperation or DropColumnOperation));
        Assert.Equal(NewTables, operations.OfType<DropTableOperation>().Select(table => table.Name).Order());
        Assert.Equal(new[] { "GroupKey", "StageKey" }, operations.OfType<DropColumnOperation>().Select(column => column.Name).Order());
        Assert.All(operations.OfType<DropColumnOperation>(), column => Assert.Equal("standing_snapshots", column.Table));
        Assert.DoesNotContain(operations.OfType<DropUniqueConstraintOperation>(), key => key.Name == "AK_standing_snapshots_Id_SeasonId");
    }

    private static CreateTableOperation Table(string name) =>
        Assert.Single(new CanonicalRecentFormPersistence().UpOperations.OfType<CreateTableOperation>(), table => table.Name == name);

    private static IEnumerable<AddForeignKeyOperation> ForeignKeys()
    {
        var operations = new CanonicalRecentFormPersistence().UpOperations;
        return operations.OfType<CreateTableOperation>().SelectMany(table => table.ForeignKeys)
            .Concat(operations.OfType<AddForeignKeyOperation>());
    }

    private sealed class RejectConnection : DbConnectionInterceptor
    {
        public int Attempts { get; private set; }
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        {
            Attempts++;
            throw new InvalidOperationException("Database connections are forbidden in offline migration tests.");
        }
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Attempts++;
            throw new InvalidOperationException("Database connections are forbidden in offline migration tests.");
        }
    }
}
