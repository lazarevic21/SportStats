using System.Data.Common;
using System.Diagnostics;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.CombinedIngestion;
using SportStats.Infrastructure.Persistence.Standings;

namespace SportStats.IntegrationTests;

/// <summary>Priority 4 scenarios (docs/recent-form-priority-4-runtime-verification-plan.md, section 7).</summary>
public enum RecentFormScenario
{
    /// <summary>Order 3: constraint and privilege-absence probes against a real publication.</summary>
    Constraints,
    /// <summary>Order 4: full 380-fixture publication through the internal route, checked at the commit point.</summary>
    Publication,
    /// <summary>Order 5: a second session blocks on the scope lock and times out within its bounded wait.</summary>
    LockTimeout,
    /// <summary>Order 5: a second session waits, then continues after the first rolls back and finds nothing of it.</summary>
    LockWaitThenContinue,
    /// <summary>Order 5: real SQL stale-baseline rejection against a state already at generation 1.</summary>
    StaleBaseline,
    /// <summary>Same-key retry of the generation-1 batch returns AlreadyApplied from a real lookup.</summary>
    AlreadyApplied,
    /// <summary>Same key with a different capture is rejected as an idempotency conflict.</summary>
    IdempotencyConflict,
    /// <summary>Order 6: authenticated adverse evidence commits invalidation-only and blocks reading.</summary>
    InvalidationOnly,
    /// <summary>Orders 7 and 8: reader parity with the calculator, boundaries, one statement, ordering, plan.</summary>
    ReaderParity,
    /// <summary>Order 7: 379-member checkpoint refused (380 control accepted); newest standings without coverage.</summary>
    ReaderRejections
}

/// <summary>Fault points of plan section 6, each after the named step of the real session.</summary>
public enum RecentFormFaultPoint { AfterStaging, AfterFirstSave, AfterInvalidationUpdate, AfterPointerSave }

/// <summary>Value-free outcome. FailedChecks holds check names only, never data or provider diagnostics.</summary>
public sealed record RecentFormScenarioObservation(CombinedIngestionDisposition? Disposition, string? Reason,
    string? Exception, IReadOnlyList<string> FailedChecks, int ChecksRun, bool ProbeReached, bool TrackingEmpty,
    bool AllFixtureRowsRolledBack, string? Evidence);

