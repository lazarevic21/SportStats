using System.Data;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.Persistence.CombinedIngestion;

namespace SportStats.IntegrationTests;

/// <summary>
/// Test-only CommitUnknown seam (P5-3). Forwards every call to the real session. CommitAsync lets the real COMMIT
/// run to completion and then throws, so the caller sees a lost response after a durable commit. It allows exactly
/// one commit and never retries. Production code is unchanged; the operation's own catch turns this into CommitUnknown.
/// </summary>
internal sealed class LostCommitResponseSession(ICombinedIngestionSession inner) : ICombinedIngestionSession
{
    public int CommitCalls { get; private set; }
    public bool RealCommitReturned { get; private set; }
    public string? StagedFingerprint { get; private set; }
    public bool RollbackAfterCommitFailed { get; private set; }

    public Task BeginAsync(CancellationToken token) => inner.BeginAsync(token);
    public Task<FootballSeasonIngestionState?> LockStateAsync(Guid stateId, CancellationToken token) => inner.LockStateAsync(stateId, token);
    public Task<FootballIngestionBatch?> FindBatchAsync(Guid stateId, string idempotencyKey, CancellationToken token) =>
        inner.FindBatchAsync(stateId, idempotencyKey, token);
    public Task<CombinedIngestionReadSet> RereadIdentityAsync(FootballSeasonIngestionState state, SourcePreservingMatches matches,
        CancellationToken token) => inner.RereadIdentityAsync(state, matches, token);
    public Task StageAsync(CombinedIngestionStage stage, CancellationToken token)
    {
        StagedFingerprint = stage.Batch.RequestFingerprint;
        return inner.StageAsync(stage, token);
    }
    public Task SaveAsync(CancellationToken token) => inner.SaveAsync(token);
    public Task FinalizeAsync(FootballSeasonIngestionState state, CombinedIngestionFinalization finalization, CancellationToken token) =>
        inner.FinalizeAsync(state, finalization, token);
    public async Task CommitAsync(CancellationToken token)
    {
        if (++CommitCalls > 1) throw new InvalidOperationException("The lost-response seam permits exactly one commit.");
        await inner.CommitAsync(token);
        RealCommitReturned = true;
        throw new LostCommitResponseException();
    }
    public async Task RollbackAsync(CancellationToken token)
    {
        try { await inner.RollbackAsync(token); }
        catch when (RealCommitReturned)
        {
            // The transaction already committed; a rollback attempt on it fails. The operation reports CommitUnknown.
            RollbackAfterCommitFailed = true;
            throw;
        }
    }
    public void ClearTracking() => inner.ClearTracking();
    public ValueTask DisposeAsync() => inner.DisposeAsync();
}

internal sealed class LostCommitResponseException() : Exception("Simulated lost COMMIT response (P5-3 test seam).");

internal enum CommitProbeLookupOutcome { Committed, NotCommitted, Conflict }

internal sealed record CommitProbeBatchRow(Guid Id, Guid StateId, string IdempotencyKey, string? RequestFingerprint,
    long BaselineGeneration, long FinalGeneration, IngestionBatchOutcome Outcome);

/// <summary>
/// Test-only authoritative recovery lookup (G5 stays a P5-4 tool deliverable). Read-only, by batch id, idempotency
/// key and request fingerprint, from a fresh session. Exactly one outcome; it never retries the write.
/// </summary>
internal static class CommitProbeLookup
{
    internal static CommitProbeLookupOutcome Classify(IReadOnlyList<CommitProbeBatchRow> rows, Guid stateId, Guid batchId,
        string idempotencyKey, string fingerprint)
    {
        if (rows.Count == 0) return CommitProbeLookupOutcome.NotCommitted;
        return rows.Count == 1 && rows[0].Id == batchId && rows[0].StateId == stateId
            && string.Equals(rows[0].IdempotencyKey, idempotencyKey, StringComparison.Ordinal)
            && string.Equals(rows[0].RequestFingerprint, fingerprint, StringComparison.Ordinal)
            ? CommitProbeLookupOutcome.Committed : CommitProbeLookupOutcome.Conflict;
    }

