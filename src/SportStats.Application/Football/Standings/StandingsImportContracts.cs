using SportStats.Domain.Football;
using SportStats.Domain.Platform;

namespace SportStats.Application.Football.Standings;

/// <summary>Admission is deliberately limited to the user-validated provider profile.</summary>
public static class FootballDataStandingsProfile
{
    public const string ProviderKey = "football-data.org";
    public const string CompetitionScope = "competition:PL";
    public const string SeasonScope = "competition:PL/season:2026";
    public const string CompetitionId = "2021";
    public const string SeasonId = "2502";
    public const int QueryYear = 2026;
}

public sealed record NormalizedStanding(int Position, string ProviderTeamId, int Played, int Wins,
    int Draws, int Losses, int GoalsFor, int GoalsAgainst, int GoalDifference, int Points);

public sealed record NormalizedStandings(DateTime RetrievedAtUtc, DateOnly SeasonStart, DateOnly SeasonEnd,
    IReadOnlyList<NormalizedStanding> Rows);

public interface IStandingsPayloadNormalizer
{
    NormalizedStandings Normalize(string json, int queryYear, DateTime retrievedAtUtc);
}

public sealed record PreparedStandingsImport(FootballStandingSnapshot Snapshot,
    IReadOnlyList<FootballStandingRow> Rows);

public interface IStandingsImportStore
{
    Task<PreparedStandingsImport> PrepareAsync(NormalizedStandings input, CancellationToken cancellationToken = default);
    Task PersistPreparedAsync(PreparedStandingsImport prepared, CancellationToken cancellationToken = default);
}

/// <summary>Pure bounded assembly after existing provider identities have been resolved.</summary>
public static class StandingsImportPreparation
{
    public static PreparedStandingsImport Create(NormalizedStandings input, Season season,
        IReadOnlyDictionary<string, FootballSeasonTeam> participants)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(season);
        ArgumentNullException.ThrowIfNull(participants);
        var rows = input.Rows?.Take(21).ToArray() ?? throw new ArgumentException("Standings rows are required.");
        if (input.RetrievedAtUtc.Kind != DateTimeKind.Utc || input.SeasonStart.Year != 2026
            || input.SeasonEnd <= input.SeasonStart || rows.Length != 20 || rows.Any(x => x is null)
            || season.Competition.Code != "PL" || season.Competition.Sport.Code != "football"
            || season.StartDate != input.SeasonStart || season.EndDate != input.SeasonEnd
            || rows.Select(x => x.Position).Distinct().Count() != 20
            || rows.Select(x => x.ProviderTeamId).Distinct(StringComparer.Ordinal).Count() != 20
            || !rows.Select(x => x.Position).Order().SequenceEqual(Enumerable.Range(1, 20)))
            throw new ArgumentException("Standings do not match the verified competition-season profile.");

        foreach (var row in rows)
        {
            if (!long.TryParse(row.ProviderTeamId, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0
                || row.ProviderTeamId != id.ToString(System.Globalization.CultureInfo.InvariantCulture)
                || row.Played < 0 || row.Wins < 0 || row.Draws < 0 || row.Losses < 0
                || row.GoalsFor < 0 || row.GoalsAgainst < 0
                || (long)row.Played != (long)row.Wins + row.Draws + row.Losses
                || (long)row.GoalDifference != (long)row.GoalsFor - row.GoalsAgainst
                || !participants.TryGetValue(row.ProviderTeamId, out var participant)
                || participant.SeasonId != season.Id)
                throw new ArgumentException("Standings statistics or canonical participants are invalid.");
        }
        if (rows.Select(x => participants[x.ProviderTeamId].TeamId).Distinct().Count() != 20)
            throw new ArgumentException("Provider teams must resolve to distinct canonical teams.");

        var snapshot = new FootballStandingSnapshot(season, FootballDataStandingsProfile.ProviderKey,
            input.RetrievedAtUtc, "TOTAL", "REGULAR_SEASON", stage: "REGULAR_SEASON", group: null,
            providerCompetitionId: FootballDataStandingsProfile.CompetitionId,
            providerSeasonId: FootballDataStandingsProfile.SeasonId, queryYear: 2026);
        var entities = rows.Select(row => new FootballStandingRow(snapshot, participants[row.ProviderTeamId], row.Position,
            row.Played, row.Wins, row.Draws, row.Losses, row.GoalsFor, row.GoalsAgainst,
            row.GoalDifference, row.Points)).ToArray();
        return new(snapshot, Array.AsReadOnly(entities));
    }
}