public sealed partial class PostgreSqlTestDatabaseFixture
{
    private static readonly TimeSpan RecentFormScenarioTimeout = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Runs one Priority 4 scenario. The real EfCombinedIngestionSession owns the only transaction (it refuses an
    /// existing one), so the synthetic scope is seeded inside it right after BEGIN. The commit-probe decorator runs
    /// the commit-point checks and returns without committing; it then rolls back. NeverCommitInterceptor stays.
    /// </summary>
    public async Task<RecentFormScenarioObservation> RunRecentFormScenarioAsync(RecentFormScenario scenario, CancellationToken token = default)
    {
        if (!Enum.IsDefined(scenario)) throw new InvalidOperationException("The guarded scenario is unavailable.");
        return await RunRecentFormAsync(scenario, null, false, token);
    }

    /// <summary>Order 4: fail or cancel after one step; nothing partial is visible elsewhere and all rows roll back.</summary>
    public async Task<RecentFormScenarioObservation> RunRecentFormFaultScenarioAsync(RecentFormFaultPoint point, bool cancel,
        CancellationToken token = default)
    {
        if (!Enum.IsDefined(point)) throw new InvalidOperationException("The guarded scenario is unavailable.");
        return await RunRecentFormAsync(RecentFormScenario.Publication, point, cancel, token);
    }

    private async Task<RecentFormScenarioObservation> RunRecentFormAsync(RecentFormScenario scenario, RecentFormFaultPoint? fault,
        bool cancel, CancellationToken token)
    {
        ValidateLiveOptIn(Environment.GetEnvironmentVariable("SPORTSTATS_RUN_POSTGRES_TESTS"));
        if (unusable) throw new InvalidOperationException("The guarded scenario is unavailable.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(RecentFormScenarioTimeout);
        token = timeout.Token;
        await VerifyOwnedSessionAsync(token);
        if (context.Database.CurrentTransaction is not null || context.ChangeTracker.Entries().Any())
            throw new InvalidOperationException("A clean fixture session is required.");
        var football = await context.Sports.AsNoTracking().SingleOrDefaultAsync(s => s.Code == "football", token)
            ?? throw new InvalidOperationException("sportstats_test requires an existing football Sport; no fixture rows will be inserted.");
        if (await context.Competitions.AnyAsync(c => c.SportId == football.Id && c.Code == "PL", token))
            throw new InvalidOperationException("sportstats_test must have an unoccupied football/PL scope; permanent rows will not be changed.");

        var scope = new RecentFormSyntheticScope(football);
        var run = new RecentFormRun(scenario, scope);
        await using var observer = await OpenAsync(Environment.GetEnvironmentVariable("SPORTSTATS_TEST_CONNECTION_STRING"), token);
        await observer.VerifyOwnedSessionAsync(token);
        using var operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await using var sessionContext = new SportStatsDbContext(CreateScenarioOptions(connection, scenarioInterceptor));
        var prior = scenario is RecentFormScenario.StaleBaseline or RecentFormScenario.AlreadyApplied
            or RecentFormScenario.IdempotencyConflict or RecentFormScenario.InvalidationOnly
            ? await CapturePriorPublicationAsync(scope, token) : null;
        var probe = new CommitProbeSession(new EfCombinedIngestionSession(sessionContext, TimeSpan.FromSeconds(10)), sessionContext,
            (tx, t) => SeedAsync(sessionContext, tx, scope, prior, t),
            (tx, t) => CommitPointAsync(run, tx, observer, t), fault,
            async (tx, t) =>
            {
                await ObserverSeesNothingAsync(run, observer, "fault", t);
                if (cancel) { await operationCancellation.CancelAsync(); operationCancellation.Token.ThrowIfCancellationRequested(); }
                throw new InjectedRecentFormFault();
            });

        var (request, evidence) = scenario switch
        {
            RecentFormScenario.StaleBaseline => (scope.Request(5003, "p4-stale-batch", 0), scope.Evidence(1)),
            RecentFormScenario.AlreadyApplied => (prior!.Request, prior.Evidence),
            RecentFormScenario.IdempotencyConflict => (prior!.Request with { MatchCapture = scope.Capture with { ServerDateUtc = scope.Capture.RetrievedAtUtc } }, prior.Evidence),
            RecentFormScenario.InvalidationOnly => scope.AdverseReplacement(prior!.Stage.Checkpoint!.Id),
            _ => (scope.Request(5001, "p4-publication-batch", 0), scope.Evidence(1))
        };
        CombinedIngestionResult? result = null;
        string? exception = null;
        try
        {
            result = await CombinedIngestionOperation.ExecuteAsync(probe, request, evidence, operationCancellation.Token);
        }
        catch (Exception error) when (fault is not null && (error is InjectedRecentFormFault || cancel && error is OperationCanceledException))
        {
            exception = error.GetType().Name;
        }
        finally
        {
            scenarioInterceptor.Deactivate();
            await ResolveContenderAsync(run, token);
        }
        if (probe.CleanupFailed)
        {
            unusable = true;
            await connection.DisposeAsync();
            throw new InvalidOperationException("Full test transaction rollback could not be confirmed; the fixture was closed and is unusable.");
        }

        run.Check("session_rolled_back", probe.RolledBack);
        if (fault is not null)
        {
            run.Check("fault_reached", probe.FaultReached);
            run.Check("fault_not_published", result is null && !probe.ProbeReached);
        }
        var trackingEmpty = !sessionContext.ChangeTracker.Entries().Any() && !context.ChangeTracker.Entries().Any()
            && context.Database.CurrentTransaction is null;
        // Reads on the same connection after rollback: if the transaction were still open, these rows would be visible.
        await VerifyOwnedSessionAsync(token);
        var removed = await NothingRemainsAsync(context, scope, token);
        run.Check("observer_sees_nothing_after_rollback", await NothingRemainsAsync(observer.context, scope, token));
        return new(result?.Disposition, result?.Reason, exception, run.Failures.AsReadOnly(), run.ChecksRun, probe.ProbeReached,
            trackingEmpty, removed, run.Evidence.Length == 0 ? null : run.Evidence.ToString());
    }

    // ---- seeding inside the session's own transaction -------------------------------------------------------------

    private async Task SeedAsync(SportStatsDbContext sessionContext, NpgsqlTransaction transaction, RecentFormSyntheticScope scope,
        PriorPublication? prior, CancellationToken token)
    {
        scenarioInterceptor.ActivateRecentForm(connection, transaction, () => VerifyOwnedSessionAsync(transaction, token));
        // The Sport row exists; attach it unchanged so the graph insert never adds it.
        sessionContext.Attach(scope.Competition.Sport);
        sessionContext.AddRange(scope.IdentityRows());
        sessionContext.Add(scope.NewState());
        await sessionContext.SaveChangesAsync(token);
        sessionContext.ChangeTracker.Clear();
        if (prior is null) return;
        // A prior generation-1 publication, built by the real CombinedIngestionOperation against an in-memory read
        // set and persisted here with the real staging seam, because a second ExecuteAsync cannot share a transaction.
        new EfCombinedIngestionSession(sessionContext).StageRows(prior.Stage);
        await sessionContext.SaveChangesAsync(token);
        sessionContext.ChangeTracker.Clear();
        var state = await sessionContext.FootballSeasonIngestionStates.AsTracking().SingleAsync(x => x.Id == scope.StateId, token);
        state.Advance(0, prior.Stage.Checkpoint, prior.Stage.Checkpoint!.Id);
        await sessionContext.SaveChangesAsync(token);
        sessionContext.ChangeTracker.Clear();
    }

    internal sealed record PriorPublication(CombinedIngestionRequest Request, CombinedIngestionApprovedEvidence Evidence,
        CombinedIngestionStage Stage);

    // Database-free; also exercised by the offline RecentFormSyntheticScopeTests.
    internal static async Task<PriorPublication> CapturePriorPublicationAsync(RecentFormSyntheticScope scope, CancellationToken token)
    {
        var request = scope.Request(5001, "p4-publication-batch", 0);
        var evidence = scope.Evidence(1);
        var capture = new StageCaptureSession(scope);
        var result = await CombinedIngestionOperation.ExecuteAsync(capture, request, evidence, token);
        if (result.Disposition != CombinedIngestionDisposition.Published || capture.Stage?.Checkpoint is null)
            throw new InvalidOperationException("The synthetic prior publication could not be built.");
        return new(request, evidence, capture.Stage);
    }

    // ---- commit-point checks (inside the uncommitted transaction) ----------------------------------------------------

    private async Task CommitPointAsync(RecentFormRun run, NpgsqlTransaction transaction, PostgreSqlTestDatabaseFixture observer,
        CancellationToken token)
    {
        try
        {
            switch (run.Scenario)
            {
                case RecentFormScenario.Constraints:
                    await PublicationVisibleAsync(run, transaction, observer, token);
                    await ConstraintProbesAsync(run, transaction, token);
                    break;
                case RecentFormScenario.Publication:
                    await PublicationVisibleAsync(run, transaction, observer, token);
                    break;
                case RecentFormScenario.LockTimeout:
                case RecentFormScenario.LockWaitThenContinue:
                    await LockContentionAsync(run, transaction, token);
                    break;
                case RecentFormScenario.InvalidationOnly:
                    await InvalidationVisibleAsync(run, transaction, observer, token);
                    break;
                case RecentFormScenario.ReaderParity:
                    await ReaderParityAsync(run, transaction, token);
                    break;
                case RecentFormScenario.ReaderRejections:
                    await ReaderRejectionsAsync(run, transaction, token);
                    break;
                default:
                    run.Check("unexpected_commit_point", false);
                    break;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException || !token.IsCancellationRequested)
        {
            run.Check("commit_point_exception:" + error.GetType().Name + (error is PostgresException pg ? ":" + pg.SqlState : ""), false);
        }
    }

    private async Task PublicationVisibleAsync(RecentFormRun run, NpgsqlTransaction transaction, PostgreSqlTestDatabaseFixture observer,
        CancellationToken token)
    {
        var scope = run.Scope;
        await using var read = await ReadContextAsync(transaction, null, token);
        var state = await read.FootballSeasonIngestionStates.AsNoTracking().SingleAsync(x => x.Id == scope.StateId, token);
        var checkpoint = await read.FootballCoverageCheckpoints.AsNoTracking().SingleOrDefaultAsync(x => x.StateId == scope.StateId, token);
        var batch = await read.FootballIngestionBatches.AsNoTracking().SingleOrDefaultAsync(x => x.StateId == scope.StateId, token);
        run.Check("generation_advanced", state.Generation == 1);
        run.Check("pointer_set", checkpoint is not null && state.CurrentCheckpointId == checkpoint.Id && state.ManifestBaselineId == checkpoint.Id);
        run.Check("checkpoint_complete", checkpoint is { Complete: true, Reconciled: true, ExpectedMatchCount: 380, Generation: 1, InvalidatedAtUtc: null });
        run.Check("batch_published", batch is { Outcome: IngestionBatchOutcome.Published, BaselineGeneration: 0, FinalGeneration: 1 } && batch.RequestFingerprint is not null);
        run.Check("membership_380", checkpoint is not null && await read.FootballCheckpointMatches.CountAsync(x => x.CheckpointId == checkpoint.Id, token) == 380);
        run.Check("versions_380", await read.FootballMatchVersions.CountAsync(x => x.StateId == scope.StateId && x.Generation == 1, token) == 380);
        run.Check("finished_versions_22", await read.FootballMatchVersions.CountAsync(x => x.StateId == scope.StateId && x.Status == FootballMatchStatus.Finished, token) == 22);
        run.Check("standing_rows_20", checkpoint is not null && await read.FootballStandingRows.CountAsync(x => x.SnapshotId == checkpoint.SnapshotId, token) == 20);
        await ObserverSeesNothingAsync(run, observer, "commit_point", token);
    }

    private static async Task ObserverSeesNothingAsync(RecentFormRun run, PostgreSqlTestDatabaseFixture observer, string when,
        CancellationToken token)
    {
        await observer.VerifyOwnedSessionAsync(token);
        run.Check("observer_invisible_" + when, await NothingRemainsAsync(observer.context, run.Scope, token));
    }

    private static async Task<bool> NothingRemainsAsync(SportStatsDbContext reader, RecentFormSyntheticScope scope, CancellationToken token)
    {
        var teamIds = scope.Participants.Select(p => p.TeamId).ToArray();
        return !await reader.Competitions.AnyAsync(c => c.Id == scope.Competition.Id, token)
            && !await reader.Seasons.AnyAsync(s => s.Id == scope.Season.Id, token)
            && !await reader.FootballTeams.AnyAsync(t => teamIds.Contains(t.Id), token)
            && !await reader.FootballMatches.AnyAsync(m => m.SeasonId == scope.Season.Id, token)
            && !await reader.FootballMatchExternalIdentities.AnyAsync(m => m.Id == scope.Id(7000), token)
            && !await reader.FootballSeasonIngestionStates.AnyAsync(s => s.Id == scope.StateId, token)
            && !await reader.FootballIngestionBatches.AnyAsync(b => b.StateId == scope.StateId, token)
            && !await reader.FootballMatchVersions.AnyAsync(v => v.StateId == scope.StateId, token)
            && !await reader.FootballCoverageCheckpoints.AnyAsync(c => c.StateId == scope.StateId, token)
            && !await reader.FootballCheckpointMatches.AnyAsync(c => c.StateId == scope.StateId, token)
            && !await reader.FootballStandingSnapshots.AnyAsync(s => s.SeasonId == scope.Season.Id, token);
    }

    // ---- order 3: constraints and privilege absence -------------------------------------------------------------------

    private async Task ConstraintProbesAsync(RecentFormRun run, NpgsqlTransaction transaction, CancellationToken token)
    {
        var scope = run.Scope;
        await using var read = await ReadContextAsync(transaction, null, token);
        var batch = await read.FootballIngestionBatches.AsNoTracking().SingleAsync(x => x.StateId == scope.StateId, token);
        var checkpoint = await read.FootballCoverageCheckpoints.AsNoTracking().SingleAsync(x => x.StateId == scope.StateId, token);
        var finished = await read.FootballMatchVersions.AsNoTracking().FirstAsync(x => x.StateId == scope.StateId && x.Status == FootballMatchStatus.Finished, token);
        var member = await read.FootballCheckpointMatches.AsNoTracking().FirstAsync(x => x.CheckpointId == checkpoint.Id, token);
        var random = Guid.NewGuid();

        // Each probe copies a valid row, changes the named fields, and must fail inside its own savepoint.
        string Copy(string table, string key, string patch) =>
            $"INSERT INTO football.{table} SELECT (jsonb_populate_record(NULL::football.{table}, to_jsonb(t) || {patch})).* FROM football.{table} t WHERE {key}";
        await ExpectAsync(run, transaction, "duplicate_idempotency_key", "23505",
            Copy("ingestion_batches", "t.\"Id\" = @id", "jsonb_build_object('Id', @new)"), batch.Id, random);
        await ExpectAsync(run, transaction, "batch_season_mismatch", "23503",
            Copy("ingestion_batches", "t.\"Id\" = @id", "jsonb_build_object('Id', @new, 'IdempotencyKey', 'p4-probe', 'SeasonId', @new)"), batch.Id, random);
        await ExpectAsync(run, transaction, "version_orphan_batch", "23503",
            Copy("match_versions", "t.\"Id\" = @id", "jsonb_build_object('Id', @new, 'BatchId', @new)"), finished.Id, random);
        await ExpectAsync(run, transaction, "version_finished_without_goals", "23514",
            Copy("match_versions", "t.\"Id\" = @id", "jsonb_build_object('Id', @new, 'HomeGoals', NULL, 'HomeGoalsPresence', 1)"), finished.Id, random);
        await ExpectAsync(run, transaction, "version_presence_mismatch", "23514",
            Copy("match_versions", "t.\"Id\" = @id", "jsonb_build_object('Id', @new, 'KickoffPresence', 1)"), finished.Id, random);
        await ExpectAsync(run, transaction, "checkpoint_state_mismatch", "23503",
            Copy("coverage_checkpoints", "t.\"Id\" = @id", "jsonb_build_object('Id', @new, 'StateId', @new)"), checkpoint.Id, random);
        await ExpectAsync(run, transaction, "membership_wrong_generation", "23514",
            Copy("checkpoint_matches", "t.\"CheckpointId\" = @id AND t.\"MatchId\" = @match",
                "jsonb_build_object('VersionGeneration', t.\"CheckpointGeneration\" + 1)"), checkpoint.Id, random, member.MatchId);
        await ExpectAsync(run, transaction, "membership_orphan_version", "23503",
            Copy("checkpoint_matches", "t.\"CheckpointId\" = @id AND t.\"MatchId\" = @match",
                "jsonb_build_object('MatchId', @new, 'MatchVersionId', @new, 'ProviderMatchId', 'p4-orphan')"), checkpoint.Id, random, member.MatchId);

        // D-P4-2 absence: immutable evidence and non-granted columns refuse UPDATE; nothing may be deleted or truncated.
        await ExpectAsync(run, transaction, "no_update_match_versions", "42501",
            "UPDATE football.match_versions SET \"HomeGoals\" = \"HomeGoals\" WHERE \"Id\" = @id", finished.Id);
        await ExpectAsync(run, transaction, "no_update_ingestion_batches", "42501",
            "UPDATE football.ingestion_batches SET \"PolicyVersion\" = \"PolicyVersion\" WHERE \"Id\" = @id", batch.Id);
        await ExpectAsync(run, transaction, "no_update_checkpoint_matches", "42501",
            "UPDATE football.checkpoint_matches SET \"ProviderMatchId\" = \"ProviderMatchId\" WHERE \"CheckpointId\" = @id", checkpoint.Id);
        await ExpectAsync(run, transaction, "no_update_checkpoint_scope_column", "42501",
            "UPDATE football.coverage_checkpoints SET \"Complete\" = \"Complete\" WHERE \"Id\" = @id", checkpoint.Id);
        await ExpectAsync(run, transaction, "no_update_state_scope_column", "42501",
            "UPDATE football.season_ingestion_state SET \"SeasonId\" = \"SeasonId\" WHERE \"Id\" = @id", scope.StateId);
        await ExpectAsync(run, transaction, "no_delete_referenced_version", "42501",
            "DELETE FROM football.match_versions WHERE \"Id\" = @id", finished.Id);
        await ExpectAsync(run, transaction, "no_delete_referenced_checkpoint", "42501",
            "DELETE FROM football.coverage_checkpoints WHERE \"Id\" = @id", checkpoint.Id);
        await ExpectAsync(run, transaction, "no_truncate_membership", "42501", "TRUNCATE football.checkpoint_matches");
        await ExpectAsync(run, transaction, "no_access_migration_history", "42501",
            "SELECT count(*) FROM platform.\"__EFMigrationsHistory\"");
        // The granted lifecycle columns stay writable (the writer relies on them).
        await ExpectAsync(run, transaction, "granted_checkpoint_lifecycle_update", null,
            "UPDATE football.coverage_checkpoints SET \"InvalidationReason\" = \"InvalidationReason\" WHERE \"Id\" = @id", checkpoint.Id);
    }

    /// <summary>Runs one statement in a savepoint and rolls it back. expected null means it must succeed.</summary>
    private async Task ExpectAsync(RecentFormRun run, NpgsqlTransaction transaction, string name, string? expected, string sql,
        Guid id = default, Guid fresh = default, Guid match = default)
    {
        const string savepoint = "p4_probe";
        await transaction.SaveAsync(savepoint);
        string? state = null;
        try
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 30 };
            if (sql.Contains("@id", StringComparison.Ordinal)) command.Parameters.AddWithValue("id", id);
            if (sql.Contains("@new", StringComparison.Ordinal)) command.Parameters.AddWithValue("new", fresh);
            if (sql.Contains("@match", StringComparison.Ordinal)) command.Parameters.AddWithValue("match", match);
            var affected = await command.ExecuteNonQueryAsync();
            if (expected is null && sql.StartsWith("UPDATE", StringComparison.Ordinal) && affected != 1) state = "rows:" + affected;
        }
        catch (PostgresException error) { state = error.SqlState; }
        finally { await transaction.RollbackAsync(savepoint); await transaction.ReleaseAsync(savepoint); }
        run.Check("constraint_" + name + (state == expected ? "" : "_got_" + (state ?? "success")), state == expected);
    }

    // ---- order 5: lock contention with a second verified session -------------------------------------------------------

    private async Task LockContentionAsync(RecentFormRun run, NpgsqlTransaction transaction, CancellationToken token)
    {
        var timeoutCase = run.Scenario == RecentFormScenario.LockTimeout;
        var wait = timeoutCase ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(30);
        var contender = await OpenAsync(Environment.GetEnvironmentVariable("SPORTSTATS_TEST_CONNECTION_STRING"), token);
        var handedOver = false;
        try
        {
        await contender.VerifyOwnedSessionAsync(token);
        var started = Stopwatch.StartNew();
        var pending = CombinedIngestionOperation.ExecuteAsync(new EfCombinedIngestionSession(contender.context, wait),
            run.Scope.Request(5004, "p4-contender-batch", 0), run.Scope.Evidence(1), token);
        var blocked = false;
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            while (!blocked && !pending.IsCompleted)
            {
                await using var command = new NpgsqlCommand("SELECT $1 = ANY(pg_catalog.pg_blocking_pids($2))", connection, transaction) { CommandTimeout = 5 };
                command.Parameters.AddWithValue(connection.ProcessID);
                command.Parameters.AddWithValue(contender.connection.ProcessID);
                blocked = (bool)(await command.ExecuteScalarAsync(deadline.Token))!;
                if (!blocked) await Task.Delay(50, deadline.Token);
            }
        }
        run.Check("contender_blocked_by_holder", blocked);
        if (timeoutCase)
        {
            Exception? failure = null;
            try { await pending; } catch (Exception error) { failure = error; }
            started.Stop();
            run.Check("contender_timed_out", failure is not null);
            run.Check("contender_wait_bounded", started.Elapsed >= wait - TimeSpan.FromMilliseconds(250) && started.Elapsed < wait + TimeSpan.FromSeconds(10));
            run.Evidence.Append("contender_failure=").Append(failure?.GetType().Name).Append(failure is PostgresException pg ? ":" + pg.SqlState : "")
                .Append("; elapsed_ms=").Append((long)started.Elapsed.TotalMilliseconds).AppendLine();
        }
        else
        {
            run.Check("contender_still_waiting_at_commit_point", !pending.IsCompleted);
            // Ownership moves to the run: the contender must outlive this probe until the holder rolls back.
            run.PendingContender = pending;
            run.KeepAlive = contender;
            handedOver = true;
        }
        }
        finally
        {
            if (!handedOver) await contender.DisposeAsync();
        }
    }

