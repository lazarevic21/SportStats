using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.Persistence.AdvisoryLocks;

namespace SportStats.Infrastructure.Persistence.CombinedIngestion;

/// <summary>Unregistered internal adapter. Only the disabled writer shell owns this dedicated context transaction.
/// No request, authority assertion, or successful savepoint enables the public write gate.</summary>
internal sealed class EfCombinedIngestionSession(SportStatsDbContext context, TimeSpan? maxLockWait = null)
    : ICombinedIngestionSession
{
    private readonly TimeSpan lockWait = ValidateWait(maxLockWait ?? TimeSpan.FromSeconds(15));
    private IDbContextTransaction? transaction;
    private Guid? lockedStateId;

    public async Task BeginAsync(CancellationToken token)
    {
        if (transaction is not null || context.Database.CurrentTransaction is not null
            || context.ChangeTracker.Entries().Any())
            throw new InvalidOperationException("Combined ingestion requires a clean dedicated context and a new transaction.");
        transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
    }

    public async Task<FootballSeasonIngestionState?> LockStateAsync(Guid stateId, CancellationToken token)
    {
        RequireTransaction();
        if (lockedStateId.HasValue) throw new InvalidOperationException("Only one scope can be ingested per transaction.");
        // Existing identity resolvers already hold this coordination lock through outer completion.
        // Acquire it before the scope row so cooperating identity writers cannot change mappings
        // between the authoritative reads and commit. Raw/noncooperating writers need runtime controls.
        await new PostgreSqlAdvisoryLockAcquirer().AcquireAsync((NpgsqlTransaction)transaction!.GetDbTransaction(),
            new FootballAdvisoryLockPlan([]), lockWait, token);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(lockWait);
        var state = await BuildStateLockQuery(stateId).SingleOrDefaultAsync(deadline.Token);
        if (state is not null) lockedStateId = state.Id;
        return state;
    }

    internal IQueryable<FootballSeasonIngestionState> BuildStateLockQuery(Guid stateId) =>
        context.FootballSeasonIngestionStates.FromSqlInterpolated($"SELECT * FROM football.season_ingestion_state WHERE \"Id\" = {stateId} FOR UPDATE")
            .AsNoTracking();

    public Task<FootballIngestionBatch?> FindBatchAsync(Guid stateId, string idempotencyKey, CancellationToken token)
    {
        RequireLocked(stateId);
        return context.FootballIngestionBatches.AsNoTracking()
            .SingleOrDefaultAsync(x => x.StateId == stateId && x.IdempotencyKey == idempotencyKey, token);
    }

    public async Task<CombinedIngestionReadSet> RereadIdentityAsync(FootballSeasonIngestionState state,
        SourcePreservingMatches matches, CancellationToken token)
    {
        RequireLocked(state.Id);
        // Retain duplicate/conflicting mappings in each bounded read rather than silently choosing one.
        var seasons = await BuildSeasonQuery(state).Take(2).ToArrayAsync(token);
        var season = seasons.Length == 1 ? seasons[0] : null;
        var teamIds = matches.Matches.SelectMany(x => new[] { x.HomeTeam.ExternalId, x.AwayTeam.ExternalId })
            .Distinct(StringComparer.Ordinal).Take(21).ToArray();
        var providerMatches = matches.Matches.Select(x => x.Identity.ExternalId).Take(381).ToArray();
        var participants = await BuildParticipantQuery(state, teamIds).Take(21).ToArrayAsync(token);
        var seasonMembers = await BuildSeasonMembershipQuery(state).Take(21).ToArrayAsync(token);
        if (!HasExactMembership(seasonMembers, participants)) participants = [];
        var canonicalMatches = await BuildMatchQuery(state, providerMatches).Take(381).ToArrayAsync(token);
        var canonicalIds = canonicalMatches.Select(x => x.Match.Id).Distinct().ToArray();
        var predecessors = await BuildPredecessorQuery(state, canonicalIds).Take(381).ToArrayAsync(token);
        var mapped = BindPredecessors(canonicalMatches, predecessors);
        var baseline = state.ManifestBaselineId is Guid baselineId
            ? await BuildManifestQuery(state, baselineId).Take(381).ToArrayAsync(token)
            : [];
        var current = state.CurrentCheckpointId is Guid checkpointId
            ? await context.FootballCoverageCheckpoints.AsNoTracking().SingleOrDefaultAsync(x => x.Id == checkpointId
                && x.StateId == state.Id && x.SeasonId == state.SeasonId && x.ProviderKey == state.ProviderKey, token)
            : null;
        return new(season, participants, mapped, baseline, current);
    }

    internal static bool HasExactMembership(IReadOnlyList<Guid> seasonMembers,
        IReadOnlyList<CombinedParticipantMapping> participants) => seasonMembers.Count == 20 && participants.Count == 20
            && seasonMembers.Distinct().Count() == 20
            && seasonMembers.ToHashSet().SetEquals(participants.Select(x => x.Participant.TeamId));

    internal static CombinedMatchMapping[] BindPredecessors(IReadOnlyList<CanonicalMatchRow> matches,
        IReadOnlyList<FootballMatchVersion> predecessors)
    {
        // Semantic ambiguity rejects replacement without hiding the current checkpoint needed by
        // independently authenticated invalidation-only evidence. Real database I/O failures still propagate.
        if (predecessors.Count > 380 || predecessors.GroupBy(x => x.MatchId).Any(group => group.Count() != 1)) return [];
        var previous = predecessors.ToDictionary(x => x.MatchId);
        return matches.Select(x => new CombinedMatchMapping(x.ProviderMatchId, x.Match,
            previous.TryGetValue(x.Match.Id, out var prior) ? prior.Id : null, prior)).ToArray();
    }

    internal IQueryable<Season> BuildSeasonQuery(FootballSeasonIngestionState state) =>
        from mapping in context.SeasonExternalIdentities.AsNoTracking()
        join season in context.Seasons.AsNoTracking().Include(x => x.Competition).ThenInclude(x => x.Sport)
            on mapping.SeasonId equals season.Id
        join competition in context.CompetitionExternalIdentities.AsNoTracking()
            on season.CompetitionId equals competition.CompetitionId
        where season.Id == state.SeasonId && season.CompetitionId == state.CompetitionId
            && mapping.ProviderKey == state.ProviderKey && mapping.IdentityScope == FootballDataStandingsProfile.SeasonScope
            && mapping.ExternalId == FootballDataStandingsProfile.SeasonId
            && competition.ProviderKey == state.ProviderKey && competition.IdentityScope == FootballDataStandingsProfile.CompetitionScope
            && competition.ExternalId == FootballDataStandingsProfile.CompetitionId
        select season;

    internal IQueryable<CombinedParticipantMapping> BuildParticipantQuery(FootballSeasonIngestionState state, string[] providerIds) =>
        from mapping in context.FootballTeamExternalIdentities.AsNoTracking()
        join participant in context.FootballSeasonTeams.AsNoTracking().Include(x => x.Team)
            on mapping.TeamId equals participant.TeamId
        where participant.SeasonId == state.SeasonId && mapping.ProviderKey == state.ProviderKey
            && mapping.IdentityScope == FootballDataStandingsProfile.CompetitionScope && providerIds.Contains(mapping.ExternalId)
        select new CombinedParticipantMapping(mapping.ExternalId, participant);

    internal IQueryable<Guid> BuildSeasonMembershipQuery(FootballSeasonIngestionState state) =>
        context.FootballSeasonTeams.AsNoTracking().Where(x => x.SeasonId == state.SeasonId).Select(x => x.TeamId);

    internal IQueryable<CanonicalMatchRow> BuildMatchQuery(FootballSeasonIngestionState state, string[] providerIds) =>
        from mapping in context.FootballMatchExternalIdentities.AsNoTracking()
        join match in context.FootballMatches.AsNoTracking() on mapping.MatchId equals match.Id
        where match.SeasonId == state.SeasonId && mapping.ProviderKey == state.ProviderKey
            && mapping.IdentityScope == FootballDataStandingsProfile.SeasonScope && providerIds.Contains(mapping.ExternalId)
        select new CanonicalMatchRow(mapping.ExternalId, match);

    internal IQueryable<FootballMatchVersion> BuildPredecessorQuery(FootballSeasonIngestionState state, Guid[] matchIds) =>
        context.FootballMatchVersions.AsNoTracking().Where(version => version.StateId == state.Id
            && version.SeasonId == state.SeasonId && version.ProviderKey == state.ProviderKey
            && version.Generation <= state.Generation && matchIds.Contains(version.MatchId)
            && !context.FootballMatchVersions.Any(newer => newer.StateId == version.StateId
                && newer.MatchId == version.MatchId && newer.Generation <= state.Generation && newer.Generation > version.Generation));

    internal IQueryable<FootballCheckpointMatch> BuildManifestQuery(FootballSeasonIngestionState state, Guid baselineId) =>
        context.FootballCheckpointMatches.AsNoTracking().Where(x => x.CheckpointId == baselineId
            && x.StateId == state.Id && x.SeasonId == state.SeasonId && x.ProviderKey == state.ProviderKey);

    public Task StageAsync(CombinedIngestionStage stage, CancellationToken token)
    {
        RequireLocked(stage.Batch.StateId);
        token.ThrowIfCancellationRequested();
        StageRows(stage);
        return Task.CompletedTask;
    }

    // Pure EF staging seam for offline graph inspection; performs no SQL, save, or transaction activation.
    internal void StageRows(CombinedIngestionStage stage)
    {
        if (context.ChangeTracker.Entries().Any()) throw new InvalidOperationException("Combined staging requires an empty tracker.");
        // Explicit entry states never traverse incoming navigation graphs or insert existing identities.
        context.Entry(stage.Batch).State = EntityState.Added;
        foreach (var version in stage.Versions) context.Entry(version).State = EntityState.Added;
        if (stage.Standings is not null)
        {
            context.Attach(stage.Standings.Snapshot.Season);
            foreach (var row in stage.Standings.Rows) context.Entry(row.Team).State = EntityState.Unchanged;
            context.Entry(stage.Standings.Snapshot).State = EntityState.Added;
            foreach (var row in stage.Standings.Rows) context.Entry(row).State = EntityState.Added;
        }
        if (stage.Checkpoint is not null) context.Entry(stage.Checkpoint).State = EntityState.Added;
        foreach (var member in stage.Membership) context.Entry(member).State = EntityState.Added;
    }

    public async Task SaveAsync(CancellationToken token)
    {
        RequireTransaction();
        await context.SaveChangesAsync(token);
    }

    public async Task FinalizeAsync(FootballSeasonIngestionState state, CombinedIngestionFinalization finalization,
        CancellationToken token)
    {
        RequireLocked(state.Id);
        if (state.Generation != finalization.ExpectedGeneration
            || finalization.NewGeneration != checked(finalization.ExpectedGeneration + 1))
            throw new InvalidOperationException("The ingestion generation changed.");
        if (finalization.InvalidatedAtUtc.Kind != DateTimeKind.Utc || string.IsNullOrWhiteSpace(finalization.Reason))
            throw new ArgumentException("Explicit UTC invalidation metadata is required.", nameof(finalization));
        var successor = finalization.CheckpointId is Guid checkpointId
            ? await context.FootballCoverageCheckpoints.SingleOrDefaultAsync(x => x.Id == checkpointId
                && x.StateId == state.Id && x.Generation == finalization.NewGeneration, token)
            : null;
        if (finalization.CheckpointId.HasValue && successor is null)
            throw new InvalidOperationException("The staged successor checkpoint is absent.");
        var obsolete = BuildObsoleteCheckpointsQuery(state, finalization.NewGeneration);
        if (await obsolete.AnyAsync(x => x.VerifiedAtUtc > finalization.InvalidatedAtUtc, token))
            throw new InvalidOperationException("Invalidation cannot precede checkpoint verification.");
        // Set-based lifecycle update does not materialize retained history; never overwrites an existing invalidation.
        await obsolete.ExecuteUpdateAsync(set => set.SetProperty(x => x.InvalidatedAtUtc, finalization.InvalidatedAtUtc)
            .SetProperty(x => x.InvalidationReason, finalization.Reason)
            .SetProperty(x => x.SuccessorId, finalization.CheckpointId), token);
        context.Attach(state);
        state.Advance(finalization.ExpectedGeneration, successor, finalization.ManifestBaselineId);
        // The caller saves this pointer/generation change only after immutable rows were saved in the same outer transaction.
    }

    internal IQueryable<FootballCoverageCheckpoint> BuildObsoleteCheckpointsQuery(FootballSeasonIngestionState state, long nextGeneration) =>
        context.FootballCoverageCheckpoints.Where(x => x.StateId == state.Id && x.SeasonId == state.SeasonId
            && x.ProviderKey == state.ProviderKey && x.Generation < nextGeneration && x.InvalidatedAtUtc == null);

    public Task CommitAsync(CancellationToken token)
    {
        RequireTransaction();
        return transaction!.CommitAsync(token);
    }

    public Task RollbackAsync(CancellationToken token) => transaction?.RollbackAsync(token) ?? Task.CompletedTask;
    public void ClearTracking() => context.ChangeTracker.Clear();
    public async ValueTask DisposeAsync()
    {
        if (transaction is not null) await transaction.DisposeAsync();
    }

    private void RequireLocked(Guid stateId)
    {
        RequireTransaction();
        if (lockedStateId != stateId) throw new InvalidOperationException("The ingestion scope row must be locked first.");
    }

    private void RequireTransaction()
    {
        if (transaction is null || !ReferenceEquals(context.Database.CurrentTransaction, transaction)
            || transaction.GetDbTransaction() is not NpgsqlTransaction { IsolationLevel: IsolationLevel.ReadCommitted, Connection.State: ConnectionState.Open })
            throw new InvalidOperationException("The original dedicated ReadCommitted PostgreSQL transaction is required.");
    }

    private static TimeSpan ValidateWait(TimeSpan value) => value >= TimeSpan.FromMilliseconds(1)
        && value <= TimeSpan.FromMilliseconds(int.MaxValue) ? value : throw new ArgumentOutOfRangeException(nameof(value));

    internal sealed record CanonicalMatchRow(string ProviderMatchId, FootballMatch Match);
}