    /// <summary>Any batch with this key in the scope, or with this batch id anywhere: a stray match is a conflict.</summary>
    internal static async Task<(CommitProbeLookupOutcome Outcome, CommitProbeBatchRow[] Rows)> LookupAsync(CommitProbeConnection fresh,
        Guid stateId, Guid batchId, string idempotencyKey, string fingerprint, CancellationToken token)
    {
        var rows = await fresh.ReadOnlyAsync((context, t) => context.FootballIngestionBatches.AsNoTracking()
            .Where(b => b.StateId == stateId && b.IdempotencyKey == idempotencyKey || b.Id == batchId)
            .Select(b => new CommitProbeBatchRow(b.Id, b.StateId, b.IdempotencyKey, b.RequestFingerprint, b.BaselineGeneration,
                b.FinalGeneration, b.Outcome))
            .Take(3).ToArrayAsync(t), token);
        return (Classify(rows, stateId, batchId, idempotencyKey, fingerprint), rows);
    }

    /// <summary>
    /// The request fingerprint as CombinedIngestionOperation computes it (CombinedIngestionOperation.cs:41-45), from
    /// what the caller already holds. Its private Freeze step only truncates collections beyond the profile bounds,
    /// which in-bounds evidence never reaches; the offline test proves equality with the stored value.
    /// </summary>
    internal static string ExpectedFingerprint(CombinedIngestionRequest request, CombinedIngestionApprovedEvidence approved)
    {
        var captured = CombinedIngestionOperation.PrepareCapture(request);
        return CombinedIngestionCapturePreparation.Digest(JsonSerializer.Serialize(new
        {
            request.StateId, request.BatchId, request.IdempotencyKey, request.BaselineGeneration,
            captured.MatchesCapture, captured.StandingsCapture, Approval = approved
        }));
    }
}

internal sealed class CommitProbeRun
{
    public List<string> Failures { get; } = [];
    public int ChecksRun { get; private set; }
    public StringBuilder Evidence { get; } = new();
    public void Check(string name, bool passed)
    {
        ChecksRun++;
        Evidence.Append(passed ? "PASS " : "FAIL ").AppendLine(name);
        if (!passed) Failures.Add(name);
    }
    public string Step { get; set; } = "start";
    public void Note(string line) => Evidence.Append("NOTE ").AppendLine(line);
}

/// <summary>
/// The single-shot P5-3 chain on one synthetic scope (user decision 2026-12-14; R10). Every assertion reads from a
/// fresh, separately opened session, never the writing one. Commits, in order: the synthetic seed, generation 0 to 1
/// (normal path), generation 1 to 2 (lost-response seam). The stale contender writes nothing. At most three probe
/// sessions are open at once (CONNECTION LIMIT 3).
/// </summary>
internal static class CommitProbeChain
{
    internal const string PublicationKey = "p5-probe-publication-1";
    internal const string StaleKey = "p5-probe-stale-contender";
    internal const string LostResponseKey = "p5-probe-publication-2-lost-response";
    internal const string NeverSentKey = "p5-probe-never-sent";
    internal const int PublicationBatch = 5101, StaleBatch = 5102, LostResponseBatch = 5103, NeverSentBatch = 5104;
    private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(10);

    internal static (CombinedIngestionRequest Request, CombinedIngestionApprovedEvidence Evidence) Publication(RecentFormSyntheticScope scope) =>
        (scope.Request(PublicationBatch, PublicationKey, 0), scope.Evidence(1));
    internal static (CombinedIngestionRequest Request, CombinedIngestionApprovedEvidence Evidence) Stale(RecentFormSyntheticScope scope) =>
        (scope.Request(StaleBatch, StaleKey, 0), scope.Evidence(1));
    internal static (CombinedIngestionRequest Request, CombinedIngestionApprovedEvidence Evidence) SecondPublication(RecentFormSyntheticScope scope) =>
        (scope.Request(LostResponseBatch, LostResponseKey, 1), scope.Evidence(2));

    internal static async Task<CommitProbeRun> RunAsync(string? optIn, string? connectionString, CancellationToken token)
    {
        var run = new CommitProbeRun();
        try { await RunCoreAsync(run, optIn, connectionString, token); }
        catch (Exception error)
        {
            // Single-shot: keep the evidence gathered so far. Type and SQLSTATE only; no message text, no values.
            run.Check("aborted_at_" + run.Step + ":" + error.GetType().Name + (error is PostgresException pg ? ":" + pg.SqlState : ""), false);
        }
        return run;
    }

