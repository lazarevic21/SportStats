using System.Net;
using SportStats.Application.Football.InitialImport;
using SportStats.Application.Football.Ingestion;
using SportStats.ControlledIngestion;
using SportStats.Domain.Football;
using SportStats.Infrastructure.FootballData;
using Xunit;

namespace SportStats.UnitTests.ControlledIngestion;

/// <summary>Offline: fake HTTP transport, fake databases, fake clock and console. No provider, no database.</summary>
public sealed class ControlledIngestionRunnerTests
{
    private sealed class Harness
    {
        internal SyntheticCaptures Captures { get; init; } = new();
        internal FakeTrialDatabase Trial { get; init; } = new();
        internal FakeReaderDatabase Reader { get; init; } = new();
        internal FakeClock Clock { get; } = new(SyntheticCaptures.Start);
        internal FakeConsole Console { get; init; } = new();
        internal FakeFootballDataHandler? Handler { get; private set; }
        internal Action<FakeFootballDataHandler>? Configure { get; init; }
        internal TimeSpan PromptTimeout { get; init; } = TimeSpan.FromSeconds(120);

        internal async Task<int> RunAsync(params string[] args)
        {
            Assert.True(ControlledIngestionOptions.TryParse(args, out var options));
            Handler = new FakeFootballDataHandler(Captures);
            Configure?.Invoke(Handler);
            var client = Handler.Client();
            var normalizer = new FootballDataNormalizer();
            var runner = new ControlledIngestionRunner(() => Trial, () => Reader,
                () => new ProviderCapture(client, client, client, Clock, Clock.Delay),
                new InitialImportValidator(normalizer, normalizer), Clock, Console, PromptTimeout);
            return await runner.RunAsync(options, CancellationToken.None);
        }
    }

    private static FakeTrialDatabase EmptyThenBootstrapped()
    {
        var trial = new FakeTrialDatabase();
        return trial.Scopes(ScopeSnapshot.Nothing, trial.Canonical.Snapshot());
    }

    private static FakeTrialDatabase Bootstrapped(params ScopeState[] states)
    {
        var trial = new FakeTrialDatabase();
        return trial.Scopes(trial.Canonical.Snapshot(states));
    }

    // ---- Dry run ----

    [Fact]
    public async Task PreviewPassesWithFiveRequestsAndWritesNothing()
    {
        var harness = new Harness { Trial = EmptyThenBootstrapped() };
        Assert.Equal(ExitCodes.Success, await harness.RunAsync());
        Assert.Equal(ControlledIngestionRunner.PassLine, harness.Console.LastLine);
        Assert.Equal(5, harness.Handler!.Calls.Count);
        Assert.Empty(harness.Trial.Writes);
        Assert.Contains("preview-bootstrap", harness.Trial.Operations);
        Assert.Equal(0, harness.Console.Reads);
        Assert.All(harness.Clock.Delays, d => Assert.True(d >= TimeSpan.FromSeconds(7)));
        Assert.Equal(4, harness.Clock.Delays.Count);
        Assert.Contains("rehearsal (in memory, no database): Published", harness.Console.Output);
    }

    [Fact]
    public async Task PreviewOnBootstrappedScopeTakesTheIngestPathAndStillPasses()
    {
        var harness = new Harness { Trial = Bootstrapped() };
        Assert.Equal(ExitCodes.Success, await harness.RunAsync("--preview"));
        Assert.Equal(ControlledIngestionRunner.PassLine, harness.Console.LastLine);
        Assert.Contains("path: ingest", harness.Console.Output);
        Assert.DoesNotContain("preview-bootstrap", harness.Trial.Operations);
        Assert.Empty(harness.Trial.Writes);
    }

    public static TheoryData<string> PreviewStops => new()
    {
        "IN_PLAY", "PAUSED", "SUSPENDED", "CANCELLED", "AWARDED", "NEW_STATUS", "missing-utcDate", "429", "timeout",
        "500", "span", "standings-mismatch", "partial-scope", "target"
    };

