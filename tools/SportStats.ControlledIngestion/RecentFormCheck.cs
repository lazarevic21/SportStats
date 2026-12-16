using System.Globalization;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Infrastructure.Persistence.Standings;

namespace SportStats.ControlledIngestion;

internal sealed record RecentFormCheckpoint(Guid Id, Guid SnapshotId, Guid CompetitionId, Guid SeasonId, DateTime CutoffUtc,
    DateTime VerifiedAtUtc, DateTime ExpiresAtUtc);

internal sealed record RecentFormVersion(Guid MatchId, string ProviderMatchId, Guid HomeTeamId, Guid AwayTeamId, DateTime? KickoffUtc,
    FootballMatchStatus? Status, int? HomeGoals, int? AwayGoals, string? Duration);

/// <summary>Everything one read-only transaction returned: the reader's answer and the calculator's input.</summary>
internal sealed record RecentFormEvidence(RecentFormCheckpoint Checkpoint, IReadOnlyList<Guid> Teams,
    IReadOnlyList<RecentFormVersion> Versions, DateTime EvaluatedAtUtc, RecentFormReadResult Read);

internal sealed record RecentFormCheckResult(bool Equal, string Reason, IReadOnlyList<string> Lines);

/// <summary>P5-7 check 6 (E1): the internal reader must return exactly what the offline calculator computes on the versions the
/// checkpoint selects. Pure; prints counts and times only, no ids.</summary>
internal static class RecentFormCheck
{
    internal static readonly RecentFormReadPolicy Policy = new(EvidenceBuilder.PolicyVersion, EvidenceBuilder.CutoffMeaning);

    /// <summary>Fixed inside the window, so a repeat after a reconnect, or after the window has passed, evaluates the same moment.</summary>
    internal static DateTime EvaluatedAt(RecentFormCheckpoint checkpoint) => checkpoint.VerifiedAtUtc + TimeSpan.FromHours(1);

    internal static RecentFormCheckResult Compare(RecentFormEvidence? evidence)
    {
        if (evidence is null) return new(false, "checkpoint_missing", []);
        var (checkpoint, teams, versions, at, read) = evidence;
        var lines = new List<string>
        {
            $"checkpoint: found, window {Time(checkpoint.VerifiedAtUtc)} to {Time(checkpoint.ExpiresAtUtc)}",
            $"policy: {Policy.PolicyVersion}, {Policy.CutoffMeaning}; evaluated at {Time(at)}",
            $"versions: {versions.Count}, finished {versions.Count(x => x.Status == FootballMatchStatus.Finished)}; teams {teams.Count}"
        };
        RecentFormCheckResult Fail(string reason) => new(false, reason, lines);
        if (at < checkpoint.VerifiedAtUtc || at >= checkpoint.ExpiresAtUtc) return Fail("evaluation_outside_window");
        if (teams.Count != RecentFormCalculator.MaximumTeams || versions.Count != RecentFormCalculator.MaximumMatches)
            return Fail("unexpected_counts");

        var scope = new RecentFormScope(checkpoint.CompetitionId, checkpoint.SeasonId);
        // The flag only says that these rows are the checkpoint's versions; it never opens the public gate.
        var calculated = RecentFormCalculator.Calculate(scope, teams, versions.Select(x => new RecentFormMatchCandidate(x.MatchId,
            x.ProviderMatchId, scope, x.HomeTeamId, x.AwayTeamId, x.KickoffUtc, Status(x.Status), x.HomeGoals, x.AwayGoals,
            x.Duration, x.Status == FootballMatchStatus.Finished)), checkpoint.CutoffUtc);
        lines.Add($"calculator: {(calculated.Succeeded ? "succeeded" : "failed, " + calculated.Reason)}; "
            + $"teams {calculated.ResultsByTeam.Count}, results {calculated.ResultsByTeam.Sum(x => x.Value.Count)}");
        lines.Add($"reader: coverage verified {(read.CoverageVerified ? "yes" : "no")}; "
            + $"teams {read.ResultsByTeam.Count}, results {read.ResultsByTeam.Sum(x => x.Value.Count)}");
        if (!calculated.Succeeded) return Fail("calculator_failed");
        if (!read.CoverageVerified) return Fail("reader_unverified");
        if (read.CheckpointId != checkpoint.Id || read.SnapshotId != checkpoint.SnapshotId) return Fail("reader_used_another_checkpoint");
        // Record equality covers match, provider id, kickoff, teams, goals and result; SequenceEqual covers the order.
        var different = calculated.ResultsByTeam.Keys.Union(read.ResultsByTeam.Keys).Count(team =>
            !calculated.ResultsByTeam.TryGetValue(team, out var expected) || !read.ResultsByTeam.TryGetValue(team, out var actual)
            || !expected.SequenceEqual(actual));
        lines.Add($"comparison: teams {calculated.ResultsByTeam.Count}, different {different}");
        return different == 0 ? new(true, "equal", lines) : Fail("results_differ");
    }

    /// <summary>The provider word for a stored status. Scheduled holds both SCHEDULED and TIMED; the calculator skips both.</summary>
    private static string? Status(FootballMatchStatus? status) => status switch
    {
        FootballMatchStatus.Scheduled => "SCHEDULED",
        FootballMatchStatus.Finished => "FINISHED",
        FootballMatchStatus.Postponed => "POSTPONED",
        FootballMatchStatus.Cancelled => "CANCELLED",
        FootballMatchStatus.Suspended => "SUSPENDED",
        // The calculator refuses the whole input for these; a trial batch can never hold them (I1).
        _ => null
    };

    private static string Time(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