    private static async Task RunCoreAsync(CommitProbeRun run, string? optIn, string? connectionString, CancellationToken token)
    {
        Task<CommitProbeConnection> Open() => CommitProbeDatabase.OpenAsync(optIn, connectionString, token);

        // ---- 0. Read-only precheck: refuse before any write unless the probe is exactly as P5-2 left it --------------
        run.Step = "precheck";
        Sport football;
        await using (var c0 = await Open())
        {
            var pre = await c0.ReadOnlyAsync(async (c, t) => new
            {
                Football = await c.Sports.AsNoTracking().Where(s => s.Code == "football").Take(2).ToArrayAsync(t),
                Competitions = await c.Competitions.CountAsync(t),
                Seasons = await c.Seasons.CountAsync(t),
                Teams = await c.FootballTeams.CountAsync(t),
                CompetitionMappings = await c.CompetitionExternalIdentities.CountAsync(t),
                SeasonMappings = await c.SeasonExternalIdentities.CountAsync(t),
                States = await c.FootballSeasonIngestionStates.CountAsync(t),
                Batches = await c.FootballIngestionBatches.CountAsync(t)
            }, token);
            if (pre.Football.Length != 1 || pre.Competitions + pre.Seasons + pre.Teams + pre.CompetitionMappings
                + pre.SeasonMappings + pre.States + pre.Batches != 0)
                throw new InvalidOperationException("sportstats_commit_probe is not in its post-P5-2 state; the probe is single-shot (R10). Nothing was written.");
            football = pre.Football[0];
        }
        run.Note("precheck: probe untouched (one football sport, no scope rows)");

        // ---- Seed: the synthetic scope, committed as sportstats_ingest with granted INSERTs only ----------------------
        run.Step = "seed";
        var scope = new RecentFormSyntheticScope(football);
        await using (var seeder = await Open())
        await using (var context = await seeder.WriterContextAsync(token))
        {
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
            context.Attach(scope.Competition.Sport);
            context.AddRange(scope.IdentityRows());
            context.Add(scope.NewState());
            await context.SaveChangesAsync(token);
            await seeder.VerifyAsync((NpgsqlTransaction)transaction.GetDbTransaction(), token);
            await transaction.CommitAsync(token);
        }
        await using (var o = await Open())
        {
            var seed = await o.ReadOnlyAsync(async (c, t) => new
            {
                State = await c.FootballSeasonIngestionStates.AsNoTracking().SingleOrDefaultAsync(s => s.Id == scope.StateId, t),
                SeasonTeams = await c.FootballSeasonTeams.CountAsync(x => x.SeasonId == scope.Season.Id, t),
                Matches = await c.FootballMatches.CountAsync(x => x.SeasonId == scope.Season.Id, t),
                TeamMappings = await c.FootballTeamExternalIdentities.CountAsync(t),
                MatchMappings = await c.FootballMatchExternalIdentities.CountAsync(t)
            }, token);
            run.Check("seed_visible_from_fresh_session", seed.State is { Generation: 0, CurrentCheckpointId: null, ManifestBaselineId: null }
                && seed.SeasonTeams == 20 && seed.Matches == 380 && seed.TeamMappings == 20 && seed.MatchMappings == 380);
        }

        // ---- Gap 1: a real COMMIT on the normal path, visible to a fresh session -----------------------------------------
        run.Step = "gap1";
        // Session B (the stale contender) is opened and verified before A commits; it stays idle until gap 2.
        var (publication, publicationEvidence) = Publication(scope);
        var publicationFingerprint = CommitProbeLookup.ExpectedFingerprint(publication, publicationEvidence);
        await using var contender = await Open();
        CombinedIngestionResult first;
        await using (var writer = await Open())
        await using (var context = await writer.WriterContextAsync(token))
            first = await CombinedIngestionOperation.ExecuteAsync(new EfCombinedIngestionSession(context, LockWait), publication,
                publicationEvidence, token);
        run.Note($"gap1 writer: disposition={first.Disposition} reason={first.Reason ?? "-"} generation={first.Generation}");
        run.Check("gap1_writer_returned_published", first is { Disposition: CombinedIngestionDisposition.Published, Generation: 1 }
            && first.CheckpointId is not null);
        await using (var o1 = await Open())
            await PublicationVisibleAsync(run, o1, scope, first.CheckpointId, publicationFingerprint, token);

        // ---- Gap 2: session B, opened before A's commit, is rejected as stale and writes nothing -----------------------
        run.Step = "gap2";
        var (stale, staleEvidence) = Stale(scope);
        CombinedIngestionResult staleResult;
        await using (var context = await contender.WriterContextAsync(token))
            staleResult = await CombinedIngestionOperation.ExecuteAsync(new EfCombinedIngestionSession(context, LockWait), stale,
                staleEvidence, token);
        await contender.DisposeAsync();
        run.Note($"gap2 contender: disposition={staleResult.Disposition} reason={staleResult.Reason ?? "-"} generation={staleResult.Generation}");
        run.Check("gap2_stale_generation", staleResult is { Disposition: CombinedIngestionDisposition.StaleGeneration,
            Reason: "recapture_required", Generation: 1 });
        await using (var o2 = await Open())
        {
            var after = await o2.ReadOnlyAsync(async (c, t) => new
            {
                State = await c.FootballSeasonIngestionStates.AsNoTracking().SingleAsync(s => s.Id == scope.StateId, t),
                Batches = await c.FootballIngestionBatches.CountAsync(b => b.StateId == scope.StateId, t),
                StaleRows = await c.FootballIngestionBatches.CountAsync(b => b.IdempotencyKey == StaleKey || b.Id == stale.BatchId, t)
            }, token);
            run.Check("gap2_nothing_written_by_contender", after.StaleRows == 0 && after.Batches == 1
                && after.State.Generation == 1 && after.State.CurrentCheckpointId == first.CheckpointId);
        }
        var staleLookup = await LookupFreshAsync(Open, scope.StateId, stale.BatchId, StaleKey,
            CommitProbeLookup.ExpectedFingerprint(stale, staleEvidence), token);
        run.Check("gap2_lookup_not_committed", staleLookup.Outcome == CommitProbeLookupOutcome.NotCommitted);

        // ---- Gap 3: real COMMIT, lost response, then one authoritative read-only lookup (no retry) ---------------------
        run.Step = "gap3";
        var (second, secondEvidence) = SecondPublication(scope);
        var secondFingerprint = CommitProbeLookup.ExpectedFingerprint(second, secondEvidence);
        LostCommitResponseSession seam;
        CombinedIngestionResult unknown;
        await using (var writer = await Open())
        await using (var context = await writer.WriterContextAsync(token))
        {
            seam = new LostCommitResponseSession(new EfCombinedIngestionSession(context, LockWait));
            unknown = await CombinedIngestionOperation.ExecuteAsync(seam, second, secondEvidence, token);
        }
        run.Note($"gap3 writer: disposition={unknown.Disposition} reason={unknown.Reason ?? "-"} commitCalls={seam.CommitCalls} " +
            $"realCommitReturned={seam.RealCommitReturned} rollbackAfterCommitFailed={seam.RollbackAfterCommitFailed}");
        run.Check("gap3_caller_sees_commit_unknown", unknown is { Disposition: CombinedIngestionDisposition.CommitUnknown,
            Reason: "authoritative_batch_lookup_required", Generation: null, CheckpointId: null });
        run.Check("gap3_exactly_one_real_commit", seam.CommitCalls == 1 && seam.RealCommitReturned);
        run.Check("gap3_fingerprint_matches_operation", string.Equals(seam.StagedFingerprint, secondFingerprint, StringComparison.Ordinal));
        var recovery = await LookupFreshAsync(Open, scope.StateId, second.BatchId, LostResponseKey, secondFingerprint, token);
        run.Note($"gap3 lookup: outcome={recovery.Outcome} rows={recovery.Rows.Length}");
        run.Check("gap3_lookup_committed_exactly_one", recovery.Outcome == CommitProbeLookupOutcome.Committed
            && recovery.Rows is [{ BaselineGeneration: 1, FinalGeneration: 2, Outcome: IngestionBatchOutcome.Published }]);
        var neverSent = await LookupFreshAsync(Open, scope.StateId, scope.Id(NeverSentBatch), NeverSentKey, secondFingerprint, token);
        run.Check("gap3_lookup_absent_key_not_committed", neverSent.Outcome == CommitProbeLookupOutcome.NotCommitted);
        var wrongFingerprint = await LookupFreshAsync(Open, scope.StateId, second.BatchId, LostResponseKey, new string('0', 64), token);
        run.Check("gap3_lookup_other_fingerprint_conflict", wrongFingerprint.Outcome == CommitProbeLookupOutcome.Conflict);
        await using (var o3 = await Open())
        {
            var state = await o3.ReadOnlyAsync(async (c, t) => new
            {
                State = await c.FootballSeasonIngestionStates.AsNoTracking().SingleAsync(s => s.Id == scope.StateId, t),
                Checkpoints = await c.FootballCoverageCheckpoints.AsNoTracking().Where(x => x.StateId == scope.StateId)
                    .OrderBy(x => x.Generation).ToArrayAsync(t)
            }, token);
            run.Check("gap3_state_advanced_to_2", state.State.Generation == 2 && state.Checkpoints.Length == 2
                && state.State.CurrentCheckpointId == state.Checkpoints[1].Id && state.Checkpoints[1].Generation == 2
                && state.Checkpoints[1].BatchId == second.BatchId && state.Checkpoints[1].InvalidatedAtUtc is null
                && state.State.ManifestBaselineId == first.CheckpointId);
            run.Check("gap3_generation1_superseded", state.Checkpoints[0].Id == first.CheckpointId
                && state.Checkpoints[0].InvalidatedAtUtc is not null && state.Checkpoints[0].SuccessorId == state.Checkpoints[1].Id
                && state.Checkpoints[0].InvalidationReason == "superseded_by_reconciled_capture");
        }

        // ---- Gap 4: every probe session closed (non-pooled), then a new session sees the complete durable state -------
        run.Step = "gap4";
        NpgsqlConnection.ClearAllPools();
        await using (var o4 = await Open())
        {
            long others = -1;
            for (var attempt = 0; attempt < 20 && others != 0; attempt++)
            {
                if (attempt > 0) await Task.Delay(TimeSpan.FromMilliseconds(250), token);
                others = await o4.OtherProbeSessionsAsync(token);
            }
            run.Check("gap4_no_other_probe_session_open", others == 0);
            await DurableStateAsync(run, o4, scope, first.CheckpointId, publicationFingerprint, secondFingerprint, token);
        }
        run.Step = "done";
    }

