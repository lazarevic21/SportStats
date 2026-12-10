using SportStats.Application.Competitions;

namespace SportStats.Application.Football.Standings;

/// <summary>Reads the latest persisted standings snapshot for a season without changing state.</summary>
public interface IStandingsReader
{
    Task<StandingsPageResponse> ReadAsync(StandingsPageRequest request,
        CancellationToken cancellationToken = default);
}

public sealed record StandingsTeamResponse(Guid Id, string Name);

public sealed record StandingRowResponse(int Position, StandingsTeamResponse Team,
    int? Played = null, int? Wins = null, int? Draws = null, int? Losses = null,
    int? GoalsFor = null, int? GoalsAgainst = null, int? GoalDifference = null, int? Points = null)
{
    public string StatisticsAvailability => new[] { Played, Wins, Draws, Losses, GoalsFor, GoalsAgainst, GoalDifference, Points }
        .All(x => x.HasValue) ? "available"
        : new[] { Played, Wins, Draws, Losses, GoalsFor, GoalsAgainst, GoalDifference, Points }.Any(x => x.HasValue)
            ? "partial" : "unavailable";

    // Canonical match coverage and score provenance have not been established for this snapshot.
    public StandingsFormResponse RecentForm => new("unavailable", "match_coverage_unverified", null);
}

public sealed record StandingsFormResultResponse(Guid MatchId, DateTime KickoffUtc, string Result);
public sealed record StandingsFormResponse(string Availability, string Reason,
    IReadOnlyList<StandingsFormResultResponse>? Results);

public sealed record StandingsSnapshotResponse(Guid Id, string ProviderKey, DateTime RetrievedAtUtc,
    string TableType, string Scope, string? Stage = null, string? Group = null,
    string? ProviderCompetitionId = null, string? ProviderSeasonId = null, int? QueryYear = null)
{
    public string PointsAuthority => "unverified";
    public string Coverage => "unverified";
    public string Freshness => "unverified";
    public DateTime? ProviderUpdatedAtUtc => null;
}

public sealed record StandingsPageResponse(Guid SeasonId, StandingsSnapshotResponse? Snapshot,
    IReadOnlyList<StandingRowResponse> Items, int Page, int PageSize, bool HasNextPage);

/// <summary>Validated season identifier and bounded, one-based offset pagination.</summary>
public sealed class StandingsPageRequest
{
    public const int DefaultPage = CompetitionPageRequest.DefaultPage;
    public const int DefaultPageSize = CompetitionPageRequest.DefaultPageSize;
    public const int MaximumPageSize = CompetitionPageRequest.MaximumPageSize;

    public StandingsPageRequest(Guid seasonId, int page = DefaultPage, int pageSize = DefaultPageSize)
    {
        if (seasonId == Guid.Empty)
            throw new ArgumentException("A season identifier is required.", nameof(seasonId));

        var pagination = new CompetitionPageRequest(page, pageSize);
        SeasonId = seasonId;
        Page = pagination.Page;
        PageSize = pagination.PageSize;
        Offset = pagination.Offset;
    }

    public Guid SeasonId { get; }
    public int Page { get; }
    public int PageSize { get; }
    public int Offset { get; }
}
