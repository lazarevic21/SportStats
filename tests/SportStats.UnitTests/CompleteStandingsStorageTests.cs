using Microsoft.EntityFrameworkCore;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.Persistence;
using Xunit;

namespace SportStats.UnitTests;

public sealed class CompleteStandingsStorageTests
{
    [Fact]
    public void LegacyConstructorsLeaveStatisticsAndSourceDetailsUnknown()
    {
        var (snapshot, participant) = Fixture();
        var row = new FootballStandingRow(snapshot, participant, 1);
        Assert.All(new[] { row.Played, row.Wins, row.Draws, row.Losses, row.GoalsFor,
            row.GoalsAgainst, row.GoalDifference, row.Points }, value => Assert.Null(value));
        Assert.Null(snapshot.Stage);
        Assert.Null(snapshot.Group);
        Assert.Null(snapshot.ProviderCompetitionId);
        Assert.Null(snapshot.ProviderSeasonId);
        Assert.Null(snapshot.QueryYear);
    }

    [Fact]
    public void SuppliedStatisticsPreserveNegativeAdjustedPointsAndGoalDifference()
    {
        var (snapshot, participant) = Fixture();
        var row = new FootballStandingRow(snapshot, participant, 20, 3, 0, 1, 2, 1, 5, -4, -2);
        Assert.Equal(3, row.Played);
        Assert.Equal(-4, row.GoalDifference);
        Assert.Equal(-2, row.Points);
    }

    [Theory]
    [InlineData(-1, null, null, null, null, null)]
    [InlineData(null, -1, null, null, null, null)]
    [InlineData(null, null, -1, null, null, null)]
    [InlineData(null, null, null, -1, null, null)]
    [InlineData(null, null, null, null, -1, null)]
    [InlineData(null, null, null, null, null, -1)]
    public void NegativeNonnegativeStatisticsAreRejected(int? played, int? wins, int? draws,
        int? losses, int? goalsFor, int? goalsAgainst)
    {
        var (snapshot, participant) = Fixture();
        Assert.Throws<ArgumentOutOfRangeException>(() => new FootballStandingRow(snapshot, participant,
            1, played, wins, draws, losses, goalsFor, goalsAgainst));
    }

    [Fact]
    public void ArithmeticValidationDoesNotOverflowOrInferMissingValues()
    {
        var (snapshot, participant) = Fixture();
        Assert.Throws<ArgumentException>(() => new FootballStandingRow(snapshot, participant, 1,
            int.MaxValue, int.MaxValue, int.MaxValue, 1));
        Assert.Throws<ArgumentException>(() => new FootballStandingRow(snapshot, participant, 1,
            goalsFor: 0, goalsAgainst: 2, goalDifference: 2));
        var partial = new FootballStandingRow(snapshot, participant, 1, wins: 2, points: 100);
        Assert.Null(partial.Played);
        Assert.Equal(100, partial.Points);
    }

    [Fact]
    public void SnapshotRetainsExplicitSourceDimensions()
    {
        var (legacy, _) = Fixture();
        var snapshot = new FootballStandingSnapshot(legacy.Season, "football-data.org", DateTime.UtcNow,
            "TOTAL", "REGULAR_SEASON", "REGULAR_SEASON", null, "2021", "2502", 2026);
        Assert.Equal("REGULAR_SEASON", snapshot.Stage);
        Assert.Null(snapshot.Group);
        Assert.Equal("2021", snapshot.ProviderCompetitionId);
        Assert.Equal("2502", snapshot.ProviderSeasonId);
        Assert.Equal(2026, snapshot.QueryYear);
    }

    [Fact]
    public void EfModelMapsStatisticsAndSourceDimensionsAsNullableWithoutDefaults()
    {
        using var context = new SportStatsDesignTimeDbContextFactory().CreateDbContext([]);
        var row = context.Model.FindEntityType(typeof(FootballStandingRow))!;
        foreach (var name in new[] { "Played", "Wins", "Draws", "Losses", "GoalsFor", "GoalsAgainst", "GoalDifference", "Points" })
        {
            var property = row.FindProperty(name)!;
            Assert.True(property.IsNullable);
            Assert.Null(property.FindAnnotation("Relational:DefaultValue"));
        }
        var snapshot = context.Model.FindEntityType(typeof(FootballStandingSnapshot))!;
        foreach (var name in new[] { "Stage", "Group", "ProviderCompetitionId", "ProviderSeasonId", "QueryYear" })
            Assert.True(snapshot.FindProperty(name)!.IsNullable);
        Assert.Contains(row.GetIndexes(), index => index.Properties.Select(p => p.Name)
            .SequenceEqual(new[] { "SnapshotId", "Position", "TeamId" }));
        Assert.Null(context.Database.GetConnectionString());
    }

    private static (FootballStandingSnapshot, FootballSeasonTeam) Fixture()
    {
        var season = new Season(new Competition(new Sport("football", "Football"), "PL", "Premier League"), "2026/27");
        return (new FootballStandingSnapshot(season, "provider", DateTime.UtcNow, "total", "all"),
            new FootballSeasonTeam(season, new FootballTeam("Synthetic FC")));
    }
}
