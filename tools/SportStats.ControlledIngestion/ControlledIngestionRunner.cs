using System.Globalization;
using System.Security.Cryptography;
using SportStats.Application.Football.IdentityResolution;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.InitialImport;

namespace SportStats.ControlledIngestion;

internal static class ExitCodes
{
    internal const int Success = 0;
    internal const int Stopped = 1;
    internal const int NotConfirmed = 2;
    internal const int OutcomeUnknown = 3;
    internal const int LookupNotCommitted = 4;
    internal const int LookupConflict = 5;
    internal const int Cancelled = 130;
}

/// <summary>The P5-4 flow. Capture (5 or 2 GETs) -> T1 -> I1 -> bootstrap list and status check (or, on an
/// existing bootstrap, the database rows check) -> read-only previews -> rehearsal -> typed phrase ->
/// C1 bootstrap -> C2 state row -> C3 combined session. Each commit is separate (R4); every stop prints the last
/// confirmed state and the one allowed recovery. No retry anywhere.</summary>
internal sealed class ControlledIngestionRunner(Func<ITrialDatabase> trialFactory, Func<IReaderDatabase> readerFactory,
    Func<ProviderCapture> captureFactory, InitialImportValidator validator, IClock clock, IOperatorConsole console,
    TimeSpan promptTimeout, Func<string> newConfirmationCode)
{
    internal const string CommitPhrase = "COMMIT PL 2026 TRIAL";
    internal const string IngestPhrase = "COMMIT PL 2026 TRIAL INGEST";
    /// <summary>Four random digits, new for every prompt and shown only there. An answer that ends with them was given after the
    /// prompt was read, so text pasted earlier, or into a frozen window, can never confirm.</summary>
    internal static string NewConfirmationCode() => RandomNumberGenerator.GetInt32(1000, 10000).ToString(CultureInfo.InvariantCulture);
    internal const string PassLine = "committed run would pass";
    internal static readonly TimeSpan DefaultPromptTimeout = TimeSpan.FromSeconds(120);

    private readonly ManifestReport report = new(console.Out);
    private string state = "nothing written";
    private string recovery = "none needed; a new window needs a new approval";

    internal async Task<int> RunAsync(ControlledIngestionOptions options, CancellationToken token)
    {
        try
        {
            return options.Mode switch
            {
                ControlledIngestionMode.LookupBootstrap => await LookupBootstrapAsync(token),
                ControlledIngestionMode.LookupBatch => await LookupBatchAsync(options, token),
                ControlledIngestionMode.LookupRecentForm => await LookupRecentFormAsync(options, token),
                _ => await IngestAsync(options.Mode, token)
            };
        }
        catch (TargetRefusedException refused)
        {
            report.Line(refused.Message);
            return Stop(options.Mode, "target_refused");
        }
        catch (OperationCanceledException)
        {
            report.Line("cancelled; no success is claimed");
            Final();
            return ExitCodes.Cancelled;
        }
        catch (Exception)
        {
            report.Line("failed; details suppressed to protect credentials and payloads");
            return Stop(options.Mode, "unexpected_failure");
        }
    }

    private async Task<int> LookupBootstrapAsync(CancellationToken token)
    {
        report.Line("mode: lookup bootstrap (read-only, sportstats_trial_reader)");
        var reader = readerFactory();
        await reader.VerifyTargetAsync(token);
        var counts = await reader.CountBootstrapAsync(token);
        report.Line($"bootstrap identities: competitions {counts.Competitions}, seasons {counts.Seasons}, teams {counts.Teams}, "
            + $"season teams {counts.SeasonTeams}, matches {counts.Matches}, state rows {counts.States}");
        var outcome = BatchLookup.ClassifyBootstrap(counts);
        report.Line("lookup bootstrap: " + outcome switch
        {
            LookupOutcome.Committed => "committed (all identities present); resume only with --ingest --commit, after a new approval",
            LookupOutcome.NotCommitted => "not committed (no identities); a new --commit needs a new approval",
            _ => "partial or unexpected; stop and report, do not resume"
        });
        return outcome switch
        {
            LookupOutcome.Committed => ExitCodes.Success,
            LookupOutcome.NotCommitted => ExitCodes.LookupNotCommitted,
            _ => ExitCodes.LookupConflict
        };
    }

    private async Task<int> LookupBatchAsync(ControlledIngestionOptions options, CancellationToken token)
    {
        report.Line("mode: lookup batch (read-only, sportstats_trial_reader)");
        var reader = readerFactory();
        await reader.VerifyTargetAsync(token);
        var rows = await reader.FindBatchesAsync(options.StateId!.Value, options.IdempotencyKey!, token);
        var outcome = BatchLookup.Classify(rows, options.Fingerprint!);
        report.Line($"batches found: {rows.Count}");
        report.Line("lookup batch: " + outcome switch
        {
            LookupOutcome.Committed => $"committed (generation {rows[0].FinalGeneration}, outcome {rows[0].Outcome}); verify it in P5-7",
            LookupOutcome.NotCommitted => "not committed; a new capture and a new key need a new approval. Never reuse the stale capture",
            _ => "conflict (another fingerprint or more than one row); stop and report"
        });
        return outcome switch
        {
            LookupOutcome.Committed => ExitCodes.Success,
            LookupOutcome.NotCommitted => ExitCodes.LookupNotCommitted,
            _ => ExitCodes.LookupConflict
        };
    }

    /// <summary>P5-7 check 6 under the named exception E1. Exit 0 only when the reader equals the calculator.</summary>
    private async Task<int> LookupRecentFormAsync(ControlledIngestionOptions options, CancellationToken token)
    {
        report.Line("mode: lookup recent form (read-only, sportstats_trial_reader, exception E1)");
        var reader = readerFactory();
        await reader.VerifyTargetAsync(token);
        var evidence = await reader.ReadRecentFormAsync(options.StateId!.Value, token);
        var check = RecentFormCheck.Compare(evidence);
        foreach (var line in check.Lines) report.Line(line);
        report.Line("lookup recent form: " + (check.Equal ? "equal" : "NOT equal (" + check.Reason + "); stop and report"));
        return check.Equal ? ExitCodes.Success : ExitCodes.LookupConflict;
    }

    private async Task<int> IngestAsync(ControlledIngestionMode mode, CancellationToken token)
    {
        var preview = mode == ControlledIngestionMode.Preview;
        report.Line(mode switch
        {
            ControlledIngestionMode.Preview => "mode: preview (dry run; no writes)",
            ControlledIngestionMode.Commit => "mode: commit (writes only after the typed phrase)",
            _ => "mode: ingest commit (resume; writes only after the typed phrase)"
        });
        var trial = trialFactory();
        await trial.VerifyTargetAsync(token);
        report.Line("target: sportstats_ingest_trial as sportstats_ingest (identity and marker verified)");

        var scope = await trial.ReadScopeAsync(token);
        report.Scope(scope);
        bool bootstrapPath;
        if (mode == ControlledIngestionMode.Commit)
        {
            if (!scope.Empty) return Stop(mode, "scope_not_empty_use_ingest");
            bootstrapPath = true;
        }
        else if (mode == ControlledIngestionMode.IngestCommit)
        {
            if (!scope.MappingsComplete) return Stop(mode, "mappings_incomplete");
            if (!ReusableState(scope)) return Stop(mode, "state_not_reusable");
            bootstrapPath = false;
        }
        else
        {
            bootstrapPath = scope.Empty;
            if (!bootstrapPath && (!scope.MappingsComplete || !ReusableState(scope))) return Stop(mode, "scope_partial");
        }
        report.Line(bootstrapPath ? "path: full (bootstrap, state row, combined session)"
            : "path: ingest (identities present; bootstrap skipped)");

        // D-P5-6: the dry run always makes the 5 requests; --ingest makes the 2 ingest requests.
        var captures = await captureFactory().CaptureAsync(mode != ControlledIngestionMode.IngestCommit, token);
        report.Captures(captures);
        if (captures.Failure is { } failure) return Stop(mode, "capture_" + failure.Reason);
        if (!captures.SpanWithinLimit) return Stop(mode, "capture_span_exceeds_5_minutes");

        var standings = captures.Get(CaptureRequest.Standings)!;
        var seasonMatches = captures.Get(CaptureRequest.SeasonMatches)!;
        var refusals = new SortedSet<string>(StringComparer.Ordinal);
        var ingestReport = CapturePreflight.Inspect("season matches", seasonMatches.Json);
        report.Preflight(ingestReport);
        refusals.UnionWith(ingestReport.Refusals);
        if (captures.Get(CaptureRequest.Matches) is { } bootstrapMatches)
        {
            var bootstrapReport = CapturePreflight.Inspect("bootstrap matches", bootstrapMatches.Json);
            report.Preflight(bootstrapReport);
            refusals.UnionWith(bootstrapReport.Refusals);
        }
        if (refusals.Count > 0) return Stop(mode, refusals.ToArray());

        if (!bootstrapPath)
        {
            // No C1 in this run: C2 and C3 build on rows written earlier, so they must still fit this capture.
            var rows = DatabaseRowsCheck.Compare(scope, seasonMatches.Json, standings.Json);
            report.DatabaseRows(rows);
            if (!rows.Accepted)
            {
                recovery = "stop and report; the existing rows and the provider data differ, so a retry alone may not help";
                return Stop(mode, DatabaseRowsCheck.Reason);
            }
        }

        IdentityResolutionBatch? batch = null;
        if (captures.Get(CaptureRequest.Competition) is { } competition)
        {
            InitialImportBundle bundle;
            try
            {
                bundle = validator.Normalize(competition.Json, captures.Get(CaptureRequest.Teams)!.Json,
                    captures.Get(CaptureRequest.Matches)!.Json, ProviderCapture.Season, captures.Get(CaptureRequest.Matches)!.CompletedAtUtc);
            }
            catch (Exception error) when (error is FormatException or ArgumentException or InvalidOperationException
                or System.Text.Json.JsonException or KeyNotFoundException)
            {
                return Stop(mode, "bootstrap_validation_failed");
            }
            report.Line($"bootstrap validation (I1): teams {bundle.Teams.Count}, matches {bundle.Matches.Count}");
            // C1 commits on its own, so a bootstrap list that C3 could not use must stop here, whatever the verdict says.
            var lists = BootstrapListCheck.Compare(bundle, seasonMatches.Json, standings.Json);
            report.BootstrapList(lists);
            if (lists.Refusals() is { Length: > 0 } differences) return Stop(mode, differences);
            if (bootstrapPath)
            {
                var sportId = await trial.ResolveFootballSportIdAsync(token);
                batch = bundle.ToBatch(sportId);
                var previewResult = await trial.PreviewBootstrapAsync(batch, token);
                report.Bootstrap("bootstrap preview", previewResult);
                if (!previewResult.Success) return Stop(mode, "bootstrap_conflicts");
            }
        }

        var rehearsal = await RehearsalSession.RunAsync(standings, seasonMatches, clock.UtcNow, token);
        report.Rehearsal(rehearsal);
        if (rehearsal.Disposition != CombinedIngestionDisposition.Published || !rehearsal.ReachedCommit)
            return Stop(mode, "rehearsal_" + (rehearsal.Reason ?? rehearsal.Disposition.ToString().ToLowerInvariant()));

        if (preview)
        {
            report.Line("writes: none (dry run)");
            report.Line(PassLine);
            return ExitCodes.Success;
        }

        var phrase = mode == ControlledIngestionMode.Commit ? CommitPhrase : IngestPhrase;
        if (!await ConfirmAsync(phrase, token)) return ExitCodes.NotConfirmed;
        // The last gate before the first write (C1, or C2 in --ingest mode).
        if (CaptureFreshnessRefusal(captures) is { } notFresh) return Stop(mode, notFresh);

        if (bootstrapPath)
        {
            InitialImportResult applied;
            try { applied = await trial.ApplyBootstrapAsync(batch!, token); }
            catch (Exception error) when (error is not TargetRefusedException)
            {
                // A refused target is verified before C1 begins, so it is not unknown. Everything else is:
                // a lost commit response and an ordinary failure cannot be told apart here: treat both as unknown.
                state = "unknown after C1 (bootstrap)";
                recovery = "run --lookup bootstrap as sportstats_trial_reader; never re-run the bootstrap before that";
                report.Line("C1 bootstrap: outcome unknown");
                Final();
                return ExitCodes.OutcomeUnknown;
            }
            report.Bootstrap("C1 bootstrap", applied);
            if (!applied.Success || !applied.Applied) return Stop(mode, "bootstrap_rejected");
            state = "bootstrap committed (identities, no state row)";
            recovery = "resume with --ingest --commit after a new approval (new capture)";
            report.Line("C1 bootstrap: committed");
            scope = await trial.ReadScopeAsync(token);
            report.Scope(scope);
            if (!scope.MappingsComplete) return Stop(mode, "mappings_incomplete_after_bootstrap");
            if (!ReusableState(scope))
            {
                state = "bootstrap committed; an unexpected state row that is not fresh exists";
                recovery = "stop and report; do not resume";
                return Stop(mode, "state_not_reusable_after_bootstrap");
            }
        }

        Guid stateId;
        if (scope.States.Count == 0)
        {
            stateId = Guid.NewGuid();
            try { await trial.InsertStateAsync(stateId, scope.SeasonId!.Value, token); }
            catch (Exception error) when (error is not TargetRefusedException)
            {
                state = "identities committed; state row unknown after C2";
                recovery = "resume with --ingest --commit after a new approval; it reads the state row first and reuses it if present";
                report.Line("C2 state row: outcome unknown");
                Final();
                return ExitCodes.OutcomeUnknown;
            }
            report.Line("C2 state row: inserted (generation 0)");
        }
        else
        {
            stateId = scope.States[0].Id;
            report.Line("C2 state row: reused (generation 0, no checkpoint, no batch); no second row inserted");
        }
        state = "identities and state row at generation 0 (no batch)";
        recovery = "resume with --ingest --commit after a new approval (new capture); the state row is reused";

        // Only --ingest may still stop on age here: it leaves at most the reusable state row. After C1 the tool never
        // stops on age, because that would strand a committed bootstrap. C3 itself does not enforce the capture age.
        if (!bootstrapPath && CaptureFreshnessRefusal(captures) is { } agedBeforeC3) return Stop(mode, agedBeforeC3);
        report.CaptureAge(clock.UtcNow - captures.FirstStartedAtUtc, MaximumCaptureAge);
        BuiltEvidence built;
        try
        {
            var verifiedAt = clock.UtcNow;
            built = EvidenceBuilder.Build(new(stateId, 0, scope.CompetitionId!.Value, scope.SeasonId!.Value, scope.Teams, scope.Matches),
                standings, seasonMatches, Guid.NewGuid(), ControlledIngestionOptions.NewIdempotencyKey(verifiedAt, Guid.NewGuid()),
                verifiedAt, verifiedAt);
        }
        catch (EvidenceRejectedException rejected)
        {
            return Stop(mode, rejected.Code);
        }
        built = EvidenceBuilder.EvaluatedAt(built, clock.UtcNow);
        var fingerprint = BatchLookup.ExpectedFingerprint(built.Request, built.Evidence);
        report.Line($"handles: state {built.Request.StateId:D}, batch {built.Request.BatchId:D}, key {built.Request.IdempotencyKey}, "
            + $"fingerprint {fingerprint}");

        CombinedRun run;
        try { run = await trial.ExecuteAsync(built.Request, built.Evidence, token); }
        catch (Exception error) when (error is not TargetRefusedException)
        {
            // The operation rethrows only when no commit was attempted, after its rollback.
            return Stop(mode, "combined_failed_before_commit");
        }
        var result = run.Result;
        report.Line($"C3 combined session: {result.Disposition}{(result.Reason is null ? "" : " (" + result.Reason + ")")}");
        // The outcome is already decided when the connection closes; a close failure never changes it.
        if (run.CloseFailed)
            report.Line(result.Disposition == CombinedIngestionDisposition.Published
                ? "C3 connection: committed; close failed" : "C3 connection: close failed (the outcome above stands)");
        switch (result.Disposition)
        {
            case CombinedIngestionDisposition.Published:
                state = $"batch published (generation {result.Generation})";
                recovery = "none; verify in P5-7";
                Final();
                return ExitCodes.Success;
            case CombinedIngestionDisposition.CommitUnknown or CombinedIngestionDisposition.CleanupUnknown:
                state = "unknown after C3 (combined session)";
                recovery = $"run --lookup batch --state {built.Request.StateId:D} --key {built.Request.IdempotencyKey} --fingerprint {fingerprint} "
                    + "as sportstats_trial_reader; never re-run C3 with this capture";
                await InProcessLookupAsync(trial, built.Request, fingerprint, token);
                Final();
                return ExitCodes.OutcomeUnknown;
            case CombinedIngestionDisposition.InvalidationOnly:
                // Not reachable in P5: the tool never supplies adverse evidence (D-P5-7). If seen, it is a defect.
                state = "invalidation-only batch committed (defect: not reachable in P5)";
                recovery = "stop and report; do not resume";
                report.Line("stop: combined_invalidation_only_defect");
                Final();
                return ExitCodes.Stopped;
            default:
                return Stop(mode, "combined_" + (result.Reason ?? result.Disposition.ToString().ToLowerInvariant()));
        }
    }

    // Security review F1: the first write never starts on an older capture, whatever the prompt did.
    // 5 min K1 span + 2 min prompt + 3 min for the previews and the rehearsal. This is the tool's own rule and is
    // unrelated to CoverageProfile.MaximumVerificationAge (5 min), which compares EvaluatedAtUtc - VerifiedAtUtc.
    internal static readonly TimeSpan MaximumCaptureAge = TimeSpan.FromMinutes(10);
    internal const string CaptureTooOldReason = "capture_older_than_10_minutes";
    internal const string ClockReason = "clock_earlier_than_capture";

    /// <summary>The time conditions, checked before the first write. C3 needs VerifiedAtUtc, a later reading of the
    /// same monotonic clock, to be no earlier than either capture completion; the first test proves that now.</summary>
    private string? CaptureFreshnessRefusal(CaptureSet captures)
    {
        var now = clock.UtcNow;
        if (now < captures.LastCompletedAtUtc) return ClockReason;
        return now - captures.FirstStartedAtUtc > MaximumCaptureAge ? CaptureTooOldReason : null;
    }

    private static bool ReusableState(ScopeSnapshot scope) => scope.States.Count == 0 || scope.States.Count == 1 && scope.States[0].Fresh;

    private async Task<bool> ConfirmAsync(string phrase, CancellationToken token)
    {
        if (console.IsInputRedirected)
        {
            report.Line("Commit not confirmed: redirected input is refused. No writes performed.");
            return false;
        }
        console.DiscardPendingInput();
        // Discarding is not enough: a frozen console window can deliver a paste after it, before the prompt is visible.
        var expected = $"{phrase} {newConfirmationCode()}";
        report.Line($"Type {expected} to confirm this invocation's writes:");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        var asked = clock.UtcNow;
        var read = console.ReadLineAsync(timeout.Token);
        var finished = await Task.WhenAny(read, Task.Delay(promptTimeout, token));
        token.ThrowIfCancellationRequested();
        // Second, clock-based guard: also holds if a console read blocked synchronously past the limit.
        if (finished != read || clock.UtcNow - asked > promptTimeout)
        {
            await timeout.CancelAsync();
            report.Line("Commit not confirmed: no answer within the time limit. No writes performed.");
            return false;
        }
        if (!string.Equals(await read, expected, StringComparison.Ordinal))
        {
            report.Line("Commit not confirmed. No writes performed.");
            return false;
        }
        return true;
    }

    private async Task InProcessLookupAsync(ITrialDatabase trial, CombinedIngestionRequest request, string fingerprint,
        CancellationToken token)
    {
        try
        {
            var row = await trial.FindBatchReadOnlyAsync(request.StateId, request.IdempotencyKey, token);
            var outcome = BatchLookup.Classify(row is null ? [] : [row], fingerprint);
            report.Line($"in-process read-only lookup (informational): {outcome}; --lookup batch as the reader decides");
        }
        catch (Exception)
        {
            report.Line("in-process read-only lookup: unavailable; --lookup batch as the reader decides");
        }
    }

    private int Stop(ControlledIngestionMode mode, params string[] reasons)
    {
        if (mode == ControlledIngestionMode.Preview)
        {
            // The dry run writes nothing, and its final line is always the verdict.
            report.Line("state: nothing written");
            report.Line("would stop: " + string.Join(", ", reasons));
            return ExitCodes.Stopped;
        }
        report.Line("stop: " + string.Join(", ", reasons));
        Final();
        return ExitCodes.Stopped;
    }

    private void Final()
    {
        report.Line("state: " + state);
        report.Line("recovery: " + recovery);
    }
}
