using System.Globalization;
using System.Text.Json;

namespace SportStats.ProviderValidation;

/// <summary>Inspects a single response in memory; emits only allowlisted labels and aggregate diagnostics.</summary>
public static class StandingsResponseInspector
{
    private static readonly string[] Fields =
    ["position", "playedGames", "won", "draw", "lost", "goalsFor", "goalsAgainst", "goalDifference", "points"];

    public static async Task<bool> InspectAsync(string json, int requestedSeason, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (requestedSeason is < 2000 or > 2100)
        {
            await output.WriteLineAsync("standings: invalid requested season.");
            return false;
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || HasDuplicateProperties(root))
                throw new FormatException();

            var competitionValid = Object(root, "competition", out var competition)
                && Integer(competition, "id", out var competitionId) && competitionId == 2021
                && competition.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String
                && code.GetString() == "PL";
            await output.WriteLineAsync($"competition: requested=PL; identityMatches={competitionValid}.");

            var seasonValid = false;
            if (Object(root, "season", out var season) && Integer(season, "id", out var seasonId) && seasonId > 0
                && Date(season, "startDate", out var start) && Date(season, "endDate", out var end) && end >= start)
            {
                seasonValid = start.Year == requestedSeason;
                await output.WriteLineAsync(FormattableString.Invariant(
                    $"season: requested={requestedSeason}; returnedId={seasonId}; startDate={start:yyyy-MM-dd}; endDate={end:yyyy-MM-dd}; matches={seasonValid}."));
            }
            else await output.WriteLineAsync("season: missing or invalid identity/date fields; matches=False.");

            if (!root.TryGetProperty("standings", out var standings) || standings.ValueKind != JsonValueKind.Array)
            {
                await output.WriteLineAsync("standings: missing, null or unexpected array type.");
                return false;
            }
            if (standings.GetArrayLength() > 32)
            {
                await output.WriteLineAsync("standings: table count exceeds inspection limit of 32; unavailable.");
                return false;
            }

            var overall = new List<JsonElement>();
            var scopesValid = true;
            var index = 0;
            foreach (var table in standings.EnumerateArray())
            {
                index++;
                if (table.ValueKind != JsonValueKind.Object)
                {
                    scopesValid = false;
                    await output.WriteLineAsync($"table {index}: unexpected object type.");
                    continue;
                }
                var type = Label(table, "type", ["TOTAL", "HOME", "AWAY"]);
                var stage = Label(table, "stage", ["REGULAR_SEASON"]);
                var group = !table.TryGetProperty("group", out var groupValue) ? "missing"
                    : groupValue.ValueKind == JsonValueKind.Null ? "null"
                    : groupValue.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(groupValue.GetString()) ? "named"
                    : "unexpected-type-or-value";
                await output.WriteLineAsync($"table {index}: type={type}; stage={stage}; group={group}.");
                if (type is "missing" or "null" or "unexpected-type" or "other-unverified" || stage is "missing" or "null" or "unexpected-type" or "other-unverified"
                    || group is "missing" or "unexpected-type-or-value") scopesValid = false;
                if (type == "TOTAL" && stage == "REGULAR_SEASON" && group == "null") overall.Add(table);
            }
            await output.WriteLineAsync($"overall: TOTAL/REGULAR_SEASON/ungrouped count={overall.Count}.");
            if (overall.Count != 1)
            {
                await output.WriteLineAsync("overall: missing or ambiguous; no table selected.");
                return false;
            }
            var rowsValid = await InspectRows(overall[0], output);
            var valid = competitionValid && seasonValid && scopesValid && rowsValid;
            await output.WriteLineAsync($"standings: structurallyValid={valid}; coverage, freshness and official adjustment semantics remain unverified.");
            return valid;
        }
        catch (Exception error) when (error is JsonException or FormatException or ArgumentException or InvalidOperationException)
        {
            await output.WriteLineAsync("standings: malformed response or duplicate properties; payload and exception details suppressed.");
            return false;
        }
    }

    private static async Task<bool> InspectRows(JsonElement table, TextWriter output)
    {
        if (!table.TryGetProperty("table", out var rows) || rows.ValueKind != JsonValueKind.Array)
        {
            await output.WriteLineAsync("overall rows: missing, null or unexpected array type.");
            return false;
        }
        if (rows.GetArrayLength() is 0 or > 1000)
        {
            await output.WriteLineAsync("overall rows: empty or exceeds inspection limit of 1000; unavailable.");
            return false;
        }
        var counts = Fields.ToDictionary(field => field, _ => new FieldCounts(), StringComparer.Ordinal);
        var teams = new HashSet<int>();
        var positions = new HashSet<int>();
        var invalidRows = 0;
        var invalidTeams = 0;
        var duplicateTeams = 0;
        var duplicatePositions = 0;
        var arithmeticFailures = 0;
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) { invalidRows++; continue; }
            var values = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var field in Fields)
            {
                var count = counts[field];
                if (!row.TryGetProperty(field, out var value)) { count.Missing++; continue; }
                if (value.ValueKind == JsonValueKind.Null) { count.Null++; continue; }
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
                { count.UnexpectedType++; continue; }
                if ((field == "position" && number <= 0)
                    || (field is not ("position" or "goalDifference" or "points") && number < 0))
                { count.InvalidValue++; continue; }
                count.Valid++;
                values[field] = number;
            }
            if (!Object(row, "team", out var team) || !Integer(team, "id", out var teamId) || teamId <= 0
                || !team.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(name.GetString())) invalidTeams++;
            else if (!teams.Add(teamId)) duplicateTeams++;
            if (values.TryGetValue("position", out var position) && !positions.Add(position)) duplicatePositions++;
            if (values.Count == Fields.Length &&
                ((long)values["playedGames"] != (long)values["won"] + values["draw"] + values["lost"]
                || (long)values["goalDifference"] != (long)values["goalsFor"] - values["goalsAgainst"])) arithmeticFailures++;
        }
        await output.WriteLineAsync($"overall rows: count={rows.GetArrayLength()}; invalidObjects={invalidRows}; invalidTeams={invalidTeams}; duplicateTeams={duplicateTeams}; duplicatePositions={duplicatePositions}; arithmeticFailures={arithmeticFailures}.");
        foreach (var field in Fields)
        {
            var count = counts[field];
            await output.WriteLineAsync($"{field}: missing={count.Missing}; null={count.Null}; unexpectedType={count.UnexpectedType}; invalidValue={count.InvalidValue}; value={count.Valid}.");
        }
        await output.WriteLineAsync("points: observed as supplied; no universal points formula or ranking tiebreaker assumed.");
        return invalidRows + invalidTeams + duplicateTeams + duplicatePositions + arithmeticFailures == 0
            && counts.Values.All(count => count.Valid == rows.GetArrayLength());
    }

    private static bool HasDuplicateProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
                if (!names.Add(property.Name) || HasDuplicateProperties(property.Value)) return true;
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) if (HasDuplicateProperties(item)) return true;
        return false;
    }

    private static string Label(JsonElement parent, string property, string[] allowed)
    {
        if (!parent.TryGetProperty(property, out var value)) return "missing";
        if (value.ValueKind == JsonValueKind.Null) return "null";
        if (value.ValueKind != JsonValueKind.String) return "unexpected-type";
        return allowed.FirstOrDefault(label => label == value.GetString()) ?? "other-unverified";
    }

    private static bool Object(JsonElement parent, string property, out JsonElement value) =>
        parent.TryGetProperty(property, out value) && value.ValueKind == JsonValueKind.Object;

    private static bool Integer(JsonElement parent, string property, out int value)
    {
        value = default;
        return parent.TryGetProperty(property, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
    }

    private static bool Date(JsonElement parent, string property, out DateOnly value)
    {
        value = default;
        return parent.TryGetProperty(property, out var element) && element.ValueKind == JsonValueKind.String
            && DateOnly.TryParseExact(element.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    private sealed class FieldCounts
    {
        public int Missing;
        public int Null;
        public int UnexpectedType;
        public int InvalidValue;
        public int Valid;
    }
}
