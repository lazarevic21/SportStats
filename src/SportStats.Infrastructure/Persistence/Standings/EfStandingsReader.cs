using Microsoft.EntityFrameworkCore;
using SportStats.Application.Football.Standings;

namespace SportStats.Infrastructure.Persistence.Standings;

public sealed class EfStandingsReader(SportStatsDbContext context) : IStandingsReader
{
    public async Task<StandingsPageResponse> ReadAsync(StandingsPageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = await BuildQuery(request).SingleOrDefaultAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return CreatePage(snapshot, request);
    }

    internal static StandingsPageResponse CreatePage(SnapshotPage? snapshot, StandingsPageRequest request)
    {
        if (snapshot is null)
            return new(request.SeasonId, null, Array.Empty<StandingRowResponse>(), request.Page, request.PageSize, false);

        var hasNextPage = snapshot.Items.Count > request.PageSize;
        if (hasNextPage) snapshot.Items.RemoveAt(snapshot.Items.Count - 1);
        return new(request.SeasonId, snapshot.Snapshot, snapshot.Items.AsReadOnly(),
            request.Page, request.PageSize, hasNextPage);
    }

    // Only the validated PL 2026 overall profile is supported; never combine/fall back across scopes.
    // A correlated collection retains snapshot metadata even when the requested page is empty.
    internal IQueryable<SnapshotPage> BuildQuery(StandingsPageRequest request) =>
        context.FootballStandingSnapshots.AsNoTracking().AsSingleQuery()
            .Where(x => x.SeasonId == request.SeasonId
                && x.ProviderKey == "football-data.org" && x.ProviderCompetitionId == "2021"
                && x.ProviderSeasonId == "2502" && x.QueryYear == 2026
                && x.TableType == "TOTAL" && x.Scope == "REGULAR_SEASON"
                && x.Stage == "REGULAR_SEASON" && x.Group == null
                && x.Season.Competition.Code == "PL" && x.Season.Competition.Sport.Code == "football"
                && x.Season.StartDate.HasValue && x.Season.StartDate.Value.Year == 2026)
            .OrderByDescending(x => x.RetrievedAtUtc).ThenByDescending(x => x.Id)
            .Take(1)
            .Select(x => new SnapshotPage(
                new StandingsSnapshotResponse(x.Id, x.ProviderKey, x.RetrievedAtUtc, x.TableType, x.Scope,
                    x.Stage, x.Group, x.ProviderCompetitionId, x.ProviderSeasonId, x.QueryYear),
                context.FootballStandingRows.AsNoTracking()
                    .Where(row => row.SnapshotId == x.Id)
                    .OrderBy(row => row.Position).ThenBy(row => row.TeamId)
                    .Skip(request.Offset).Take(request.PageSize + 1)
                    .Select(row => new StandingRowResponse(row.Position,
                        new StandingsTeamResponse(row.TeamId, row.Team.Name),
                        row.Played, row.Wins, row.Draws, row.Losses, row.GoalsFor, row.GoalsAgainst,
                        row.GoalDifference, row.Points)).ToList()));

    internal sealed record SnapshotPage(StandingsSnapshotResponse Snapshot, List<StandingRowResponse> Items);
}
