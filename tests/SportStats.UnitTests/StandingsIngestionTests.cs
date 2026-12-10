using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.FootballData;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.Standings;
using Xunit;

namespace SportStats.UnitTests;

public sealed class StandingsIngestionTests
{
    private static readonly DateTime Retrieved = new(2026, 10, 25, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void NormalizerPreservesProviderRankAndAdjustedPointsWithoutFormula()
    {
        var normalized = Normalize(Fixture());
        Assert.Equal(20, normalized.Rows.Count);
        Assert.Equal(-4, normalized.Rows[0].Points);
        Assert.Equal(1, normalized.Rows[0].Position);
        Assert.Equal(0, normalized.Rows[0].GoalsFor);
        Assert.Equal(Retrieved, normalized.RetrievedAtUtc);
    }

    [Theory]
    [InlineData("position")]
    [InlineData("playedGames")]
    [InlineData("won")]
    [InlineData("draw")]
    [InlineData("lost")]
    [InlineData("goalsFor")]
    [InlineData("goalsAgainst")]
    [InlineData("goalDifference")]
    [InlineData("points")]
    public void EveryRequiredFieldMustBePresentAndInteger(string field)
    {
        var missing = JsonNode.Parse(Fixture())!;
        var row = missing["standings"]![0]!["table"]![0]!.AsObject();
        row.Remove(field);
        Assert.Throws<FormatException>(() => Normalize(missing.ToJsonString()));
        row[field] = null;
        Assert.Throws<FormatException>(() => Normalize(missing.ToJsonString()));
        row[field] = "sensitive-provider-value";
        var error = Assert.Throws<FormatException>(() => Normalize(missing.ToJsonString()));
        Assert.DoesNotContain("sensitive-provider-value", error.ToString());
        Assert.Null(error.InnerException);
    }

    [Theory]
    [InlineData("competition", "id", "2022")]
    [InlineData("competition", "code", "\"BL1\"")]
    [InlineData("season", "id", "999")]
    [InlineData("season", "startDate", "\"2025-08-21\"")]
    public void UnverifiedCompetitionOrSeasonRejected(string parent, string field, string replacement)
    {
        var root = JsonNode.Parse(Fixture())!;
        root[parent]![field] = JsonNode.Parse(replacement);
        Assert.Throws<FormatException>(() => Normalize(root.ToJsonString()));
    }

    [Theory]
    [InlineData("type", "\"HOME\"")]
    [InlineData("stage", "\"GROUP_STAGE\"")]
    [InlineData("group", "\"GROUP_A\"")]
    public void OnlyVerifiedOverallScopeAdmitted(string field, string replacement)
    {
        var root = JsonNode.Parse(Fixture())!;
        root["standings"]![0]![field] = JsonNode.Parse(replacement);
        Assert.Throws<FormatException>(() => Normalize(root.ToJsonString()));
    }

    [Fact]
    public void RejectsDuplicatePropertiesAndAmbiguousOrIncompleteTables()
    {
        Assert.Throws<FormatException>(() => Normalize(Fixture().Replace("\"points\":-4", "\"points\":-4,\"points\":7")));
        var root = JsonNode.Parse(Fixture())!;
        root["standings"]!.AsArray().Add(root["standings"]![0]!.DeepClone());
        Assert.Throws<FormatException>(() => Normalize(root.ToJsonString()));
        root = JsonNode.Parse(Fixture())!;
        root["standings"]![0]!["table"]!.AsArray().RemoveAt(0);
        Assert.Throws<FormatException>(() => Normalize(root.ToJsonString()));
    }

    [Fact]
    public void RejectsDuplicateTeamsRanksAndIncoherentArithmetic()
    {
        var root = JsonNode.Parse(Fixture())!;
        var rows = root["standings"]![0]!["table"]!;
        rows[1]!["team"]!["id"] = 1;
        Assert.Throws<FormatException>(() => Normalize(root.ToJsonString()));
        root = JsonNode.Parse(Fixture())!;
        root["standings"]![0]!["table"]![1]!["position"] = 1;
        Assert.Throws<FormatException>(() => Normalize(root.ToJsonString()));
        root = JsonNode.Parse(Fixture())!;
        root["standings"]![0]!["table"]![0]!["playedGames"] = 1;
        Assert.Throws<FormatException>(() => Normalize(root.ToJsonString()));
    }

    [Fact]
    public void UnverifiedQueryYearAndNonUtcRetrievalRejected()
    {
        var normalizer = new FootballDataStandingsNormalizer();
        Assert.Throws<ArgumentException>(() => normalizer.Normalize(Fixture(), 2025, Retrieved));
        Assert.Throws<ArgumentException>(() => normalizer.Normalize(Fixture(), 2026, DateTime.SpecifyKind(Retrieved, DateTimeKind.Unspecified)));
    }

    [Fact]
    public void PurePreparationBuildsOneConsistentSnapshotWithoutInventingValues()
    {
        var batch = Normalize(Fixture());
        var (season, participants) = Canonical(batch);
        var prepared = StandingsImportPreparation.Create(batch, season, participants);
        Assert.Equal(20, prepared.Rows.Count);
        Assert.All(prepared.Rows, row => Assert.Same(prepared.Snapshot, row.Snapshot));
        Assert.Equal(-4, prepared.Rows[0].Points);
        Assert.Equal("TOTAL", prepared.Snapshot.TableType);
        Assert.Equal("REGULAR_SEASON", prepared.Snapshot.Scope);
        Assert.Equal("REGULAR_SEASON", prepared.Snapshot.Stage);
        Assert.Null(prepared.Snapshot.Group);
        Assert.Equal("2502", prepared.Snapshot.ProviderSeasonId);
        Assert.Equal("2021", prepared.Snapshot.ProviderCompetitionId);
        Assert.Equal(2026, prepared.Snapshot.QueryYear);
    }

    [Fact]
    public void PreparationRequiresCompleteDistinctExistingSeasonMemberships()
    {
        var batch = Normalize(Fixture());
        var (season, participants) = Canonical(batch);
        participants.Remove("1");
        Assert.Throws<ArgumentException>(() => StandingsImportPreparation.Create(batch, season, participants));
        (_, participants) = Canonical(batch);
        var different = new Season(season.Competition, "other", batch.SeasonStart, batch.SeasonEnd);
        participants["1"] = new(different, new FootballTeam("Wrong season"));
        Assert.Throws<ArgumentException>(() => StandingsImportPreparation.Create(batch, season, participants));
    }

    [Fact]
    public void InternalStagingAddsOnlySnapshotAndRowsWithoutDatabaseAccess()
    {
        var batch = Normalize(Fixture());
        var (season, participants) = Canonical(batch);
        var prepared = StandingsImportPreparation.Create(batch, season, participants);
        var guard = new RejectConnection();
        using var context = Context(guard);
        new EfStandingsImportStore(context).StagePrepared(prepared);
        Assert.Equal(21, context.ChangeTracker.Entries().Count(entry => entry.State == EntityState.Added));
        Assert.All(context.ChangeTracker.Entries().Where(entry => entry.Entity is Season or Competition or Sport or FootballTeam),
            entry => Assert.Equal(EntityState.Unchanged, entry.State));
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void InternalStagingRejectsMalformedPreparationBeforeTracking()
    {
        var batch = Normalize(Fixture());
        var (season, participants) = Canonical(batch);
        var prepared = StandingsImportPreparation.Create(batch, season, participants);
        var guard = new RejectConnection();
        using var context = Context(guard);
        var store = new EfStandingsImportStore(context);
        Assert.Throws<ArgumentException>(() => store.StagePrepared(prepared with { Rows = prepared.Rows.Take(19).ToArray() }));
        var legacy = new FootballStandingSnapshot(season, "football-data.org", Retrieved, "TOTAL", "REGULAR_SEASON");
        Assert.Throws<ArgumentException>(() => store.StagePrepared(prepared with { Snapshot = legacy }));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public async Task ApplyGateBlocksBeforeAnyDatabaseAccess()
    {
        var guard = new RejectConnection();
        await using var context = Context(guard);
        var store = new EfStandingsImportStore(context);
        Assert.False(EfStandingsImportStore.ApplySafetyVerified);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.PersistPreparedAsync(null!));
        Assert.Equal(0, guard.Attempts);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task InvalidAndCancelledPreparationNeverConnects()
    {
        var guard = new RejectConnection();
        await using var context = Context(guard);
        var store = new EfStandingsImportStore(context);
        await Assert.ThrowsAsync<ArgumentException>(() => store.PrepareAsync(Normalize(Fixture()) with { Rows = [] }));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.PrepareAsync(Normalize(Fixture()), cancelled.Token));
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void IdentityQueriesTranslateOfflineWithProfileIsolationAndBoundedLookahead()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        var store = new EfStandingsImportStore(context);
        var seasons = store.BuildSeasonQuery().Take(2).ToQueryString();
        var members = store.BuildParticipantQuery(Guid.NewGuid(), ["1", "2"]).Take(21).ToQueryString();
        Assert.Contains("football-data.org", seasons);
        Assert.Contains("competition:PL/season:2026", seasons);
        Assert.Contains("2502", seasons);
        Assert.Contains("2021", seasons);
        Assert.Contains("LIMIT", seasons);
        Assert.Contains("competition:PL", members);
        Assert.Contains("season_teams", members);
        Assert.Contains("LIMIT", members);
        Assert.Equal(0, guard.Attempts);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static NormalizedStandings Normalize(string json) => new FootballDataStandingsNormalizer().Normalize(json, 2026, Retrieved);
    private static string Fixture() => JsonSerializer.Serialize(new
    {
        competition = new { id = 2021, code = "PL" },
        season = new { id = 2502, startDate = "2026-08-21", endDate = "2027-05-30" },
        standings = new[] { new { type = "TOTAL", stage = "REGULAR_SEASON", group = (string?)null,
            table = Enumerable.Range(1, 20).Select(position => new { position, team = new { id = position, name = "Synthetic team" },
                playedGames = 0, won = 0, draw = 0, lost = 0, goalsFor = 0, goalsAgainst = 0, goalDifference = 0, points = -4 }).ToArray() } }
    });

    private static (Season, Dictionary<string, FootballSeasonTeam>) Canonical(NormalizedStandings batch)
    {
        var season = new Season(new Competition(new Sport("football", "Football"), "PL", "Premier League"),
            "2026/27", batch.SeasonStart, batch.SeasonEnd);
        return (season, batch.Rows.ToDictionary(row => row.ProviderTeamId,
            row => new FootballSeasonTeam(season, new FootballTeam("Synthetic " + row.ProviderTeamId)), StringComparer.Ordinal));
    }

    private static SportStatsDbContext Context(RejectConnection guard) => new(new DbContextOptionsBuilder<SportStatsDbContext>()
        .UseNpgsql("Host=offline.invalid;Database=synthetic;Username=synthetic;Password=synthetic").AddInterceptors(guard).Options);
    private sealed class RejectConnection : DbConnectionInterceptor
    {
        public int Attempts { get; private set; }
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        { Attempts++; throw new InvalidOperationException("Offline test forbids connection."); }
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
        { Attempts++; throw new InvalidOperationException("Offline test forbids connection."); }
    }
}
