namespace SportStats.ControlledIngestion;

internal sealed record DatabaseRowsReport(ListDifference Fixtures, int Repeated, int TeamsDifferent, ListDifference Teams,
    int SeasonMembers, int SeasonDatesDifferent, int ProfileDifferent)
{
    internal bool Accepted => Fixtures.Matches(BootstrapListCheck.ExpectedFixtures) && Repeated == 0 && TeamsDifferent == 0
        && Teams.Matches(BootstrapListCheck.ExpectedTeams) && SeasonMembers == BootstrapListCheck.ExpectedTeams
        && SeasonDatesDifferent == 0 && ProfileDifferent == 0;
}

/// <summary>For a run that starts on an existing bootstrap (no C1): compares the capture (requests 4 and 5) with the rows C3 will
/// read, before C2 writes the state row. The rehearsal uses placeholder rows built from the capture, so it cannot see a
/// difference. Status, score and kickoff of the bootstrap rows are create-only and expected to be old (R2); C3 does not read
/// them and they are not compared. "Missing" is in the capture only, "extra" is in the database only.</summary>
internal static class DatabaseRowsCheck
{
    internal const string Reason = "database_rows_mismatch";

    internal static DatabaseRowsReport Compare(ScopeSnapshot scope, string seasonMatchesJson, string standingsJson)
    {
        var capture = SeasonList.Read(seasonMatchesJson);
        var standings = SeasonList.StandingsSeason(standingsJson);
        bool Same(string? provider, Guid canonical) => provider is not null && scope.Teams.TryGetValue(provider, out var id) && id == canonical;
        return new(ListDifference.Of(scope.Matches.Keys, capture.Fixtures.Keys), capture.Repeated,
            capture.Fixtures.Count(x => scope.Matches.TryGetValue(x.Key, out var row)
                && !(Same(x.Value.Home, row.HomeTeamId) && Same(x.Value.Away, row.AwayTeamId))),
            ListDifference.Of(scope.Teams.Keys, capture.Teams()),
            scope.Season?.Members ?? 0,
            scope.Season is { Start: { } start, End: { } end } && standings.Start == SeasonList.Date(start) && standings.End == SeasonList.Date(end) ? 0 : 1,
            scope.Season is { CompetitionCode: "PL", SportCode: "football" } ? 0 : 1);
    }
}
