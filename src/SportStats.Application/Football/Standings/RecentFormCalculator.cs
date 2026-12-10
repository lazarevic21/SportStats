using System.Collections.ObjectModel;
using System.Globalization;

namespace SportStats.Application.Football.Standings;

/// <summary>The explicit canonical and source boundary for an offline calculation.</summary>
public sealed record RecentFormScope(Guid CompetitionId, Guid SeasonId,
    string ProviderKey = FootballDataStandingsProfile.ProviderKey,
    string ProviderCompetitionId = FootballDataStandingsProfile.CompetitionId,
    string ProviderSeasonId = FootballDataStandingsProfile.SeasonId,
    int QueryYear = FootballDataStandingsProfile.QueryYear, string TableType = "TOTAL",
    string Scope = "REGULAR_SEASON", string Stage = "REGULAR_SEASON", string? Group = null);

/// <summary>
/// An immutable caller-supplied observation. ProvenanceVerified is a trusted-adapter
/// assertion about these fields, not proof of authenticity, completeness, freshness
/// or permission to expose public Recent Form. It defaults to false.
/// </summary>
public sealed record RecentFormMatchCandidate(Guid MatchId, string ProviderMatchId,
    RecentFormScope Scope, Guid HomeTeamId, Guid AwayTeamId, DateTime? KickoffUtc,
    string? Status, int? HomeGoals, int? AwayGoals, string? ScoreDuration = null,
    bool ProvenanceVerified = false);

/// <summary>Offline calculation metadata; the public wire contract remains unchanged.</summary>
public sealed record CalculatedRecentFormResult(Guid MatchId, string ProviderMatchId,
    DateTime KickoffUtc, Guid HomeTeamId, Guid AwayTeamId, int HomeGoals, int AwayGoals, string Result)
{
    public StandingsFormResultResponse ToResponse() => new(MatchId, KickoffUtc, Result);
}

/// <summary>Calculation success never grants public availability or canonical coverage.</summary>
public sealed class RecentFormCalculation
{
    internal RecentFormCalculation(bool succeeded, string reason,
        IReadOnlyDictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>> resultsByTeam)
    {
        Succeeded = succeeded;
        Reason = reason;
        ResultsByTeam = resultsByTeam;
    }

    public bool Succeeded { get; }
    public string Reason { get; }
    public IReadOnlyDictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>> ResultsByTeam { get; }
}

/// <summary>
/// Pure, bounded PL 2026 calculation, deliberately disconnected from readers and DI.
/// Teams are the complete admitted participant set, not a paginated team subset.
/// The candidate stream is consumed once; results retain at most five per team.
/// </summary>
public static class RecentFormCalculator
{
    public const int MaximumMatches = 380;
    public const int MaximumTeams = 20;
    public const int ResultsPerTeam = 5;
    private static readonly IReadOnlyDictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>> Empty =
        new ReadOnlyDictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>>(
            new Dictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>>());

    public static RecentFormCalculation Calculate(RecentFormScope? scope, IEnumerable<Guid>? teamIds,
        IEnumerable<RecentFormMatchCandidate>? matches, DateTime cutoffUtc,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ValidScope(scope) || teamIds is null || matches is null || cutoffUtc.Kind != DateTimeKind.Utc)
            return Failure("invalid_calculation_request");

        var teams = new Dictionary<Guid, List<CalculatedRecentFormResult>>();
        foreach (var teamId in teamIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (teams.Count == MaximumTeams || teamId == Guid.Empty || !teams.TryAdd(teamId, new()))
                return Failure("invalid_team_membership");
        }
        if (teams.Count == 0) return Failure("invalid_team_membership");

        var canonicalIds = new HashSet<Guid>();
        var providerIds = new HashSet<int>();
        var fixtures = new HashSet<(Guid Home, Guid Away)>();
        var inspected = 0;
        foreach (var match in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++inspected > MaximumMatches) return Failure("match_input_limit_exceeded");
            if (match is null || match.Scope is null) return Failure("invalid_match_observation");
            // Other known identity boundaries cannot contribute or collide with this scope.
            if (match.Scope != scope) continue;

