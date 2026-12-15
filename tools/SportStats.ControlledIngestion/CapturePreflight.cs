using System.Text.Json;

namespace SportStats.ControlledIngestion;

/// <summary>Sanitized counts only. No team name, identifier or other provider value is retained.</summary>
internal sealed record StatusCount(string Status, int Total, int WithUtcDate, int WithoutUtcDate);

/// <summary>Fixtures of one status per score.duration value. Any value other than REGULAR is only counted as "other".</summary>
internal sealed record DurationCount(string Status, int Regular, int Absent, int Null, int Other);

internal sealed record PreflightReport(string Source, int Fixtures, int Teams, int Finished,
    IReadOnlyList<StatusCount> Statuses, IReadOnlyList<DurationCount> Durations, IReadOnlyList<string> Refusals)
{
    internal bool Accepted => Refusals.Count == 0;
}

/// <summary>T1: refuse IN_PLAY, PAUSED, SUSPENDED, CANCELLED, AWARDED, any unknown status and any missing utcDate,
/// before any write. CoverageValidator is shared and unchanged (C1); this check is the tool's own.</summary>
internal static class CapturePreflight
{
    internal static readonly IReadOnlySet<string> Accepted = new HashSet<string>(StringComparer.Ordinal)
        { "SCHEDULED", "TIMED", "POSTPONED", "FINISHED" };
    internal static readonly IReadOnlyList<string> Blocking = ["IN_PLAY", "PAUSED", "SUSPENDED", "CANCELLED", "AWARDED"];
    private const string Other = "OTHER";

    internal static PreflightReport Inspect(string source, string matchesJson)
    {
        var refusals = new SortedSet<string>(StringComparer.Ordinal);
        var statuses = new Dictionary<string, int[]>(StringComparer.Ordinal);
        var durations = new SortedDictionary<string, DurationCount>(StringComparer.Ordinal);
        var teams = new HashSet<string>(StringComparer.Ordinal);
        int fixtures = 0, finished = 0;
        try
        {
            using var document = JsonDocument.Parse(matchesJson, new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
            if (!document.RootElement.TryGetProperty("matches", out var matches) || matches.ValueKind != JsonValueKind.Array)
                throw new FormatException();
            foreach (var match in matches.EnumerateArray())
            {
                if (match.ValueKind != JsonValueKind.Object) throw new FormatException();
                fixtures++;
                var raw = match.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
                // Unknown tokens are counted under one fixed label, never echoed.
                var status = raw is not null && (Accepted.Contains(raw) || Blocking.Contains(raw)) ? raw : Other;
                var hasDate = match.TryGetProperty("utcDate", out var date) && date.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(date.GetString());
                if (!statuses.TryGetValue(status, out var counts)) statuses[status] = counts = new int[3];
                counts[0]++; counts[hasDate ? 1 : 2]++;
                if (!Accepted.Contains(status)) refusals.Add("status_" + status.ToLowerInvariant());
                if (!hasDate) refusals.Add("utc_date_missing");
                if (status == "FINISHED") finished++;
                var duration = "absent";
                if (match.TryGetProperty("score", out var score) && score.ValueKind == JsonValueKind.Object
                    && score.TryGetProperty("duration", out var d))
                    duration = d.ValueKind == JsonValueKind.Null ? "null"
                        : d.ValueKind == JsonValueKind.String && d.GetString() == "REGULAR" ? "REGULAR" : "other";
                var seen = durations.TryGetValue(status, out var previous) ? previous : new DurationCount(status, 0, 0, 0, 0);
                durations[status] = duration switch
                {
                    "REGULAR" => seen with { Regular = seen.Regular + 1 },
                    "absent" => seen with { Absent = seen.Absent + 1 },
                    "null" => seen with { Null = seen.Null + 1 },
                    _ => seen with { Other = seen.Other + 1 }
                };
                // K4 on every matches capture (QA review M1): FINISHED needs REGULAR; a non-finished fixture allows
                // REGULAR, absent or null only.
                if (Accepted.Contains(status) && (status == "FINISHED" ? duration != "REGULAR" : duration == "other"))
                    refusals.Add("duration_not_allowed");
                foreach (var side in new[] { "homeTeam", "awayTeam" })
                    if (match.TryGetProperty(side, out var team) && team.ValueKind == JsonValueKind.Object
                        && team.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number)
                        teams.Add(id.GetRawText());
            }
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException)
        {
            refusals.Add("matches_payload_malformed");
        }
        var ordered = statuses.OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => new StatusCount(x.Key, x.Value[0], x.Value[1], x.Value[2])).ToArray();
        return new(source, fixtures, teams.Count, finished, ordered, durations.Values.ToArray(), refusals.ToArray());
    }
}
