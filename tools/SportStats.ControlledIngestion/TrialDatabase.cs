using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SportStats.Application.Football.IdentityResolution;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.InitialImport;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.CombinedIngestion;
using SportStats.Infrastructure.Persistence.InitialImport;

namespace SportStats.ControlledIngestion;

internal sealed record ScopeMatch(Guid MatchId, Guid HomeTeamId, Guid AwayTeamId);
internal sealed record ScopeState(Guid Id, long Generation, Guid? CurrentCheckpointId, Guid? ManifestBaselineId, int Batches)
{
    /// <summary>The only state row a resume may reuse: generation 0, no checkpoint, no baseline, no batch.</summary>
    internal bool Fresh => Generation == 0 && CurrentCheckpointId is null && ManifestBaselineId is null && Batches == 0;
}

/// <summary>What C3 requires of the season itself. Members counts every team of the season, mapped or not.</summary>
internal sealed record ScopeSeason(DateOnly? Start, DateOnly? End, string CompetitionCode, string SportCode, int Members);

/// <summary>Read-only picture of the PL 2026 scope on the trial database. Ids only; no names.</summary>
internal sealed record ScopeSnapshot(int CompetitionMappings, int SeasonMappings, int TeamMappings, int MatchMappings,
    Guid? CompetitionId, Guid? SeasonId, IReadOnlyDictionary<string, Guid> Teams,
    IReadOnlyDictionary<string, ScopeMatch> Matches, IReadOnlyList<ScopeState> States, ScopeSeason? Season)
{
    internal static ScopeSnapshot Nothing { get; } = new(0, 0, 0, 0, null, null,
        new Dictionary<string, Guid>(), new Dictionary<string, ScopeMatch>(), [], null);
    internal bool Empty => CompetitionMappings == 0 && SeasonMappings == 0 && TeamMappings == 0 && MatchMappings == 0 && States.Count == 0;
    internal bool MappingsComplete => CompetitionMappings == 1 && SeasonMappings == 1 && CompetitionId is not null
        && SeasonId is not null && TeamMappings == 20 && Teams.Count == 20 && MatchMappings == 380 && Matches.Count == 380;
}

internal sealed record BatchRecord(Guid Id, string? RequestFingerprint, long FinalGeneration, IngestionBatchOutcome Outcome);

/// <summary>The C3 outcome, plus whether closing the connection afterwards failed. The close cannot change the outcome.</summary>
internal sealed record CombinedRun(CombinedIngestionResult Result, bool CloseFailed);

/// <summary>Every database action the tool can take on the trial database. Only the three marked writes commit.</summary>
internal interface ITrialDatabase
{
    Task VerifyTargetAsync(CancellationToken token);
    Task<ScopeSnapshot> ReadScopeAsync(CancellationToken token);
    Task<Guid> ResolveFootballSportIdAsync(CancellationToken token);
    Task<InitialImportResult> PreviewBootstrapAsync(IdentityResolutionBatch batch, CancellationToken token);
    Task<BatchRecord?> FindBatchReadOnlyAsync(Guid stateId, string idempotencyKey, CancellationToken token);
    /// <summary>Write C1: the create-only bootstrap (E2: trial database, P5-6 only).</summary>
    Task<InitialImportResult> ApplyBootstrapAsync(IdentityResolutionBatch batch, CancellationToken token);
    /// <summary>Write C2: one season_ingestion_state row at generation 0.</summary>
    Task InsertStateAsync(Guid stateId, Guid seasonId, CancellationToken token);
    /// <summary>Write C3: the combined session.</summary>
    Task<CombinedRun> ExecuteAsync(CombinedIngestionRequest request, CombinedIngestionApprovedEvidence evidence,
        CancellationToken token);
}

