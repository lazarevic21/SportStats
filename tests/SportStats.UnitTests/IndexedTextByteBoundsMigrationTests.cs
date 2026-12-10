using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SportStats.Domain;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.Migrations;
using Xunit;

namespace SportStats.UnitTests;

/// <summary>
/// Offline operation/SQL review guards for the F3 byte-bound migration. Not PostgreSQL enforcement or execution
/// evidence: no test here opens a connection.
/// </summary>
public sealed class IndexedTextByteBoundsMigrationTests
{
    private enum Kind { Required, Optional }

    private sealed record Bound(string Schema, string Table, string Column, Kind Kind, int Bytes, int Constant)
    {
        public string Name => $"CK_{Table}_{Column}_bytes";

        public string CheckSql => Kind == Kind.Required
            ? $"octet_length(\"{Column}\") BETWEEN 1 AND {Bytes}"
            : $"\"{Column}\" IS NULL OR octet_length(\"{Column}\") <= {Bytes}";

        public string Violation => Kind == Kind.Required
            ? $"octet_length(\"{Column}\") NOT BETWEEN 1 AND {Bytes}"
            : $"\"{Column}\" IS NOT NULL AND octet_length(\"{Column}\") > {Bytes}";
    }

    private const string Platform = "platform";
    private const string Football = "football";
    private const Kind R = Kind.Required;
    private const Kind O = Kind.Optional;

    // Literal expected table (plan "Bounds" section). Bytes are literal numbers on purpose; the last column names the
    // TextByteBounds constant each literal must equal, so a constant change without a new migration is caught.
    private static readonly Bound[] Expected =
    [
        new(Platform, "sports", "Code", R, 32, TextByteBounds.SportCode),
        new(Platform, "competitions", "Code", R, 64, TextByteBounds.CompetitionCode),
        new(Platform, "seasons", "Key", R, 32, TextByteBounds.SeasonKey),

        new(Platform, "competition_external_ids", "ProviderKey", R, 64, TextByteBounds.ProviderKey),
        new(Platform, "competition_external_ids", "IdentityScope", R, 128, TextByteBounds.IdentityScope),
        new(Platform, "competition_external_ids", "ExternalId", R, 64, TextByteBounds.ExternalId),
        new(Platform, "season_external_ids", "ProviderKey", R, 64, TextByteBounds.ProviderKey),
        new(Platform, "season_external_ids", "IdentityScope", R, 128, TextByteBounds.IdentityScope),
        new(Platform, "season_external_ids", "ExternalId", R, 64, TextByteBounds.ExternalId),
        new(Football, "team_external_ids", "ProviderKey", R, 64, TextByteBounds.ProviderKey),
        new(Football, "team_external_ids", "IdentityScope", R, 128, TextByteBounds.IdentityScope),
        new(Football, "team_external_ids", "ExternalId", R, 64, TextByteBounds.ExternalId),
        new(Football, "match_external_ids", "ProviderKey", R, 64, TextByteBounds.ProviderKey),
        new(Football, "match_external_ids", "IdentityScope", R, 128, TextByteBounds.IdentityScope),
        new(Football, "match_external_ids", "ExternalId", R, 64, TextByteBounds.ExternalId),

        new(Football, "matches", "Status", R, 32, TextByteBounds.MatchStatus),

        new(Football, "standing_snapshots", "ProviderKey", R, 64, TextByteBounds.ProviderKey),
        new(Football, "standing_snapshots", "TableType", R, 32, TextByteBounds.ScopeToken),
        new(Football, "standing_snapshots", "Scope", R, 32, TextByteBounds.ScopeToken),
        new(Football, "standing_snapshots", "StageKey", R, 33, TextByteBounds.StageKey),
        new(Football, "standing_snapshots", "GroupKey", R, 129, TextByteBounds.GroupKey),
        new(Football, "standing_snapshots", "Stage", O, 32, TextByteBounds.ScopeToken),
        new(Football, "standing_snapshots", "Group", O, 128, TextByteBounds.Group),

        new(Football, "season_ingestion_state", "ProviderKey", R, 64, TextByteBounds.ProviderKey),
        new(Football, "season_ingestion_state", "TableType", R, 32, TextByteBounds.ScopeToken),
        new(Football, "season_ingestion_state", "Scope", R, 32, TextByteBounds.ScopeToken),
        new(Football, "season_ingestion_state", "Stage", R, 32, TextByteBounds.ScopeToken),
        new(Football, "season_ingestion_state", "GroupKey", R, 129, TextByteBounds.GroupKey),

        new(Football, "ingestion_batches", "ProviderKey", R, 64, TextByteBounds.ProviderKey),
        new(Football, "ingestion_batches", "TableType", R, 32, TextByteBounds.ScopeToken),
        new(Football, "ingestion_batches", "Scope", R, 32, TextByteBounds.ScopeToken),
        new(Football, "ingestion_batches", "Stage", R, 32, TextByteBounds.ScopeToken),
        new(Football, "ingestion_batches", "GroupKey", R, 129, TextByteBounds.GroupKey),
        new(Football, "ingestion_batches", "IdempotencyKey", R, 384, TextByteBounds.IdempotencyKey),

        new(Football, "match_versions", "ProviderKey", R, 64, TextByteBounds.ProviderKey),
        new(Football, "match_versions", "IdentityScope", R, 128, TextByteBounds.IdentityScope),
        new(Football, "match_versions", "ProviderMatchId", R, 64, TextByteBounds.ProviderMatchId),

        new(Football, "coverage_checkpoints", "ProviderKey", R, 64, TextByteBounds.ProviderKey),
        new(Football, "coverage_checkpoints", "TableType", R, 32, TextByteBounds.ScopeToken),
        new(Football, "coverage_checkpoints", "Scope", R, 32, TextByteBounds.ScopeToken),
        new(Football, "coverage_checkpoints", "Stage", R, 32, TextByteBounds.ScopeToken),
        new(Football, "coverage_checkpoints", "StageKey", R, 33, TextByteBounds.StageKey),
        new(Football, "coverage_checkpoints", "GroupKey", R, 129, TextByteBounds.GroupKey),
        new(Football, "coverage_checkpoints", "Group", O, 128, TextByteBounds.Group),

        new(Football, "checkpoint_matches", "ProviderKey", R, 64, TextByteBounds.ProviderKey),
        new(Football, "checkpoint_matches", "IdentityScope", R, 128, TextByteBounds.IdentityScope),
        new(Football, "checkpoint_matches", "ProviderMatchId", R, 64, TextByteBounds.ProviderMatchId),
    ];

