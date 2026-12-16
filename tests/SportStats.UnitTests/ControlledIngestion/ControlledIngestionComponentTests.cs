using System.Net;
using SportStats.Application.Football.Ingestion;
using SportStats.ControlledIngestion;
using SportStats.Domain.Football;
using Xunit;

namespace SportStats.UnitTests.ControlledIngestion;

public sealed class ControlledIngestionOptionsTests
{
    private static readonly string Fingerprint = new('0', 64);

    [Theory]
    [InlineData("Preview")]
    [InlineData("Preview", "--preview")]
    [InlineData("Commit", "--commit")]
    [InlineData("IngestCommit", "--ingest", "--commit")]
    [InlineData("IngestCommit", "--commit", "--ingest")]
    [InlineData("LookupBootstrap", "--lookup", "bootstrap")]
    public void AcceptsExactlyTheApprovedModes(string mode, params string[] args)
    {
        Assert.True(ControlledIngestionOptions.TryParse(args, out var options));
        Assert.Equal(Enum.Parse<ControlledIngestionMode>(mode), options.Mode);
    }

    [Fact]
    public void AcceptsAValidatedLookupBatchTriple()
    {
        var state = Guid.NewGuid();
        Assert.True(ControlledIngestionOptions.TryParse(["--lookup", "batch", "--state", state.ToString("D"), "--key", "p5-trial-1",
            "--fingerprint", Fingerprint], out var options));
        Assert.Equal((ControlledIngestionMode.LookupBatch, state, "p5-trial-1", Fingerprint),
            (options.Mode, options.StateId!.Value, options.IdempotencyKey, options.Fingerprint));
    }

    [Fact]
    public void AcceptsAValidatedRecentFormLookup()
    {
        var state = Guid.NewGuid();
        Assert.True(ControlledIngestionOptions.TryParse(["--lookup", "recent-form", "--state", state.ToString("D")], out var options));
        Assert.Equal((ControlledIngestionMode.LookupRecentForm, state), (options.Mode, options.StateId!.Value));
    }

