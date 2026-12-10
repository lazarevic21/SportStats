using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SportStats.ProviderValidation;

/// <summary>Sanitized source presence, never verification. Unsupported values are discarded.</summary>
public sealed record FieldObservation
{
    public required string State { get; init; }
    public required string? Value { get; init; }
    public required string? ReasonCode { get; init; }
}

public sealed record ObservationMatchV2
{
    public required int MatchId { get; init; }
    public required int HomeTeamId { get; init; }
    public required int AwayTeamId { get; init; }
    public required string Stage { get; init; }
    public required string? Group { get; init; }
    public required FieldObservation Kickoff { get; init; }
    public required FieldObservation Status { get; init; }
    public required FieldObservation HomeGoals { get; init; }
    public required FieldObservation AwayGoals { get; init; }
    public required FieldObservation Duration { get; init; }
    public required FieldObservation ProviderUpdated { get; init; }
}

/// <summary>Untrusted PL source observation. No canonical IDs or authority flags.</summary>
public sealed record ObservationArtifactV2
{
    public required int SchemaVersion { get; init; }
    public required string Kind { get; init; }
    public required string Provider { get; init; }
    public required string CompetitionCode { get; init; }
    public required int CompetitionId { get; init; }
    public required int SeasonId { get; init; }
    public required int QueryYear { get; init; }
    public required string SeasonStartDate { get; init; }
    public required string SeasonEndDate { get; init; }
    public required string TableType { get; init; }
    public required string Scope { get; init; }
    public required string Stage { get; init; }
    public required string? Group { get; init; }
    public required string SourceEndpoint { get; init; }
    public required string ScopePolicy { get; init; }
    public required string RequestStartedAtUtc { get; init; }
    public required string RetrievedAtUtc { get; init; }
    public required string? ServerDateUtc { get; init; }
    public required ReconciliationStanding[]? Standings { get; init; }
    public required ObservationMatchV2[]? Matches { get; init; }
    public required int? ReportedCount { get; init; }
    public required int? ReportedPlayed { get; init; }
}

