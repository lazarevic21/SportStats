using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SportStats.ProviderValidation;

/// <summary>Minimal allowlisted observation; no names, credentials, headers or raw provider fields.</summary>
public sealed record ReconciliationArtifact
{
    public required int SchemaVersion { get; init; }
    public required string Kind { get; init; }
    public required string Provider { get; init; }
    public required string CompetitionCode { get; init; }
    public required int CompetitionId { get; init; }
    public required int QueryYear { get; init; }
    public required int SeasonId { get; init; }
    public required string SeasonStartDate { get; init; }
    public required string SeasonEndDate { get; init; }
    public required string TableType { get; init; }
    public required string Stage { get; init; }
    public required string? Group { get; init; }
    public required string RequestStartedAtUtc { get; init; }
    public required string RetrievedAtUtc { get; init; }
    public string? ServerDateUtc { get; init; }
    public ReconciliationStanding[]? Standings { get; init; }
    public ReconciliationMatch[]? Matches { get; init; }
    public int? ReportedCount { get; init; }
    public int? ReportedPlayed { get; init; }
}

public sealed record ReconciliationStanding
{
    public required int TeamId { get; init; }
    public required int Position { get; init; }
    public required int Played { get; init; }
    public required int Wins { get; init; }
    public required int Draws { get; init; }
    public required int Losses { get; init; }
    public required int GoalsFor { get; init; }
    public required int GoalsAgainst { get; init; }
    public required int GoalDifference { get; init; }
    public required int Points { get; init; }
}

public sealed record ReconciliationMatch
{
    public required int MatchId { get; init; }
    public required int HomeTeamId { get; init; }
    public required int AwayTeamId { get; init; }
    public required string KickoffUtc { get; init; }
    public required string Status { get; init; }
    public required string Stage { get; init; }
    public required string? Group { get; init; }
    public required string? Duration { get; init; }
    public required int? HomeGoals { get; init; }
    public required int? AwayGoals { get; init; }
}