    [Theory]
    [InlineData("--lookup", "recent-form")]
    [InlineData("--lookup", "recent-form", "--state", "not-a-guid")]
    [InlineData("--lookup", "recent-form", "--state", "00000000-0000-0000-0000-000000000000")]
    [InlineData("--lookup", "recent-form", "--state", "7f4b6c1e-1d1a-4e8f-9a33-2b7a1a6c9d01", "--key", "k")]
    [InlineData("--lookup", "recent-form", "--state", "7f4b6c1e-1d1a-4e8f-9a33-2b7a1a6c9d01", "--commit")]
    [InlineData("--ingest")]
    [InlineData("--commit", "--commit")]
    [InlineData("--preview", "--commit")]
    [InlineData("--apply")]
    [InlineData("--bootstrap", "--commit")]
    [InlineData("--commit", "extra")]
    [InlineData("--lookup")]
    [InlineData("--lookup", "other")]
    [InlineData("--lookup", "bootstrap", "--commit")]
    [InlineData("--lookup", "bootstrap", "--key", "k")]
    [InlineData("--lookup", "batch")]
    [InlineData("--lookup", "batch", "--state", "not-a-guid", "--key", "k", "--fingerprint", "0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("--lookup", "batch", "--state", "00000000-0000-0000-0000-000000000000", "--key", "k", "--fingerprint", "0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("--lookup", "batch", "--state", "7f4b6c1e-1d1a-4e8f-9a33-2b7a1a6c9d01", "--key", "bad key", "--fingerprint", "0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("--lookup", "batch", "--state", "7f4b6c1e-1d1a-4e8f-9a33-2b7a1a6c9d01", "--key", "k", "--fingerprint", "ABCDEF0000000000000000000000000000000000000000000000000000000000")]
    [InlineData("--lookup", "batch", "--state", "7f4b6c1e-1d1a-4e8f-9a33-2b7a1a6c9d01", "--key", "k", "--fingerprint", "00")]
    [InlineData("--commit", "--state", "7f4b6c1e-1d1a-4e8f-9a33-2b7a1a6c9d01")]
    // The printed handles with --state and --key swapped.
    [InlineData("--lookup", "batch", "--state", "p5-trial-20261214T120000-abcdef12", "--key", "7f4b6c1e-1d1a-4e8f-9a33-2b7a1a6c9d01", "--fingerprint", "0000000000000000000000000000000000000000000000000000000000000000")]
    public void RefusesEverythingElse(params string[] args) => Assert.False(ControlledIngestionOptions.TryParse(args, out _));

    [Fact]
    public void IdempotencyKeysAreBoundedAndDistinct()
    {
        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        var first = ControlledIngestionOptions.NewIdempotencyKey(now, Guid.NewGuid());
        Assert.StartsWith("p5-trial-20261214T120000-", first);
        Assert.True(ControlledIngestionOptions.ValidKey(first));
        Assert.NotEqual(first, ControlledIngestionOptions.NewIdempotencyKey(now, Guid.NewGuid()));
    }
}

public sealed class TargetConfigurationTests
{
    private const string Password = SyntheticCaptures.FakePassword;
    private static string Connection(string database, string user, string extra = "Pooling=false;Enlist=false") =>
        $"Host=127.0.0.1;Port=55432;Database={database};Username={user};Password={Password};{extra}";

    [Theory]
    [InlineData("Ingest", "sportstats_ingest")]
    [InlineData("TrialReader", "sportstats_trial_reader")]
    public void AcceptsOnlyTheTrialDatabaseWithTheExpectedRole(string roleName, string user)
    {
        var role = Enum.Parse<TargetRole>(roleName);
        var settings = new Npgsql.NpgsqlConnectionStringBuilder(TargetConfiguration.Validate(Connection("sportstats_ingest_trial", user,
            "Pooling=false;Enlist=false;Client Encoding=LATIN1;Encoding=iso-8859-1;Timezone=Asia/Tokyo"), role));
        Assert.Equal(("UTF8", "UTF8", "UTC"), (settings.ClientEncoding, settings.Encoding, settings.Timezone));
        Assert.False(settings.Pooling);
        Assert.False(settings.IncludeErrorDetail);
        Assert.False(settings.LogParameters);
        Assert.False(settings.PersistSecurityInfo);
    }

    public static TheoryData<string?, string> Refused => new()
    {
        { Connection("sportstats_test", "sportstats_app"), "Ingest" },
        { Connection("sportstats_test", "sportstats_ingest"), "Ingest" },
        { Connection("sportstats_commit_probe", "sportstats_ingest"), "Ingest" },
        { Connection("sportstats_dev", "sportstats_ingest"), "Ingest" },
        { Connection("sportstats_ingest_trial", "sportstats_app"), "Ingest" },
        { Connection("sportstats_ingest_trial", "postgres"), "Ingest" },
        { Connection("sportstats_ingest_trial", "sportstats_trial_reader"), "Ingest" },
        { Connection("sportstats_ingest_trial", "sportstats_ingest"), "TrialReader" },
        { Connection("sportstats_ingest_trial", "sportstats_ingest", "Enlist=false"), "Ingest" },
        { Connection("sportstats_ingest_trial", "sportstats_ingest", "Pooling=true;Enlist=false"), "Ingest" },
        { Connection("sportstats_ingest_trial", "sportstats_ingest", "Pooling=false;Enlist=true"), "Ingest" },
        { Connection("sportstats_ingest_trial", "sportstats_ingest", "Pooling=false;Enlist=false;Options=-c role=x"), "Ingest" },
        { Connection("sportstats_ingest_trial", "sportstats_ingest", "Pooling=false;Enlist=false;Search Path=public"), "Ingest" },
        { "Host=a,b;Database=sportstats_ingest_trial;Username=sportstats_ingest;Pooling=false;Enlist=false", "Ingest" },
        { "Database=sportstats_ingest_trial;Username=sportstats_ingest;Pooling=false;Enlist=false", "Ingest" },
        { "not a connection string;;==" + Password, "Ingest" },
        { "", "Ingest" },
        { null, "Ingest" }
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void RefusesEveryOtherTargetWithoutEchoingIt(string? value, string roleName)
    {
        var role = Enum.Parse<TargetRole>(roleName);
        var error = Assert.Throws<TargetRefusedException>(() => TargetConfiguration.Validate(value, role));
        Assert.Equal(TargetConfiguration.ConfigurationRefused, error.Message);
        Assert.DoesNotContain(Password, error.ToString());
        Assert.Null(error.InnerException);
    }

    [Theory]
    [InlineData("database")]
    [InlineData("current")]
    [InlineData("session")]
    [InlineData("superuser")]
    [InlineData("createdb")]
    [InlineData("createrole")]
    [InlineData("bypassrls")]
    [InlineData("replication")]
    [InlineData("member")]
    [InlineData("marker")]
    [InlineData("no-marker")]
    [InlineData("role-setting")]
    public void ServerIdentityRefusesAnyDeviation(string deviation)
    {
        void Verify(TargetRole role, string user) => TargetConfiguration.VerifyServerIdentity(role,
            deviation == "database" ? "sportstats_commit_probe" : "sportstats_ingest_trial",
            deviation == "current" ? "sportstats_app" : user, deviation == "session" ? "postgres" : user,
            deviation == "superuser", deviation == "createdb", deviation == "createrole", deviation == "bypassrls",
            deviation == "replication", deviation == "member",
            deviation == "marker" ? "sportstats-p5-disposable:sportstats_commit_probe" : deviation == "no-marker" ? null : TargetConfiguration.Marker,
            deviation == "role-setting" ? "sportstats_ingest" : "none");
        Assert.Throws<TargetRefusedException>(() => Verify(TargetRole.Ingest, "sportstats_ingest"));
        Assert.Throws<TargetRefusedException>(() => Verify(TargetRole.TrialReader, "sportstats_trial_reader"));
    }

    [Fact]
    public void ServerIdentityAcceptsTheExactTrialIdentity()
    {
        TargetConfiguration.VerifyServerIdentity(TargetRole.Ingest, "sportstats_ingest_trial", "sportstats_ingest", "sportstats_ingest",
            false, false, false, false, false, false, TargetConfiguration.Marker, "none");
        Assert.Throws<TargetRefusedException>(() => TargetConfiguration.VerifyServerIdentity(TargetRole.TrialReader, "sportstats_ingest_trial",
            "sportstats_ingest", "sportstats_ingest", false, false, false, false, false, false, TargetConfiguration.Marker, "none"));
    }
}

public sealed class CapturePreflightTests
{
    [Fact]
    public void CountsStatusesDatesDurationsAndTeamsWithoutValues()
    {
        var captures = new SyntheticCaptures()
            .With(1, f => f with { Status = "SCHEDULED", Duration = null })
            .With(2, f => f with { Status = "SCHEDULED", DurationPresent = false })
            .With(3, f => f with { Status = "POSTPONED" });
        var report = CapturePreflight.Inspect("season matches", captures.MatchesJson);
        Assert.True(report.Accepted);
        Assert.Equal((380, 20, 95), (report.Fixtures, report.Teams, report.Finished));
        Assert.Equal(new StatusCount("SCHEDULED", 2, 2, 0), report.Statuses.Single(x => x.Status == "SCHEDULED"));
        Assert.Equal(new StatusCount("POSTPONED", 1, 1, 0), report.Statuses.Single(x => x.Status == "POSTPONED"));
        Assert.Equal([new("FINISHED", 95, 0, 0, 0), new("POSTPONED", 1, 0, 0, 0), new("SCHEDULED", 0, 1, 1, 0), new("TIMED", 282, 0, 0, 0)],
            report.Durations);
    }

    [Theory]
    [InlineData("IN_PLAY", "status_in_play")]
    [InlineData("PAUSED", "status_paused")]
    [InlineData("SUSPENDED", "status_suspended")]
    [InlineData("CANCELLED", "status_cancelled")]
    [InlineData("AWARDED", "status_awarded")]
    [InlineData("LIVE", "status_other")]
    [InlineData("timed", "status_other")]
    public void RefusesEveryBlockingOrUnknownStatus(string status, string reason)
    {
        var report = CapturePreflight.Inspect("x", new SyntheticCaptures().With(10, f => f with { Status = status }).MatchesJson);
        Assert.Equal([reason], report.Refusals);
        Assert.DoesNotContain(report.Statuses, x => x.Status == "LIVE" || x.Status == "timed");
    }

    [Fact]
    public void RefusesAMissingUtcDateAndCountsIt()
    {
        var report = CapturePreflight.Inspect("x", new SyntheticCaptures()
            .With(5, f => f with { Status = "SCHEDULED", KickoffUtc = null }).MatchesJson);
        Assert.Equal(["utc_date_missing"], report.Refusals);
        Assert.Equal(new StatusCount("SCHEDULED", 1, 0, 1), report.Statuses.Single(x => x.Status == "SCHEDULED"));
    }

    [Theory]
    [InlineData("FINISHED", "REGULAR", true)]
    [InlineData("FINISHED", "<absent>", false)]
    [InlineData("FINISHED", "<null>", false)]
    [InlineData("FINISHED", "EXTRA_TIME", false)]
    [InlineData("FINISHED", "PENALTY_SHOOTOUT", false)]
    [InlineData("TIMED", "REGULAR", true)]
    [InlineData("TIMED", "<absent>", true)]
    [InlineData("TIMED", "<null>", true)]
    [InlineData("TIMED", "EXTRA_TIME", false)]
    [InlineData("SCHEDULED", "REGULAR", true)]
    [InlineData("SCHEDULED", "<absent>", true)]
    [InlineData("SCHEDULED", "<null>", true)]
    [InlineData("SCHEDULED", "regular", false)]
    [InlineData("POSTPONED", "REGULAR", true)]
    [InlineData("POSTPONED", "<absent>", true)]
    [InlineData("POSTPONED", "<null>", true)]
    [InlineData("POSTPONED", "PENALTY_SHOOTOUT", false)]
    public void DurationFollowsTheStatus(string status, string duration, bool accepted)
    {
        // Index 0 is FINISHED and index 1 is TIMED in the synthetic season.
        var report = CapturePreflight.Inspect("x", new SyntheticCaptures().With(status == "FINISHED" ? 0 : 1, f => f with
        {
            Status = status, DurationPresent = duration != "<absent>", Duration = duration == "<null>" ? null : duration
        }).MatchesJson);
        Assert.Equal(accepted ? Array.Empty<string>() : ["duration_not_allowed"], report.Refusals);
        // A value other than REGULAR is counted, never kept.
        Assert.Equal(duration is "EXTRA_TIME" or "PENALTY_SHOOTOUT" or "regular" ? 1 : 0, report.Durations.Sum(x => x.Other));
        Assert.Equal(380, report.Durations.Sum(x => x.Regular + x.Absent + x.Null + x.Other));
    }

    [Fact]
    public void RefusesAMalformedPayload() =>
        Assert.Equal(["matches_payload_malformed"], CapturePreflight.Inspect("x", "{\"matches\":3}").Refusals);
}

public sealed class ProviderCaptureTests
{
    private static (ProviderCapture Capture, FakeFootballDataHandler Handler, FakeClock Clock) Create(Action<FakeFootballDataHandler>? configure = null)
    {
        var handler = new FakeFootballDataHandler(new SyntheticCaptures());
        configure?.Invoke(handler);
        var client = handler.Client();
        var clock = new FakeClock(SyntheticCaptures.Start);
        return (new ProviderCapture(client, client, client, clock, clock.Delay), handler, clock);
    }

    [Fact]
    public async Task MakesTheFiveRequestsInOrderSpacedAtLeastSevenSeconds()
    {
        var (capture, handler, clock) = Create();
        var result = await capture.CaptureAsync(true, CancellationToken.None);
        Assert.True(result.Complete);
        Assert.Equal(["/v4/competitions/PL", "/v4/competitions/PL/teams", "/v4/competitions/PL/matches",
            "/v4/competitions/PL/standings?season=2026", "/v4/competitions/PL/matches?season=2026"], handler.Calls);
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromSeconds(7), 4), clock.Delays);
        Assert.All(result.Responses, r => Assert.Equal(200, r.StatusCode));
    }

    [Fact]
    public async Task IngestModeMakesOnlyTheTwoIngestRequests()
    {
        var (capture, handler, _) = Create();
        Assert.True((await capture.CaptureAsync(false, CancellationToken.None)).Complete);
        Assert.Equal(["/v4/competitions/PL/standings?season=2026", "/v4/competitions/PL/matches?season=2026"], handler.Calls);
    }

    public static TheoryData<int, string> Failures => new()
    {
        { 401, "unauthorized" }, { 403, "forbidden" }, { 404, "not_found" }, { 500, "provider_failure" },
        { 503, "provider_failure" }, { 302, "unexpected_status" }, { 203, "unexpected_response" }
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task AnyNon200StopsAtThatRequestWithoutRetry(int status, string reason)
    {
        var (capture, handler, _) = Create(h => h.Respond("/v4/competitions/PL/matches", () => new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent("{\"x\":1}")
        }));
        var result = await capture.CaptureAsync(true, CancellationToken.None);
        Assert.Equal(CaptureRequest.Matches, result.Failure!.Request);
        Assert.Equal(reason, result.Failure.Reason);
        Assert.Equal(3, handler.Calls.Count);
        Assert.Single(handler.Calls, "/v4/competitions/PL/matches");
    }

    [Fact]
    public async Task RateLimitReportsRetryAfterDeltaAndStops()
    {
        var (capture, handler, _) = Create(h => h.Respond("/v4/competitions/PL", () => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            { Headers = { RetryAfter = new(TimeSpan.FromSeconds(61)) } }));
        var result = await capture.CaptureAsync(true, CancellationToken.None);
        Assert.Equal(("rate_limited", 429, TimeSpan.FromSeconds(61)), (result.Failure!.Reason, result.Failure.StatusCode, result.Failure.RetryAfter!.Value));
        Assert.Single(handler.Calls);
        Assert.Empty(result.Responses);
    }

    [Fact]
    public async Task RateLimitReportsRetryAfterDateAndStops()
    {
        var at = new DateTimeOffset(2026, 10, 28, 13, 0, 0, TimeSpan.Zero);
        var (capture, handler, _) = Create(h => h.Respond("/v4/competitions/PL/standings?season=2026",
            () => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(at) } }));
        var result = await capture.CaptureAsync(true, CancellationToken.None);
        Assert.Equal(at, result.Failure!.RetryAfterUtc);
        Assert.Equal(4, handler.Calls.Count);
    }