    private static async Task<(CommitProbeLookupOutcome Outcome, CommitProbeBatchRow[] Rows)> LookupFreshAsync(
        Func<Task<CommitProbeConnection>> open, Guid stateId, Guid batchId, string key, string fingerprint, CancellationToken token)
    {
        await using var fresh = await open();
        return await CommitProbeLookup.LookupAsync(fresh, stateId, batchId, key, fingerprint, token);
    }

    private static async Task PublicationVisibleAsync(CommitProbeRun run, CommitProbeConnection fresh, RecentFormSyntheticScope scope,
        Guid? checkpointId, string fingerprint, CancellationToken token)
    {
        var v = await fresh.ReadOnlyAsync(async (c, t) => new
        {
            State = await c.FootballSeasonIngestionStates.AsNoTracking().SingleAsync(s => s.Id == scope.StateId, t),
            Checkpoint = await c.FootballCoverageCheckpoints.AsNoTracking().SingleOrDefaultAsync(x => x.StateId == scope.StateId, t),
            Batch = await c.FootballIngestionBatches.AsNoTracking().SingleOrDefaultAsync(x => x.StateId == scope.StateId, t),
            Members = await c.FootballCheckpointMatches.CountAsync(x => x.StateId == scope.StateId, t),
            Versions = await c.FootballMatchVersions.CountAsync(x => x.StateId == scope.StateId && x.Generation == 1, t),
            Finished = await c.FootballMatchVersions.CountAsync(x => x.StateId == scope.StateId && x.Status == FootballMatchStatus.Finished, t),
            StandingRows = await c.FootballStandingRows.CountAsync(x => c.FootballCoverageCheckpoints
                .Any(k => k.StateId == scope.StateId && k.SnapshotId == x.SnapshotId), t)
        }, token);
        run.Check("gap1_generation_1_visible", v.State.Generation == 1);
        run.Check("gap1_pointer_visible", v.Checkpoint is not null && v.Checkpoint.Id == checkpointId
            && v.State.CurrentCheckpointId == checkpointId && v.State.ManifestBaselineId == checkpointId);
        run.Check("gap1_checkpoint_complete", v.Checkpoint is { Complete: true, Reconciled: true, ExpectedMatchCount: 380, Generation: 1,
            InvalidatedAtUtc: null });
        run.Check("gap1_batch_published", v.Batch is { Outcome: IngestionBatchOutcome.Published, BaselineGeneration: 0, FinalGeneration: 1,
            IdempotencyKey: PublicationKey } && v.Batch.RequestFingerprint == fingerprint);
        run.Check("gap1_membership_380", v.Members == 380);
        run.Check("gap1_versions_380", v.Versions == 380);
        run.Check("gap1_finished_versions_22", v.Finished == 22);
        run.Check("gap1_standing_rows_20", v.StandingRows == 20);
    }

