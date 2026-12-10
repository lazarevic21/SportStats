using System.Globalization;
using System.Text.Json;
using SportStats.Application.Football.Standings;

namespace SportStats.Infrastructure.FootballData;

/// <summary>Pure admission of the verified PL 2026 overall standings profile; no provider requests.</summary>
public sealed class FootballDataStandingsNormalizer : IStandingsPayloadNormalizer
{
    public NormalizedStandings Normalize(string json, int queryYear, DateTime retrievedAtUtc)
    {
        if (queryYear != 2026 || retrievedAtUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Only the verified season and a UTC retrieval timestamp are supported.");
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Duplicate(root)) throw new FormatException();
            var competition = root.GetProperty("competition");
            if (Number(competition, "id") != 2021 || competition.GetProperty("code").GetString() != "PL") throw new FormatException();
            var season = root.GetProperty("season");
            var start = Date(season, "startDate");
            var end = Date(season, "endDate");
            if (Number(season, "id") != 2502 || start.Year != queryYear || end <= start) throw new FormatException();
            var tables = root.GetProperty("standings");
            if (tables.ValueKind != JsonValueKind.Array || tables.GetArrayLength() > 32) throw new FormatException();
            var overall = tables.EnumerateArray().Where(table =>
                table.GetProperty("type").GetString() == "TOTAL"
                && table.GetProperty("stage").GetString() == "REGULAR_SEASON"
                && table.GetProperty("group").ValueKind == JsonValueKind.Null).ToArray();
            if (overall.Length != 1) throw new FormatException();
            var table = overall[0].GetProperty("table");
            if (table.ValueKind != JsonValueKind.Array || table.GetArrayLength() != 20) throw new FormatException();
            var rows = table.EnumerateArray().Select(row => new NormalizedStanding(
                Number(row, "position"), Number(row.GetProperty("team"), "id").ToString(CultureInfo.InvariantCulture),
                Number(row, "playedGames"), Number(row, "won"), Number(row, "draw"), Number(row, "lost"),
                Number(row, "goalsFor"), Number(row, "goalsAgainst"), Number(row, "goalDifference"), Number(row, "points"))).ToArray();
            foreach (var row in rows)
                if (row.Played < 0 || row.Wins < 0 || row.Draws < 0 || row.Losses < 0 || row.GoalsFor < 0 || row.GoalsAgainst < 0
                    || (long)row.Played != (long)row.Wins + row.Draws + row.Losses
                    || (long)row.GoalDifference != (long)row.GoalsFor - row.GoalsAgainst || long.Parse(row.ProviderTeamId, CultureInfo.InvariantCulture) <= 0)
                    throw new FormatException();
            if (!rows.Select(row => row.Position).Order().SequenceEqual(Enumerable.Range(1, 20))
                || rows.Select(row => row.ProviderTeamId).Distinct(StringComparer.Ordinal).Count() != 20) throw new FormatException();
            return new(retrievedAtUtc, start, end, Array.AsReadOnly(rows));
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or OverflowException or ArgumentException)
        {
            // Never retain an inner exception or raw provider values in diagnostics.
            throw new FormatException("Standings payload does not match the verified PL 2026 overall profile.");
        }
    }

    private static int Number(JsonElement parent, string name)
    {
        var value = parent.GetProperty(name);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number)) throw new FormatException();
        return number;
    }

    private static DateOnly Date(JsonElement parent, string name)
    {
        if (!DateOnly.TryParseExact(parent.GetProperty(name).GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date)) throw new FormatException();
        return date;
    }

    private static bool Duplicate(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
                if (!names.Add(property.Name) || Duplicate(property.Value)) return true;
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) if (Duplicate(item)) return true;
        return false;
    }
}