    [Fact]
    public async Task TimeoutStopsWithoutRetry()
    {
        var (capture, handler, _) = Create(h => h.Timeout("/v4/competitions/PL/teams"));
        var result = await capture.CaptureAsync(true, CancellationToken.None);
        Assert.Equal("timeout", result.Failure!.Reason);
        Assert.Equal(2, handler.Calls.Count);
    }

    [Fact]
    public async Task InvalidBodyStopsWithoutRetry()
    {
        var (capture, handler, _) = Create(h => h.Ok("/v4/competitions/PL/teams", "not json"));
        Assert.Equal("invalid_response", (await capture.CaptureAsync(true, CancellationToken.None)).Failure!.Reason);
        Assert.Equal(2, handler.Calls.Count);
    }

    private static CapturedResponse Response(DateTime start, DateTime end) => new(CaptureRequest.Standings, "{}", start, end, null, 200, 2);

    [Fact]
    public void K1SpanOfExactlyFiveMinutesIsAccepted()
    {
        var start = SyntheticCaptures.Start;
        var set = new CaptureSet([Response(start, start.AddSeconds(1)), Response(start.AddMinutes(4), start.AddMinutes(5))], null);
        Assert.Equal(TimeSpan.FromMinutes(5), set.Span);
        Assert.True(set.SpanWithinLimit);
    }

