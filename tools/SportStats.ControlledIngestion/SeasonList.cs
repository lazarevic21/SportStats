using System.Globalization;
using System.Text.Json;

namespace SportStats.ControlledIngestion;

/// <summary>Counts for one kind of entity. Never an identifier.</summary>
internal sealed record ListDifference(int Compared, int Season, int Missing, int Extra)
{
    internal bool Matches(int expected) => Compared == expected && Season == expected && Missing == 0 && Extra == 0;

    internal static ListDifference Of(IEnumerable<string> compared, IEnumerable<string> season)
    {
        var left = compared.ToHashSet(StringComparer.Ordinal);
        var right = season.ToHashSet(StringComparer.Ordinal);
        return new(left.Count, right.Count, right.Count(x => !left.Contains(x)), left.Count(x => !right.Contains(x)));
    }
}

/// <summary>The season of one fixture or table, as the provider wrote it.</summary>
internal sealed record SeasonText(string? Id, string? Start, string? End);

internal sealed record SeasonFixture(string? Home, string? Away, SeasonText Season, string? Status, int? HomeGoals, int? AwayGoals);

/// <summary>The season list (request 5) by provider fixture id. Used only to compare and count; nothing here is printed.
/// A row without a readable id, or with an id seen before, is counted in Repeated and left out.</summary>
internal sealed record SeasonList(IReadOnlyDictionary<string, SeasonFixture> Fixtures, int Repeated)
{
    internal static SeasonList Read(string matchesJson)
    {
        var fixtures = new Dictionary<string, SeasonFixture>(StringComparer.Ordinal);
        var rows = 0;
        using var document = JsonDocument.Parse(matchesJson, new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
        foreach (var match in document.RootElement.GetProperty("matches").EnumerateArray())
        {
            rows++;
            var goals = Child(Child(match, "score"), "fullTime");
            if (Id(match) is { } id)
                fixtures.TryAdd(id, new(Id(Child(match, "homeTeam")), Id(Child(match, "awayTeam")), Season(match),
                    Text(Child(match, "status")), Goals(Child(goals, "home")), Goals(Child(goals, "away"))));
        }
        return new(fixtures, rows - fixtures.Count);
    }

    internal static SeasonText StandingsSeason(string standingsJson)
    {
        try
        {
            using var document = JsonDocument.Parse(standingsJson, new JsonDocumentOptions { MaxDepth = 32 });
            return Season(document.RootElement);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return new(null, null, null); // Unreadable: never equal to a real season, so the check refuses with its own code.
        }
    }

    internal static HashSet<string> Teams(IEnumerable<(string? Home, string? Away)> fixtures) =>
        fixtures.SelectMany(x => new[] { x.Home, x.Away }).OfType<string>().ToHashSet(StringComparer.Ordinal);

    internal HashSet<string> Teams() => Teams(Fixtures.Values.Select(x => (x.Home, x.Away)));

    internal static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static SeasonText Season(JsonElement parent)
    {
        var season = Child(parent, "season");
        return new(Id(season), Text(Child(season, "startDate")), Text(Child(season, "endDate")));
    }

    private static JsonElement Child(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : default;
    private static string? Id(JsonElement parent) =>
        Child(parent, "id") is { ValueKind: JsonValueKind.Number } id && id.TryGetInt64(out var value)
            ? value.ToString(CultureInfo.InvariantCulture) : null;
    private static string? Text(JsonElement value)
    {
        try { return value.ValueKind == JsonValueKind.String ? value.GetString() : null; }
        catch (InvalidOperationException) { return null; } // An invalid escape: unreadable, so different from any real value.
    }

    /// <summary>Absent and null both mean no score. Anything else unreadable is -1, which no accepted score equals.</summary>
    private static int? Goals(JsonElement value) =>
        value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var goals) ? goals : -1;
}
