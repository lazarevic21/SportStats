using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SportStats.Application.Football.Standings;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.Standings;

namespace SportStats.ControlledIngestion;

/// <summary>Counts of the PL 2026 bootstrap identities, visible to the trial reader (no teams or matches table).</summary>
internal sealed record BootstrapCounts(int Competitions, int Seasons, int Teams, int SeasonTeams, int Matches, int States)
{
    internal bool Complete => Competitions == 1 && Seasons == 1 && Teams == 20 && SeasonTeams == 20 && Matches == 380;
    internal bool None => Competitions == 0 && Seasons == 0 && Teams == 0 && SeasonTeams == 0 && Matches == 0;
}

/// <summary>D-P5-7: the deciding lookups run as sportstats_trial_reader, in a READ ONLY transaction.</summary>
internal interface IReaderDatabase
{
    Task VerifyTargetAsync(CancellationToken token);
    Task<BootstrapCounts> CountBootstrapAsync(CancellationToken token);
    Task<IReadOnlyList<BatchRecord>> FindBatchesAsync(Guid stateId, string idempotencyKey, CancellationToken token);
    /// <summary>E1, P5-7 only: the internal reader and, separately, the versions it must agree with.</summary>
    Task<RecentFormEvidence?> ReadRecentFormAsync(Guid stateId, CancellationToken token);
}

/// <summary>Every query the reader can run. EfReaderDatabase gets no context, only these, so the offline test that
/// enumerates them covers all reader SQL. Reader grants allow no teams or matches table.</summary>
internal sealed class ReaderQueries(SportStatsDbContext context)
{
    private const string Provider = FootballDataStandingsProfile.ProviderKey;

    internal IQueryable<Guid> Competitions() => context.CompetitionExternalIdentities.AsNoTracking().Where(x => x.ProviderKey == Provider
        && x.IdentityScope == FootballDataStandingsProfile.CompetitionScope).Select(x => x.CompetitionId);
    internal IQueryable<Guid> Seasons() => context.SeasonExternalIdentities.AsNoTracking().Where(x => x.ProviderKey == Provider
        && x.IdentityScope == FootballDataStandingsProfile.SeasonScope).Select(x => x.SeasonId);
    internal IQueryable<Guid> Teams() => context.FootballTeamExternalIdentities.AsNoTracking().Where(x => x.ProviderKey == Provider
        && x.IdentityScope == FootballDataStandingsProfile.CompetitionScope).Select(x => x.TeamId);
    internal IQueryable<Guid> SeasonTeams(Guid seasonId) => context.FootballSeasonTeams.AsNoTracking()
        .Where(x => x.SeasonId == seasonId).Select(x => x.TeamId);
    internal IQueryable<Guid> Matches() => context.FootballMatchExternalIdentities.AsNoTracking().Where(x => x.ProviderKey == Provider
        && x.IdentityScope == FootballDataStandingsProfile.SeasonScope).Select(x => x.MatchId);
    internal IQueryable<Guid> States() => context.FootballSeasonIngestionStates.AsNoTracking().Select(x => x.Id);
    /// <summary>The state's current checkpoint.</summary>
    internal IQueryable<RecentFormCheckpoint> Checkpoints(Guid stateId) =>
        from state in context.FootballSeasonIngestionStates.AsNoTracking()
        join checkpoint in context.FootballCoverageCheckpoints.AsNoTracking() on state.CurrentCheckpointId equals (Guid?)checkpoint.Id
        where state.Id == stateId
        select new RecentFormCheckpoint(checkpoint.Id, checkpoint.SnapshotId, state.CompetitionId, state.SeasonId,
            checkpoint.CutoffUtc, checkpoint.VerifiedAtUtc, checkpoint.ExpiresAtUtc);
    /// <summary>The calculator's input, read without the reader's own SQL.</summary>
    internal IQueryable<RecentFormVersion> Versions(Guid checkpointId) =>
        from member in context.FootballCheckpointMatches.AsNoTracking()
        join version in context.FootballMatchVersions.AsNoTracking() on member.MatchVersionId equals version.Id
        where member.CheckpointId == checkpointId
        select new RecentFormVersion(version.MatchId, version.ProviderMatchId, version.HomeTeamId, version.AwayTeamId,
            version.KickoffUtc, version.Status, version.HomeGoals, version.AwayGoals, version.Duration);
    internal IQueryable<BatchRecord> Batches(Guid stateId, string idempotencyKey) => context.FootballIngestionBatches.AsNoTracking()
        .Where(x => x.StateId == stateId && x.IdempotencyKey == idempotencyKey)
        .Select(x => new BatchRecord(x.Id, x.RequestFingerprint, x.FinalGeneration, x.Outcome));
}