    [Fact]
    public void K1SpanOfFiveMinutesPlusOneTickIsRefused()
    {
        var start = SyntheticCaptures.Start;
        var set = new CaptureSet([Response(start, start.AddSeconds(1)), Response(start.AddMinutes(4), start.AddMinutes(5).AddTicks(1))], null);
        Assert.False(set.SpanWithinLimit);
    }
}

public sealed class BatchLookupAndEvidenceTests
{
    private static readonly string Fingerprint = new('c', 64);

    [Fact]
    public void ClassifiesCommittedNotCommittedAndConflict()
    {
        var row = new BatchRecord(Guid.NewGuid(), Fingerprint, 1, IngestionBatchOutcome.Published);
        Assert.Equal(LookupOutcome.Committed, BatchLookup.Classify([row], Fingerprint));
        Assert.Equal(LookupOutcome.NotCommitted, BatchLookup.Classify([], Fingerprint));
        Assert.Equal(LookupOutcome.Conflict, BatchLookup.Classify([row with { RequestFingerprint = new string('d', 64) }], Fingerprint));
        Assert.Equal(LookupOutcome.Conflict, BatchLookup.Classify([row with { RequestFingerprint = null }], Fingerprint));
        Assert.Equal(LookupOutcome.Conflict, BatchLookup.Classify([row, row], Fingerprint));
    }

