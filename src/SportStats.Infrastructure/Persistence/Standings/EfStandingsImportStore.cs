using Microsoft.EntityFrameworkCore;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;

namespace SportStats.Infrastructure.Persistence.Standings;

/// <summary>Bounded read-only preparation. Public persistence remains disabled pending guarded atomicity verification.</summary>
public sealed class EfStandingsImportStore(SportStatsDbContext context) : IStandingsImportStore
{
    internal static bool ApplySafetyVerified => false;

    public async Task<PreparedStandingsImport> PrepareAsync(NormalizedStandings input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        cancellationToken.ThrowIfCancellationRequested();
        if (context.ChangeTracker.Entries().Any())
            throw new InvalidOperationException("Standings preparation requires an empty dedicated context.");
        // Copy caller-owned collections before awaiting; cap all materialization independently of input.
        var rows = input.Rows?.Take(21).ToArray() ?? throw new ArgumentException("Standings rows are required.");
        if (rows.Length != 20 || rows.Any(row => row is null)
            || input.SeasonStart.Year != 2026 || input.SeasonEnd <= input.SeasonStart
            || input.RetrievedAtUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Standings do not match the verified profile.");
        var copy = input with { Rows = Array.AsReadOnly(rows) };
        var seasons = await BuildSeasonQuery().Take(2).ToArrayAsync(cancellationToken);
        if (seasons.Length != 1) throw new InvalidOperationException("An unambiguous existing provider competition-season mapping is required.");
        var season = seasons[0];
        var teamIds = rows.Select(row => row.ProviderTeamId).ToArray();
        var participants = await BuildParticipantQuery(season.Id, teamIds).Take(21).ToArrayAsync(cancellationToken);
        if (participants.Length != 20 || participants.Select(item => item.ExternalId).Distinct(StringComparer.Ordinal).Count() != 20)
            throw new InvalidOperationException("Every provider team requires one existing canonical season membership.");
        return StandingsImportPreparation.Create(copy, season,
            participants.ToDictionary(item => item.ExternalId, item => item.Participant, StringComparer.Ordinal));
    }

    public Task PersistPreparedAsync(PreparedStandingsImport prepared, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        throw new InvalidOperationException("Standings apply is disabled pending guarded PostgreSQL atomicity verification.");
    }

    // Staging only: never opens a connection, saves or commits. Future operational persistence
    // requires separately verified target/role checks, identity revalidation and atomicity.
    // No host or CLI registers a writer that can call this internal seam.
    internal void StagePrepared(PreparedStandingsImport prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        if (context.ChangeTracker.Entries().Any()) throw new InvalidOperationException("Standings staging requires an empty dedicated context.");
        var snapshot = prepared.Snapshot;
        var rows = prepared.Rows?.Take(21).ToArray() ?? throw new ArgumentException("Prepared rows are required.");
        if (snapshot is null || snapshot.ProviderKey != FootballDataStandingsProfile.ProviderKey
            || snapshot.TableType != "TOTAL" || snapshot.Scope != "REGULAR_SEASON" || snapshot.Stage != "REGULAR_SEASON"
            || snapshot.Group is not null || snapshot.ProviderCompetitionId != FootballDataStandingsProfile.CompetitionId
            || snapshot.ProviderSeasonId != FootballDataStandingsProfile.SeasonId || snapshot.QueryYear != 2026
            || snapshot.Season.StartDate?.Year != 2026 || snapshot.Season.EndDate is null || snapshot.Season.EndDate <= snapshot.Season.StartDate
            || snapshot.Season.Competition.Code != "PL" || snapshot.Season.Competition.Sport.Code != "football"
            || rows.Length != 20 || rows.Any(row => row is null)
            || !rows.Select(row => row.Position).Order().SequenceEqual(Enumerable.Range(1, 20))
            || rows.Select(row => row.TeamId).Distinct().Count() != 20)
            throw new ArgumentException("Prepared standings do not match the verified profile.");
        foreach (var row in rows)
            if (!ReferenceEquals(row.Snapshot, snapshot) || row.SnapshotId != snapshot.Id || row.SeasonId != snapshot.SeasonId
                || row.Played is null or < 0 || row.Wins is null or < 0 || row.Draws is null or < 0 || row.Losses is null or < 0
                || row.GoalsFor is null or < 0 || row.GoalsAgainst is null or < 0 || row.GoalDifference is null || row.Points is null
                || (long)row.Played != (long)row.Wins + row.Draws + row.Losses
                || (long)row.GoalDifference != (long)row.GoalsFor - row.GoalsAgainst)
                throw new ArgumentException("Prepared statistics or snapshot relationships are invalid.");

        context.Attach(snapshot.Season);
        foreach (var row in rows) context.Entry(row.Team).State = EntityState.Unchanged;
        context.Entry(snapshot).State = EntityState.Added;
        foreach (var row in rows) context.Entry(row).State = EntityState.Added;
    }

    internal IQueryable<Season> BuildSeasonQuery() =>
        from mapping in context.SeasonExternalIdentities.AsNoTracking()
        join season in context.Seasons.AsNoTracking().Include(item => item.Competition).ThenInclude(item => item.Sport)
            on mapping.SeasonId equals season.Id
        join competitionMapping in context.CompetitionExternalIdentities.AsNoTracking()
            on season.CompetitionId equals competitionMapping.CompetitionId
        where mapping.ProviderKey == FootballDataStandingsProfile.ProviderKey
            && mapping.IdentityScope == FootballDataStandingsProfile.SeasonScope
            && mapping.ExternalId == FootballDataStandingsProfile.SeasonId
            && competitionMapping.ProviderKey == FootballDataStandingsProfile.ProviderKey
            && competitionMapping.IdentityScope == FootballDataStandingsProfile.CompetitionScope
            && competitionMapping.ExternalId == FootballDataStandingsProfile.CompetitionId
            && season.Competition.Code == "PL" && season.Competition.Sport.Code == "football"
        select season;

    internal IQueryable<ParticipantMapping> BuildParticipantQuery(Guid seasonId, string[] externalIds) =>
        from mapping in context.FootballTeamExternalIdentities.AsNoTracking()
        join participant in context.FootballSeasonTeams.AsNoTracking().Include(item => item.Team)
            on mapping.TeamId equals participant.TeamId
        where participant.SeasonId == seasonId
            && mapping.ProviderKey == FootballDataStandingsProfile.ProviderKey
            && mapping.IdentityScope == FootballDataStandingsProfile.CompetitionScope
            && externalIds.Contains(mapping.ExternalId)
        select new ParticipantMapping(mapping.ExternalId, participant);

    internal sealed record ParticipantMapping(string ExternalId, FootballSeasonTeam Participant);
}
