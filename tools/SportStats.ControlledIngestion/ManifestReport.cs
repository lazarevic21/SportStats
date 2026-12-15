using System.Globalization;
using SportStats.Application.Football.InitialImport;

namespace SportStats.ControlledIngestion;

/// <summary>Operator console seam. The real one refuses redirected input before reading anything.</summary>
internal interface IOperatorConsole
{
    TextWriter Out { get; }
    bool IsInputRedirected { get; }
    /// <summary>Drops keys typed or pasted before the prompt, so they cannot confirm a preview nobody has seen.</summary>
    void DiscardPendingInput();
    Task<string?> ReadLineAsync(CancellationToken token);
}

internal sealed class SystemConsole(Func<string?>? readLine = null) : IOperatorConsole
{
    public TextWriter Out => Console.Out;
    public bool IsInputRedirected => Console.IsInputRedirected;
    public void DiscardPendingInput() { while (Console.KeyAvailable) Console.ReadKey(intercept: true); }
    // Console.In.ReadLineAsync completes synchronously on a real console, so the prompt timeout could never fire.
    // The read runs on its own background thread instead; on timeout the process exits without waiting for it.
    public Task<string?> ReadLineAsync(CancellationToken token) => Task.Factory.StartNew(readLine ?? Console.In.ReadLine,
        CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}

/// <summary>Sanitized output only: fixed labels, counts, durations, sizes, status codes, ids and digests.
/// Never a team name, a provider value, a token, a password or a connection string.</summary>
internal sealed class ManifestReport(TextWriter output)
{
    private static string Ms(TimeSpan value) => ((long)value.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + " ms";
    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Seconds(TimeSpan value) => value.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture) + " s";

    internal void Line(string text) => output.WriteLine(text);

    internal void Scope(ScopeSnapshot scope)
    {
        Line($"scope: competition mappings {N(scope.CompetitionMappings)}, season mappings {N(scope.SeasonMappings)}, "
            + $"team mappings {N(scope.TeamMappings)} (in season {N(scope.Teams.Count)}), match mappings {N(scope.MatchMappings)} "
            + $"(in season {N(scope.Matches.Count)}), state rows {N(scope.States.Count)}");
        foreach (var state in scope.States)
            Line($"state row: generation {N(state.Generation)}, checkpoint {(state.CurrentCheckpointId is null ? "none" : "set")}, "
                + $"baseline {(state.ManifestBaselineId is null ? "none" : "set")}, batches {N(state.Batches)}");
    }

    internal void Captures(CaptureSet captures)
    {
        foreach (var response in captures.Responses)
            Line($"request {Name(response.Request)}: status {N(response.StatusCode)}, {N(response.Bytes)} bytes, {Ms(response.Duration)}");
        if (captures.Failure is { } failure)
        {
            var retry = failure.RetryAfter is TimeSpan delta ? $", Retry-After {Seconds(delta)}"
                : failure.RetryAfterUtc is DateTimeOffset at ? ", Retry-After " + at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) : "";
            Line($"request {Name(failure.Request)}: failed ({failure.Reason}{(failure.StatusCode is int code ? ", status " + N(code) : "")}{retry}); "
                + "no retry, no further request");
        }
        Line($"capture span: {Seconds(captures.Span)} (limit {Seconds(CaptureSet.MaximumSpan)})");
    }

    internal void CaptureAge(TimeSpan age, TimeSpan limit) =>
        Line($"capture age before C3: {Seconds(age)} (limit before the first write {Seconds(limit)})");

    internal void Preflight(PreflightReport report)
    {
        Line($"{report.Source}: fixtures {N(report.Fixtures)}, teams {N(report.Teams)}, finished {N(report.Finished)}");
        foreach (var status in report.Statuses)
            Line($"{report.Source} status {status.Status}: {N(status.Total)} (with utcDate {N(status.WithUtcDate)}, without {N(status.WithoutUtcDate)})");
        foreach (var duration in report.Durations)
            Line($"{report.Source} durations {duration.Status}: REGULAR {N(duration.Regular)}, absent {N(duration.Absent)}, "
                + $"null {N(duration.Null)}{(duration.Other == 0 ? "" : ", other " + N(duration.Other))}");
    }