    private static (CapturedResponse Standings, CapturedResponse Matches) Captures(SyntheticCaptures captures)
    {
        var start = SyntheticCaptures.Start;
        return (new(CaptureRequest.Standings, captures.StandingsJson, start, start.AddSeconds(1), null, 200, 1),
            new(CaptureRequest.SeasonMatches, captures.MatchesJson, start.AddSeconds(8), start.AddSeconds(9), null, 200, 1));
    }

    [Fact]
    public async Task RehearsalPublishesAndTheExpectedFingerprintEqualsTheStagedOne()
    {
        var (standings, matches) = Captures(new SyntheticCaptures());
        var result = await RehearsalSession.RunAsync(standings, matches, SyntheticCaptures.Start.AddSeconds(10), CancellationToken.None);
        Assert.Equal(CombinedIngestionDisposition.Published, result.Disposition);
        Assert.True(result.ReachedCommit);
        Assert.Equal(result.ExpectedFingerprint, result.StagedFingerprint);
    }

    [Fact]
    public async Task RehearsalAcceptsScheduledAndPostponedWithNullScores()
    {
        var captures = new SyntheticCaptures()
            .With(1, f => f with { Status = "SCHEDULED", DurationPresent = false })
            .With(2, f => f with { Status = "POSTPONED", Duration = null });
        var (standings, matches) = Captures(captures);
        var result = await RehearsalSession.RunAsync(standings, matches, SyntheticCaptures.Start.AddSeconds(10), CancellationToken.None);
        Assert.Equal(CombinedIngestionDisposition.Published, result.Disposition);
    }

