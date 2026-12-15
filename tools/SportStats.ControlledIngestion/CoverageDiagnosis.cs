using SportStats.Application.Football.Coverage;

namespace SportStats.ControlledIngestion;

/// <summary>Teams whose standings row differs from the totals of the finished fixtures, per field, and which side has more
/// games. Never a team.</summary>
internal sealed record StandingsDifference(int Teams, int Played, int Won, int Drawn, int Lost, int GoalsFor, int GoalsAgainst,
    int StandingsAhead, int ResultsAhead, long StandingsPlayed, long ResultsPlayed);

/// <summary>Provider lastUpdated against this tool's clock. Null when no fixture carries the value.</summary>
internal sealed record UpdateTimes(int Fixtures, int AfterRetrieval, TimeSpan? LatestMinusRetrieval, TimeSpan? LatestMinusVerification);

/// <summary>Fixture status against the cutoff. Null when there is no finished fixture.</summary>
internal sealed record FixtureTimes(int FinishedBeforeKickoff, TimeSpan? LatestFinishedKickoffMinusCutoff, int UnfinishedPastKickoff,
    int UnfinishedWithScore);

internal sealed record CoverageDiagnosis(IReadOnlyList<string> Reasons, StandingsDifference Standings, UpdateTimes Updates,
    FixtureTimes Fixtures)
{
    /// <summary>Explains a coverage_not_eligible rejection, which carries no detail of its own. Runs the same public validator on
    /// the same evidence, so the reasons are the validator's fixed codes; the counts only describe them and decide nothing.</summary>
    internal static CoverageDiagnosis Explain(CoverageRequest coverage)
    {
        var validation = CoverageValidator.Validate(coverage);
        var rows = coverage.Snapshot.Rows.ToDictionary(x => x.TeamId);
        var pairs = validation.Teams.Select(x => (Results: x, Standing: rows[x.TeamId])).ToArray();
        int Count(Func<TeamReconciliation, StandingStatistics, bool> differs) => pairs.Count(x => differs(x.Results, x.Standing));
        var standings = new StandingsDifference(validation.Teams.Count(x => !x.MatchesStanding),
            Count((r, s) => r.Played != s.Played), Count((r, s) => r.Wins != s.Wins), Count((r, s) => r.Draws != s.Draws),
            Count((r, s) => r.Losses != s.Losses), Count((r, s) => r.GoalsFor != s.GoalsFor),
            Count((r, s) => r.GoalsAgainst != s.GoalsAgainst), Count((r, s) => s.Played > r.Played), Count((r, s) => r.Played > s.Played),
            pairs.Sum(x => (long)x.Standing.Played), pairs.Sum(x => x.Results.Played));

        var updated = coverage.Observations.Where(x => x.Provenance?.ProviderUpdatedAtUtc is not null)
            .Select(x => (Updated: x.Provenance!.ProviderUpdatedAtUtc!.Value, Retrieved: x.Provenance.RetrievedAtUtc)).ToArray();
        var updates = new UpdateTimes(updated.Length, updated.Count(x => x.Updated > x.Retrieved),
            updated.Length == 0 ? null : updated.Max(x => x.Updated - x.Retrieved),
            updated.Length == 0 ? null : updated.Max(x => x.Updated) - coverage.Freshness.VerifiedAtUtc);

        var cutoff = coverage.Snapshot.CutoffUtc;
        var finished = coverage.Observations.Where(x => x.Status == "FINISHED" && x.KickoffUtc is not null).ToArray();
        var unfinished = coverage.Observations.Where(x => x.Status != "FINISHED").ToArray();
        return new(validation.Reasons, standings, updates, new(finished.Count(x => x.KickoffUtc > cutoff),
            finished.Length == 0 ? null : finished.Max(x => x.KickoffUtc!.Value) - cutoff,
            unfinished.Count(x => x.KickoffUtc <= cutoff), unfinished.Count(x => x.HomeGoals is not null || x.AwayGoals is not null)));
    }
}