    private static readonly Regex PreValidationStatement = new(
        @"IF EXISTS \(SELECT 1 FROM (?<schema>\w+)\.(?<table>\w+) WHERE (?<where>[^\r\n]+?)\) THEN\s+RAISE EXCEPTION '(?<message>[^'\r\n]*)';\s+END IF;",
        RegexOptions.CultureInvariant);

    [Fact]
    public void ExpectedTableHas47DistinctEntriesAndLiteralBoundsEqualTextByteBoundsConstants()
    {
        Assert.Equal(47, Expected.Length);
        Assert.Equal(47, Expected.Select(bound => (bound.Schema, bound.Table, bound.Column)).Distinct().Count());
        Assert.Equal(44, Expected.Count(bound => bound.Kind == Kind.Required));
        Assert.All(Expected, bound => Assert.True(bound.Bytes == bound.Constant,
            $"{bound.Schema}.{bound.Table}.{bound.Column}: migration literal {bound.Bytes} differs from TextByteBounds {bound.Constant}; add a new migration."));
    }

    [Fact]
    public void UpIsWaitLimitsThenPreValidationThenExactly47ChecksAndNothingElse()
    {
        var operations = new IndexedTextByteBounds().UpOperations.ToList();
        Assert.Equal(49, operations.Count);
        Assert.Equal(2, operations.OfType<SqlOperation>().Count());
        Assert.Equal(47, operations.OfType<AddCheckConstraintOperation>().Count());

        var limits = Assert.IsType<SqlOperation>(operations[0]);
        Assert.Contains("SET LOCAL lock_timeout", limits.Sql, StringComparison.Ordinal);
        Assert.Contains("SET LOCAL statement_timeout", limits.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("$f3$", limits.Sql, StringComparison.Ordinal);
        var preValidation = Assert.IsType<SqlOperation>(operations[1]);
        Assert.StartsWith("DO $f3$", preValidation.Sql.TrimStart(), StringComparison.Ordinal);
        Assert.All(operations.OfType<SqlOperation>(), operation => Assert.False(operation.SuppressTransaction));
        Assert.All(operations.Skip(2), operation => Assert.IsType<AddCheckConstraintOperation>(operation));
    }

    [Fact]
    public void DownDropsExactlyTheSame47ChecksAndNothingElse()
    {
        var migration = new IndexedTextByteBounds();
        var down = migration.DownOperations;
        Assert.Equal(47, down.Count);
        Assert.All(down, operation => Assert.IsType<DropCheckConstraintOperation>(operation));
        var up = migration.UpOperations.OfType<AddCheckConstraintOperation>().Select(check => (check.Schema, check.Table, check.Name));
        var dropped = down.Cast<DropCheckConstraintOperation>().Select(check => (check.Schema, check.Table, check.Name));
        Assert.Equal(Sorted(up), Sorted(dropped));
    }

    [Fact]
    public void UpChecksMatchTheLiteralTableByNameTableAndSql()
    {
        var actual = new IndexedTextByteBounds().UpOperations.OfType<AddCheckConstraintOperation>()
            .Select(check => (check.Schema, check.Table, check.Name, check.Sql));
        var expected = Expected.Select(bound => ((string?)bound.Schema, bound.Table, bound.Name, bound.CheckSql));
        Assert.Equal(Sorted(expected), Sorted(actual));
    }

    [Fact]
    public void PreValidationHasExactlyOneNonEchoingGuardPerCheckAndNoOtherStatements()
    {
        var sql = new IndexedTextByteBounds().UpOperations.OfType<SqlOperation>()
            .Single(operation => operation.Sql.Contains("$f3$", StringComparison.Ordinal)).Sql;
        var matches = PreValidationStatement.Matches(sql);
        Assert.Equal(47, matches.Count);

        foreach (var bound in Expected)
        {
            var match = Assert.Single(matches, m => m.Groups["schema"].Value == bound.Schema
                && m.Groups["table"].Value == bound.Table && m.Groups["where"].Value == bound.Violation);
            var message = match.Groups["message"].Value;
            Assert.Contains($"{bound.Schema}.{bound.Table}.{bound.Column} ", message, StringComparison.Ordinal);
            Assert.DoesNotContain("%", message, StringComparison.Ordinal);
        }

        // Every guard is accounted for above; what remains must be only the DO/BEGIN/END frame.
        var remainder = Regex.Replace(PreValidationStatement.Replace(sql, string.Empty), @"\s+", " ").Trim();
        Assert.Equal("DO $f3$ BEGIN END $f3$;", remainder);
        Assert.DoesNotMatch(new Regex(@"\b(UPDATE|DELETE|INSERT|MERGE|TRUNCATE|ALTER|DROP|CREATE|GRANT|REVOKE|EXECUTE|PERFORM)\b",
            RegexOptions.IgnoreCase), sql);
    }

    [Fact]
    public void DesignTimeModelAndSnapshotCarryExactlyTheSame47ByteChecks()
    {
        using var context = new SportStatsDesignTimeDbContextFactory().CreateDbContext([]);
        Assert.Null(context.Database.GetConnectionString());
        Assert.False(context.Database.HasPendingModelChanges());
        var expected = Sorted(Expected.Select(bound => ((string?)bound.Schema, (string?)bound.Table, bound.Name, bound.CheckSql)));

        var model = context.GetService<IDesignTimeModel>().Model;
        Assert.Equal(expected, Sorted(ByteChecks(model)));
        var snapshot = context.GetService<IMigrationsAssembly>().ModelSnapshot!.Model;
        Assert.Equal(expected, Sorted(ByteChecks(snapshot)));
    }

    [Fact]
    public void GeneratedScriptIsOfflineSingleTransactionAddsOnly47ChecksAndRecordsHistoryLast()
    {
        var guard = new RejectConnection();
        var options = new DbContextOptionsBuilder<SportStatsDbContext>()
            .UseNpgsql(provider => provider.MigrationsHistoryTable("__EFMigrationsHistory", "platform"))
            .AddInterceptors(guard).Options;
        using var context = new SportStatsDbContext(options);
        Assert.Null(context.Database.GetConnectionString());
        var migrations = context.GetService<IMigrationsAssembly>().Migrations;
        var previous = Assert.Single(migrations, migration => migration.Value.AsType() == typeof(CanonicalRecentFormPersistence)).Key;
        var target = Assert.Single(migrations, migration => migration.Value.AsType() == typeof(IndexedTextByteBounds)).Key;

        var sql = context.GetService<IMigrator>().GenerateScript(previous, target);

        Assert.Single(Regex.Matches(sql, @"^\s*START TRANSACTION;", RegexOptions.Multiline));
        Assert.Single(Regex.Matches(sql, @"^\s*COMMIT;", RegexOptions.Multiline));
        Assert.Equal(47, Regex.Matches(sql, "ADD CONSTRAINT \"CK_[A-Za-z_]+_bytes\" CHECK").Count);
        Assert.Equal(47, Regex.Matches(sql, "ADD CONSTRAINT \"CK_").Count);
        Assert.DoesNotMatch(new Regex(@"^\s*(DROP|CREATE|TRUNCATE|DELETE|UPDATE|GRANT|REVOKE)\b",
            RegexOptions.IgnoreCase | RegexOptions.Multiline), sql);
        Assert.DoesNotContain("ALTER COLUMN", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CONCURRENTLY", sql, StringComparison.OrdinalIgnoreCase);

        var start = sql.IndexOf("START TRANSACTION;", StringComparison.Ordinal);
        var limits = sql.IndexOf("SET LOCAL lock_timeout", StringComparison.Ordinal);
        var preValidation = sql.IndexOf("DO $f3$", StringComparison.Ordinal);
        var firstCheck = sql.IndexOf("ADD CONSTRAINT", StringComparison.Ordinal);
        var history = sql.IndexOf("INSERT INTO platform.\"__EFMigrationsHistory\"", StringComparison.Ordinal);
        var commit = sql.IndexOf("COMMIT;", StringComparison.Ordinal);
        Assert.True(start >= 0 && start < limits && limits < preValidation && preValidation < firstCheck);
        Assert.True(history > sql.LastIndexOf("ADD CONSTRAINT", StringComparison.Ordinal));
        Assert.True(commit > history);
        Assert.Single(Regex.Matches(sql, Regex.Escape("INSERT INTO platform.\"__EFMigrationsHistory\"")));
        Assert.Contains(target, sql);
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void NewMigrationIsLatestAndEarlierMigrationsCarryNoByteChecks()
    {
        using var context = new SportStatsDesignTimeDbContextFactory().CreateDbContext([]);
        var migrations = context.GetService<IMigrationsAssembly>().Migrations;
        var target = Assert.Single(migrations, migration => migration.Value.AsType() == typeof(IndexedTextByteBounds)).Key;
        var canonical = Assert.Single(migrations, migration => migration.Value.AsType() == typeof(CanonicalRecentFormPersistence)).Key;
        Assert.Equal("20261210212551_IndexedTextByteBounds", target);
        Assert.StartsWith("20261028125731", canonical, StringComparison.Ordinal);
        Assert.True(string.CompareOrdinal(target, canonical) > 0);
        Assert.Equal(target, migrations.Keys.Max(StringComparer.Ordinal));

        foreach (var (id, type) in migrations.Where(migration => migration.Key != target))
        {
            var migration = (Migration)Activator.CreateInstance(type.AsType())!;
            Assert.DoesNotContain(migration.UpOperations.OfType<AddCheckConstraintOperation>(), check => check.Name.EndsWith("_bytes", StringComparison.Ordinal));
            Assert.DoesNotContain(migration.UpOperations.OfType<CreateTableOperation>().SelectMany(table => table.CheckConstraints),
                check => check.Name.EndsWith("_bytes", StringComparison.Ordinal));
            Assert.DoesNotContain(migration.UpOperations.OfType<SqlOperation>(), operation => operation.Sql.Contains("octet_length", StringComparison.OrdinalIgnoreCase));
            Assert.False(string.IsNullOrEmpty(id));
        }
    }

    private static IEnumerable<(string? Schema, string? Table, string Name, string Sql)> ByteChecks(IReadOnlyModel model) =>
        model.GetEntityTypes()
            .SelectMany(entity => entity.GetCheckConstraints().Select(check => (entity.GetSchema(), entity.GetTableName(), check.ModelName, check.Sql)))
            .Where(check => check.ModelName.EndsWith("_bytes", StringComparison.Ordinal));

    private static List<T> Sorted<T>(IEnumerable<T> items) => items.OrderBy(item => item!.ToString(), StringComparer.Ordinal).ToList();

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
