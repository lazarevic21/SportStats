using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SportStats.Infrastructure.Persistence;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using Xunit;

namespace SportStats.UnitTests;

/// <summary>Offline metadata assertions; these do not execute PostgreSQL constraints.</summary>
public sealed class CanonicalPersistenceModelTests
{
    private static readonly string[] Tables =
        ["ingestion_batches", "match_versions", "season_ingestion_state", "coverage_checkpoints", "checkpoint_matches"];

    [Fact]
    public void CanonicalStorageAddsExactlyFiveLogicalTablesWithExplicitRestrictiveRelationships()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        foreach (var table in Tables)
        {
            var entity = Table(context.Model, table);
            Assert.Equal("football", entity.GetSchema());
            Assert.NotNull(entity.FindPrimaryKey());
            Assert.All(entity.GetForeignKeys(), fk =>
            {
                Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior);
                Assert.DoesNotContain(fk.Properties, p => p.IsShadowProperty());
            });
        }
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void CheckpointMembershipReferencesRetainedVersionsAndPreservesCanonicalAndProviderUniqueness()
    {
        using var context = Context(new RejectConnection());
        var member = Table(context.Model, "checkpoint_matches");
        Assert.Contains(member.GetForeignKeys(), fk => fk.PrincipalEntityType.GetTableName() == "coverage_checkpoints");
        Assert.Contains(member.GetForeignKeys(), fk => fk.PrincipalEntityType.GetTableName() == "match_versions" &&
            fk.Properties.Count > 1 && fk.Properties.Any(p => p.Name == "SeasonId"));
        var unique = member.GetKeys().Select(k => k.Properties.Select(p => p.Name).ToArray())
            .Concat(member.GetIndexes().Where(i => i.IsUnique).Select(i => i.Properties.Select(p => p.Name).ToArray())).ToArray();
        Assert.Contains(unique, names => names.Any(n => n.Contains("Checkpoint", StringComparison.Ordinal)) && names.Contains("MatchId"));
        Assert.Contains(unique, names => names.Any(n => n.Contains("Checkpoint", StringComparison.Ordinal)) &&
            names.Any(n => n.Contains("ProviderMatch", StringComparison.Ordinal)));
    }

    [Fact]
    public void ManifestTablesDoNotImposeLeagueSpecificDirectedPairUniqueness()
    {
        using var context = Context(new RejectConnection());
        foreach (var table in new[] { "match_versions", "checkpoint_matches" })
        {
            var entity = Table(context.Model, table);
            Assert.DoesNotContain(entity.GetIndexes(), i => i.IsUnique &&
                i.Properties.Any(p => p.Name == "HomeTeamId") && i.Properties.Any(p => p.Name == "AwayTeamId") &&
                !i.Properties.Any(p => p.Name.Contains("Version", StringComparison.Ordinal) || p.Name == "MatchId"));
        }
    }

    [Fact]
    public void NullAndMissingUnfinishedScoresRemainDistinctAndNeverBecomeZero()
    {
        var (season, match) = Fixture();
        var batch = Batch(season);
        var version = new FootballMatchVersion(Guid.NewGuid(), batch, match, "fixture", "001-A", 0, Fields());
        Assert.Null(version.HomeGoals);
        Assert.Null(version.AwayGoals);
        Assert.Equal(SourceFieldPresence.Missing, version.HomeGoalsPresence);
        Assert.Equal(SourceFieldPresence.Null, version.AwayGoalsPresence);
        Assert.Null(version.Duration);
        Assert.Null(batch.MatchProviderRevision);
        Assert.Null(batch.StandingsProviderRevision);
    }

    [Fact]
    public void FinishedVersionsRequireCompleteFullTimeFieldsAndRegularDuration()
    {
        var (season, match) = Fixture();
        var batch = Batch(season);
        var complete = Fields() with { Status = FootballMatchStatus.Finished, HomeGoals = 0,
            HomeGoalsPresence = SourceFieldPresence.Value, AwayGoals = 1, AwayGoalsPresence = SourceFieldPresence.Value,
            Duration = "REGULAR", DurationPresence = SourceFieldPresence.Value };
        Assert.Equal(0, new FootballMatchVersion(Guid.NewGuid(), batch, match, "fixture", "001", 0, complete).HomeGoals);
        foreach (var fields in new[] { complete with { HomeGoals = null, HomeGoalsPresence = SourceFieldPresence.Null },
                     complete with { AwayGoals = null, AwayGoalsPresence = SourceFieldPresence.Missing },
                     complete with { Duration = null, DurationPresence = SourceFieldPresence.Null },
                     complete with { Duration = "EXTRA_TIME" }, complete with { KickoffUtc = null, KickoffPresence = SourceFieldPresence.Missing } })
            Assert.Throws<ArgumentException>(() => new FootballMatchVersion(Guid.NewGuid(), batch, match, "fixture", "001", 0, fields));
    }

    [Fact]
    public void MembershipRetainsUnfinishedFixturesAndRejectsOtherSeasonOrProviderState()
    {
        var (season, match) = Fixture();
        var batch = Batch(season);
        var checkpoint = Checkpoint(batch, season);
        var version = new FootballMatchVersion(Guid.NewGuid(), batch, match, "fixture", "001", 0, Fields());
        var member = new FootballCheckpointMatch(checkpoint, version);
        Assert.Equal(version.Id, member.MatchVersionId);
        Assert.Equal(match.Id, member.MatchId);
        Assert.Equal(380, checkpoint.ExpectedMatchCount);
        Assert.False(checkpoint.Complete); // A row count claim alone does not prove complete membership.
        var (otherSeason, _) = Fixture();
        Assert.Throws<ArgumentException>(() => new FootballMatchVersion(Guid.NewGuid(), Batch(otherSeason), match, "fixture", "001", 0, Fields()));
        Assert.Throws<ArgumentException>(() => new FootballCheckpointMatch(Checkpoint(Batch(season, "other-provider"), season), version));
    }

    [Fact]
    public void ScopeGroupEncodingAndIdempotencyKeysRetainExactLocalIdentity()
    {
        Assert.NotEqual(new FootballIngestionScope("p", "TOTAL", "REGULAR_SEASON", null).GroupKey,
            new FootballIngestionScope("p", "TOTAL", "REGULAR_SEASON", "").GroupKey);
        Assert.NotEqual(new FootballIngestionScope("p", "TOTAL", "REGULAR_SEASON", null).GroupKey,
            new FootballIngestionScope("p", "TOTAL", "REGULAR_SEASON", "N").GroupKey);
        var (season, _) = Fixture();
        Assert.Equal("synthetic-idempotency", Batch(season).IdempotencyKey);
        Assert.Throws<ArgumentException>(() => Batch(season, idempotency: " "));
        var exact = Batch(season, " Provider ", " key ");
        Assert.Equal(" Provider ", exact.ProviderKey);
        Assert.Equal(" key ", exact.IdempotencyKey);
        var (_, match) = Fixture();
        var identityVersion = new FootballMatchVersion(Guid.NewGuid(), Batch(match.Season), match, " scope ", " 001-A ", 0, Fields());
        Assert.Equal(" scope ", identityVersion.IdentityScope);
        Assert.Equal(" 001-A ", identityVersion.ProviderMatchId);
    }

    [Fact]
    public void InvalidationMetadataRetainsBaselineAndRejectsIncompleteReasonTimestampPairs()
    {
        var (season, _) = Fixture();
        var batch = Batch(season);
        var baseline = Guid.NewGuid();
        var successor = Guid.NewGuid();
        var invalidated = Checkpoint(batch, season, baseline, Utc.AddMinutes(2), "authenticated-conflict", successor);
        Assert.Equal(baseline, invalidated.ManifestBaselineId);
        Assert.Equal(successor, invalidated.SuccessorId);
        Assert.Equal("authenticated-conflict", invalidated.InvalidationReason);
        Assert.Throws<ArgumentException>(() => Checkpoint(batch, season, invalidated: Utc));
        Assert.Throws<ArgumentException>(() => Checkpoint(batch, season, reason: "conflict"));
        Assert.Throws<ArgumentException>(() => Checkpoint(batch, season, invalidated: Utc, reason: ""));
        Assert.Throws<ArgumentException>(() => Checkpoint(batch, season, successor: Guid.NewGuid()));
    }

    [Fact]
    public void CompositeRelationshipsFenceScopeGenerationParticipantsAndVersionLineage()
    {
        using var context = Context(new RejectConnection());
        var model = context.Model;
        AssertForeignKey(Table(model, "season_ingestion_state"), "coverage_checkpoints", "CurrentCheckpointId", "Id", "SeasonId", "ProviderKey", "Generation");
        AssertForeignKey(Table(model, "ingestion_batches"), "season_ingestion_state", "StateId", "SeasonId", "ProviderKey", "TableType", "Scope", "Stage", "GroupKey");
        AssertForeignKey(Table(model, "match_versions"), "ingestion_batches", "BatchId", "StateId", "SeasonId", "ProviderKey", "Generation");
        AssertForeignKey(Table(model, "match_versions"), "matches", "MatchId", "SeasonId", "HomeTeamId", "AwayTeamId");
        AssertForeignKey(Table(model, "match_versions"), "match_versions", "PredecessorId", "StateId", "SeasonId", "ProviderKey", "MatchId", "IdentityScope", "ProviderMatchId");
        AssertForeignKey(Table(model, "coverage_checkpoints"), "standing_snapshots", "SnapshotId", "SeasonId", "ProviderKey", "TableType", "Scope", "StageKey", "GroupKey");
        AssertForeignKey(Table(model, "checkpoint_matches"), "coverage_checkpoints", "CheckpointId", "StateId", "SeasonId", "ProviderKey", "CheckpointGeneration");
        AssertForeignKey(Table(model, "checkpoint_matches"), "match_versions", "MatchVersionId", "StateId", "SeasonId", "ProviderKey", "MatchId", "HomeTeamId", "AwayTeamId", "IdentityScope", "ProviderMatchId", "VersionGeneration");
        AssertUnique(Table(model, "ingestion_batches"), "StateId", "IdempotencyKey");
        AssertUnique(Table(model, "match_versions"), "BatchId", "ObservationIndex");
        AssertUnique(Table(model, "coverage_checkpoints"), "StateId", "Generation");
        AssertUnique(Table(model, "season_ingestion_state"), "SeasonId", "ProviderKey", "TableType", "Scope", "Stage", "GroupKey");
    }

    [Fact]
    public void SourceBundlesVersionsAndMembershipRejectEfUpdatesWhileLifecycleRemainsMutable()
    {
        using var context = Context(new RejectConnection());
        foreach (var table in new[] { "ingestion_batches", "match_versions", "checkpoint_matches" })
            Assert.All(Table(context.Model, table).GetProperties(), p => Assert.Equal(PropertySaveBehavior.Throw, p.GetAfterSaveBehavior()));
        var checkpoint = Table(context.Model, "coverage_checkpoints");
        Assert.Equal(PropertySaveBehavior.Throw, checkpoint.FindProperty("SnapshotId")!.GetAfterSaveBehavior());
        Assert.Equal(PropertySaveBehavior.Save, checkpoint.FindProperty("InvalidatedAtUtc")!.GetAfterSaveBehavior());
        var checks = Table(context.GetService<IDesignTimeModel>().Model, "match_versions").GetCheckConstraints().ToArray();
        Assert.Contains(checks, c => c.Sql.Contains("\"Duration\" = 'REGULAR'", StringComparison.Ordinal));
        Assert.Contains(checks, c => c.Sql.Contains("\"Duration\" IS NOT NULL", StringComparison.Ordinal));
        Assert.Contains(Table(context.GetService<IDesignTimeModel>().Model, "coverage_checkpoints").GetCheckConstraints(),
            c => c.Sql.Contains("\"InvalidationReason\" IS NOT NULL", StringComparison.Ordinal));
        foreach (var name in new[] { "KickoffPresence", "StatusPresence", "HomeGoalsPresence", "AwayGoalsPresence", "DurationPresence", "StagePresence", "GroupPresence" })
            Assert.Contains(checks, c => c.Sql.Contains($"\"{name}\" IN (0,1,2,3)", StringComparison.Ordinal));
    }

    [Fact]
    public void CompleteSyntheticManifestRetainsAll380DirectedFixturesIncludingUnfinishedOnes()
    {
        var (season, _) = Fixture();
        var batch = Batch(season);
        var checkpoint = Checkpoint(batch, season);
        var teams = Enumerable.Range(1, 20).Select(i => new FootballSeasonTeam(season, new FootballTeam($"Synthetic {i}"))).ToArray();
        var members = new List<FootballCheckpointMatch>();
        var ordinal = 0;
        foreach (var home in teams)
        foreach (var away in teams.Where(t => t.TeamId != home.TeamId))
        {
            var match = new FootballMatch(season, home, away);
            var version = new FootballMatchVersion(Guid.NewGuid(), batch, match, "fixture", $"fixture-{ordinal}", ordinal++, Fields());
            members.Add(new(checkpoint, version));
        }
        Assert.Equal(380, members.Count);
        Assert.Equal(380, members.Select(m => m.MatchId).Distinct().Count());
        Assert.Equal(380, members.Select(m => m.ProviderMatchId).Distinct().Count());
        Assert.Equal(380, members.Select(m => (m.HomeTeamId, m.AwayTeamId)).Distinct().Count());
        Assert.All(members, m => Assert.Equal(checkpoint.Id, m.CheckpointId));
        Assert.All(teams, team => Assert.Equal(38, members.Count(m => m.HomeTeamId == team.TeamId || m.AwayTeamId == team.TeamId)));
    }

    [Fact]
    public void ExactCheckpointVersionJoinTranslatesWithoutAnyConnectionAttempt()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        var checkpointId = Guid.NewGuid();
        var query = from membership in context.Set<FootballCheckpointMatch>().AsNoTracking()
                    join version in context.Set<FootballMatchVersion>() on membership.MatchVersionId equals version.Id
                    where membership.CheckpointId == checkpointId
                    select new { membership.MatchId, version.HomeGoals, version.AwayGoals, version.Status };
        var sql = query.ToQueryString();
        Assert.Contains("football.checkpoint_matches", sql);
        Assert.Contains("football.match_versions", sql);
        Assert.Contains("INNER JOIN", sql);
        Assert.Contains("WHERE", sql);
        Assert.Contains(checkpointId.ToString(), sql);
        Assert.DoesNotContain("football.matches", sql);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void SnapshotScopeKeysSeparateNullFromEveryValueAndCheckpointScopeFksCannotBeNullBypassed()
    {
        var (season, _) = Fixture();
        var absent = new FootballStandingSnapshot(season, "provider", Utc, "TOTAL", "REGULAR_SEASON");
        var valued = new FootballStandingSnapshot(season, "provider", Utc, "TOTAL", "REGULAR_SEASON", "N", "N");
        Assert.Equal("N", absent.StageKey);
        Assert.Equal("N", absent.GroupKey);
        Assert.Equal("VN", valued.StageKey);
        Assert.Equal("VN", valued.GroupKey);
        using var context = Context(new RejectConnection());
        var checkpoint = Table(context.Model, "coverage_checkpoints");
        foreach (var target in new[] { "ingestion_batches", "standing_snapshots" })
        {
            var fk = Assert.Single(checkpoint.GetForeignKeys(), f => f.PrincipalEntityType.GetTableName() == target);
            Assert.True(fk.IsRequired);
            Assert.All(fk.Properties, p => Assert.False(p.IsNullable));
        }
        var snapshotChecks = Table(context.GetService<IDesignTimeModel>().Model, "standing_snapshots").GetCheckConstraints();
        Assert.Contains(snapshotChecks, c => c.Sql.Contains("\"StageKey\"", StringComparison.Ordinal) && c.Sql.Contains("CASE WHEN", StringComparison.Ordinal));
        Assert.Contains(snapshotChecks, c => c.Sql.Contains("\"GroupKey\"", StringComparison.Ordinal) && c.Sql.Contains("CASE WHEN", StringComparison.Ordinal));
    }

    [Fact]
    public void UnsupportedNormalizedTokensRequireUnsupportedPresenceInsteadOfInventedValues()
    {
        var (season, match) = Fixture();
        var batch = Batch(season);
        Assert.Throws<ArgumentException>(() => new FootballSeasonIngestionState(Guid.NewGuid(), season,
            new("football-data.org", "TOTAL", "REGULAR_SEASON", null, "invented-scope")));
        Assert.Throws<ArgumentException>(() => new FootballMatchVersion(Guid.NewGuid(), batch, match, "fixture", "001", 0,
            Fields() with { Duration = "invented-duration", DurationPresence = SourceFieldPresence.Value }));
        Assert.Throws<ArgumentException>(() => new FootballMatchVersion(Guid.NewGuid(), batch, match, "fixture", "001", 0,
            Fields() with { Stage = "invented-stage", StagePresence = SourceFieldPresence.Value }));
        var unsupported = new FootballMatchVersion(Guid.NewGuid(), batch, match, "fixture", "001", 0,
            Fields() with { Duration = null, DurationPresence = SourceFieldPresence.Unsupported });
        Assert.Equal(SourceFieldPresence.Unsupported, unsupported.DurationPresence);
        Assert.Null(unsupported.Duration);
    }

    private static void AssertForeignKey(IEntityType entity, string target, params string[] fields) =>
        Assert.Contains(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.GetTableName() == target && fk.Properties.Select(p => p.Name).SequenceEqual(fields));
    private static void AssertUnique(IEntityType entity, params string[] fields) =>
        Assert.Contains(entity.GetIndexes(), index => index.IsUnique && index.Properties.Select(p => p.Name).SequenceEqual(fields));

    private static readonly DateTime Utc = new(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);
    private static (Season, FootballMatch) Fixture()
    {
        var season = new Season(new Competition(new Sport("football", "Football"), "PL", "Premier League"),
            "2026/27", new(2026, 8, 1), new(2027, 6, 1));
        return (season, new FootballMatch(season, new(season, new FootballTeam("Home")), new(season, new FootballTeam("Away"))));
    }
    private static MatchVersionFields Fields() => new(Utc, SourceFieldPresence.Value,
        FootballMatchStatus.Scheduled, SourceFieldPresence.Value, null, SourceFieldPresence.Missing,
        null, SourceFieldPresence.Null, null, SourceFieldPresence.Null,
        "REGULAR_SEASON", SourceFieldPresence.Value, null, SourceFieldPresence.Null);
    private static FootballIngestionBatch Batch(Season season, string provider = "football-data.org", string idempotency = "synthetic-idempotency") =>
        new(Guid.NewGuid(), new(Guid.NewGuid(), season, new(provider, "TOTAL", "REGULAR_SEASON", null)),
            idempotency, "synthetic-profile", "2021", "2502", "unapproved-storage-policy",
            new("{}", "synthetic-json", "synthetic-digest", Utc, Utc), new("{}", "synthetic-json", "synthetic-digest", Utc, Utc),
            0, 1, IngestionBatchOutcome.Recorded);
    private static FootballCoverageCheckpoint Checkpoint(FootballIngestionBatch batch, Season season, Guid? baseline = null,
        DateTime? invalidated = null, string? reason = null, Guid? successor = null) =>
        new(Guid.NewGuid(), batch, new FootballStandingSnapshot(season, batch.ProviderKey, Utc, "TOTAL", "REGULAR_SEASON",
            "REGULAR_SEASON", null, "2021", "2502", 2026), 0, "synthetic-manifest", Utc, "unapproved-observation-cutoff",
            Utc, Utc.AddHours(1), 380, false, false, baseline, invalidated, reason, successor);

    private static IEntityType Table(IModel model, string table) =>
        Assert.Single(model.GetEntityTypes(), entity => entity.GetTableName() == table);

    private static SportStatsDbContext Context(RejectConnection guard) => new(
        new DbContextOptionsBuilder<SportStatsDbContext>()
            .UseNpgsql("Host=offline.invalid;Database=synthetic;Username=synthetic")
            .AddInterceptors(guard).Options);

    private sealed class RejectConnection : DbConnectionInterceptor
    {
        public int Attempts { get; private set; }
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        {
            Attempts++;
            throw new InvalidOperationException("Offline test forbids connections.");
        }
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Attempts++;
            throw new InvalidOperationException("Offline test forbids connections.");
        }
    }
}