    [Fact]
    public async Task RehearsalRejectsStandingsThatDoNotReconcile()
    {
        var (_, matches) = Captures(new SyntheticCaptures());
        var (standings, _) = Captures(new SyntheticCaptures().With(0, f => f with { HomeGoals = 9 }));
        var result = await RehearsalSession.RunAsync(standings, matches, SyntheticCaptures.Start.AddSeconds(10), CancellationToken.None);
        Assert.Equal((CombinedIngestionDisposition.Rejected, "coverage_not_eligible", false), (result.Disposition, result.Reason, result.ReachedCommit));
    }

    [Fact]
    public async Task RehearsalRejectsAnIncompleteFixtureList()
    {
        var captures = new SyntheticCaptures();
        captures.Fixtures.RemoveAt(379);
        var (standings, matches) = Captures(captures);
        var result = await RehearsalSession.RunAsync(standings, matches, SyntheticCaptures.Start.AddSeconds(10), CancellationToken.None);
        Assert.Equal((CombinedIngestionDisposition.Rejected, "canonical_mappings_incomplete_or_conflicting", false),
            (result.Disposition, result.Reason, result.ReachedCommit));
    }

    [Fact]
    public async Task RehearsalRejectsStaleVerification()
    {
        var (standings, matches) = Captures(new SyntheticCaptures());
        // Verified before the captures completed: never valid.
        var result = await RehearsalSession.RunAsync(standings, matches, SyntheticCaptures.Start, CancellationToken.None);
        Assert.Equal((CombinedIngestionDisposition.Rejected, "malformed_or_unbound_source", false),
            (result.Disposition, result.Reason, result.ReachedCommit));
    }

    [Fact]
    public void EvidenceBuilderRefusesAFixtureWhoseTeamsDisagreeWithTheCanonicalMatch()
    {
        var canonical = new SyntheticCaptures.Canonical();
        var snapshot = canonical.Snapshot();
        var first = snapshot.Matches.First();
        var swapped = snapshot.Matches.ToDictionary(x => x.Key, x => x.Key == first.Key
            ? x.Value with { HomeTeamId = x.Value.AwayTeamId, AwayTeamId = x.Value.HomeTeamId } : x.Value, StringComparer.Ordinal);
        var (standings, matches) = Captures(new SyntheticCaptures());
        var error = Assert.Throws<EvidenceRejectedException>(() => EvidenceBuilder.Build(new(Guid.NewGuid(), 0, canonical.CompetitionEntity.Id,
            canonical.SeasonEntity.Id, snapshot.Teams, swapped), standings, matches, Guid.NewGuid(), "k", SyntheticCaptures.Start.AddMinutes(1),
            SyntheticCaptures.Start.AddMinutes(1)));
        Assert.Equal("fixture_identity_conflict", error.Code);
    }
}
