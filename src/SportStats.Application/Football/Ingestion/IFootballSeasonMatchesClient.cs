namespace SportStats.Application.Football.Ingestion;

/// <summary>Single-season, read-only match transport; successful JSON is not coverage evidence.</summary>
public interface IFootballSeasonMatchesClient
{
    Task<FootballDataResponse> GetMatchesAsync(string competitionCode, int season,
        CancellationToken cancellationToken = default);
}