/// <summary>Pure codec/projection. Digests establish equality only, never authenticity or freshness.</summary>
public static class ObservationArtifactV2Codec
{
    public const int MaximumBytes = 4 * 1024 * 1024;
    public const string DigestEncoding = "SS-PROVIDER-OBS/2";
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32
    };

    public static ObservationArtifactV2 Parse(string json)
    {
        try
        {
            using var document = Document(json, MaximumBytes);
            var artifact = JsonSerializer.Deserialize<ObservationArtifactV2>(document.RootElement, Options) ?? throw Invalid();
            return Normalize(artifact);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or FormatException or OverflowException)
        { throw Invalid(); }
    }

    public static string Serialize(ObservationArtifactV2 artifact)
    {
        var json = JsonSerializer.Serialize(Normalize(artifact), Options);
        if (Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw Invalid();
        return json;
    }

    public static string ComputeDigest(ObservationArtifactV2 artifact) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(DigestEncoding + "\n" + Serialize(artifact))));

    public static ObservationArtifactV2 FromMatches(string json, DateTimeOffset requestStarted,
        DateTimeOffset retrieved, DateTimeOffset? serverDate = null)
    {
        try
        {
            using var document = Document(json, 16 * 1024 * 1024);
            var root = document.RootElement;
            Competition(root.GetProperty("competition"));
            var filters = root.GetProperty("filters");
            if (filters.ValueKind != JsonValueKind.Object || filters.EnumerateObject().Count() != 1
                || !filters.TryGetProperty("season", out var year)
                || !(year.ValueKind == JsonValueKind.Number && year.TryGetInt32(out var n) && n == 2026
                    || year.ValueKind == JsonValueKind.String && year.GetString() == "2026")) throw Invalid();
            var source = root.GetProperty("matches");
            if (source.ValueKind != JsonValueKind.Array || source.GetArrayLength() is < 1 or > 380) throw Invalid();
            var first = source[0].GetProperty("season");
            Season(first);
            var matches = new List<ObservationMatchV2>();
            foreach (var item in source.EnumerateArray())
            {
                Competition(item.GetProperty("competition"));
                var season = item.GetProperty("season");
                Season(season);
                if (season.GetProperty("startDate").GetString() != first.GetProperty("startDate").GetString()
                    || season.GetProperty("endDate").GetString() != first.GetProperty("endDate").GetString()) throw Invalid();
                if (item.GetProperty("stage").GetString() != "REGULAR_SEASON" || item.GetProperty("group").ValueKind != JsonValueKind.Null) throw Invalid();
                var score = Child(item, "score");
                var fullTime = Child(score, "fullTime");
                matches.Add(new()
                {
                    MatchId = Positive(item.GetProperty("id")), HomeTeamId = Positive(item.GetProperty("homeTeam").GetProperty("id")),
                    AwayTeamId = Positive(item.GetProperty("awayTeam").GetProperty("id")), Stage = "REGULAR_SEASON", Group = null,
                    Kickoff = Field(Child(item, "utcDate"), "timestamp"), Status = Field(Child(item, "status"), "status"),
                    HomeGoals = Field(Child(fullTime, "home"), "goals"), AwayGoals = Field(Child(fullTime, "away"), "goals"),
                    Duration = Field(Child(score, "duration"), "duration"), ProviderUpdated = Field(Child(item, "lastUpdated"), "timestamp")
                });
            }
            return Normalize(Envelope("matches", first, requestStarted, retrieved, serverDate) with
            {
                Matches = matches.ToArray(), ReportedCount = root.GetProperty("resultSet").GetProperty("count").GetInt32(),
                ReportedPlayed = root.GetProperty("resultSet").GetProperty("played").GetInt32()
            });
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or FormatException or KeyNotFoundException or OverflowException)
        { throw Invalid(); }
    }

    public static ObservationArtifactV2 FromStandings(string json, DateTimeOffset requestStarted,
        DateTimeOffset retrieved, DateTimeOffset? serverDate = null)
    {
        try
        {
            using var document = Document(json, 16 * 1024 * 1024);
            var root = document.RootElement;
            Competition(root.GetProperty("competition"));
            var season = root.GetProperty("season");
            Season(season);
            if (root.TryGetProperty("filters", out var filters))
            {
                if (filters.ValueKind != JsonValueKind.Object || filters.EnumerateObject().Any(x => x.Name != "season")) throw Invalid();
                if (filters.TryGetProperty("season", out var year)
                    && !(year.ValueKind == JsonValueKind.Number && year.TryGetInt32(out var n) && n == 2026
                        || year.ValueKind == JsonValueKind.String && year.GetString() == "2026")) throw Invalid();
            }
            var source = root.GetProperty("standings");
            if (source.ValueKind != JsonValueKind.Array || source.GetArrayLength() is < 1 or > 32) throw Invalid();
            var tables = source.EnumerateArray().Where(x => x.GetProperty("type").GetString() == "TOTAL").ToArray();
            if (tables.Length != 1 || tables[0].GetProperty("stage").GetString() != "REGULAR_SEASON"
                || tables[0].GetProperty("group").ValueKind != JsonValueKind.Null) throw Invalid();
            var rows = tables[0].GetProperty("table");
            if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() != 20) throw Invalid();
            var standings = rows.EnumerateArray().Select(x => new ReconciliationStanding
            {
                TeamId = Positive(x.GetProperty("team").GetProperty("id")), Position = x.GetProperty("position").GetInt32(),
                Played = x.GetProperty("playedGames").GetInt32(), Wins = x.GetProperty("won").GetInt32(),
                Draws = x.GetProperty("draw").GetInt32(), Losses = x.GetProperty("lost").GetInt32(),
                GoalsFor = x.GetProperty("goalsFor").GetInt32(), GoalsAgainst = x.GetProperty("goalsAgainst").GetInt32(),
                GoalDifference = x.GetProperty("goalDifference").GetInt32(), Points = x.GetProperty("points").GetInt32()
            }).ToArray();
            return Normalize(Envelope("standings", season, requestStarted, retrieved, serverDate) with { Standings = standings });
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or FormatException or KeyNotFoundException or OverflowException)
        { throw Invalid(); }
    }

    private static ObservationArtifactV2 Envelope(string kind, JsonElement season, DateTimeOffset start, DateTimeOffset end, DateTimeOffset? server) => new()
    {
        SchemaVersion = 2, Kind = kind, Provider = "football-data.org", CompetitionCode = "PL", CompetitionId = 2021,
        SeasonId = 2502, QueryYear = 2026, SeasonStartDate = season.GetProperty("startDate").GetString()!, SeasonEndDate = season.GetProperty("endDate").GetString()!,
        TableType = "TOTAL", Scope = "REGULAR_SEASON", Stage = "REGULAR_SEASON", Group = null,
        SourceEndpoint = kind == "matches" ? "competition-matches-season" : "competition-standings-season", ScopePolicy = "PL-2026-TOTAL-1",
        RequestStartedAtUtc = Format(start), RetrievedAtUtc = Format(end), ServerDateUtc = server.HasValue ? Format(server.Value) : null,
        Matches = null, Standings = null, ReportedCount = null, ReportedPlayed = null
    };

    private static ObservationArtifactV2 Normalize(ObservationArtifactV2 a)
    {
        if (a is null || a.SchemaVersion != 2 || a.Kind is not ("matches" or "standings") || a.Provider != "football-data.org"
            || a.CompetitionCode != "PL" || a.CompetitionId != 2021 || a.SeasonId != 2502 || a.QueryYear != 2026
            || a.TableType != "TOTAL" || a.Scope != "REGULAR_SEASON" || a.Stage != "REGULAR_SEASON" || a.Group is not null
            || a.ScopePolicy != "PL-2026-TOTAL-1" || a.SourceEndpoint != (a.Kind == "matches" ? "competition-matches-season" : "competition-standings-season")) throw Invalid();
        if (!DateOnly.TryParseExact(a.SeasonStartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var seasonStart)
            || !DateOnly.TryParseExact(a.SeasonEndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var seasonEnd)
            || seasonStart.Year != 2026 || seasonEnd.Year != 2027 || seasonEnd <= seasonStart) throw Invalid();
        var start = Utc(a.RequestStartedAtUtc); var end = Utc(a.RetrievedAtUtc);
        if (end < start || end - start > TimeSpan.FromMinutes(5)
            || a.ServerDateUtc is not null && (Utc(a.ServerDateUtc) - end).Duration() > TimeSpan.FromMinutes(5)) throw Invalid();
        if (a.Kind == "matches")
        {
            if (a.Standings is not null || a.Matches is null || a.Matches.Length is < 1 or > 380
                || a.ReportedCount != a.Matches.Length || a.ReportedPlayed is null or < 0 or > 380) throw Invalid();
            var ids = new HashSet<int>(); var pairs = new HashSet<(int, int)>(); var teams = new HashSet<int>();
            foreach (var m in a.Matches)
            {
                if (m is null || m.MatchId <= 0 || m.HomeTeamId <= 0 || m.AwayTeamId <= 0 || m.HomeTeamId == m.AwayTeamId
                    || m.Stage != "REGULAR_SEASON" || m.Group is not null || !ids.Add(m.MatchId) || !pairs.Add((m.HomeTeamId, m.AwayTeamId))) throw Invalid();
                teams.Add(m.HomeTeamId); teams.Add(m.AwayTeamId);
                ValidateField(m.Kickoff, "timestamp"); ValidateField(m.Status, "status"); ValidateField(m.HomeGoals, "goals");
                ValidateField(m.AwayGoals, "goals"); ValidateField(m.Duration, "duration"); ValidateField(m.ProviderUpdated, "timestamp");
                if (m.ProviderUpdated.State == "Value" && Utc(m.ProviderUpdated.Value!) > end) throw Invalid();
                if (m.Status.Value == "FINISHED" && m.Kickoff.State == "Value" && Utc(m.Kickoff.Value!) > end) throw Invalid();
            }
            var finished = a.Matches.Count(x => x.Status.Value == "FINISHED");
            var unknown = a.Matches.Count(x => x.Status.State != "Value");
            if (teams.Count > 20 || a.ReportedPlayed < finished || a.ReportedPlayed > finished + unknown) throw Invalid();
        }
        else
        {
            if (a.Matches is not null || a.ReportedCount is not null || a.ReportedPlayed is not null || a.Standings is null || a.Standings.Length != 20) throw Invalid();
            var teams = new HashSet<int>(); var positions = new HashSet<int>();
            foreach (var row in a.Standings)
                if (row is null || row.TeamId <= 0 || !teams.Add(row.TeamId) || row.Position is < 1 or > 20 || !positions.Add(row.Position)
                    || row.Played is < 0 or > 38 || row.Wins < 0 || row.Draws < 0 || row.Losses < 0 || row.GoalsFor < 0 || row.GoalsAgainst < 0
                    || (long)row.Played != (long)row.Wins + row.Draws + row.Losses || (long)row.GoalDifference != (long)row.GoalsFor - row.GoalsAgainst) throw Invalid();
        }
        return a with { RequestStartedAtUtc = Format(start), RetrievedAtUtc = Format(end), ServerDateUtc = a.ServerDateUtc is null ? null : Format(Utc(a.ServerDateUtc)),
            Matches = a.Matches?.OrderBy(x => x.MatchId).ToArray(), Standings = a.Standings?.OrderBy(x => x.TeamId).ToArray() };
    }

    private static FieldObservation Field(JsonElement value, string type)
    {
        if (value.ValueKind == JsonValueKind.Undefined) return new() { State = "Missing", Value = null, ReasonCode = null };
        if (value.ValueKind == JsonValueKind.Null) return new() { State = "Null", Value = null, ReasonCode = null };
        string? normalized = null;
        if (type == "goals" && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var goals) && goals >= 0)
            normalized = goals.ToString(CultureInfo.InvariantCulture);
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString();
            if (type == "status" && ReconciliationArtifactCodec.KnownStatuses.Contains(text!)) normalized = text;
            if (type == "duration" && text == "REGULAR") normalized = text;
            if (type == "timestamp") { try { normalized = Format(Utc(text!)); } catch (FormatException) { } }
        }
        return normalized is null ? new() { State = "Unsupported", Value = null, ReasonCode = "unsupported_value" }
            : new() { State = "Value", Value = normalized, ReasonCode = null };
    }

    private static void ValidateField(FieldObservation? field, string type)
    {
        if (field is null || field.State is not ("Missing" or "Null" or "Value" or "Unsupported")) throw Invalid();
        if (field.State == "Unsupported") { if (field.Value is not null || field.ReasonCode != "unsupported_value") throw Invalid(); return; }
        if (field.ReasonCode is not null || field.State != "Value" && field.Value is not null || field.State == "Value" && field.Value is null) throw Invalid();
        if (field.State != "Value") return;
        var valid = type switch
        {
            "goals" => int.TryParse(field.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var goals) && goals >= 0 && goals.ToString(CultureInfo.InvariantCulture) == field.Value,
            "status" => ReconciliationArtifactCodec.KnownStatuses.Contains(field.Value!),
            "duration" => field.Value == "REGULAR",
            _ => Format(Utc(field.Value!)) == field.Value
        };
        if (!valid) throw Invalid();
    }

    // A malformed/null parent cannot establish a child's explicit null or absence.
    // Preserve it as unsupported instead of silently manufacturing a child observation.
    private static JsonElement Child(JsonElement parent, string member)
    {
        if (parent.ValueKind == JsonValueKind.Undefined) return default;
        if (parent.ValueKind != JsonValueKind.Object) return JsonSerializer.SerializeToElement(false);
        return parent.TryGetProperty(member, out var value) ? value : default;
    }
    private static void Competition(JsonElement value)
    { if (value.GetProperty("id").GetInt32() != 2021 || value.GetProperty("code").GetString() != "PL") throw Invalid(); }
    private static void Season(JsonElement value)
    {
        if (value.GetProperty("id").GetInt32() != 2502
            || !DateOnly.TryParseExact(value.GetProperty("startDate").GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || !DateOnly.TryParseExact(value.GetProperty("endDate").GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
            || start.Year != 2026 || end.Year != 2027 || end <= start) throw Invalid();
    }
    private static int Positive(JsonElement value) => value.TryGetInt32(out var n) && n > 0 ? n : throw Invalid();
    private static DateTimeOffset Utc(string value) => ReconciliationArtifactCodec.Utc(value);
    private static string Format(DateTimeOffset value) => value.Offset == TimeSpan.Zero ? value.ToString("O", CultureInfo.InvariantCulture) : throw Invalid();
    private static JsonDocument Document(string json, int maximum)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > maximum) throw Invalid();
        var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        if (document.RootElement.ValueKind != JsonValueKind.Object || Duplicate(document.RootElement)) { document.Dispose(); throw Invalid(); }
        return document;
    }
    private static bool Duplicate(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject()) if (!names.Add(property.Name) || Duplicate(property.Value)) return true;
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) if (Duplicate(item)) return true;
        return false;
    }
    private static FormatException Invalid() => new("Invalid sanitized version-2 observation artifact.");
}
