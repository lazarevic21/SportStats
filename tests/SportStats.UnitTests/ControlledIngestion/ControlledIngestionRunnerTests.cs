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
    private const string Code = "4821";
    private const string CommitAnswer = ControlledIngestionRunner.CommitPhrase + " " + Code;
    private const string IngestAnswer = ControlledIngestionRunner.IngestPhrase + " " + Code;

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
                new InitialImportValidator(normalizer, normalizer), Clock, Console, PromptTimeout, () => Code);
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
        { "commit pl 2026 trial " + Code, false, false },
        { ControlledIngestionRunner.CommitPhrase, false, false },
        { ControlledIngestionRunner.CommitPhrase + " 4822", false, false },
        { ControlledIngestionRunner.CommitPhrase + Code, false, false },
        { Code, false, false },
        { "", false, false },
        { null, false, false },
        { IngestAnswer, false, false },
        { CommitAnswer, true, false },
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
        { "commit pl 2026 trial ingest " + Code, false, false },
        { ControlledIngestionRunner.IngestPhrase, false, false },
        { ControlledIngestionRunner.IngestPhrase + " 4822", false, false },
        { "", false, false },
        { null, false, false },
        { CommitAnswer, false, false },
        { IngestAnswer + " ", false, false },
        { IngestAnswer, true, false },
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
        Console = new FakeConsole(ingest ? IngestAnswer : CommitAnswer),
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
            Console = new FakeConsole { TypedAhead = ingest ? IngestAnswer : CommitAnswer }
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
            Console = new FakeConsole(CommitAnswer)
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
        var harness = new Harness { Trial = trial.Scopes(ScopeSnapshot.Nothing), Console = new FakeConsole(CommitAnswer) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync(mode));
        Assert.Contains(prefix + "bootstrap_conflicts", harness.Console.Output);
        Assert.Contains("bootstrap preview conflict RelationshipConflict: 1", harness.Console.Output);
        Assert.Equal(0, harness.Console.Reads);
        Assert.Empty(harness.Trial.Writes);
    }

    // ---- Bootstrap list (requests 1-3) against the season list (request 5), before C1 ----

    // Distinctive ids: if one ever reached the output, the assertions would find it.
    private const int OtherFixtureId = 987654321;
    private const int OtherTeam = 765432000;

    private static Harness WithBootstrap(SyntheticCaptures bootstrap, SyntheticCaptures? season = null) => new()
    {
        Trial = EmptyThenBootstrapped(), Captures = season ?? new SyntheticCaptures(),
        Console = new FakeConsole(CommitAnswer),
        Configure = handler =>
        {
            handler.Ok("/v4/competitions/PL", bootstrap.CompetitionJson);
            handler.Ok("/v4/competitions/PL/teams", bootstrap.TeamsJson);
            handler.Ok("/v4/competitions/PL/matches", bootstrap.MatchesJson);
        }
    };

    private static SyntheticCaptures Without(int index)
    {
        var captures = new SyntheticCaptures();
        captures.Fixtures.RemoveAt(index);
        return captures;
    }

    private static Harness ListMismatch(string scenario)
    {
        var other = new SyntheticCaptures();
        switch (scenario)
        {
            case "bootstrap-379": return WithBootstrap(Without(1));
            case "season-379": return WithBootstrap(new(), Without(1));
            case "both-379": return WithBootstrap(Without(1), Without(1));
            case "season-381":
                other.Fixtures.Add(other.Fixtures[1] with { Id = OtherFixtureId });
                return WithBootstrap(new(), other);
            case "same-count-other-id": return WithBootstrap(other.With(1, f => f with { Id = OtherFixtureId }));
            case "season-repeats-an-id": return WithBootstrap(new(), other.With(1, f => f with { Id = other.Fixtures[2].Id }));
            case "season-copies-a-row":
                other.Fixtures.Add(other.Fixtures[1]);
                return WithBootstrap(new(), other);
            case "swapped-home-away": return WithBootstrap(other.With(1, f => f with { Home = f.Away, Away = f.Home }));
            case "other-season-id":
                return WithBootstrap(new() { MatchSeason = new { id = 2502, startDate = "2026-08-21", endDate = "2027-05-30" } },
                    new() { MatchSeason = new { id = 2503, startDate = "2026-08-21", endDate = "2027-05-30" } });
            case "other-season-start": return WithBootstrap(new(), new() { MatchSeason = new { id = 2502, startDate = "2026-08-20", endDate = "2027-05-30" } });
            case "other-season-end": return WithBootstrap(new(), new() { MatchSeason = new { id = 2502, startDate = "2026-08-21", endDate = "2027-05-31" } });
            case "standings-other-start": return WithBootstrap(new(), new() { StandingsSeason = new { id = 2502, startDate = "2026-08-20", endDate = "2027-05-30" } });
            case "standings-other-end": return WithBootstrap(new(), new() { StandingsSeason = new { id = 2502, startDate = "2026-08-21", endDate = "2027-05-31" } });
            case "other-competition": return WithBootstrap(new() { CompetitionId = 2022 });
            case "extra-team-in-team-list":
                other.TeamNumbers.Add(OtherTeam);
                return WithBootstrap(other);
            default: // other-team-set: one club replaced by another everywhere in requests 2 and 3
                other.TeamNumbers[19] = OtherTeam;
                for (var i = 0; i < other.Fixtures.Count; i++)
                    other.With(i, f => f with { Home = f.Home == 20 ? OtherTeam : f.Home, Away = f.Away == 20 ? OtherTeam : f.Away });
                return WithBootstrap(other);
        }
    }

    public static TheoryData<string, string, string, string> ListMismatches => new()
    {
        { "bootstrap-379", "bootstrap 379, season 380 (expected 380), missing 1, extra 0, repeated or unreadable 0, different teams or season 0", "20|20|0|0", "20|20|0|0" },
        { "season-379", "bootstrap 380, season 379 (expected 380), missing 0, extra 1, repeated or unreadable 0, different teams or season 0", "20|20|0|0", "20|20|0|0" },
        { "both-379", "bootstrap 379, season 379 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 0", "20|20|0|0", "20|20|0|0" },
        { "season-381", "bootstrap 380, season 381 (expected 380), missing 1, extra 0, repeated or unreadable 0, different teams or season 0", "20|20|0|0", "20|20|0|0" },
        { "same-count-other-id", "bootstrap 380, season 380 (expected 380), missing 1, extra 1, repeated or unreadable 0, different teams or season 0", "20|20|0|0", "20|20|0|0" },
        { "season-repeats-an-id", "bootstrap 380, season 379 (expected 380), missing 0, extra 1, repeated or unreadable 1, different teams or season 1", "20|20|0|0", "20|20|0|0" },
        { "season-copies-a-row", "bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 1, different teams or season 0", "20|20|0|0", "20|20|0|0" },
        { "swapped-home-away", "bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 1", "20|20|0|0", "20|20|0|0" },
        { "other-season-id", "bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 380", "20|20|0|0", "20|20|0|0" },
        { "other-season-start", "bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 380", "20|20|0|0", "20|20|0|0" },
        { "other-season-end", "bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 380", "20|20|0|0", "20|20|0|0" },
        { "standings-other-start", "bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 0", "20|20|0|0", "20|20|0|0" },
        { "standings-other-end", "bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 0", "20|20|0|0", "20|20|0|0" },
        { "other-competition", "bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 0", "20|20|0|0", "20|20|0|0" },
        { "extra-team-in-team-list", "bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 0", "20|20|0|0", "21|20|0|1" },
        { "other-team-set", "bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 38", "20|20|1|1", "20|20|1|1" }
    };

    [Theory]
    [MemberData(nameof(ListMismatches))]
    public async Task ABootstrapListThatDiffersFromTheSeasonListStopsBeforeC1(string scenario, string fixtures, string fixtureTeams, string teamList)
    {
        static string Teams(string counts) => string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "bootstrap {0}, season {1} (expected 20), missing {2}, extra {3}", counts.Split('|'));
        foreach (var mode in new[] { "--preview", "--commit" })
        {
            var harness = ListMismatch(scenario);
            Assert.Equal(ExitCodes.Stopped, await harness.RunAsync(mode));
            var lines = harness.Console.Output.Split(Environment.NewLine);
            Assert.Contains("bootstrap list check fixtures: " + fixtures, lines);
            Assert.Contains("bootstrap list check teams in fixtures: " + Teams(fixtureTeams), lines);
            Assert.Contains("bootstrap list check team list: " + Teams(teamList), lines);
            Assert.Contains("bootstrap list check season and competition: different standings season "
                + (scenario.StartsWith("standings-", StringComparison.Ordinal) ? "1" : "0")
                + ", different competition " + (scenario == "other-competition" ? "1" : "0"), lines);
            Assert.DoesNotContain("2022", harness.Console.Output);
            Assert.Contains((mode == "--preview" ? "would stop: " : "stop: ") + "bootstrap_list_mismatch", lines);
            Assert.Contains("state: nothing written", lines);
            Assert.DoesNotContain(ControlledIngestionRunner.PassLine, harness.Console.Output);
            Assert.DoesNotContain("preview-bootstrap", harness.Trial.Operations);
            Assert.Equal(0, harness.Console.Reads);
            Assert.Empty(harness.Trial.Writes);
            Assert.DoesNotContain("987654321", harness.Console.Output);
            Assert.DoesNotContain("765432", harness.Console.Output);
            Assert.DoesNotContain(SyntheticCaptures.TeamNameMarker, harness.Console.Output);
        }
    }

    [Fact]
    public async Task EqualListsInAnotherOrderPassAndPrintTheCounts()
    {
        var reversed = new SyntheticCaptures();
        reversed.Fixtures.Reverse();
        var harness = WithBootstrap(reversed);
        Assert.Equal(ExitCodes.Success, await harness.RunAsync());
        Assert.Equal(ControlledIngestionRunner.PassLine, harness.Console.LastLine);
        var lines = harness.Console.Output.Split(Environment.NewLine);
        Assert.Contains("bootstrap list check fixtures: bootstrap 380, season 380 (expected 380), missing 0, extra 0, "
            + "repeated or unreadable 0, different teams or season 0", lines);
        Assert.Contains("bootstrap list check team list: bootstrap 20, season 20 (expected 20), missing 0, extra 0", lines);
        Assert.Contains("bootstrap list check season and competition: different standings season 0, different competition 0", lines);
    }

    // ---- Status and score of requests 3 and 5 ----

    private static Harness StatusMismatch(string scenario) => scenario switch
    {
        // P5-5 attempt 2: 149 finished in request 3 and 150 in request 5, with standings that match request 5.
        "149-150" => WithBootstrap(new SyntheticCaptures().WithFinished(149), new SyntheticCaptures().WithFinished(150)),
        "150-149" => WithBootstrap(new SyntheticCaptures().WithFinished(150), new SyntheticCaptures().WithFinished(149)),
        "status-only" => WithBootstrap(new(), new SyntheticCaptures().With(1, f => f with { Status = "POSTPONED" })),
        "score-only" => WithBootstrap(new(), new SyntheticCaptures().With(0, f => f with { HomeGoals = 9 })),
        "away-score-only" => WithBootstrap(new(), new SyntheticCaptures().With(0, f => f with { AwayGoals = 9 })),
        _ => WithBootstrap(Without(1), new SyntheticCaptures().With(0, f => f with { HomeGoals = 9 }))
    };

    [Theory]
    [InlineData("149-150", "different status 1, different score 1; finished bootstrap 149, season 150", "bootstrap_status_mismatch")]
    [InlineData("150-149", "different status 1, different score 1; finished bootstrap 150, season 149", "bootstrap_status_mismatch")]
    [InlineData("status-only", "different status 1, different score 0; finished bootstrap 95, season 95", "bootstrap_status_mismatch")]
    [InlineData("score-only", "different status 0, different score 1; finished bootstrap 95, season 95", "bootstrap_status_mismatch")]
    [InlineData("away-score-only", "different status 0, different score 1; finished bootstrap 95, season 95", "bootstrap_status_mismatch")]
    [InlineData("list-and-score", "different status 0, different score 1; finished bootstrap 95, season 95", "bootstrap_list_mismatch, bootstrap_status_mismatch")]
    public async Task AFixtureWithAnotherStatusOrScoreStopsBeforeC1(string scenario, string counts, string reasons)
    {
        foreach (var mode in new[] { "--preview", "--commit" })
        {
            var harness = StatusMismatch(scenario);
            Assert.Equal(ExitCodes.Stopped, await harness.RunAsync(mode));
            var lines = harness.Console.Output.Split(Environment.NewLine);
            Assert.Contains("bootstrap status check: " + counts, lines);
            Assert.Contains((mode == "--preview" ? "would stop: " : "stop: ") + reasons, lines);
            Assert.Contains("state: nothing written", lines);
            await AssertOnlyKnownLines(harness, "bootstrap status check: " + counts, [mode]);
            Assert.DoesNotContain("preview-bootstrap", harness.Trial.Operations);
            Assert.Equal(0, harness.Console.Reads);
            Assert.Empty(harness.Trial.Writes);
        }
    }

    /// <summary>Up to the check, every line has the shape of a line of a passing run (digits ignored), so an added id or date is
    /// found. After it, the lines are exactly the verdict.</summary>
    private static async Task AssertOnlyKnownLines(Harness stopped, string check, string[] args)
    {
        static string Shape(string line) => System.Text.RegularExpressions.Regex.Replace(line, "[0-9]+", "#");
        var ingest = check.StartsWith("database", StringComparison.Ordinal);
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var captures in new[] { new SyntheticCaptures(), new SyntheticCaptures().With(1, f => f with { Status = "POSTPONED" }) })
        {
            var passing = new Harness { Trial = ingest ? Bootstrapped() : EmptyThenBootstrapped(), Captures = captures };
            Assert.Equal(ExitCodes.Success, await passing.RunAsync("--preview"));
            known.UnionWith(passing.Console.Output.Split(Environment.NewLine).Select(Shape));
        }
        known.Add("mode: commit (writes only after the typed phrase)");
        known.Add("mode: ingest commit (resume; writes only after the typed phrase)");
        var lines = stopped.Console.Output.TrimEnd().Split(Environment.NewLine);
        var end = Array.IndexOf(lines, check);
        if (!ingest) Assert.Equal(Shape(check), Shape(lines[end]));
        Assert.All(lines[..end], line => Assert.Contains(Shape(line), known));
        var rest = lines[(end + 1)..];
        if (args[0] == "--preview")
        {
            Assert.Equal(2, rest.Length);
            Assert.Equal("state: nothing written", rest[0]);
            Assert.Matches("^would stop: [a-z_, ]+$", rest[1]);
            return;
        }
        Assert.Equal(3, rest.Length);
        Assert.Matches("^stop: [a-z_, ]+$", rest[0]);
        Assert.Equal("state: nothing written", rest[1]);
        Assert.Equal("recovery: " + (ingest ? "stop and report; the existing rows and the provider data differ, so a retry alone may not help"
            : "none needed; a new window needs a new approval"), rest[2]);
    }

    [Theory]
    [InlineData("\"0\"")]
    [InlineData("1.5")]
    public async Task AnUnreadableScoreInRequest5CountsAsDifferent(string goals)
    {
        var harness = Edited(SeasonMatchesPath, "\"home\":null", "\"home\":" + goals, EmptyThenBootstrapped());
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync());
        Assert.Contains("different score 1;", harness.Console.Output);
        Assert.Contains("would stop: bootstrap_status_mismatch", harness.Console.Output);
    }

    [Fact]
    public async Task AnUnreadableStandingsDateStopsWithTheReasonOfTheCheck()
    {
        foreach (var ingest in new[] { false, true })
        {
            var harness = Edited("/v4/competitions/PL/standings?season=2026", "\"startDate\":\"", "\"startDate\":\"\\ud800",
                ingest ? Bootstrapped() : EmptyThenBootstrapped());
            Assert.Equal(ExitCodes.Stopped, await harness.RunAsync(ingest ? IngestArgs : ["--commit"]));
            Assert.Contains("stop: " + (ingest ? "database_rows_mismatch" : "bootstrap_list_mismatch"), harness.Console.Output);
            Assert.Equal(0, harness.Console.Reads);
            Assert.Empty(harness.Trial.Writes);
        }
    }

    /// <summary>One response with the first occurrence of a text replaced.</summary>
    private static Harness Edited(string path, string from, string to, FakeTrialDatabase trial)
    {
        var captures = new SyntheticCaptures();
        var json = path == SeasonMatchesPath ? captures.MatchesJson : captures.StandingsJson;
        var at = json.IndexOf(from, StringComparison.Ordinal);
        Assert.True(at >= 0);
        return new() { Trial = trial, Captures = captures, Configure = handler => handler.Ok(path, json[..at] + to + json[(at + from.Length)..]) };
    }

    [Fact]
    public async Task EqualStatusesAndScoresPassWith150FinishedInBoth()
    {
        var harness = WithBootstrap(new SyntheticCaptures().WithFinished(150), new SyntheticCaptures().WithFinished(150));
        Assert.Equal(ExitCodes.Success, await harness.RunAsync());
        Assert.Contains("bootstrap status check: different status 0, different score 0; finished bootstrap 150, season 150", harness.Console.Output);
        Assert.Equal(ControlledIngestionRunner.PassLine, harness.Console.LastLine);
    }

    // ---- --ingest: the capture against the rows already in the database, before C2 ----

    private static Harness DatabaseMismatch(string scenario)
    {
        var captures = new SyntheticCaptures();
        var trial = new FakeTrialDatabase();
        var rows = trial.Canonical.Snapshot();
        var season = rows.Season!;
        switch (scenario)
        {
            case "other-id": captures.With(1, f => f with { Id = OtherFixtureId }); break;
            case "379": captures = Without(1); break;
            case "copied-row": captures.Fixtures.Add(captures.Fixtures[1]); break;
            case "swapped": captures.With(1, f => f with { Home = f.Away, Away = f.Home }); break;
            case "other-team":
                captures.TeamNumbers[19] = OtherTeam;
                for (var i = 0; i < captures.Fixtures.Count; i++)
                    captures.With(i, f => f with { Home = f.Home == 20 ? OtherTeam : f.Home, Away = f.Away == 20 ? OtherTeam : f.Away });
                break;
            case "dates-start": rows = rows with { Season = season with { Start = season.Start!.Value.AddDays(-1) } }; break;
            case "dates-end": rows = rows with { Season = season with { End = season.End!.Value.AddDays(1) } }; break;
            case "no-dates": rows = rows with { Season = season with { Start = null, End = null } }; break;
            case "members": rows = rows with { Season = season with { Members = 21 } }; break;
            case "competition": rows = rows with { Season = season with { CompetitionCode = "XX" } }; break;
            case "sport": rows = rows with { Season = season with { SportCode = "xx" } }; break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario));
        }
        return new() { Trial = trial.Scopes(rows), Captures = captures, Console = new FakeConsole(IngestAnswer) };
    }

    private const string SameFixtures = "database 380, capture 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams 0";
    private const string SameTeams = "database 20, capture 20 (expected 20), missing 0, extra 0, season members 20";
    private const string SameSeason = "different dates 0, different competition or sport 0";

    [Theory]
    [InlineData("other-id", "database 380, capture 380 (expected 380), missing 1, extra 1, repeated or unreadable 0, different teams 0", SameTeams, SameSeason)]
    [InlineData("379", "database 380, capture 379 (expected 380), missing 0, extra 1, repeated or unreadable 0, different teams 0", SameTeams, SameSeason)]
    [InlineData("copied-row", "database 380, capture 380 (expected 380), missing 0, extra 0, repeated or unreadable 1, different teams 0", SameTeams, SameSeason)]
    [InlineData("swapped", "database 380, capture 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams 1", SameTeams, SameSeason)]
    [InlineData("other-team", "database 380, capture 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams 38",
        "database 20, capture 20 (expected 20), missing 1, extra 1, season members 20", SameSeason)]
    [InlineData("dates-start", SameFixtures, SameTeams, "different dates 1, different competition or sport 0")]
    [InlineData("dates-end", SameFixtures, SameTeams, "different dates 1, different competition or sport 0")]
    [InlineData("no-dates", SameFixtures, SameTeams, "different dates 1, different competition or sport 0")]
    [InlineData("members", SameFixtures, "database 20, capture 20 (expected 20), missing 0, extra 0, season members 21", SameSeason)]
    [InlineData("competition", SameFixtures, SameTeams, "different dates 0, different competition or sport 1")]
    [InlineData("sport", SameFixtures, SameTeams, "different dates 0, different competition or sport 1")]
    public async Task ACaptureThatDoesNotFitTheExistingRowsStopsBeforeC2(string scenario, string fixtures, string teams, string season)
    {
        foreach (var args in new[] { IngestArgs, ["--preview"] })
        {
            var harness = DatabaseMismatch(scenario);
            Assert.Equal(ExitCodes.Stopped, await harness.RunAsync(args));
            Assert.Equal(["database rows check fixtures: " + fixtures, "database rows check teams: " + teams, "database rows check season: " + season],
                harness.Console.Output.Split(Environment.NewLine).Where(x => x.StartsWith("database rows", StringComparison.Ordinal)));
            Assert.Contains(args == IngestArgs ? Environment.NewLine + "stop: database_rows_mismatch" : "would stop: database_rows_mismatch", harness.Console.Output);
            Assert.DoesNotContain("rehearsal", harness.Console.Output);
            await AssertOnlyKnownLines(harness, "database rows check season: " + season, args);
            Assert.Equal(0, harness.Console.Reads);
            Assert.Empty(harness.Trial.Writes);
            Assert.DoesNotContain("987654321", harness.Console.Output);
            Assert.DoesNotContain("765432", harness.Console.Output);
            Assert.DoesNotContain(SyntheticCaptures.TeamNameMarker, harness.Console.Output);
        }
    }

    [Fact]
    public async Task AnIngestThatFitsTheExistingRowsPrintsTheCheckAndPublishesEvenWhenTheirStatusIsOld()
    {
        // The existing rows carry no status to compare; more finished matches than at bootstrap time is the normal case.
        var harness = new Harness
        {
            Trial = Bootstrapped(), Captures = new SyntheticCaptures().WithFinished(160), Console = new FakeConsole(IngestAnswer)
        };
        Assert.Equal(ExitCodes.Success, await harness.RunAsync(IngestArgs));
        Assert.Contains("database rows check fixtures: " + SameFixtures, harness.Console.Output);
        Assert.Contains("database rows check teams: " + SameTeams, harness.Console.Output);
        Assert.Contains("database rows check season: " + SameSeason, harness.Console.Output);
        Assert.DoesNotContain("bootstrap list check", harness.Console.Output);
        Assert.Equal(["insert-state", "execute"], harness.Trial.Writes);
    }

    [Fact]
    public async Task AFullRunDoesNotPrintTheDatabaseRowsCheck()
    {
        var harness = new Harness { Trial = EmptyThenBootstrapped() };
        Assert.Equal(ExitCodes.Success, await harness.RunAsync());
        Assert.DoesNotContain("database rows", harness.Console.Output);
    }

    // ---- Why a rehearsal was refused: coverage_not_eligible names its sub-reason ----

    private const string SeasonMatchesPath = "/v4/competitions/PL/matches?season=2026";

    private static Harness Refused(string scenario)
    {
        var captures = new SyntheticCaptures();
        SyntheticCaptures? standings = null;
        SyntheticCaptures? season = null;
        string? updated = null;
        switch (scenario)
        {
            // Fixture 0 is a finished 0-0; fixture 1 is not finished; fixture 4 is a finished 1-1.
            case "other-result": standings = new SyntheticCaptures().With(0, f => f with { HomeGoals = 9 }); break;
            case "other-goals-only": standings = new SyntheticCaptures().With(4, f => f with { HomeGoals = 3, AwayGoals = 3 }); break;
            case "standings-ahead": // the standings already count a match that the list still shows as TIMED
                captures.With(1, f => f with { KickoffUtc = SyntheticCaptures.Start.AddHours(-2) });
                standings = new SyntheticCaptures().With(1, f => f with { Status = "FINISHED", HomeGoals = 0, AwayGoals = 0 });
                break;
            case "results-ahead": standings = new SyntheticCaptures().With(0, f => f with { Status = "TIMED" }); break;
            case "updated-after-retrieval": updated = "2026-10-28T12:00:40Z"; break;
            case "finished-before-kickoff": captures.With(0, f => f with { KickoffUtc = SyntheticCaptures.Start.AddHours(1) }); break;
            case "unfinished-with-score": season = new SyntheticCaptures().With(1, f => f with { HomeGoals = 2, AwayGoals = 0 }); break;
            case "pair-twice": captures.With(1, f => f with { Home = captures.Fixtures[2].Home, Away = captures.Fixtures[2].Away }); break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario));
        }
        return new()
        {
            // The status check stops a fixture that differs between requests 3 and 5 earlier, so only --ingest can reach this one.
            Trial = scenario == "unfinished-with-score" ? Bootstrapped() : EmptyThenBootstrapped(),
            Captures = captures, Console = new FakeConsole(CommitAnswer),
            Configure = handler =>
            {
                if (standings is not null) handler.Ok("/v4/competitions/PL/standings?season=2026", standings.StandingsJson);
                if (season is not null) handler.Ok(SeasonMatchesPath, season.MatchesJson);
                if (updated is not null)
                {
                    var json = captures.MatchesJson;
                    var first = json.IndexOf("2026-10-27T00:00:00Z", StringComparison.Ordinal);
                    handler.Ok(SeasonMatchesPath, json[..first] + updated + json[(first + updated.Length)..]);
                }
            }
        };
    }

    private static string[][] RefusedModes(string scenario) => scenario == "unfinished-with-score" ? [IngestArgs] : [["--preview"], ["--commit"]];

    private const string NoDifference = "teams different 0 (played 0, won 0, drawn 0, lost 0, goals for 0, goals against 0); "
        + "standings ahead 0, results ahead 0; played total standings 190, results 190";
    // The fake clock retrieves request 5 at 30.25 s, verifies at 30.5 s and has its cutoff at 22.75 s after the start.
    // With --ingest only requests 4 and 5 are made: 7.75 s, 8.0 s and 0.25 s after the start.
    private const string IngestUpdates = "fixtures 380, updated after retrieval 0; latest update minus retrieval -129607.750 s, minus verification -129608.000 s";
    private const string OldUpdates = "fixtures 380, updated after retrieval 0; latest update minus retrieval -129630.250 s, minus verification -129630.500 s";
    private const string NormalTimes = "finished before kickoff 0, latest finished kickoff minus cutoff -4435222.750 s; unfinished past kickoff 0, unfinished with a score 0";

    public static TheoryData<string, string, string, string, string> CoverageRefusals => new()
    {
        { "other-result", "team_statistics_mismatch", "teams different 2 (played 0, won 1, drawn 2, lost 1, goals for 1, goals against 1); "
            + "standings ahead 0, results ahead 0; played total standings 190, results 190", OldUpdates, NormalTimes },
        { "other-goals-only", "team_statistics_mismatch", "teams different 2 (played 0, won 0, drawn 0, lost 0, goals for 2, goals against 2); "
            + "standings ahead 0, results ahead 0; played total standings 190, results 190", OldUpdates, NormalTimes },
        { "standings-ahead", "team_statistics_mismatch", "teams different 2 (played 2, won 0, drawn 2, lost 0, goals for 0, goals against 0); "
            + "standings ahead 2, results ahead 0; played total standings 192, results 190", OldUpdates,
            "finished before kickoff 0, latest finished kickoff minus cutoff -4435222.750 s; unfinished past kickoff 1, unfinished with a score 0" },
        { "results-ahead", "team_statistics_mismatch", "teams different 2 (played 2, won 0, drawn 2, lost 0, goals for 0, goals against 0); "
            + "standings ahead 0, results ahead 2; played total standings 188, results 190", OldUpdates, NormalTimes },
        { "updated-after-retrieval", "observation_time_invalid", NoDifference,
            "fixtures 380, updated after retrieval 1; latest update minus retrieval 9.750 s, minus verification 9.500 s", NormalTimes },
        // The validator leaves such a fixture out of the results, so the standings differ as a consequence.
        { "finished-before-kickoff", "finished_fields_conflict, team_statistics_mismatch",
            "teams different 2 (played 2, won 0, drawn 2, lost 0, goals for 0, goals against 0); "
            + "standings ahead 2, results ahead 0; played total standings 190, results 188", OldUpdates,
            "finished before kickoff 1, latest finished kickoff minus cutoff 3577.250 s; unfinished past kickoff 0, unfinished with a score 0" },
        { "unfinished-with-score", "unfinished_fields_conflict", NoDifference, IngestUpdates,
            "finished before kickoff 0, latest finished kickoff minus cutoff -4435200.250 s; unfinished past kickoff 0, unfinished with a score 1" },
        { "pair-twice", "manifest_incomplete", NoDifference, OldUpdates, NormalTimes }
    };

    [Theory]
    [MemberData(nameof(CoverageRefusals))]
    public async Task ARefusedRehearsalNamesItsSubReasonWithCountsOnly(string scenario, string reasons, string standings, string updates, string fixtures)
    {
        foreach (var mode in RefusedModes(scenario))
        {
            var harness = Refused(scenario);
            Assert.Equal(ExitCodes.Stopped, await harness.RunAsync(mode));
            Assert.Equal(["coverage reasons: " + reasons, "coverage standings against finished results: " + standings,
                "coverage provider update times: " + updates, "coverage fixture times: " + fixtures],
                harness.Console.Output.Split(Environment.NewLine).Where(x => x.StartsWith("coverage ", StringComparison.Ordinal)));
            Assert.Contains((mode[0] == "--preview" ? "would stop: " : "stop: ") + "rehearsal_coverage_not_eligible" + Environment.NewLine,
                harness.Console.Output);
            Assert.Equal(0, harness.Console.Reads);
            Assert.Empty(harness.Trial.Writes);
            Assert.DoesNotContain(SyntheticCaptures.TeamNameMarker, harness.Console.Output);
            Assert.DoesNotContain(SyntheticCaptures.FakeToken, harness.Console.Output);
        }
    }

    [Fact]
    public async Task ACoverageRefusalPrintsNoIdentifier()
    {
        // Distinctive ids everywhere, so any printed fixture or team id would be found.
        var captures = new SyntheticCaptures();
        for (var i = 0; i < captures.Fixtures.Count; i++)
            captures.With(i, f => f with { Id = OtherFixtureId + i, Home = OtherTeam + f.Home, Away = OtherTeam + f.Away });
        for (var i = 0; i < 20; i++) captures.TeamNumbers[i] += OtherTeam;
        var standings = new SyntheticCaptures().With(0, f => f with { HomeGoals = 9 }).StandingsJson;
        for (var team = 20; team >= 1; team--)
            standings = standings.Replace($"\"id\":{100 + team},", $"\"id\":{100 + OtherTeam + team},", StringComparison.Ordinal);
        var harness = new Harness
        {
            Trial = EmptyThenBootstrapped(), Captures = captures,
            Configure = handler => handler.Ok("/v4/competitions/PL/standings?season=2026", standings)
        };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync());
        Assert.Contains("coverage reasons: team_statistics_mismatch" + Environment.NewLine, harness.Console.Output);
        Assert.DoesNotContain("98765", harness.Console.Output);
        Assert.DoesNotContain("76543", harness.Console.Output);
    }

    [Fact]
    public async Task APassingRehearsalPrintsNoCoverageLines()
    {
        var harness = new Harness { Trial = EmptyThenBootstrapped() };
        Assert.Equal(ExitCodes.Success, await harness.RunAsync());
        Assert.DoesNotContain("coverage ", harness.Console.Output);
    }

    [Fact]
    public async Task DurationsArePrintedPerStatusForBothLists()
    {
        var harness = new Harness
        {
            Trial = EmptyThenBootstrapped(),
            Captures = new SyntheticCaptures().With(1, f => f with { DurationPresent = false }).With(2, f => f with { Duration = null })
                .With(3, f => f with { Status = "POSTPONED", Duration = null })
        };
        Assert.Equal(ExitCodes.Success, await harness.RunAsync());
        var lines = harness.Console.Output.Split(Environment.NewLine);
        foreach (var source in new[] { "season matches", "bootstrap matches" })
        {
            Assert.Equal([$"{source} durations FINISHED: REGULAR 95, absent 0, null 0", $"{source} durations POSTPONED: REGULAR 0, absent 0, null 1",
                $"{source} durations TIMED: REGULAR 282, absent 1, null 1"], lines.Where(x => x.StartsWith(source + " durations", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public async Task AnotherDurationValueIsCountedButNeverPrinted()
    {
        var harness = new Harness { Trial = EmptyThenBootstrapped(), Captures = new SyntheticCaptures().With(1, f => f with { Duration = "EXTRA_TIME" }) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync());
        Assert.Contains("season matches durations TIMED: REGULAR 284, absent 0, null 0, other 1", harness.Console.Output);
        Assert.Equal("would stop: duration_not_allowed", harness.Console.LastLine);
        Assert.DoesNotContain("EXTRA_TIME", harness.Console.Output);
    }

    // ---- After C1: the state row is read again ----

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public async Task AStateRowThatIsNotFreshAfterC1StopsBeforeC2(long generation, int batches)
    {
        var trial = new FakeTrialDatabase();
        trial.Scopes(ScopeSnapshot.Nothing, trial.Canonical.Snapshot(new ScopeState(Guid.NewGuid(), generation, null, null, batches)));
        var harness = new Harness { Trial = trial, Console = new FakeConsole(CommitAnswer) };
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
        var harness = new Harness { Trial = trial, Console = new FakeConsole(CommitAnswer) };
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
        var harness = new Harness { Trial = trial, Console = new FakeConsole(CommitAnswer) };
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
        var harness = new Harness { Trial = trial, Console = new FakeConsole(IngestAnswer) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync(IngestArgs));
        Assert.Contains("stop: combined_coverage_not_eligible", harness.Console.Output);
        Assert.Contains("C3 connection: close failed", harness.Console.Output);
        Assert.DoesNotContain("committed; close failed", harness.Console.Output);
    }

    // ---- Full committed flow ----

    [Fact]
    public async Task CommitRunsC1C2C3InOrderAndPublishes()
    {
        var harness = new Harness { Trial = EmptyThenBootstrapped(), Console = new FakeConsole(CommitAnswer) };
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
        var harness = new Harness { Trial = Bootstrapped(), Console = new FakeConsole(CommitAnswer) };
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
        var harness = new Harness { Trial = trial, Console = new FakeConsole(CommitAnswer) };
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
        var harness = new Harness { Trial = Bootstrapped(), Console = new FakeConsole(IngestAnswer) };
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
            Console = new FakeConsole(IngestAnswer)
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
        var harness = new Harness { Trial = trial, Console = new FakeConsole(IngestAnswer) };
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
            Console = new FakeConsole(IngestAnswer)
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
        var harness = new Harness { Trial = trial, Console = new FakeConsole(IngestAnswer) };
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
        var harness = new Harness { Trial = trial, Console = new FakeConsole(IngestAnswer) };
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
    [InlineData(true, ExitCodes.Success, "lookup recent form: equal")]
    [InlineData(false, ExitCodes.LookupConflict, "lookup recent form: NOT equal (checkpoint_missing); stop and report")]
    public async Task LookupRecentFormReadsOnlyAndReportsTheComparison(bool present, int exit, string last)
    {
        var harness = new Harness { Reader = new FakeReaderDatabase { RecentForm = present ? RecentFormCheckTests.Evidence() : null } };
        var state = Guid.NewGuid();
        Assert.Equal(exit, await harness.RunAsync("--lookup", "recent-form", "--state", state.ToString("D")));
        Assert.Equal(state, harness.Reader.RecentFormState);
        Assert.Equal(["verify", "read-recent-form"], harness.Reader.Operations);
        Assert.EndsWith(last, harness.Console.Output.TrimEnd());
        Assert.DoesNotContain(SyntheticCaptures.TeamNameMarker, harness.Console.Output);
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
        var harness = new Harness { Trial = trial, Console = new FakeConsole(IngestAnswer) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--ingest", "--commit"));
        Assert.Contains("stop: " + reason + Environment.NewLine, harness.Console.Output);
        Assert.Contains("resume with --ingest --commit", harness.Console.Output);
    }

    [Fact]
    public async Task InvalidationOnlyIsReportedAsADefectWithTheTrueState()
    {
        var trial = new FakeTrialDatabase { ExecuteOverride = new(CombinedIngestionDisposition.InvalidationOnly, Guid.Empty, "", 1) };
        trial.Scopes(trial.Canonical.Snapshot(new ScopeState(Guid.NewGuid(), 0, null, null, 0)));
        var harness = new Harness { Trial = trial, Console = new FakeConsole(IngestAnswer) };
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
        var harness = new Harness { Trial = trial, Console = new FakeConsole(CommitAnswer) };
        Assert.Equal(ExitCodes.Stopped, await harness.RunAsync("--commit"));
        Assert.Equal(["apply-bootstrap"], harness.Trial.Writes);
        Assert.Contains("stop: bootstrap_rejected", harness.Console.Output);
    }

    [Fact]
    public async Task K1SpanOverFiveMinutesStopsTheCommitBeforeAnyWrite()
    {
        var harness = new Harness { Trial = EmptyThenBootstrapped(), Console = new FakeConsole(CommitAnswer) };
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
        var published = new Harness { Trial = EmptyThenBootstrapped(), Console = new FakeConsole(CommitAnswer) };
        await Run(published, "--commit");
        Assert.All(published.Handler!.Tokens, token => Assert.Equal(SyntheticCaptures.FakeToken, token));
        await Run(new Harness { Trial = EmptyThenBootstrapped() });
        await Run(new Harness { Trial = EmptyThenBootstrapped(), Captures = new SyntheticCaptures().With(3, f => f with { Status = "IN_PLAY" }) });
        await Run(new Harness { Trial = new FakeTrialDatabase { ApplyFailure = new InvalidOperationException(SyntheticCaptures.FakePassword) }
            .Scopes(ScopeSnapshot.Nothing), Console = new FakeConsole(CommitAnswer) }, "--commit");
        await Run(new Harness { Trial = new FakeTrialDatabase { VerifyFailure = new InvalidOperationException(
            "Host=x;Password=" + SyntheticCaptures.FakePassword + ";Token=" + SyntheticCaptures.FakeToken) } });
        await Run(new Harness { Trial = EmptyThenBootstrapped(), Configure = h => h.Timeout("/v4/competitions/PL/teams") });
        // Every other stop point, with the secret inside whatever the failing part could carry.
        const string secret = "Password=" + SyntheticCaptures.FakePassword + ";" + SyntheticCaptures.FakeToken + ";" + SyntheticCaptures.TeamNameMarker;
        InitialImportResult conflict = new(false, [new("Matches", 0, 379, 0, 1)],
            [new(SportStats.Application.Football.IdentityResolution.IdentityResolutionFailureCode.RelationshipConflict, secret, secret)]);
        FakeConsole Typed(string answer) => new(answer);
        FakeTrialDatabase Ready(FakeTrialDatabase trial) => trial.Scopes(trial.Canonical.Snapshot());
        await Run(new Harness { Trial = Ready(new() { InsertFailure = new TimeoutException(secret) }), Console = Typed(IngestAnswer) }, IngestArgs);
        await Run(new Harness { Trial = Ready(new() { ExecuteFailure = new InvalidOperationException(secret) }), Console = Typed(IngestAnswer) }, IngestArgs);
        foreach (var disposition in new[] { CombinedIngestionDisposition.CommitUnknown, CombinedIngestionDisposition.CleanupUnknown, CombinedIngestionDisposition.InvalidationOnly })
            await Run(new Harness { Trial = Ready(new() { CloseFails = true, ExecuteOverride = new(disposition, Guid.Empty, "") }),
                Console = Typed(IngestAnswer) }, IngestArgs);
        await Run(new Harness { Trial = new FakeTrialDatabase { PreviewResult = conflict } }, "--commit");
        await Run(new Harness { Trial = new FakeTrialDatabase { ApplyResult = conflict }, Console = Typed(CommitAnswer) }, "--commit");
        await Run(new Harness { Trial = EmptyThenBootstrapped(), Captures = new SyntheticCaptures().With(1, f => f with { HomeGoals = 1 }) });
        await Run(new Harness { Trial = EmptyThenBootstrapped(), Console = Typed(secret) }, "--commit");
        await Run(new Harness { Trial = new FakeTrialDatabase { VerifyFailure = new OperationCanceledException(secret) } });
        await Run(new Harness(), "--lookup", "bootstrap");
        await Run(new Harness { Reader = new FakeReaderDatabase { Rows = [new(Guid.NewGuid(), secret, 1, IngestionBatchOutcome.Published)] } },
            "--lookup", "batch", "--state", Guid.NewGuid().ToString("D"), "--key", "k", "--fingerprint", new string('a', 64));
        foreach (var scenario in new[] { "bootstrap-379", "same-count-other-id", "other-team-set" })
            await Run(ListMismatch(scenario), "--commit");
        foreach (var scenario in new[] { "other-result", "updated-after-retrieval", "finished-before-kickoff", "unfinished-with-score", "pair-twice" })
            await Run(Refused(scenario), RefusedModes(scenario)[0]);
        foreach (var scenario in new[] { "149-150", "score-only" }) await Run(StatusMismatch(scenario));
        foreach (var scenario in new[] { "other-id", "other-team", "dates-end" }) await Run(DatabaseMismatch(scenario), IngestArgs);
        Assert.Equal(31, outputs.Count);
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