    private static async Task DurableStateAsync(CommitProbeRun run, CommitProbeConnection fresh, RecentFormSyntheticScope scope,
        Guid? firstCheckpoint, string firstFingerprint, string secondFingerprint, CancellationToken token)
    {
        var d = await fresh.ReadOnlyAsync(async (c, t) => new
        {
            State = await c.FootballSeasonIngestionStates.AsNoTracking().SingleAsync(s => s.Id == scope.StateId, t),
            Batches = await c.FootballIngestionBatches.AsNoTracking().Where(b => b.StateId == scope.StateId)
                .OrderBy(b => b.FinalGeneration).ToArrayAsync(t),
            Checkpoints = await c.FootballCoverageCheckpoints.AsNoTracking().Where(x => x.StateId == scope.StateId)
                .OrderBy(x => x.Generation).ToArrayAsync(t),
            Versions = await c.FootballMatchVersions.CountAsync(x => x.StateId == scope.StateId, t),
            Members = await c.FootballCheckpointMatches.CountAsync(x => x.StateId == scope.StateId, t),
            Snapshots = await c.FootballStandingSnapshots.CountAsync(x => x.SeasonId == scope.Season.Id, t),
            StandingRows = await c.FootballStandingRows.CountAsync(x => c.FootballStandingSnapshots
                .Any(s => s.SeasonId == scope.Season.Id && s.Id == x.SnapshotId), t),
            SeasonTeams = await c.FootballSeasonTeams.CountAsync(x => x.SeasonId == scope.Season.Id, t),
            Matches = await c.FootballMatches.CountAsync(x => x.SeasonId == scope.Season.Id, t),
            MatchMappings = await c.FootballMatchExternalIdentities.CountAsync(t)
        }, token);
        run.Check("gap4_state_generation_2", d.State.Generation == 2 && d.Checkpoints.Length == 2
            && d.State.CurrentCheckpointId == d.Checkpoints[1].Id && d.State.ManifestBaselineId == firstCheckpoint);
        run.Check("gap4_two_published_batches", d.Batches is
            [{ IdempotencyKey: PublicationKey, BaselineGeneration: 0, FinalGeneration: 1, Outcome: IngestionBatchOutcome.Published },
             { IdempotencyKey: LostResponseKey, BaselineGeneration: 1, FinalGeneration: 2, Outcome: IngestionBatchOutcome.Published }]
            && d.Batches[0].RequestFingerprint == firstFingerprint && d.Batches[1].RequestFingerprint == secondFingerprint);
        run.Check("gap4_lifecycle_durable", d.Checkpoints[0].Id == firstCheckpoint && d.Checkpoints[0].SuccessorId == d.Checkpoints[1].Id
            && d.Checkpoints[0].InvalidatedAtUtc is not null && d.Checkpoints[1].InvalidatedAtUtc is null
            && d.Checkpoints.All(x => x is { Complete: true, Reconciled: true, ExpectedMatchCount: 380 }));
        run.Check("gap4_versions_760_members_760", d.Versions == 760 && d.Members == 760);
        run.Check("gap4_snapshots_2_rows_40", d.Snapshots == 2 && d.StandingRows == 40);
        run.Check("gap4_seed_identities_intact", d.SeasonTeams == 20 && d.Matches == 380 && d.MatchMappings == 380);
    }
}