    /// <summary>After the holder rolled back, the waiting contender must proceed and find nothing of the holder's work.</summary>
    private static async Task ResolveContenderAsync(RecentFormRun run, CancellationToken token)
    {
        if (run.PendingContender is not { } pending) return;
        try
        {
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(45), token);
            run.Check("contender_continued_after_holder_rollback", result.Disposition == CombinedIngestionDisposition.Rejected
                && result.Reason == "ingestion_state_missing");
        }
        catch (Exception error) { run.Check("contender_failed:" + error.GetType().Name, false); }
        finally
        {
            run.PendingContender = null;
            if (run.KeepAlive is { } keep) { run.KeepAlive = null; await keep.DisposeAsync(); }
        }
    }

    // ---- order 6: invalidation-only -------------------------------------------------------------------------------------

    private async Task InvalidationVisibleAsync(RecentFormRun run, NpgsqlTransaction transaction, PostgreSqlTestDatabaseFixture observer,
        CancellationToken token)
    {
        var scope = run.Scope;
        await using var read = await ReadContextAsync(transaction, null, token);
        var state = await read.FootballSeasonIngestionStates.AsNoTracking().SingleAsync(x => x.Id == scope.StateId, token);
        var old = await read.FootballCoverageCheckpoints.AsNoTracking().SingleAsync(x => x.StateId == scope.StateId, token);
        var batches = await read.FootballIngestionBatches.AsNoTracking().Where(x => x.StateId == scope.StateId).ToListAsync(token);
        run.Check("generation_2", state.Generation == 2);
        run.Check("pointer_cleared", state.CurrentCheckpointId is null);
        run.Check("baseline_retained", state.ManifestBaselineId == old.Id);
        run.Check("coverage_invalidated", old.InvalidatedAtUtc is not null && old.InvalidationReason == "p4-synthetic-authenticated-adverse" && old.SuccessorId is null);
        run.Check("invalidation_batch", batches.Count == 2 && batches.Count(b => b.Outcome == IngestionBatchOutcome.InvalidationOnly && b.FinalGeneration == 2) == 1);
        run.Check("evidence_retained", await read.FootballMatchVersions.CountAsync(x => x.StateId == scope.StateId, token) == 380
            && await read.FootballCheckpointMatches.CountAsync(x => x.CheckpointId == old.Id, token) == 380);
        var outcome = await ReadRecentFormAsync(transaction, scope, PolicyFor(), RecentFormSyntheticScope.Now.AddMinutes(1), token);
        run.Check("reader_unavailable_after_invalidation", outcome.Result is { CoverageVerified: false, CheckpointId: null } && outcome.Result.SnapshotId is not null);
        await ObserverSeesNothingAsync(run, observer, "commit_point", token);
    }

    // ---- orders 7 and 8: reader ----------------------------------------------------------------------------------------

    private static RecentFormReadPolicy PolicyFor(string? version = null) =>
        new(version ?? RecentFormSyntheticScope.PolicyVersion, RecentFormSyntheticScope.CutoffMeaning);

    private async Task ReaderParityAsync(RecentFormRun run, NpgsqlTransaction transaction, CancellationToken token)
    {
        var scope = run.Scope;
        var expected = scope.Calculate();
        run.Check("calculator_succeeded", expected.Succeeded);
        var at = RecentFormSyntheticScope.Now.AddMinutes(1);
        var read = await ReadRecentFormAsync(transaction, scope, PolicyFor(), at, token, explain: true);
        run.Check("reader_one_statement", read.Statements == 1);
        run.Check("reader_coverage_verified", read.Result.CoverageVerified && read.Result.CheckpointId is not null);
        run.Check("reader_all_teams", read.Result.ResultsByTeam.Count == 20);
        foreach (var team in scope.Participants.Select(p => p.TeamId))
        {
            var want = expected.ResultsByTeam.TryGetValue(team, out var w) ? w : [];
            var got = read.Result.ResultsByTeam.TryGetValue(team, out var g) ? g : [];
            if (!want.SequenceEqual(got)) run.Check("parity_team_" + Array.FindIndex(scope.Participants, p => p.TeamId == team), false);
        }
        run.ChecksRun++;
        var counts = scope.Participants.Select(p => read.Result.ResultsByTeam.TryGetValue(p.TeamId, out var g) ? g.Count : -1).ToArray();
        run.Check("counts_cover_0_to_5", counts[0] == 5 && counts[1] == 5 && counts[2] == 2 && counts[6] == 1 && counts[19] == 0);
        run.Check("outcomes_w_d_l", read.Result.ResultsByTeam.Values.SelectMany(x => x).Select(x => x.Result).Distinct().Count() == 3);
        run.Check("cutoff_boundary_included", read.Result.ResultsByTeam[scope.Participants[1].TeamId].Any(x => x.KickoffUtc == RecentFormSyntheticScope.CutoffUtc));
        run.Check("unfinished_excluded", read.Result.ResultsByTeam.Values.SelectMany(x => x).All(x => scope.Results[Array.FindIndex(scope.Fixtures, f => f.MatchId == x.MatchId)].Status == "FINISHED"));
        run.Check("tie_top_five_identical", read.Result.ResultsByTeam[scope.Participants[0].TeamId].All(x => x.KickoffUtc == RecentFormSyntheticScope.TiedKickoffUtc));

        // Freshness and policy boundaries: the same checkpoint becomes unavailable, never partially available.
        foreach (var (name, when, policy) in new[]
        {
            ("expiry_exclusive", RecentFormSyntheticScope.ExpiresAtUtc, PolicyFor()),
            ("before_verification", RecentFormSyntheticScope.Now.AddMilliseconds(-1), PolicyFor()),
            ("other_policy_version", at, PolicyFor("p4-other-policy"))
        })
        {
            var refused = await ReadRecentFormAsync(transaction, scope, policy, when, token);
            run.Check("refused_" + name, refused.Result is { CoverageVerified: false, CheckpointId: null } && refused.Result.ResultsByTeam.Count == 0);
        }
        var lastMoment = await ReadRecentFormAsync(transaction, scope, PolicyFor(), RecentFormSyntheticScope.ExpiresAtUtc.AddMilliseconds(-1), token);
        run.Check("accepted_just_before_expiry", lastMoment.Result.CoverageVerified);

        // Order 8: PostgreSQL uuid::text COLLATE "C" order equals .NET Guid order, including adversarial UUIDs.
        var ids = scope.Fixtures.Select(f => f.MatchId).Concat(
            new[] { "00000000-0000-0000-0000-000000000001", "80000000-0000-0000-0000-000000000000", "7fffffff-ffff-ffff-ffff-ffffffffffff",
             "ffffffff-ffff-ffff-ffff-ffffffffffff", "00000000-8000-0000-0000-000000000000", "00000000-0000-8000-0000-000000000000",
             "00000000-0000-0000-8000-000000000000", "00000000-0000-0000-0080-000000000000", "00000000-0000-0000-0000-800000000000" }
            .Select(Guid.Parse)).ToArray();
        await using (var command = new NpgsqlCommand("SELECT x::text FROM unnest($1::uuid[]) x ORDER BY x::text COLLATE \"C\"", connection, transaction) { CommandTimeout = 30 })
        {
            command.Parameters.AddWithValue(ids);
            var database = new List<string>();
            await using (var reader = await command.ExecuteReaderAsync(token))
                while (await reader.ReadAsync(token)) database.Add(reader.GetString(0));
            run.Check("uuid_order_parity", database.SequenceEqual(ids.Order().Select(x => x.ToString("D"))));
        }
        run.Evidence.AppendLine("EXPLAIN (reader statement, 380-fixture dataset, no ANALYZE):").AppendLine(read.Plan);
    }

    private async Task ReaderRejectionsAsync(RecentFormRun run, NpgsqlTransaction transaction, CancellationToken token)
    {
        var scope = run.Scope;
        var at = RecentFormSyntheticScope.Now.AddMinutes(1);
        await using var read = await ReadContextAsync(transaction, null, token);
        var batch = await read.FootballIngestionBatches.AsNoTracking().SingleAsync(x => x.StateId == scope.StateId, token);
        var checkpoint = await read.FootballCoverageCheckpoints.AsNoTracking().SingleAsync(x => x.StateId == scope.StateId, token);
        var baseline = await ReadRecentFormAsync(transaction, scope, PolicyFor(), at, token);
        run.Check("baseline_verified", baseline.Result.CoverageVerified);

        // A successor checkpoint copied from the published one: 380 members is accepted, 379 must be refused whole.
        foreach (var members in new[] { 380, 379 })
        {
            await transaction.SaveAsync("p4_successor");
            try
            {
                var newBatch = Guid.NewGuid();
                var newCheckpoint = Guid.NewGuid();
                await ExecuteAsync(transaction, """
                    INSERT INTO football.ingestion_batches SELECT (jsonb_populate_record(NULL::football.ingestion_batches, to_jsonb(b)
                      || jsonb_build_object('Id', $2, 'IdempotencyKey', 'p4-successor', 'BaselineGeneration', b."FinalGeneration",
                                            'FinalGeneration', b."FinalGeneration" + 1))).*
                    FROM football.ingestion_batches b WHERE b."Id" = $1
                    """, batch.Id, newBatch);
                await ExecuteAsync(transaction, """
                    INSERT INTO football.coverage_checkpoints SELECT (jsonb_populate_record(NULL::football.coverage_checkpoints, to_jsonb(c)
                      || jsonb_build_object('Id', $2, 'BatchId', $3, 'Generation', c."Generation" + 1, 'MappingGeneration', c."Generation",
                                            'ManifestBaselineId', c."Id"))).*
                    FROM football.coverage_checkpoints c WHERE c."Id" = $1
                    """, checkpoint.Id, newCheckpoint, newBatch);
                await ExecuteAsync(transaction, $"""
                    INSERT INTO football.checkpoint_matches SELECT (jsonb_populate_record(NULL::football.checkpoint_matches, to_jsonb(m)
                      || jsonb_build_object('CheckpointId', $2, 'CheckpointGeneration', m."CheckpointGeneration" + 1))).*
                    FROM (SELECT * FROM football.checkpoint_matches WHERE "CheckpointId" = $1 ORDER BY "MatchId" LIMIT {members}) m
                    """, checkpoint.Id, newCheckpoint);
                await ExecuteAsync(transaction, """
                    UPDATE football.season_ingestion_state SET "Generation" = "Generation" + 1, "CurrentCheckpointId" = $2 WHERE "Id" = $1
                    """, scope.StateId, newCheckpoint);
                var outcome = await ReadRecentFormAsync(transaction, scope, PolicyFor(), at, token);
                if (members == 380)
                    run.Check("successor_380_accepted", outcome.Result.CoverageVerified && outcome.Result.CheckpointId == newCheckpoint
                        && outcome.Result.ResultsByTeam.Count == 20);
                else
                    run.Check("successor_379_refused_whole", outcome.Result is { CoverageVerified: false, CheckpointId: null }
                        && outcome.Result.SnapshotId == baseline.Result.SnapshotId && outcome.Result.ResultsByTeam.Count == 0);
            }
            finally { await transaction.RollbackAsync("p4_successor"); await transaction.ReleaseAsync("p4_successor"); }
        }

        // Newer standings without coverage: unavailable, with no fallback to the older covered snapshot.
        await transaction.SaveAsync("p4_newer_snapshot");
        try
        {
            var newer = Guid.NewGuid();
            await ExecuteAsync(transaction, """
                INSERT INTO football.standing_snapshots SELECT (jsonb_populate_record(NULL::football.standing_snapshots, to_jsonb(s)
                  || jsonb_build_object('Id', $2, 'RetrievedAtUtc', s."RetrievedAtUtc" + interval '1 second'))).*
                FROM football.standing_snapshots s WHERE s."Id" = $1
                """, checkpoint.SnapshotId, newer);
            var outcome = await ReadRecentFormAsync(transaction, scope, PolicyFor(), at, token);
            run.Check("newest_snapshot_without_coverage_unavailable", outcome.Result is { CoverageVerified: false, CheckpointId: null }
                && outcome.Result.SnapshotId == newer);
        }
        finally { await transaction.RollbackAsync("p4_newer_snapshot"); await transaction.ReleaseAsync("p4_newer_snapshot"); }
        var after = await ReadRecentFormAsync(transaction, scope, PolicyFor(), at, token);
        run.Check("savepoints_restored_baseline", after.Result.CoverageVerified && after.Result.CheckpointId == checkpoint.Id);
    }

    private async Task ExecuteAsync(NpgsqlTransaction transaction, string sql, params Guid[] values)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 30 };
        foreach (var value in values) command.Parameters.AddWithValue(value);
        await command.ExecuteNonQueryAsync();
    }

    private sealed record ReaderOutcome(RecentFormReadResult Result, int Statements, string Plan);

    private async Task<ReaderOutcome> ReadRecentFormAsync(NpgsqlTransaction transaction, RecentFormSyntheticScope scope,
        RecentFormReadPolicy policy, DateTime at, CancellationToken token, bool explain = false)
    {
        var capture = new ReadOnlyCaptureInterceptor();
        var plan = "";
        RecentFormReadResult result;
        await using (var read = await ReadContextAsync(transaction, capture, token))
        {
            result = await new EfRecentFormReader(read).ReadCoreAsync(new StandingsPageRequest(scope.Season.Id, 1, 20), policy, at, token);
            if (explain) plan = await ExplainAsync(transaction, capture, token);
        }
        return new(result, capture.Statements, plan);
    }

    private async Task<string> ExplainAsync(NpgsqlTransaction transaction, ReadOnlyCaptureInterceptor capture, CancellationToken token)
    {
        if (capture.LastCommand is not { } text) return "(no statement captured)";
        // Evidence only (D-P4-4). A failed EXPLAIN must not abort the probed transaction.
        await transaction.SaveAsync("p4_explain", token);
        try
        {
            await using var command = new NpgsqlCommand("EXPLAIN (FORMAT TEXT, COSTS true) " + text, connection, transaction) { CommandTimeout = 30 };
            foreach (var parameter in capture.LastParameters) command.Parameters.Add(parameter);
            var lines = new StringBuilder();
            await using (var reader = await command.ExecuteReaderAsync(token))
                while (await reader.ReadAsync(token)) lines.AppendLine(reader.GetString(0));
            return lines.ToString();
        }
        catch (Exception error) when (error is PostgresException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return "(EXPLAIN failed: " + error.GetType().Name + (error is PostgresException pg ? " " + pg.SqlState : "") + ")";
        }
        finally { await transaction.RollbackAsync("p4_explain", token); await transaction.ReleaseAsync("p4_explain", token); }
    }

    /// <summary>A read-only context bound to the session transaction. It cannot write, save, commit or reopen.</summary>
    private async Task<SportStatsDbContext> ReadContextAsync(NpgsqlTransaction transaction, ReadOnlyCaptureInterceptor? capture,
        CancellationToken token)
    {
        var options = new DbContextOptionsBuilder<SportStatsDbContext>()
            .UseNpgsql(connection, postgres => postgres.MaxBatchSize(1))
            .AddInterceptors(new RefuseReopeningInterceptor(), new NeverCommitInterceptor(), capture ?? new ReadOnlyCaptureInterceptor(), new MetadataSaveProbe())
            .EnableSensitiveDataLogging(false).EnableDetailedErrors(false).Options;
        var read = new SportStatsDbContext(options);
        await read.Database.UseTransactionAsync(transaction, token);
        return read;
    }

    private async Task VerifyOwnedSessionAsync(NpgsqlTransaction transaction, CancellationToken token)
    {
        if (unusable) throw new InvalidOperationException("The PostgreSQL test fixture is unusable after cleanup failure.");
        RequireUnchangedOpenSession(connection, originalConnectionString);
        if (!ReferenceEquals(transaction.Connection, connection))
            throw new InvalidOperationException("Fixture writes require the verified fixture connection.");
        await using var command = new NpgsqlCommand(ServerIdentitySql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new InvalidOperationException("Test database identity verification failed.");
        VerifyRestrictedServerIdentity(reader);
    }

    // ---- run state, decorator and capture sessions --------------------------------------------------------------------

    private sealed class RecentFormRun(RecentFormScenario scenario, RecentFormSyntheticScope scope)
    {
        public RecentFormScenario Scenario { get; } = scenario;
        public RecentFormSyntheticScope Scope { get; } = scope;
        public List<string> Failures { get; } = [];
        public int ChecksRun { get; set; }
        public StringBuilder Evidence { get; } = new();
        public Task<CombinedIngestionResult>? PendingContender { get; set; }
        public PostgreSqlTestDatabaseFixture? KeepAlive { get; set; }
        public void Check(string name, bool passed)
        {
            ChecksRun++;
            if (!passed) Failures.Add(name);
        }
    }

    private sealed class InjectedRecentFormFault : Exception { }

    /// <summary>
    /// D-P4-1 (a). Forwards every call to the real session. Two additions, both test-only: after BEGIN it seeds the
    /// synthetic scope in the session's own transaction, and at the fault points it can fail or cancel. CommitAsync runs
    /// the commit-point checks and returns without committing; disposal then rolls back. It never calls the real commit.
    /// </summary>
    private sealed class CommitProbeSession(EfCombinedIngestionSession inner, SportStatsDbContext context,
        Func<NpgsqlTransaction, CancellationToken, Task> afterBegin, Func<NpgsqlTransaction, CancellationToken, Task> atCommit,
        RecentFormFaultPoint? fault, Func<NpgsqlTransaction, CancellationToken, Task> atFault) : ICombinedIngestionSession
    {
        private NpgsqlTransaction? transaction;
        private int saves;
        public bool ProbeReached { get; private set; }
        public bool FaultReached { get; private set; }
        public bool RolledBack { get; private set; }
        public bool CleanupFailed { get; private set; }

        public async Task BeginAsync(CancellationToken token)
        {
            await inner.BeginAsync(token);
            transaction = (NpgsqlTransaction)context.Database.CurrentTransaction!.GetDbTransaction();
            await afterBegin(transaction, token);
        }
        public Task<FootballSeasonIngestionState?> LockStateAsync(Guid stateId, CancellationToken token) => inner.LockStateAsync(stateId, token);
        public Task<FootballIngestionBatch?> FindBatchAsync(Guid stateId, string idempotencyKey, CancellationToken token) =>
            inner.FindBatchAsync(stateId, idempotencyKey, token);
        public Task<CombinedIngestionReadSet> RereadIdentityAsync(FootballSeasonIngestionState state, SourcePreservingMatches matches,
            CancellationToken token) => inner.RereadIdentityAsync(state, matches, token);
        public async Task StageAsync(CombinedIngestionStage stage, CancellationToken token)
        {
            await inner.StageAsync(stage, token);
            await FaultAsync(RecentFormFaultPoint.AfterStaging, token);
        }
        public async Task SaveAsync(CancellationToken token)
        {
            await inner.SaveAsync(token);
            await FaultAsync(++saves == 1 ? RecentFormFaultPoint.AfterFirstSave : RecentFormFaultPoint.AfterPointerSave, token);
        }
        public async Task FinalizeAsync(FootballSeasonIngestionState state, CombinedIngestionFinalization finalization, CancellationToken token)
        {
            await inner.FinalizeAsync(state, finalization, token);
            await FaultAsync(RecentFormFaultPoint.AfterInvalidationUpdate, token);
        }
        public async Task CommitAsync(CancellationToken token)
        {
            await atCommit(transaction!, token);
            ProbeReached = true;
        }
        public async Task RollbackAsync(CancellationToken token)
        {
            await inner.RollbackAsync(token);
            RolledBack = true;
        }
        public void ClearTracking() => inner.ClearTracking();
        public async ValueTask DisposeAsync()
        {
            try
            {
                // After a probed "commit" the operation skips rollback; the probe never leaves the transaction open.
                if (!RolledBack && transaction is not null)
                {
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    await inner.RollbackAsync(cleanup.Token);
                    RolledBack = true;
                }
            }
            catch { CleanupFailed = true; throw; }
            finally { await inner.DisposeAsync(); }
        }
        private async Task FaultAsync(RecentFormFaultPoint point, CancellationToken token)
        {
            if (fault != point) return;
            FaultReached = true;
            await atFault(transaction!, token);
        }
    }

    /// <summary>In-memory session that only captures the stage the real operation builds; no database access.</summary>
    internal sealed class StageCaptureSession(RecentFormSyntheticScope scope, FootballSeasonIngestionState? state = null,
        FootballCoverageCheckpoint? current = null) : ICombinedIngestionSession
    {
        public CombinedIngestionStage? Stage { get; private set; }
        public Task BeginAsync(CancellationToken token) => Task.CompletedTask;
        public Task<FootballSeasonIngestionState?> LockStateAsync(Guid stateId, CancellationToken token) =>
            Task.FromResult<FootballSeasonIngestionState?>(stateId == scope.StateId ? state ?? scope.NewState() : null);
        public Task<FootballIngestionBatch?> FindBatchAsync(Guid stateId, string idempotencyKey, CancellationToken token) =>
            Task.FromResult<FootballIngestionBatch?>(null);
        public Task<CombinedIngestionReadSet> RereadIdentityAsync(FootballSeasonIngestionState state, SourcePreservingMatches matches,
            CancellationToken token) => Task.FromResult(new CombinedIngestionReadSet(scope.Season,
                scope.Participants.Select((p, i) => new CombinedParticipantMapping((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), p)).ToArray(),
                scope.Fixtures.Select((f, i) => new CombinedMatchMapping(f.ProviderMatchId, scope.Matches[i], null)).ToArray(), [], current));
        public Task StageAsync(CombinedIngestionStage stage, CancellationToken token) { Stage = stage; return Task.CompletedTask; }
        public Task SaveAsync(CancellationToken token) => Task.CompletedTask;
        public Task FinalizeAsync(FootballSeasonIngestionState state, CombinedIngestionFinalization finalization, CancellationToken token) => Task.CompletedTask;
        public Task CommitAsync(CancellationToken token) => Task.CompletedTask;
        public Task RollbackAsync(CancellationToken token) => Task.CompletedTask;
        public void ClearTracking() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>Allows only SELECT/WITH statements; counts them and keeps the last one for EXPLAIN.</summary>
    private sealed class ReadOnlyCaptureInterceptor : DbCommandInterceptor
    {
        public int Statements { get; private set; }
        public string? LastCommand { get; private set; }
        public List<NpgsqlParameter> LastParameters { get; } = [];
        private void Check(DbCommand command)
        {
            var sql = command.CommandText.TrimStart();
            if (!sql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) && !sql.StartsWith("WITH", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Commit-point reads must not write.");
            Statements++;
            LastCommand = command.CommandText;
            LastParameters.Clear();
            foreach (NpgsqlParameter p in command.Parameters)
                LastParameters.Add(new NpgsqlParameter(p.ParameterName, p.NpgsqlDbType) { Value = p.Value });
        }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) { Check(command); return ValueTask.FromResult(result); }
        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result) { Check(command); return result; }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) { Check(command); return ValueTask.FromResult(result); }
        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        { Check(command); return result; }
        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<object> result, CancellationToken cancellationToken = default) { Check(command); return ValueTask.FromResult(result); }
    }
}