internal sealed class EfReaderDatabase(string connectionString) : IReaderDatabase
{
    private SportStatsDbContext NewContext() => new(new DbContextOptionsBuilder<SportStatsDbContext>()
        .UseNpgsql(connectionString, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "platform"))
        .EnableSensitiveDataLogging(false).EnableDetailedErrors(false).Options);

    public async Task VerifyTargetAsync(CancellationToken token)
    {
        await using var context = NewContext();
        await context.Database.OpenConnectionAsync(token);
        await TargetConfiguration.VerifyServerIdentityAsync((NpgsqlConnection)context.Database.GetDbConnection(), null,
            TargetRole.TrialReader, token);
    }

    private Task<T> ReadOnlyAsync<T>(Func<ReaderQueries, CancellationToken, Task<T>> read, CancellationToken token) =>
        ReadOnlyWithReaderAsync((queries, _, ct) => read(queries, ct), token);

    private async Task<T> ReadOnlyWithReaderAsync<T>(Func<ReaderQueries, EfRecentFormReader, CancellationToken, Task<T>> read,
        CancellationToken token)
    {
        await using var context = NewContext();
        await context.Database.OpenConnectionAsync(token);
        await TargetConfiguration.VerifyServerIdentityAsync((NpgsqlConnection)context.Database.GetDbConnection(), null,
            TargetRole.TrialReader, token);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await using (var command = context.Database.GetDbConnection().CreateCommand())
        {
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = "SET TRANSACTION READ ONLY";
            await command.ExecuteNonQueryAsync(token);
        }
        try { return await read(new ReaderQueries(context), new EfRecentFormReader(context), token); }
        finally { await transaction.RollbackAsync(CancellationToken.None); }
    }

    public Task<BootstrapCounts> CountBootstrapAsync(CancellationToken token) => ReadOnlyAsync(async (queries, ct) =>
    {
        var competitions = await queries.Competitions().CountAsync(ct);
        var seasonIds = await queries.Seasons().Take(2).ToArrayAsync(ct);
        var teams = await queries.Teams().CountAsync(ct);
        var seasonTeams = seasonIds.Length == 1 ? await queries.SeasonTeams(seasonIds[0]).CountAsync(ct) : 0;
        var matches = await queries.Matches().CountAsync(ct);
        var states = await queries.States().CountAsync(ct);
        return new BootstrapCounts(competitions, seasonIds.Length, teams, seasonTeams, matches, states);
    }, token);

    public Task<IReadOnlyList<BatchRecord>> FindBatchesAsync(Guid stateId, string idempotencyKey, CancellationToken token) =>
        ReadOnlyAsync<IReadOnlyList<BatchRecord>>(async (queries, ct) =>
            await queries.Batches(stateId, idempotencyKey).Take(2).ToArrayAsync(ct), token);

    public Task<RecentFormEvidence?> ReadRecentFormAsync(Guid stateId, CancellationToken token) =>
        ReadOnlyWithReaderAsync<RecentFormEvidence?>(async (queries, reader, ct) =>
        {
            var checkpoints = await queries.Checkpoints(stateId).Take(2).ToArrayAsync(ct);
            if (checkpoints.Length != 1) return null;
            var checkpoint = checkpoints[0];
            var teams = await queries.SeasonTeams(checkpoint.SeasonId).Take(RecentFormCalculator.MaximumTeams + 1).ToArrayAsync(ct);
            var versions = await queries.Versions(checkpoint.Id).Take(RecentFormCalculator.MaximumMatches + 1).ToArrayAsync(ct);
            var evaluatedAt = RecentFormCheck.EvaluatedAt(checkpoint);
            // E1: the only call of the internal seam on real data. The public ReadAsync stays closed.
            var read = await reader.ReadCoreAsync(new StandingsPageRequest(checkpoint.SeasonId, 1, RecentFormCalculator.MaximumTeams),
                RecentFormCheck.Policy, evaluatedAt, ct);
            return new(checkpoint, teams, versions, evaluatedAt, read);
        }, token);
}