            if (match.MatchId == Guid.Empty || !ProviderId(match.ProviderMatchId, out var providerId)
                || match.HomeTeamId == Guid.Empty || match.AwayTeamId == Guid.Empty
                || match.HomeTeamId == match.AwayTeamId || !teams.ContainsKey(match.HomeTeamId)
                || !teams.ContainsKey(match.AwayTeamId))
                return Failure("invalid_match_identity");
            if (!canonicalIds.Add(match.MatchId) || !providerIds.Add(providerId)
                || !fixtures.Add((match.HomeTeamId, match.AwayTeamId)))
                return Failure("duplicate_match_observation");

            if (match.Status is "SCHEDULED" or "TIMED" or "IN_PLAY" or "PAUSED"
                or "POSTPONED" or "CANCELLED" or "SUSPENDED") continue;
            if (match.Status != "FINISHED") return Failure("match_status_unverified");
            if (!match.ProvenanceVerified) return Failure("match_provenance_unverified");
            if (match.ScoreDuration != "REGULAR" || match.HomeGoals is not >= 0 || match.AwayGoals is not >= 0
                || match.KickoffUtc is not DateTime kickoff || kickoff.Kind != DateTimeKind.Utc || kickoff > cutoffUtc)
                return Failure("invalid_finished_match");

            var homeGoals = match.HomeGoals.Value;
            var awayGoals = match.AwayGoals.Value;
            Retain(teams[match.HomeTeamId], new(match.MatchId, match.ProviderMatchId, kickoff,
                match.HomeTeamId, match.AwayTeamId, homeGoals, awayGoals, Outcome(homeGoals, awayGoals)));
            Retain(teams[match.AwayTeamId], new(match.MatchId, match.ProviderMatchId, kickoff,
                match.HomeTeamId, match.AwayTeamId, homeGoals, awayGoals, Outcome(awayGoals, homeGoals)));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var results = new Dictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>>();
        foreach (var team in teams.OrderBy(pair => pair.Key))
            results.Add(team.Key, Array.AsReadOnly(team.Value.ToArray()));
        return new(true, "calculated_offline",
            new ReadOnlyDictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>>(results));
    }

    private static bool ValidScope(RecentFormScope? scope) => scope is not null
        && scope.CompetitionId != Guid.Empty && scope.SeasonId != Guid.Empty
        && scope.ProviderKey == FootballDataStandingsProfile.ProviderKey
        && scope.ProviderCompetitionId == FootballDataStandingsProfile.CompetitionId
        && scope.ProviderSeasonId == FootballDataStandingsProfile.SeasonId
        && scope.QueryYear == FootballDataStandingsProfile.QueryYear && scope.TableType == "TOTAL"
        && scope.Scope == "REGULAR_SEASON" && scope.Stage == "REGULAR_SEASON" && scope.Group is null;

    private static bool ProviderId(string? value, out int id)
    {
        id = 0;
        return value is { Length: > 0 and <= 10 }
            && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0
            && value == id.ToString(CultureInfo.InvariantCulture);
    }

    private static string Outcome(int goals, int opponentGoals) => goals > opponentGoals ? "W"
        : goals == opponentGoals ? "D" : "L";

    private static void Retain(List<CalculatedRecentFormResult> results, CalculatedRecentFormResult result)
    {
        var index = 0;
        while (index < results.Count && Compare(results[index], result) < 0) index++;
        results.Insert(index, result);
        if (results.Count > ResultsPerTeam) results.RemoveAt(0);
    }

    // Ties use DateTime.CompareTo then Guid.CompareTo exactly. A future relational
    // query must verify ordering parity rather than assuming its UUID ordering.
    private static int Compare(CalculatedRecentFormResult left, CalculatedRecentFormResult right)
    {
        var time = left.KickoffUtc.CompareTo(right.KickoffUtc);
        return time != 0 ? time : left.MatchId.CompareTo(right.MatchId);
    }

    private static RecentFormCalculation Failure(string reason) => new(false, reason, Empty);
}
