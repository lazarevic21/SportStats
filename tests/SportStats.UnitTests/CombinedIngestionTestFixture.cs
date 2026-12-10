using System.Globalization;
using System.Text.Json;
using SportStats.Application.Football.Coverage;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;

namespace SportStats.UnitTests;

/// <summary>Entirely synthetic identities and observations; never provider or authority evidence.</summary>
internal sealed class CombinedIngestionTestFixture
{
    internal static readonly DateTime Now = new(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);
    internal static Guid Id(int number) => Guid.Parse($"10000000-0000-0000-0000-{number:D12}");
    internal Season Season { get; }
    internal FootballSeasonTeam[] Participants { get; }
    internal FootballMatch[] Matches { get; }
    internal FixtureIdentity[] Fixtures { get; }
    internal string MatchJson { get; }
    internal string StandingsJson { get; }
    internal SourceCaptureMetadata Capture { get; } = new(Now.AddMinutes(-2), Now.AddMinutes(-1));
    internal SourcePreservingMatches Projection => SourcePreservingMatchProjection.Project(MatchJson, Capture);
    internal NormalizedStandings Standings { get; }

    internal CombinedIngestionTestFixture()
    {
        Season = new(Id(1001), new Competition(Id(1000), new Sport("football", "Football"), "PL", "Premier League"),
            "2026/27", new(2026, 8, 21), new(2027, 5, 30));
        Participants = Enumerable.Range(1, 20).Select(i => new FootballSeasonTeam(Season, new FootballTeam(Id(i), $"Synthetic {i}"))).ToArray();
        var pairs = (from home in Participants from away in Participants where home.TeamId != away.TeamId select (home, away)).ToArray();
        Matches = pairs.Select((pair, index) => new FootballMatch(Id(2000 + index), Season, pair.home, pair.away)).ToArray();
        Fixtures = pairs.Select((pair, index) => new FixtureIdentity((index + 1).ToString(CultureInfo.InvariantCulture), Matches[index].Id,
            (Array.IndexOf(Participants, pair.home) + 1).ToString(CultureInfo.InvariantCulture),
            (Array.IndexOf(Participants, pair.away) + 1).ToString(CultureInfo.InvariantCulture), pair.home.TeamId, pair.away.TeamId)).ToArray();
        var competition = new { id = 2021, code = "PL" };
        var season = new { id = 2502, startDate = "2026-08-21", endDate = "2027-05-30" };
        MatchJson = JsonSerializer.Serialize(new
        {
            competition,
            filters = new { season = 2026 },
            matches = Fixtures.Select((fixture, index) => new
            {
                id = index + 1,
                competition,
                season,
                homeTeam = new { id = int.Parse(fixture.ProviderHomeTeamId, CultureInfo.InvariantCulture) },
                awayTeam = new { id = int.Parse(fixture.ProviderAwayTeamId, CultureInfo.InvariantCulture) },
                utcDate = (index < 80 ? Now.AddDays(-1) : Now.AddDays(1)).ToString("O", CultureInfo.InvariantCulture),
                status = index < 80 ? "FINISHED" : "TIMED",
                stage = "REGULAR_SEASON",
                group = (string?)null,
                score = new { duration = index < 80 ? "REGULAR" : null, fullTime = new { home = index < 80 ? (int?)0 : null, away = index < 80 ? (int?)0 : null } }
            })
        });
        var rows = Participants.Select((team, index) =>
        {
            var played = Fixtures.Take(80).Count(fixture => fixture.HomeTeamId == team.TeamId || fixture.AwayTeamId == team.TeamId);
            return new NormalizedStanding(index + 1, (index + 1).ToString(CultureInfo.InvariantCulture), played, 0, played, 0, 0, 0, 0, played);
        }).ToArray();
        Standings = new(Capture.RetrievedAtUtc, Season.StartDate!.Value, Season.EndDate!.Value, rows);
        StandingsJson = JsonSerializer.Serialize(new
        {
            competition,
            season,
            standings = new[] { new { type = "TOTAL", stage = "REGULAR_SEASON", group = (string?)null,
                table = rows.Select(row => new { position = row.Position, team = new { id = int.Parse(row.ProviderTeamId, CultureInfo.InvariantCulture) },
                    playedGames = row.Played, won = row.Wins, draw = row.Draws, lost = row.Losses,
                    goalsFor = row.GoalsFor, goalsAgainst = row.GoalsAgainst, goalDifference = row.GoalDifference, points = row.Points }) } }
        });
    }
}
