using SportStats.Application.Football.InitialImport;
using SportStats.Application.Football.Standings;

namespace SportStats.ControlledIngestion;

internal sealed record BootstrapListReport(ListDifference Fixtures, int Repeated, int DetailsDifferent,
    ListDifference FixtureTeams, ListDifference TeamList, int StandingsSeasonDifferent, int CompetitionDifferent,
    int StatusDifferent, int ScoreDifferent, int BootstrapFinished, int SeasonFinished)
{
    /// <summary>Every reason that applies, or none.</summary>
    internal string[] Refusals()
    {
        var lists = Fixtures.Matches(BootstrapListCheck.ExpectedFixtures) && Repeated == 0 && DetailsDifferent == 0
            && FixtureTeams.Matches(BootstrapListCheck.ExpectedTeams) && TeamList.Matches(BootstrapListCheck.ExpectedTeams)
            && StandingsSeasonDifferent == 0 && CompetitionDifferent == 0;
        var status = StatusDifferent == 0 && ScoreDifferent == 0;
        return [.. lists ? Array.Empty<string>() : [BootstrapListCheck.ListReason],
            .. status ? Array.Empty<string>() : [BootstrapListCheck.StatusReason]];
    }
}

/// <summary>Compares what C1 would write (requests 1-3, after I1) with what C3 uses: the season list (request 5) and the
/// season of the standings (request 4). C1 is a separate commit, so any difference that would stop the run after it must be
/// found before it. A different status or score would not stop C3; it shows that the two answers are from different moments, so
/// the capture is refused as well. "Missing" is in the season list only, "extra" is in the bootstrap only.</summary>
internal static class BootstrapListCheck
{
    internal const int ExpectedFixtures = 380;
    internal const int ExpectedTeams = 20;
    internal const string ListReason = "bootstrap_list_mismatch";
    internal const string StatusReason = "bootstrap_status_mismatch";

    internal static BootstrapListReport Compare(InitialImportBundle bundle, string seasonMatchesJson, string standingsJson)
    {
        var bootstrap = new Dictionary<string, SeasonFixture>(StringComparer.Ordinal);
        foreach (var match in bundle.Matches)
            bootstrap.TryAdd(match.Identity.ExternalId, new(match.HomeTeam.ExternalId, match.AwayTeam.ExternalId,
                Season(match.Season), match.ProviderStatus, match.HomeGoals.Value, match.AwayGoals.Value));
        var season = SeasonList.Read(seasonMatchesJson);
        var seasonTeams = season.Teams();
        int Count(Func<SeasonFixture, SeasonFixture, bool> differs) =>
            bootstrap.Count(x => season.Fixtures.TryGetValue(x.Key, out var other) && differs(x.Value, other));
        return new(ListDifference.Of(bootstrap.Keys, season.Fixtures.Keys),
            bundle.Matches.Count - bootstrap.Count + season.Repeated,
            Count((x, y) => x.Home != y.Home || x.Away != y.Away || x.Season != y.Season),
            ListDifference.Of(SeasonList.Teams(bootstrap.Values.Select(x => (x.Home, x.Away))), seasonTeams),
            ListDifference.Of(bundle.Teams.Select(x => x.Identity.ExternalId), seasonTeams),
            // C3 requires the standings dates to equal the season row that C1 writes. The rehearsal builds its season from
            // the standings themselves, so it cannot see a difference.
            SeasonList.StandingsSeason(standingsJson) == Season(bundle.Season) ? 0 : 1,
            // I1 checks only the competition code; every later step looks the competition up by this id.
            bundle.Competition.Identity.ExternalId == FootballDataStandingsProfile.CompetitionId ? 0 : 1,
            Count((x, y) => x.Status != y.Status),
            Count((x, y) => x.HomeGoals != y.HomeGoals || x.AwayGoals != y.AwayGoals),
            bootstrap.Values.Count(x => x.Status == "FINISHED"), season.Fixtures.Values.Count(x => x.Status == "FINISHED"));
    }

    private static SeasonText Season(SportStats.Application.Football.Ingestion.NormalizedSeason season) =>
        new(season.Identity.ExternalId, SeasonList.Date(season.StartDate), SeasonList.Date(season.EndDate));
}