/// <summary>Strict versioned schema and allowlist projection; source documents are never written.</summary>
public static class ReconciliationArtifactCodec
{
    public const int MaximumBytes = 4 * 1024 * 1024;
    public static readonly TimeSpan MaximumObservationWindow = TimeSpan.FromMinutes(5);
    internal static readonly HashSet<string> KnownStatuses =
        ["SCHEDULED", "TIMED", "IN_PLAY", "PAUSED", "FINISHED", "POSTPONED", "CANCELLED", "SUSPENDED"];
    private static readonly string[] UtcFormats =
        ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
         "yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"];
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32,
        WriteIndented = true
    };

    public static async Task<ReconciliationArtifact> FromStandingsAsync(string json,
        DateTimeOffset requestStartedAtUtc, DateTimeOffset retrievedAtUtc, DateTimeOffset? serverDateUtc = null)
    {
        ValidateProviderSize(json);
        if (!await StandingsResponseInspector.InspectAsync(json, 2026, TextWriter.Null)) throw Invalid();
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        var root = document.RootElement;
        var season = root.GetProperty("season");
        var table = root.GetProperty("standings").EnumerateArray().Single(value =>
            value.GetProperty("type").GetString() == "TOTAL"
            && value.GetProperty("stage").GetString() == "REGULAR_SEASON"
            && value.GetProperty("group").ValueKind == JsonValueKind.Null);
        var rows = table.GetProperty("table").EnumerateArray().Select(row => new ReconciliationStanding
        {
            TeamId = row.GetProperty("team").GetProperty("id").GetInt32(),
            Position = row.GetProperty("position").GetInt32(), Played = row.GetProperty("playedGames").GetInt32(),
            Wins = row.GetProperty("won").GetInt32(), Draws = row.GetProperty("draw").GetInt32(),
            Losses = row.GetProperty("lost").GetInt32(), GoalsFor = row.GetProperty("goalsFor").GetInt32(),
            GoalsAgainst = row.GetProperty("goalsAgainst").GetInt32(),
            GoalDifference = row.GetProperty("goalDifference").GetInt32(), Points = row.GetProperty("points").GetInt32()
        }).ToArray();
        var artifact = Envelope("standings", season, requestStartedAtUtc, retrievedAtUtc, serverDateUtc)
            with { Standings = rows };
        Validate(artifact);
        return artifact;
    }

    public static async Task<ReconciliationArtifact> FromMatchesAsync(string json,
        DateTimeOffset requestStartedAtUtc, DateTimeOffset retrievedAtUtc, DateTimeOffset? serverDateUtc = null)
    {
        ValidateProviderSize(json);
        if (!await MatchResponseInspector.InspectAsync(json, 2026, TextWriter.Null)) throw Invalid();
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        var root = document.RootElement;
        var source = root.GetProperty("matches").EnumerateArray().ToArray();
        var matches = source.Select(match => new ReconciliationMatch
        {
            MatchId = match.GetProperty("id").GetInt32(),
            HomeTeamId = match.GetProperty("homeTeam").GetProperty("id").GetInt32(),
            AwayTeamId = match.GetProperty("awayTeam").GetProperty("id").GetInt32(),
            KickoffUtc = Format(Utc(match.GetProperty("utcDate").GetString()!)),
            Status = match.GetProperty("status").GetString()!, Stage = "REGULAR_SEASON", Group = null,
            Duration = RegularDuration(match) ? "REGULAR" : null,
            HomeGoals = Goal(match, "home"), AwayGoals = Goal(match, "away")
        }).ToArray();
        var artifact = Envelope("matches", source[0].GetProperty("season"), requestStartedAtUtc, retrievedAtUtc, serverDateUtc)
            with { Matches = matches, ReportedCount = root.GetProperty("resultSet").GetProperty("count").GetInt32(),
                ReportedPlayed = root.GetProperty("resultSet").GetProperty("played").GetInt32() };
        Validate(artifact);
        return artifact;
    }

    public static string Serialize(ReconciliationArtifact artifact)
    {
        Validate(artifact);
        var json = JsonSerializer.Serialize(artifact, JsonOptions);
        if (Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw Invalid();
        return json;
    }

    public static ReconciliationArtifact Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw Invalid();
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        if (document.RootElement.ValueKind != JsonValueKind.Object || Duplicates(document.RootElement)) throw Invalid();
        var artifact = JsonSerializer.Deserialize<ReconciliationArtifact>(json, JsonOptions) ?? throw Invalid();
        Validate(artifact);
        return artifact;
    }

    public static async Task WriteNewAsync(string path, ReconciliationArtifact artifact,
        CancellationToken cancellationToken = default)
    {
        // Serialize and validate the entire allowlist before opening the destination.
        var bytes = Encoding.UTF8.GetBytes(Serialize(artifact));
        cancellationToken.ThrowIfCancellationRequested();
        await using var stream = new FileStream(LocalPath(path), FileMode.CreateNew, FileAccess.Write, FileShare.None,
            8192, FileOptions.Asynchronous);
        await stream.WriteAsync(bytes, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    internal static string LocalPath(string path)
    {
        // Reject network/device namespaces before opening or querying filesystem metadata.
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith(@"\\", StringComparison.Ordinal)
            || path.StartsWith("//", StringComparison.Ordinal) || path.Any(char.IsControl)) throw Invalid();
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal) || full.StartsWith("//", StringComparison.Ordinal)) throw Invalid();
        if (OperatingSystem.IsWindows())
        {
            if (full.Length < 3 || !char.IsAsciiLetter(full[0]) || full[1] != ':' || full[2] != '\\'
                || full.AsSpan(2).Contains(':')) throw Invalid();
            foreach (var segment in full[3..].Split('\\'))
            {
                var stem = segment.Split('.')[0].ToUpperInvariant();
                if (stem is "CON" or "PRN" or "AUX" or "NUL"
                    || stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal)
                        || stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] is >= '1' and <= '9') throw Invalid();
            }
        }
        return full;
    }

    internal static void Validate(ReconciliationArtifact artifact)
    {
        if (artifact is null || artifact.SchemaVersion != 1 || artifact.Kind is not ("standings" or "matches")
            || artifact.Provider != "football-data.org" || artifact.CompetitionCode != "PL" || artifact.CompetitionId != 2021
            || artifact.QueryYear != 2026 || artifact.SeasonId != 2502 || artifact.TableType != "TOTAL"
            || artifact.Stage != "REGULAR_SEASON" || artifact.Group is not null) throw Invalid();
        var start = Date(artifact.SeasonStartDate);
        var end = Date(artifact.SeasonEndDate);
        if (start.Year != 2026 || end.Year != 2027 || end < start) throw Invalid();
        var request = Utc(artifact.RequestStartedAtUtc);
        var retrieved = Utc(artifact.RetrievedAtUtc);
        if (retrieved < request || retrieved - request > MaximumObservationWindow) throw Invalid();
        if (artifact.ServerDateUtc is not null && (Utc(artifact.ServerDateUtc) - retrieved).Duration() > MaximumObservationWindow)
            throw Invalid();
        if (artifact.Kind == "standings")
        {
            if (artifact.Standings is null || artifact.Standings.Length != 20 || artifact.Matches is not null
                || artifact.ReportedCount is not null || artifact.ReportedPlayed is not null) throw Invalid();
            foreach (var row in artifact.Standings)
                if (row is null || row.TeamId <= 0 || row.Position is < 1 or > 20 || row.Played is < 0 or > 38
                    || row.Wins < 0 || row.Draws < 0 || row.Losses < 0 || row.GoalsFor < 0 || row.GoalsAgainst < 0)
                    throw Invalid();
        }
        else
        {
            if (artifact.Matches is null || artifact.Matches.Length is < 1 or > 380 || artifact.Standings is not null
                || artifact.ReportedCount is null or < 0 or > 380 || artifact.ReportedPlayed is null or < 0 or > 380) throw Invalid();
            foreach (var match in artifact.Matches)
            {
                if (match is null || match.MatchId <= 0 || match.HomeTeamId <= 0 || match.AwayTeamId <= 0
                    || match.HomeTeamId == match.AwayTeamId || !KnownStatuses.Contains(match.Status)
                    || match.Stage != "REGULAR_SEASON" || match.Group is not null
                    || match.Duration is not (null or "REGULAR") || match.HomeGoals is < 0 || match.AwayGoals is < 0)
                    throw Invalid();
                var kickoff = Utc(match.KickoffUtc);
                if (match.Status == "FINISHED" && (match.Duration != "REGULAR" || !match.HomeGoals.HasValue
                    || !match.AwayGoals.HasValue || kickoff > retrieved)) throw Invalid();
            }
        }
    }

    internal static DateTimeOffset Utc(string value)
    {
        if (!DateTimeOffset.TryParseExact(value, UtcFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var result) || result.Offset != TimeSpan.Zero) throw Invalid();
        return result;
    }

    private static DateOnly Date(string value) => DateOnly.TryParseExact(value, "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out var result) ? result : throw Invalid();
    private static string Format(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    private static ReconciliationArtifact Envelope(string kind, JsonElement season, DateTimeOffset request,
        DateTimeOffset retrieved, DateTimeOffset? serverDate) => new()
    {
        SchemaVersion = 1, Kind = kind, Provider = "football-data.org", CompetitionCode = "PL", CompetitionId = 2021,
        QueryYear = 2026, SeasonId = season.GetProperty("id").GetInt32(),
        SeasonStartDate = season.GetProperty("startDate").GetString()!, SeasonEndDate = season.GetProperty("endDate").GetString()!,
        TableType = "TOTAL", Stage = "REGULAR_SEASON", Group = null,
        RequestStartedAtUtc = Format(request), RetrievedAtUtc = Format(retrieved),
        ServerDateUtc = serverDate.HasValue ? Format(serverDate.Value) : null
    };
    private static bool RegularDuration(JsonElement match) => match.TryGetProperty("score", out var score)
        && score.ValueKind == JsonValueKind.Object && score.TryGetProperty("duration", out var duration)
        && duration.ValueKind == JsonValueKind.String && duration.GetString() == "REGULAR";
    private static int? Goal(JsonElement match, string side) => match.TryGetProperty("score", out var score)
        && score.ValueKind == JsonValueKind.Object && score.TryGetProperty("fullTime", out var fullTime)
        && fullTime.ValueKind == JsonValueKind.Object && fullTime.TryGetProperty(side, out var goal)
        && goal.ValueKind == JsonValueKind.Number && goal.TryGetInt32(out var value) && value >= 0 ? value : null;
    private static void ValidateProviderSize(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > 16 * 1024 * 1024) throw Invalid();
    }
    private static bool Duplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
                if (!names.Add(property.Name) || Duplicates(property.Value)) return true;
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) if (Duplicates(item)) return true;
        return false;
    }
    private static FormatException Invalid() => new("Invalid sanitized reconciliation artifact.");
}