/// <summary>Every method opens its own connection and verifies database, role and trial marker on it first.
/// The verification is a parameter only so offline tests can prove that order without a connection.</summary>
internal sealed class EfTrialDatabase(string connectionString, Func<SportStatsDbContext, CancellationToken, Task>? openVerified = null)
    : ITrialDatabase
{
    internal static readonly TimeSpan LockWait = TimeSpan.FromSeconds(15);
    internal static FootballIngestionScope IngestionScope => new(FootballDataStandingsProfile.ProviderKey, "TOTAL", "REGULAR_SEASON", null);

    private SportStatsDbContext NewContext() => new(new DbContextOptionsBuilder<SportStatsDbContext>()
        .UseNpgsql(connectionString, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "platform"))
        .EnableSensitiveDataLogging(false).EnableDetailedErrors(false).Options);

    private Task OpenVerifiedAsync(SportStatsDbContext context, CancellationToken token) =>
        (openVerified ?? OpenAndVerifyAsync)(context, token);

    private static async Task OpenAndVerifyAsync(SportStatsDbContext context, CancellationToken token)
    {
        await context.Database.OpenConnectionAsync(token);
        await TargetConfiguration.VerifyServerIdentityAsync((NpgsqlConnection)context.Database.GetDbConnection(), null,
            TargetRole.Ingest, token);
    }

    public async Task VerifyTargetAsync(CancellationToken token)
    {
        await using var context = NewContext();
        await OpenVerifiedAsync(context, token);
    }

    private async Task<T> ReadOnlyAsync<T>(Func<SportStatsDbContext, CancellationToken, Task<T>> read, CancellationToken token)
    {
        await using var context = NewContext();
        await OpenVerifiedAsync(context, token);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await using (var command = context.Database.GetDbConnection().CreateCommand())
        {
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = "SET TRANSACTION READ ONLY";
            await command.ExecuteNonQueryAsync(token);
        }
        try { return await read(context, token); }
        finally { await transaction.RollbackAsync(CancellationToken.None); }
    }

    public Task<ScopeSnapshot> ReadScopeAsync(CancellationToken token) => ReadOnlyAsync(ReadScopeCoreAsync, token);

    /// <summary>The season row only if it belongs to the mapped competition.</summary>
    internal static IQueryable<ScopeSeason> SeasonQuery(SportStatsDbContext context, Guid seasonId, Guid competitionId) =>
        context.Seasons.AsNoTracking().Where(x => x.Id == seasonId && x.CompetitionId == competitionId)
            .Select(x => new ScopeSeason(x.StartDate, x.EndDate, x.Competition.Code, x.Competition.Sport.Code,
                context.FootballSeasonTeams.Count(member => member.SeasonId == x.Id)));

    private static async Task<ScopeSnapshot> ReadScopeCoreAsync(SportStatsDbContext context, CancellationToken token)
    {
        const string provider = FootballDataStandingsProfile.ProviderKey;
        var competitions = await context.CompetitionExternalIdentities.AsNoTracking()
            .Where(x => x.ProviderKey == provider && x.IdentityScope == FootballDataStandingsProfile.CompetitionScope)
            .Select(x => new { x.ExternalId, x.CompetitionId }).Take(2).ToArrayAsync(token);
        var seasons = await context.SeasonExternalIdentities.AsNoTracking()
            .Where(x => x.ProviderKey == provider && x.IdentityScope == FootballDataStandingsProfile.SeasonScope)
            .Select(x => new { x.ExternalId, x.SeasonId }).Take(2).ToArrayAsync(token);
        var teamMappings = await context.FootballTeamExternalIdentities.AsNoTracking()
            .CountAsync(x => x.ProviderKey == provider && x.IdentityScope == FootballDataStandingsProfile.CompetitionScope, token);
        var matchMappings = await context.FootballMatchExternalIdentities.AsNoTracking()
            .CountAsync(x => x.ProviderKey == provider && x.IdentityScope == FootballDataStandingsProfile.SeasonScope, token);
        Guid? competitionId = competitions.Length == 1 && competitions[0].ExternalId == FootballDataStandingsProfile.CompetitionId
            ? competitions[0].CompetitionId : null;
        Guid? seasonId = seasons.Length == 1 && seasons[0].ExternalId == FootballDataStandingsProfile.SeasonId ? seasons[0].SeasonId : null;
        // Runs on an empty scope too (no row has an empty id), so a dry run proves its SQL and grants before C1 depends on it.
        var seasonRow = await SeasonQuery(context, seasonId ?? Guid.Empty, competitionId ?? Guid.Empty).SingleOrDefaultAsync(token);
        if (competitionId is not null && seasonRow is null) seasonId = null;
        var teams = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var matches = new Dictionary<string, ScopeMatch>(StringComparer.Ordinal);
        var states = new List<ScopeState>();
        if (seasonId is Guid season)
        {
            var teamRows = await (from mapping in context.FootballTeamExternalIdentities.AsNoTracking()
                                  join member in context.FootballSeasonTeams.AsNoTracking() on mapping.TeamId equals member.TeamId
                                  where member.SeasonId == season && mapping.ProviderKey == provider
                                      && mapping.IdentityScope == FootballDataStandingsProfile.CompetitionScope
                                  select new { mapping.ExternalId, mapping.TeamId }).Take(21).ToArrayAsync(token);
            // Duplicates are kept out of the map, so an ambiguous scope is never complete.
            foreach (var group in teamRows.GroupBy(x => x.ExternalId, StringComparer.Ordinal))
                if (group.Count() == 1) teams[group.Key] = group.Single().TeamId;
            var matchRows = await (from mapping in context.FootballMatchExternalIdentities.AsNoTracking()
                                   join match in context.FootballMatches.AsNoTracking() on mapping.MatchId equals match.Id
                                   where match.SeasonId == season && mapping.ProviderKey == provider
                                       && mapping.IdentityScope == FootballDataStandingsProfile.SeasonScope
                                   select new { mapping.ExternalId, match.Id, match.HomeTeamId, match.AwayTeamId })
                .Take(381).ToArrayAsync(token);
            foreach (var group in matchRows.GroupBy(x => x.ExternalId, StringComparer.Ordinal))
                if (group.Count() == 1) matches[group.Key] = new(group.Single().Id, group.Single().HomeTeamId, group.Single().AwayTeamId);
            var scope = IngestionScope;
            var rows = await context.FootballSeasonIngestionStates.AsNoTracking()
                .Where(x => x.SeasonId == season && x.ProviderKey == scope.ProviderKey && x.TableType == scope.TableType
                    && x.Scope == scope.Scope && x.Stage == scope.Stage && x.GroupKey == scope.GroupKey)
                .Take(2).ToArrayAsync(token);
            foreach (var row in rows)
                states.Add(new(row.Id, row.Generation, row.CurrentCheckpointId, row.ManifestBaselineId,
                    await context.FootballIngestionBatches.AsNoTracking().CountAsync(x => x.StateId == row.Id, token)));
        }
        else if (await context.FootballSeasonIngestionStates.AsNoTracking().AnyAsync(token))
            // A state row without a resolvable season still blocks --commit.
            states.Add(new(Guid.Empty, -1, null, null, 0));
        return new(competitions.Length, seasons.Length, teamMappings, matchMappings, competitionId, seasonId,
            teams, matches, states.AsReadOnly(), seasonRow);
    }

    public async Task<Guid> ResolveFootballSportIdAsync(CancellationToken token)
    {
        await using var context = NewContext();
        await OpenVerifiedAsync(context, token);
        return await new EfInitialImportStore(context, InitialImportTarget.TrialIngest).ResolveFootballSportIdAsync(token);
    }

    public async Task<InitialImportResult> PreviewBootstrapAsync(IdentityResolutionBatch batch, CancellationToken token)
    {
        await using var context = NewContext();
        await OpenVerifiedAsync(context, token);
        return await new EfInitialImportStore(context, InitialImportTarget.TrialIngest).PreviewAsync(batch, token);
    }

    public Task<BatchRecord?> FindBatchReadOnlyAsync(Guid stateId, string idempotencyKey, CancellationToken token) =>
        ReadOnlyAsync(async (context, ct) =>
        {
            var rows = await context.FootballIngestionBatches.AsNoTracking()
                .Where(x => x.StateId == stateId && x.IdempotencyKey == idempotencyKey)
                .Select(x => new BatchRecord(x.Id, x.RequestFingerprint, x.FinalGeneration, x.Outcome)).Take(2).ToArrayAsync(ct);
            return rows.Length == 1 ? rows[0] : null;
        }, token);

    public async Task<InitialImportResult> ApplyBootstrapAsync(IdentityResolutionBatch batch, CancellationToken token)
    {
        await using var context = NewContext();
        await OpenVerifiedAsync(context, token);
        return await new EfInitialImportStore(context, InitialImportTarget.TrialIngest).ApplyForSafetyVerificationAsync(batch, token);
    }

    public async Task InsertStateAsync(Guid stateId, Guid seasonId, CancellationToken token)
    {
        await using var context = NewContext();
        await OpenVerifiedAsync(context, token);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        var season = await context.Seasons.AsNoTracking().Include(x => x.Competition).ThenInclude(x => x.Sport)
            .SingleAsync(x => x.Id == seasonId, token);
        var scope = IngestionScope;
        if (await context.FootballSeasonIngestionStates.AsNoTracking().AnyAsync(x => x.SeasonId == seasonId
                && x.ProviderKey == scope.ProviderKey && x.TableType == scope.TableType && x.Scope == scope.Scope
                && x.Stage == scope.Stage && x.GroupKey == scope.GroupKey, token))
            throw new InvalidOperationException("A state row already exists for this scope.");
        context.FootballSeasonIngestionStates.Add(new FootballSeasonIngestionState(stateId, season, scope));
        await context.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    public Task<CombinedRun> ExecuteAsync(CombinedIngestionRequest request,
        CombinedIngestionApprovedEvidence evidence, CancellationToken token)
    {
        var context = NewContext();
        return RunThenCloseAsync(async () =>
        {
            await OpenVerifiedAsync(context, token);
            return await CombinedIngestionOperation.ExecuteAsync(new EfCombinedIngestionSession(context, LockWait), request, evidence, token);
        }, context.DisposeAsync);
    }

    /// <summary>A close failure after a returned result is reported next to it; after a failure, the first one wins.</summary>
    internal static async Task<CombinedRun> RunThenCloseAsync(Func<Task<CombinedIngestionResult>> run, Func<ValueTask> close)
    {
        CombinedIngestionResult result;
        try { result = await run(); }
        catch (Exception)
        {
            try { await close(); } catch (Exception) { }
            throw;
        }
        try { await close(); }
        catch (Exception) { return new(result, true); }
        return new(result, false);
    }
}
