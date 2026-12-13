namespace SportStats.Application.Football.Ingestion;

/// <summary>Read-only standings transport for explicit-season provider validation.</summary>
public interface IFootballStandingsClient
{
    Task<FootballDataResponse> GetStandingsAsync(string competitionCode, int season,
        CancellationToken cancellationToken = default);
}