    [Theory]
    [MemberData(nameof(PreviewStops))]
    public async Task PreviewNeverWritesAndEndsWithWouldStop(string scenario)
    {
        var captures = new SyntheticCaptures();
        var trial = scenario == "partial-scope"
            ? new FakeTrialDatabase().Scopes(ScopeSnapshot.Nothing with { TeamMappings = 3 })
            : scenario == "target" ? new FakeTrialDatabase { VerifyFailure = new TargetRefusedException(TargetConfiguration.IdentityRefused) }
            : EmptyThenBootstrapped();
        if (scenario is "IN_PLAY" or "PAUSED" or "SUSPENDED" or "CANCELLED" or "AWARDED" or "NEW_STATUS")
            captures.With(7, f => f with { Status = scenario });
        if (scenario == "missing-utcDate") captures.With(9, f => f with { KickoffUtc = null });
        var harness = new Harness
        {
            Captures = captures, Trial = trial,
            Configure = handler =>
            {
                if (scenario == "429") handler.Respond("/v4/competitions/PL/teams", () => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                    { Headers = { RetryAfter = new(TimeSpan.FromSeconds(42)) } });
                if (scenario == "timeout") handler.Timeout("/v4/competitions/PL/matches");
                if (scenario == "500") handler.Respond("/v4/competitions/PL/standings?season=2026", () => new HttpResponseMessage(HttpStatusCode.InternalServerError));
                if (scenario == "standings-mismatch") handler.Ok("/v4/competitions/PL/standings?season=2026",
                    new SyntheticCaptures().With(0, f => f with { HomeGoals = 9 }).StandingsJson);
            }
        };
        if (scenario == "span") harness.Clock.Step = TimeSpan.FromSeconds(60);
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync());
        var expected = scenario switch
        {
            "429" => "capture_rate_limited", "500" => "capture_provider_failure", "timeout" => "capture_timeout",
            "missing-utcDate" => "utc_date_missing", "NEW_STATUS" => "status_other", "partial-scope" => "scope_partial",
            "span" => "capture_span_exceeds_5_minutes", "standings-mismatch" => "rehearsal_coverage_not_eligible",
            "target" => "target_refused", _ => "status_" + scenario.ToLowerInvariant()
        };
        Assert.Equal("would stop: " + expected, harness.Console.LastLine);
        Assert.Empty(harness.Trial.Writes);
        Assert.DoesNotContain(ControlledIngestionRunner.PassLine, harness.Console.Output);
    }

    [Theory]
    [InlineData("IN_PLAY", "would stop: status_in_play")]
    [InlineData("NEW_STATUS", "would stop: status_other")]
    [InlineData("missing-utcDate", "would stop: utc_date_missing")]
    public async Task PreviewNamesTheStatusReason(string scenario, string expected)
    {
        var captures = scenario == "missing-utcDate" ? new SyntheticCaptures().With(9, f => f with { KickoffUtc = null })
            : new SyntheticCaptures().With(7, f => f with { Status = scenario });
        var harness = new Harness { Captures = captures, Trial = EmptyThenBootstrapped() };
        await harness.RunAsync();
        Assert.Equal(expected, harness.Console.LastLine);
        Assert.DoesNotContain("NEW_STATUS", harness.Console.Output);
    }

    [Fact]
    public async Task RateLimitStopsAtOnceWithRetryAfterAndNoRetry()
    {
        var harness = new Harness
        {
            Trial = EmptyThenBootstrapped(),
            Configure = handler => handler.Respond("/v4/competitions/PL/teams", () => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                { Headers = { RetryAfter = new(TimeSpan.FromSeconds(42)) } })
        };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--commit"));
        Assert.Equal(["/v4/competitions/PL", "/v4/competitions/PL/teams"], harness.Handler!.Calls);
        Assert.Contains("Retry-After 42.000 s", harness.Console.Output);
        Assert.Contains("stop: capture_rate_limited", harness.Console.Output);
        Assert.Empty(harness.Trial.Writes);
        Assert.Equal(0, harness.Console.Reads);
    }

    // ---- Typed phrase ----

    public static TheoryData<string?, bool, bool> RefusedConfirmations => new()
    {
        { "commit pl 2026 trial", false, false },
        { "", false, false },
        { null, false, false },
        { "COMMIT PL 2026 TRIAL INGEST", false, false },
        { ControlledIngestionRunner.CommitPhrase, true, false },
        { null, false, true }
    };

    // The short timeout belongs only to the console that never answers; every other row must be refused by its answer.
    private static async Task AssertNotConfirmed(FakeTrialDatabase trial, string? answer, bool redirected, bool neverAnswers, params string[] args)
    {
        var harness = new Harness
        {
            Trial = trial,
            Console = new FakeConsole(answer) { IsInputRedirected = redirected, NeverAnswers = neverAnswers },
            PromptTimeout = neverAnswers ? TimeSpan.FromMilliseconds(50) : TimeSpan.FromSeconds(120)
        };
        Assert.Equal(ExitCodes.NotConfirmed, await harness.RunAsync(args));
        Assert.Empty(harness.Trial.Writes);
        Assert.Equal(redirected ? "Commit not confirmed: redirected input is refused. No writes performed."
            : neverAnswers ? "Commit not confirmed: no answer within the time limit. No writes performed."
            : "Commit not confirmed. No writes performed.", harness.Console.LastLine);
        Assert.Equal(redirected ? 0 : 1, harness.Console.Reads);
    }

    [Theory]
    [MemberData(nameof(RefusedConfirmations))]
    public Task CommitWithoutTheTypedPhraseWritesNothing(string? answer, bool redirected, bool neverAnswers) =>
        AssertNotConfirmed(EmptyThenBootstrapped(), answer, redirected, neverAnswers, "--commit");

    public static TheoryData<string?, bool, bool> RefusedIngestConfirmations => new()
    {
        { "commit pl 2026 trial ingest", false, false },
        { "", false, false },
        { null, false, false },
        { ControlledIngestionRunner.CommitPhrase, false, false },
        { ControlledIngestionRunner.IngestPhrase + " ", false, false },
        { ControlledIngestionRunner.IngestPhrase, true, false },
        { null, false, true }
    };

    [Theory]
    [MemberData(nameof(RefusedIngestConfirmations))]
    public Task IngestWithoutTheTypedPhraseWritesNothing(string? answer, bool redirected, bool neverAnswers) =>
        AssertNotConfirmed(Bootstrapped(), answer, redirected, neverAnswers, IngestArgs);

    private static readonly string[] CommitArgs = ["--commit"];
    private static readonly string[] IngestArgs = ["--ingest", "--commit"];

    private static Harness Confirming(bool ingest, TimeSpan? promptTimeout = null) => new()
    {
        Trial = ingest ? Bootstrapped() : EmptyThenBootstrapped(),
        Console = new FakeConsole(ingest ? ControlledIngestionRunner.IngestPhrase : ControlledIngestionRunner.CommitPhrase),
        PromptTimeout = promptTimeout ?? TimeSpan.FromSeconds(120)
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConsoleThatBlocksSynchronouslyPastTheLimitIsRefusedEvenWithTheRightPhrase(bool ingest)
    {
        var harness = Confirming(ingest);
        harness.Console.OnRead = () => harness.Clock.Now += TimeSpan.FromSeconds(121);
        Assert.Equal(ExitCodes.NotConfirmed, await harness.RunAsync(ingest ? IngestArgs : CommitArgs));
        Assert.Equal("Commit not confirmed: no answer within the time limit. No writes performed.", harness.Console.LastLine);
        Assert.Equal(1, harness.Console.Reads);
        Assert.Empty(harness.Trial.Writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APhraseTypedBeforeThePromptDoesNotConfirm(bool ingest)
    {
        var harness = new Harness
        {
            Trial = ingest ? Bootstrapped() : EmptyThenBootstrapped(),
            Console = new FakeConsole { TypedAhead = ingest ? ControlledIngestionRunner.IngestPhrase : ControlledIngestionRunner.CommitPhrase }
        };
        Assert.Equal(ExitCodes.NotConfirmed, await harness.RunAsync(ingest ? IngestArgs : CommitArgs));
        Assert.Equal(1, harness.Console.Reads);
        Assert.Empty(harness.Trial.Writes);
    }

    [Fact]
    public async Task TheRealConsoleNeverBlocksItsCaller()
    {
        using var release = new ManualResetEventSlim();
        var read = new SystemConsole(() => { release.Wait(TimeSpan.FromSeconds(30)); return "typed"; }).ReadLineAsync(CancellationToken.None);
        Assert.False(read.IsCompleted);
        release.Set();
        Assert.Equal("typed", await read);
    }

    // ---- Capture age: the last gate before the first write, and never a stop after C1 ----

    [Theory]
    [InlineData(false, 0, true)]
    [InlineData(false, 1, false)]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, false)]
    public async Task TheFirstWriteNeedsACaptureOfAtMostTenMinutes(bool ingest, long extraTicks, bool accepted)
    {
        // Step zero keeps every clock reading exact, so the age at the gate is exactly what the prompt leaves.
        var harness = Confirming(ingest, TimeSpan.FromHours(1));
        harness.Clock.Step = TimeSpan.Zero;
        harness.Console.OnRead = () => harness.Clock.Now = SyntheticCaptures.Start.AddMinutes(10).AddTicks(extraTicks);
        Assert.Equal(accepted ? ExitCodes.Success : ExitCodes.Stopped, await harness.RunAsync(ingest ? IngestArgs : CommitArgs));
        if (accepted) return;
        Assert.Contains("stop: capture_older_than_10_minutes", harness.Console.Output);
        Assert.Contains("state: nothing written", harness.Console.Output);
        Assert.Empty(harness.Trial.Writes);
    }

    [Fact]
    public async Task AClockEarlierThanTheCaptureStopsBeforeAnyWrite()
    {
        var harness = Confirming(false);
        harness.Console.OnRead = () => harness.Clock.Now = SyntheticCaptures.Start;
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--commit"));
        Assert.Contains("stop: clock_earlier_than_capture", harness.Console.Output);
        Assert.Empty(harness.Trial.Writes);
    }

    [Theory]
    [InlineData("apply-bootstrap")]
    [InlineData("insert-state")]
    public async Task OnceC1HasCommittedTheCaptureAgeNeverStopsTheRun(string slow)
    {
        var harness = Confirming(false);
        harness.Trial.OnOperation = name => { if (name == slow) harness.Clock.Now += TimeSpan.FromMinutes(30); };
        Assert.Equal(ExitCodes.Success, await harness.RunAsync("--commit"));
        Assert.Equal(["apply-bootstrap", "insert-state", "execute"], harness.Trial.Writes);
        Assert.Contains("C3 combined session: Published", harness.Console.Output);
        Assert.Contains("capture age before C3: 18", harness.Console.Output);
    }

    [Fact]
    public async Task IngestStopsBeforeC3WhenTheCaptureAgedDuringC2AndOnlyTheReusableRowRemains()
    {
        var harness = Confirming(true);
        harness.Trial.OnOperation = name => { if (name == "insert-state") harness.Clock.Now += TimeSpan.FromMinutes(10); };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync(IngestArgs));
        Assert.Contains("stop: capture_older_than_10_minutes", harness.Console.Output);
        Assert.Contains("the state row is reused", harness.Console.Output);
        Assert.Equal(["insert-state"], harness.Trial.Writes);
    }

    [Fact]
    public void TheSystemClockIsUtcAndNeverGoesBack()
    {
        var clock = new SystemClock();
        var previous = clock.UtcNow;
        Assert.Equal(DateTimeKind.Utc, previous.Kind);
        for (var i = 0; i < 1000; i++) { var now = clock.UtcNow; Assert.True(now >= previous); previous = now; }
    }

    // ---- Bootstrap stops before the prompt ----

    [Theory]
    [InlineData("--preview", "would stop: ")]
    [InlineData("--commit", "stop: ")]
    public async Task ATimedFixtureWithScoresStopsAsBootstrapValidationFailed(string mode, string prefix)
    {
        var harness = new Harness
        {
            Trial = EmptyThenBootstrapped(), Captures = new SyntheticCaptures().With(1, f => f with { HomeGoals = 1, AwayGoals = 0 }),
            Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase)
        };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync(mode));
        Assert.Contains(prefix + "bootstrap_validation_failed", harness.Console.Output);
        Assert.DoesNotContain("preview-bootstrap", harness.Trial.Operations);
        Assert.Equal(0, harness.Console.Reads);
        Assert.Empty(harness.Trial.Writes);
    }

    [Theory]
    [InlineData("--preview", "would stop: ")]
    [InlineData("--commit", "stop: ")]
    public async Task BootstrapPreviewConflictsStopBeforeThePrompt(string mode, string prefix)
    {
        var trial = new FakeTrialDatabase
        {
            PreviewResult = new InitialImportResult(false, [new("Matches", 0, 379, 0, 1)],
                [new(SportStats.Application.Football.IdentityResolution.IdentityResolutionFailureCode.RelationshipConflict, "Matches[3].Metadata", "x")])
        };
        var harness = new Harness { Trial = trial.Scopes(ScopeSnapshot.Nothing), Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync(mode));
        Assert.Contains(prefix + "bootstrap_conflicts", harness.Console.Output);
        Assert.Contains("bootstrap preview conflict RelationshipConflict: 1", harness.Console.Output);
        Assert.Equal(0, harness.Console.Reads);
        Assert.Empty(harness.Trial.Writes);
    }

    // ---- After C1: the state row is read again ----

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public async Task AStateRowThatIsNotFreshAfterC1StopsBeforeC2(long generation, int batches)
    {
        var trial = new FakeTrialDatabase();
        trial.Scopes(ScopeSnapshot.Nothing, trial.Canonical.Snapshot(new ScopeState(Guid.NewGuid(), generation, null, null, batches)));
        var harness = new Harness { Trial = trial, Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--commit"));
        Assert.Contains("stop: state_not_reusable_after_bootstrap", harness.Console.Output);
        Assert.Contains("state: bootstrap committed; an unexpected state row", harness.Console.Output);
        Assert.Contains("recovery: stop and report; do not resume", harness.Console.Output);
        Assert.Equal(["apply-bootstrap"], harness.Trial.Writes);
    }

    // ---- A refused target is never "unknown"; a failed close after C3 is never "failed" ----

    [Theory]
    [InlineData("C1", "state: nothing written")]
    [InlineData("C2", "state: bootstrap committed (identities, no state row)")]
    [InlineData("C3", "state: identities and state row at generation 0 (no batch)")]
    public async Task ATargetRefusedJustBeforeAWriteReportsTheLastConfirmedState(string at, string expected)
    {
        TargetRefusedException? Refused(string step) => at == step ? new(TargetConfiguration.IdentityRefused) : null;
        var trial = new FakeTrialDatabase { ApplyFailure = Refused("C1"), InsertFailure = Refused("C2"), ExecuteFailure = Refused("C3") };
        trial.Scopes(ScopeSnapshot.Nothing, trial.Canonical.Snapshot());
        var harness = new Harness { Trial = trial, Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--commit"));
        Assert.Contains("stop: target_refused", harness.Console.Output);
        Assert.Contains(expected, harness.Console.Output);
        Assert.DoesNotContain("unknown", harness.Console.Output);
    }

    [Fact]
    public async Task ACloseFailureAfterAPublishedC3IsCommittedCloseFailed()
    {
        var trial = new FakeTrialDatabase { CloseFails = true };
        trial.Scopes(ScopeSnapshot.Nothing, trial.Canonical.Snapshot());
        var harness = new Harness { Trial = trial, Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase) };
        Assert.Equal(ExitCodes.Success, await harness.RunAsync("--commit"));
        Assert.Contains("C3 connection: committed; close failed", harness.Console.Output);
        Assert.Contains("state: batch published (generation 1)", harness.Console.Output);
        Assert.DoesNotContain("combined_failed_before_commit", harness.Console.Output);
    }

    [Fact]
    public async Task ACloseFailureAfterARejectedC3IsNotReportedAsCommitted()
    {
        var trial = new FakeTrialDatabase
        {
            CloseFails = true, ExecuteOverride = new(CombinedIngestionDisposition.Rejected, Guid.Empty, "", Reason: "coverage_not_eligible")
        };
        trial.Scopes(trial.Canonical.Snapshot());
        var harness = new Harness { Trial = trial, Console = new FakeConsole(ControlledIngestionRunner.IngestPhrase) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync(IngestArgs));
        Assert.Contains("stop: combined_coverage_not_eligible", harness.Console.Output);
        Assert.Contains("C3 connection: close failed", harness.Console.Output);
        Assert.DoesNotContain("committed; close failed", harness.Console.Output);
    }

    // ---- Full committed flow ----

    [Fact]
    public async Task CommitRunsC1C2C3InOrderAndPublishes()
    {
        var harness = new Harness { Trial = EmptyThenBootstrapped(), Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase) };
        Assert.Equal(ExitCodes.Success, await harness.RunAsync("--commit"));
        Assert.Equal(["apply-bootstrap", "insert-state", "execute"], harness.Trial.Writes);
        Assert.Equal(harness.Trial.InsertedStateId, harness.Trial.ExecutedRequest!.StateId);
        Assert.Contains("C3 combined session: Published", harness.Console.Output);
        Assert.Contains("state: batch published (generation 1)", harness.Console.Output);
        // The printed fingerprint is the one the operation staged.
        Assert.Contains("fingerprint " + harness.Trial.StagedFingerprint, harness.Console.Output);
        var evidence = harness.Trial.ExecutedEvidence!;
        Assert.Equal(EvidenceBuilder.PolicyVersion, evidence.PolicyVersion);
        Assert.Equal(EvidenceBuilder.ManifestVersion, evidence.ManifestVersion);
        Assert.Equal(EvidenceBuilder.CutoffMeaning, evidence.CutoffMeaning);
        Assert.Equal(evidence.Coverage.Freshness.VerifiedAtUtc + TimeSpan.FromHours(24), evidence.ExpiresAtUtc);
        Assert.True(evidence.Coverage.EvaluatedAtUtc > evidence.Coverage.Freshness.VerifiedAtUtc);
        var request = harness.Trial.ExecutedRequest;
        var earlier = request.MatchCapture.RetrievedAtUtc < request.StandingsCapture.RetrievedAtUtc
            ? request.MatchCapture.RetrievedAtUtc : request.StandingsCapture.RetrievedAtUtc;
        Assert.Equal(earlier, evidence.Coverage.Snapshot.CutoffUtc);
    }

    [Fact]
    public async Task CommitRefusesANonEmptyScopeBeforeAnyRequest()
    {
        var harness = new Harness { Trial = Bootstrapped(), Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--commit"));
        Assert.Contains("stop: scope_not_empty_use_ingest", harness.Console.Output);
        Assert.Empty(harness.Handler!.Calls);
        Assert.Empty(harness.Trial.Writes);
    }

    // ---- Stop points between C1, C2 and C3, and their recovery ----

    [Fact]
    public async Task LostC1ResponseIsUnknownAndPointsToLookupBootstrap()
    {
        var trial = new FakeTrialDatabase { ApplyFailure = new InvalidOperationException("Import commit outcome is indeterminate") };
        trial.Scopes(ScopeSnapshot.Nothing);
        var harness = new Harness { Trial = trial, Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase) };
        Assert.Equal(ExitCodes.OutcomeUnknown, await harness.RunAsync("--commit"));
        Assert.Equal(["apply-bootstrap"], harness.Trial.Writes);
        Assert.Contains("state: unknown after C1 (bootstrap)", harness.Console.Output);
        Assert.Contains("--lookup bootstrap", harness.Console.Output);
        Assert.DoesNotContain("indeterminate", harness.Console.Output);
    }

    [Theory]
    [InlineData(1, 1, 20, 20, 380, ExitCodes.Success, "committed")]
    [InlineData(0, 0, 0, 0, 0, ExitCodes.LookupNotCommitted, "not committed")]
    [InlineData(1, 1, 20, 20, 379, ExitCodes.LookupConflict, "partial")]
    [InlineData(1, 0, 0, 0, 0, ExitCodes.LookupConflict, "partial")]
    public async Task LookupBootstrapDecidesAfterALostC1Response(int competitions, int seasons, int teams, int seasonTeams,
        int matches, int exit, string verdict)
    {
        var harness = new Harness { Reader = new FakeReaderDatabase { Counts = new(competitions, seasons, teams, seasonTeams, matches, 0) } };
        Assert.Equal(exit, await harness.RunAsync("--lookup", "bootstrap"));
        Assert.Contains("lookup bootstrap: " + verdict, harness.Console.Output);
        Assert.Empty(harness.Handler!.Calls);
        Assert.Empty(harness.Trial.Operations);
        Assert.Equal(["verify", "count-bootstrap"], harness.Reader.Operations);
    }

    [Fact]
    public async Task AfterC1TheResumeInsertsTheStateRowAndSkipsTheBootstrap()
    {
        var harness = new Harness { Trial = Bootstrapped(), Console = new FakeConsole(ControlledIngestionRunner.IngestPhrase) };
        Assert.Equal(ExitCodes.Success, await harness.RunAsync("--ingest", "--commit"));
        Assert.Equal(["/v4/competitions/PL/standings?season=2026", "/v4/competitions/PL/matches?season=2026"], harness.Handler!.Calls);
        Assert.Equal(["insert-state", "execute"], harness.Trial.Writes);
        Assert.DoesNotContain("preview-bootstrap", harness.Trial.Operations);
        Assert.Contains("C3 combined session: Published", harness.Console.Output);
    }

    [Fact]
    public async Task AfterC2TheResumeReusesTheStateRowAndNeverInsertsASecond()
    {
        var existing = Guid.NewGuid();
        var harness = new Harness
        {
            Trial = Bootstrapped(new ScopeState(existing, 0, null, null, 0)),
            Console = new FakeConsole(ControlledIngestionRunner.IngestPhrase)
        };
        Assert.Equal(ExitCodes.Success, await harness.RunAsync("--ingest", "--commit"));
        Assert.Equal(["execute"], harness.Trial.Writes);
        Assert.Equal(existing, harness.Trial.ExecutedRequest!.StateId);
        Assert.Contains("C2 state row: reused", harness.Console.Output);
    }

    [Fact]
    public async Task LostC2ResponseIsUnknownAndTheResumeReadsTheRowFirst()
    {
        var trial = new FakeTrialDatabase { InsertFailure = new TimeoutException("synthetic") };
        trial.Scopes(trial.Canonical.Snapshot());
        var harness = new Harness { Trial = trial, Console = new FakeConsole(ControlledIngestionRunner.IngestPhrase) };
        Assert.Equal(ExitCodes.OutcomeUnknown, await harness.RunAsync("--ingest", "--commit"));
        Assert.Equal(["insert-state"], harness.Trial.Writes);
        Assert.Contains("C2 state row: outcome unknown", harness.Console.Output);
        Assert.Contains("reuses it if present", harness.Console.Output);
    }

    [Theory]
    [InlineData(1, false, false, 0)]
    [InlineData(0, true, false, 0)]
    [InlineData(0, false, true, 0)]
    [InlineData(0, false, false, 1)]
    public async Task ResumeRefusesAStateRowThatIsNotFresh(long generation, bool checkpoint, bool baseline, int batches)
    {
        var harness = new Harness
        {
            Trial = Bootstrapped(new ScopeState(Guid.NewGuid(), generation, checkpoint ? Guid.NewGuid() : null,
                baseline ? Guid.NewGuid() : null, batches)),
            Console = new FakeConsole(ControlledIngestionRunner.IngestPhrase)
        };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--ingest", "--commit"));
        Assert.Contains("stop: state_not_reusable", harness.Console.Output);
        Assert.Empty(harness.Handler!.Calls);
        Assert.Empty(harness.Trial.Writes);
    }

    [Fact]
    public async Task ResumeRefusesIncompleteMappings()
    {
        var trial = new FakeTrialDatabase();
        trial.Scopes(trial.Canonical.Snapshot() with { MatchMappings = 379 });
        var harness = new Harness { Trial = trial, Console = new FakeConsole(ControlledIngestionRunner.IngestPhrase) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--ingest", "--commit"));
        Assert.Contains("stop: mappings_incomplete", harness.Console.Output);
        Assert.Empty(harness.Trial.Writes);
    }

    [Theory]
    [InlineData(CombinedIngestionDisposition.CommitUnknown)]
    [InlineData(CombinedIngestionDisposition.CleanupUnknown)]
    public async Task LostC3ResponsePrintsTheLookupHandles(CombinedIngestionDisposition disposition)
    {
        var trial = new FakeTrialDatabase
        {
            ExecuteOverride = new(disposition, Guid.Empty, "", Reason: "authoritative_batch_lookup_required")
        };
        trial.Scopes(trial.Canonical.Snapshot(new ScopeState(Guid.NewGuid(), 0, null, null, 0)));
        var harness = new Harness { Trial = trial, Console = new FakeConsole(ControlledIngestionRunner.IngestPhrase) };
        Assert.Equal(ExitCodes.OutcomeUnknown, await harness.RunAsync("--ingest", "--commit"));
        var request = harness.Trial.ExecutedRequest!;
        var fingerprint = BatchLookup.ExpectedFingerprint(request, harness.Trial.ExecutedEvidence!);
        Assert.Contains($"--lookup batch --state {request.StateId:D} --key {request.IdempotencyKey} --fingerprint {fingerprint}",
            harness.Console.Output);
        Assert.Equal((request.StateId, request.IdempotencyKey), harness.Trial.LookupArguments);
        Assert.Equal(["execute"], harness.Trial.Writes);
    }

    [Theory]
    [InlineData("committed", ExitCodes.Success)]
    [InlineData("absent", ExitCodes.LookupNotCommitted)]
    [InlineData("other-fingerprint", ExitCodes.LookupConflict)]
    [InlineData("two-rows", ExitCodes.LookupConflict)]
    public async Task LookupBatchDecidesAfterALostC3Response(string scenario, int exit)
    {
        var fingerprint = new string('a', 64);
        var row = new BatchRecord(Guid.NewGuid(), fingerprint, 1, IngestionBatchOutcome.Published);
        IReadOnlyList<BatchRecord> rows = scenario switch
        {
            "committed" => [row],
            "absent" => [],
            "other-fingerprint" => [row with { RequestFingerprint = new string('b', 64) }],
            _ => [row, row with { Id = Guid.NewGuid() }]
        };
        var harness = new Harness { Reader = new FakeReaderDatabase { Rows = rows } };
        var state = Guid.NewGuid();
        // The key is itself a valid GUID here, so a mix-up between the two values could not hide behind validation.
        var key = Guid.NewGuid().ToString("D");
        Assert.Equal(exit, await harness.RunAsync("--lookup", "batch", "--state", state.ToString("D"),
            "--key", key, "--fingerprint", fingerprint));
        Assert.Equal((state, key), harness.Reader.LookupArguments);
        Assert.Equal(["verify", "find-batches"], harness.Reader.Operations);
        Assert.Empty(harness.Handler!.Calls);
        Assert.Empty(harness.Trial.Operations);
    }

    [Theory]
    [InlineData("rejected", "combined_coverage_not_eligible")]
    [InlineData("stale", "combined_recapture_required")]
    [InlineData("throws", "combined_failed_before_commit")]
    public async Task C3RejectionOrFailureBeforeCommitStops(string scenario, string reason)
    {
        var trial = new FakeTrialDatabase
        {
            ExecuteOverride = scenario switch
            {
                "rejected" => new(CombinedIngestionDisposition.Rejected, Guid.Empty, "", Reason: "coverage_not_eligible"),
                "stale" => new(CombinedIngestionDisposition.StaleGeneration, Guid.Empty, "", Reason: "recapture_required"),
                _ => null
            },
            ExecuteFailure = scenario == "throws" ? new InvalidOperationException("synthetic") : null
        };
        trial.Scopes(trial.Canonical.Snapshot(new ScopeState(Guid.NewGuid(), 0, null, null, 0)));
        var harness = new Harness { Trial = trial, Console = new FakeConsole(ControlledIngestionRunner.IngestPhrase) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--ingest", "--commit"));
        Assert.Contains("stop: " + reason + Environment.NewLine, harness.Console.Output);
        Assert.Contains("resume with --ingest --commit", harness.Console.Output);
    }

    [Fact]
    public async Task InvalidationOnlyIsReportedAsADefectWithTheTrueState()
    {
        var trial = new FakeTrialDatabase { ExecuteOverride = new(CombinedIngestionDisposition.InvalidationOnly, Guid.Empty, "", 1) };
        trial.Scopes(trial.Canonical.Snapshot(new ScopeState(Guid.NewGuid(), 0, null, null, 0)));
        var harness = new Harness { Trial = trial, Console = new FakeConsole(ControlledIngestionRunner.IngestPhrase) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--ingest", "--commit"));
        Assert.Contains("stop: combined_invalidation_only_defect", harness.Console.Output);
        Assert.Contains("state: invalidation-only batch committed", harness.Console.Output);
        Assert.Contains("recovery: stop and report; do not resume", harness.Console.Output);
    }

    [Fact]
    public async Task BootstrapRejectionStopsBeforeC2()
    {
        var trial = new FakeTrialDatabase
        {
            ApplyResult = new InitialImportResult(false, [new("Matches", 0, 379, 0, 1)],
                [new(SportStats.Application.Football.IdentityResolution.IdentityResolutionFailureCode.RelationshipConflict, "Matches[3].Metadata", "x")])
        };
        trial.Scopes(ScopeSnapshot.Nothing);
        var harness = new Harness { Trial = trial, Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--commit"));
        Assert.Equal(["apply-bootstrap"], harness.Trial.Writes);
        Assert.Contains("stop: bootstrap_rejected", harness.Console.Output);
    }

    [Fact]
    public async Task K1SpanOverFiveMinutesStopsTheCommitBeforeAnyWrite()
    {
        var harness = new Harness { Trial = EmptyThenBootstrapped(), Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase) };
        harness.Clock.Step = TimeSpan.FromSeconds(60);
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--commit"));
        Assert.Contains("stop: capture_span_exceeds_5_minutes", harness.Console.Output);
        Assert.Empty(harness.Trial.Writes);
        Assert.Equal(0, harness.Console.Reads);
    }

    // ---- Leakage ----

    [Fact]
    public async Task NoTokenPasswordOrTeamNameInAnyOutput()
    {
        var outputs = new List<string>();
        async Task Run(Harness harness, params string[] args) { await harness.RunAsync(args); outputs.Add(harness.Console.Output); }
        var published = new Harness { Trial = EmptyThenBootstrapped(), Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase) };
        await Run(published, "--commit");
        Assert.All(published.Handler!.Tokens, token => Assert.Equal(SyntheticCaptures.FakeToken, token));
        await Run(new Harness { Trial = EmptyThenBootstrapped() });
        await Run(new Harness { Trial = EmptyThenBootstrapped(), Captures = new SyntheticCaptures().With(3, f => f with { Status = "IN_PLAY" }) });
        await Run(new Harness { Trial = new FakeTrialDatabase { ApplyFailure = new InvalidOperationException(SyntheticCaptures.FakePassword) }
            .Scopes(ScopeSnapshot.Nothing), Console = new FakeConsole(ControlledIngestionRunner.CommitPhrase) }, "--commit");
        await Run(new Harness { Trial = new FakeTrialDatabase { VerifyFailure = new InvalidOperationException(
            "Host=x;Password=" + SyntheticCaptures.FakePassword + ";Token=" + SyntheticCaptures.FakeToken) } });
        await Run(new Harness { Trial = EmptyThenBootstrapped(), Configure = h => h.Timeout("/v4/competitions/PL/teams") });
        // Every other stop point, with the secret inside whatever the failing part could carry.
        const string secret = "Password=" + SyntheticCaptures.FakePassword + ";" + SyntheticCaptures.FakeToken + ";" + SyntheticCaptures.TeamNameMarker;
        InitialImportResult conflict = new(false, [new("Matches", 0, 379, 0, 1)],
            [new(SportStats.Application.Football.IdentityResolution.IdentityResolutionFailureCode.RelationshipConflict, secret, secret)]);
        FakeConsole Typed(string answer) => new(answer);
        FakeTrialDatabase Ready(FakeTrialDatabase trial) => trial.Scopes(trial.Canonical.Snapshot());
        await Run(new Harness { Trial = Ready(new() { InsertFailure = new TimeoutException(secret) }), Console = Typed(ControlledIngestionRunner.IngestPhrase) }, IngestArgs);
        await Run(new Harness { Trial = Ready(new() { ExecuteFailure = new InvalidOperationException(secret) }), Console = Typed(ControlledIngestionRunner.IngestPhrase) }, IngestArgs);
        foreach (var disposition in new[] { CombinedIngestionDisposition.CommitUnknown, CombinedIngestionDisposition.CleanupUnknown, CombinedIngestionDisposition.InvalidationOnly })
            await Run(new Harness { Trial = Ready(new() { CloseFails = true, ExecuteOverride = new(disposition, Guid.Empty, "") }),
                Console = Typed(ControlledIngestionRunner.IngestPhrase) }, IngestArgs);
        await Run(new Harness { Trial = new FakeTrialDatabase { PreviewResult = conflict } }, "--commit");
        await Run(new Harness { Trial = new FakeTrialDatabase { ApplyResult = conflict }, Console = Typed(ControlledIngestionRunner.CommitPhrase) }, "--commit");
        await Run(new Harness { Trial = EmptyThenBootstrapped(), Captures = new SyntheticCaptures().With(1, f => f with { HomeGoals = 1 }) });
        await Run(new Harness { Trial = EmptyThenBootstrapped(), Console = Typed(secret) }, "--commit");
        await Run(new Harness { Trial = new FakeTrialDatabase { VerifyFailure = new OperationCanceledException(secret) } });
        await Run(new Harness(), "--lookup", "bootstrap");
        await Run(new Harness { Reader = new FakeReaderDatabase { Rows = [new(Guid.NewGuid(), secret, 1, IngestionBatchOutcome.Published)] } },
            "--lookup", "batch", "--state", Guid.NewGuid().ToString("D"), "--key", "k", "--fingerprint", new string('a', 64));
        Assert.Equal(18, outputs.Count);
        foreach (var output in outputs)
        {
            Assert.NotEmpty(output);
            Assert.DoesNotContain(SyntheticCaptures.FakeToken, output);
            Assert.DoesNotContain(SyntheticCaptures.FakePassword, output);
            Assert.DoesNotContain(SyntheticCaptures.TeamNameMarker, output);
            Assert.DoesNotContain("Password", output, StringComparison.OrdinalIgnoreCase);
        }
    }
}