    internal void BootstrapList(BootstrapListReport lists)
    {
        Line($"bootstrap list check fixtures: {Compared(lists.Fixtures, BootstrapListCheck.ExpectedFixtures)}, "
            + $"repeated or unreadable {N(lists.Repeated)}, different teams or season {N(lists.DetailsDifferent)}");
        Line($"bootstrap list check teams in fixtures: {Compared(lists.FixtureTeams, BootstrapListCheck.ExpectedTeams)}");
        Line($"bootstrap list check team list: {Compared(lists.TeamList, BootstrapListCheck.ExpectedTeams)}");
        Line($"bootstrap list check season and competition: different standings season {N(lists.StandingsSeasonDifferent)}, "
            + $"different competition {N(lists.CompetitionDifferent)}");
        Line($"bootstrap status check: different status {N(lists.StatusDifferent)}, different score {N(lists.ScoreDifferent)}; "
            + $"finished bootstrap {N(lists.BootstrapFinished)}, season {N(lists.SeasonFinished)}");
    }

    internal void DatabaseRows(DatabaseRowsReport rows)
    {
        Line($"database rows check fixtures: {Compared(rows.Fixtures, BootstrapListCheck.ExpectedFixtures, "database", "capture")}, "
            + $"repeated or unreadable {N(rows.Repeated)}, different teams {N(rows.TeamsDifferent)}");
        Line($"database rows check teams: {Compared(rows.Teams, BootstrapListCheck.ExpectedTeams, "database", "capture")}, "
            + $"season members {N(rows.SeasonMembers)}");
        Line($"database rows check season: different dates {N(rows.SeasonDatesDifferent)}, "
            + $"different competition or sport {N(rows.ProfileDifferent)}");
    }

    private static string Compared(ListDifference x, int expected, string left = "bootstrap", string right = "season") =>
        $"{left} {N(x.Compared)}, {right} {N(x.Season)} (expected {N(expected)}), missing {N(x.Missing)}, extra {N(x.Extra)}";

    internal void Bootstrap(string label, InitialImportResult result)
    {
        foreach (var count in result.Counts)
            Line($"{label} {count.Entity}: created {N(count.Created)}, existing {N(count.Existing)}, rejected {N(count.Rejected)}, "
                + $"conflicted {N(count.Conflicted)}");
        foreach (var code in result.Conflicts.GroupBy(x => x.Code).OrderBy(x => x.Key))
            Line($"{label} conflict {code.Key}: {N(code.Count())}");
    }

    internal void Rehearsal(RehearsalResult result)
    {
        Line($"rehearsal (in memory, no database): {result.Disposition}{(result.Reason is null ? "" : " (" + result.Reason + ")")}, "
            + $"reached commit {(result.ReachedCommit ? "yes" : "no")}");
        if (result.Coverage is not { } coverage) return;
        Line("coverage reasons: " + string.Join(", ", coverage.Reasons));
        var s = coverage.Standings;
        Line($"coverage standings against finished results: teams different {N(s.Teams)} (played {N(s.Played)}, won {N(s.Won)}, "
            + $"drawn {N(s.Drawn)}, lost {N(s.Lost)}, goals for {N(s.GoalsFor)}, goals against {N(s.GoalsAgainst)}); "
            + $"standings ahead {N(s.StandingsAhead)}, results ahead {N(s.ResultsAhead)}; "
            + $"played total standings {N(s.StandingsPlayed)}, results {N(s.ResultsPlayed)}");
        var u = coverage.Updates;
        Line($"coverage provider update times: fixtures {N(u.Fixtures)}, updated after retrieval {N(u.AfterRetrieval)}; "
            + $"latest update minus retrieval {Optional(u.LatestMinusRetrieval)}, minus verification {Optional(u.LatestMinusVerification)}");
        var f = coverage.Fixtures;
        Line($"coverage fixture times: finished before kickoff {N(f.FinishedBeforeKickoff)}, latest finished kickoff minus cutoff "
            + $"{Optional(f.LatestFinishedKickoffMinusCutoff)}; unfinished past kickoff {N(f.UnfinishedPastKickoff)}, "
            + $"unfinished with a score {N(f.UnfinishedWithScore)}");
    }

    private static string Optional(TimeSpan? value) => value is { } time ? Seconds(time) : "none";

    internal static string Name(CaptureRequest request) => request switch
    {
        CaptureRequest.Competition => "1 /v4/competitions/PL",
        CaptureRequest.Teams => "2 /v4/competitions/PL/teams",
        CaptureRequest.Matches => "3 /v4/competitions/PL/matches",
        CaptureRequest.Standings => "4 /v4/competitions/PL/standings?season=2026",
        _ => "5 /v4/competitions/PL/matches?season=2026"
    };
}
