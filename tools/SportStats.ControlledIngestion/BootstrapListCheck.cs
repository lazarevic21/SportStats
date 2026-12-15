using System.Globalization;
using System.Text.Json;
using SportStats.Application.Football.InitialImport;
using SportStats.Application.Football.Standings;

namespace SportStats.ControlledIngestion;

/// <summary>Counts for one kind of entity. Never an identifier.</summary>
internal sealed record ListDifference(int Compared, int Season, int Missing, int Extra)
{
    internal bool Matches(int expected) => Compared == expected && Season == expected && Missing == 0 && Extra == 0;
}

internal sealed record BootstrapListReport(ListDifference Fixtures, int Repeated, int DetailsDifferent,
    ListDifference FixtureTeams, ListDifference TeamList, int StandingsSeasonDifferent, int CompetitionDifferent)
{
    internal bool Accepted => Fixtures.Matches(BootstrapListCheck.ExpectedFixtures) && Repeated == 0 && DetailsDifferent == 0
        && FixtureTeams.Matches(BootstrapListCheck.ExpectedTeams) && TeamList.Matches(BootstrapListCheck.ExpectedTeams)
        && StandingsSeasonDifferent == 0 && CompetitionDifferent == 0;
}

/// <summary>Compares what C1 would write (requests 1-3, after I1) with what C3 uses: the season list (request 5) and the
/// season of the standings (request 4). C1 is a separate
/// commit, so any difference that would stop the run after it must be found before it. "Missing" is in the season list
/// only, "extra" is in the bootstrap only.</summary>
internal static class BootstrapListCheck
{
    internal const int ExpectedFixtures = 380;
    internal const int ExpectedTeams = 20;
    internal const string Reason = "bootstrap_list_mismatch";

    private sealed record Details(string? Home, string? Away, string? Season, string? Start, string? End);

    internal static BootstrapListReport Compare(InitialImportBundle bundle, string seasonMatchesJson, string standingsJson)
    {
        var bootstrap = new Dictionary<string, Details>(StringComparer.Ordinal);
        foreach (var match in bundle.Matches)
            bootstrap.TryAdd(match.Identity.ExternalId, new(match.HomeTeam.ExternalId, match.AwayTeam.ExternalId,
                match.Season.Identity.ExternalId, Date(match.Season.StartDate), Date(match.Season.EndDate)));
        var season = new Dictionary<string, Details>(StringComparer.Ordinal);
        var rows = 0;
        using var document = JsonDocument.Parse(seasonMatchesJson, new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
        foreach (var match in document.RootElement.GetProperty("matches").EnumerateArray())
        {
            rows++;
            var scope = Child(match, "season");
            // A row without a readable id is never added, so it counts as repeated and the check refuses.
            if (Id(match) is { } id)
                season.TryAdd(id, new(Id(Child(match, "homeTeam")), Id(Child(match, "awayTeam")), Id(scope),
                    Text(Child(scope, "startDate")), Text(Child(scope, "endDate"))));
        }
        var seasonTeams = Teams(season.Values);
        using var standings = JsonDocument.Parse(standingsJson, new JsonDocumentOptions { MaxDepth = 32 });
        var standingsSeason = Child(standings.RootElement, "season");
        // C3 requires the standings dates to equal the season row that C1 writes. The rehearsal builds its season from the
        // standings themselves, so it cannot see a difference.
        var sameSeason = Id(standingsSeason) == bundle.Season.Identity.ExternalId
            && Text(Child(standingsSeason, "startDate")) == Date(bundle.Season.StartDate)
            && Text(Child(standingsSeason, "endDate")) == Date(bundle.Season.EndDate);
        // I1 checks only the competition code; every later step looks the competition up by this id.
        var sameCompetition = bundle.Competition.Identity.ExternalId == FootballDataStandingsProfile.CompetitionId;
        return new(Difference(bootstrap.Keys, season.Keys),
            bundle.Matches.Count - bootstrap.Count + rows - season.Count,
            bootstrap.Count(x => season.TryGetValue(x.Key, out var other) && other != x.Value),
            Difference(Teams(bootstrap.Values), seasonTeams),
            Difference(bundle.Teams.Select(x => x.Identity.ExternalId), seasonTeams),
            sameSeason ? 0 : 1, sameCompetition ? 0 : 1);
    }

    private static ListDifference Difference(IEnumerable<string> compared, IEnumerable<string> season)
    {
        var left = compared.ToHashSet(StringComparer.Ordinal);
        var right = season.ToHashSet(StringComparer.Ordinal);
        return new(left.Count, right.Count, right.Count(x => !left.Contains(x)), left.Count(x => !right.Contains(x)));
    }

    private static HashSet<string> Teams(IEnumerable<Details> fixtures) =>
        fixtures.SelectMany(x => new[] { x.Home, x.Away }).OfType<string>().ToHashSet(StringComparer.Ordinal);

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static JsonElement Child(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : default;
    private static string? Id(JsonElement parent) =>
        Child(parent, "id") is { ValueKind: JsonValueKind.Number } id && id.TryGetInt64(out var value)
            ? value.ToString(CultureInfo.InvariantCulture) : null;
    private static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
