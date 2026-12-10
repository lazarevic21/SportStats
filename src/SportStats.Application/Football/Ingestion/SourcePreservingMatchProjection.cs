using System.Globalization;
using System.Text;
using System.Text.Json;
using SportStats.Domain.Football;
using SportStats.Application.Football.Standings;

namespace SportStats.Application.Football.Ingestion;

/// <summary>Sanitized normalized scalar; unsupported source contents are deliberately not retained.</summary>
public sealed record SourceObservedField
{
    public SourceObservedField(SourceFieldPresence presence, string? value = null)
    {
        if (!Enum.IsDefined(presence) || (presence == SourceFieldPresence.Value) != (value is not null))
            throw new ArgumentException("Source presence and normalized value must agree.");
        Presence = presence;
        Value = value;
    }
    public SourceFieldPresence Presence { get; }
    public string? Value { get; }
}

/// <summary>Actual local transport facts, not provider revision, authority or effective-as-of evidence.</summary>
public sealed record SourceCaptureMetadata(DateTime RequestStartedAtUtc, DateTime RetrievedAtUtc,
    DateTime? ServerDateUtc = null, string? ProviderObservationId = null, string? ProviderRevisionId = null);

/// <summary>One source bundle. No canonical IDs, verified flags or inferred score values.</summary>
public sealed record SourcePreservingMatch(ProviderIdentity Identity, NormalizedSeason Season,
    ProviderIdentity HomeTeam, ProviderIdentity AwayTeam, SourceObservedField KickoffUtc,
    SourceObservedField Status, SourceObservedField HomeGoals, SourceObservedField AwayGoals,
    SourceObservedField Duration, SourceObservedField Stage, SourceObservedField Group,
    SourceObservedField ProviderUpdatedAtUtc)
{
    /// <summary>A necessary structural condition only; source trust still requires approved policy.</summary>
    public bool HasCompleteFinishedFields => Status.Value == "FINISHED"
        && KickoffUtc.Presence == SourceFieldPresence.Value
        && HomeGoals.Presence == SourceFieldPresence.Value && AwayGoals.Presence == SourceFieldPresence.Value
        && Duration.Value == "REGULAR";
}

public sealed record SourcePreservingMatches(ProviderIdentity Competition, int QueryYear,
    MatchObservationSource Source, SourceCaptureMetadata Capture, IReadOnlyList<SourcePreservingMatch> Matches);

/// <summary>Pure initial-profile projection. Does not approve null semantics, corrections, coverage or writes.</summary>
public static class SourcePreservingMatchProjection
{
    public const int MaximumBytes = 4 * 1024 * 1024;
    private const string Provider = FootballDataStandingsProfile.ProviderKey;
    private const string CompetitionScope = FootballDataStandingsProfile.CompetitionScope;
    private static readonly string[] TimestampFormats = ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
        "yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"];

    public static SourcePreservingMatches Project(string json, SourceCaptureMetadata capture)
    {
        ArgumentNullException.ThrowIfNull(capture);
        if (capture.RequestStartedAtUtc.Kind != DateTimeKind.Utc || capture.RetrievedAtUtc.Kind != DateTimeKind.Utc
            || capture.RetrievedAtUtc < capture.RequestStartedAtUtc
            || capture.ServerDateUtc is { Kind: not DateTimeKind.Utc })
            throw new ArgumentException("Capture requires UTC timestamps and an ordered local interval.");
        try
        {
            if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw Invalid();
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
            var root = document.RootElement;
            Competition(root.GetProperty("competition"));
            if (root.TryGetProperty("filters", out var filters))
            {
                if (filters.ValueKind != JsonValueKind.Object || filters.EnumerateObject().Any(x => x.Name != "season")) throw Invalid();
                if (filters.TryGetProperty("season", out var year)
                    && !(year.ValueKind == JsonValueKind.Number && year.TryGetInt32(out var number) && number == FootballDataStandingsProfile.QueryYear
                        || year.ValueKind == JsonValueKind.String && year.GetString() == "2026")) throw Invalid();
            }
            var source = root.GetProperty("matches");
            if (source.ValueKind != JsonValueKind.Array || source.GetArrayLength() is < 1 or > 380) throw Invalid();
            var matches = new List<SourcePreservingMatch>();
            var identities = new HashSet<string>(StringComparer.Ordinal);
            NormalizedSeason? expectedSeason = null;
            foreach (var item in source.EnumerateArray())
            {
                Competition(item.GetProperty("competition"));
                var season = Season(item.GetProperty("season"));
                expectedSeason ??= season;
                if (season != expectedSeason) throw Invalid();
                var id = Identity(item.GetProperty("id"), FootballDataStandingsProfile.SeasonScope);
                var home = Identity(item.GetProperty("homeTeam").GetProperty("id"), CompetitionScope);
                var away = Identity(item.GetProperty("awayTeam").GetProperty("id"), CompetitionScope);
                if (home == away || !identities.Add(id.ExternalId)) throw Invalid();
                var score = Child(item, "score");
                var fullTime = Child(score, "fullTime");
                matches.Add(new(id, season, home, away, Field(Child(item, "utcDate"), "timestamp"),
                    Field(Child(item, "status"), "status"), Field(Child(fullTime, "home"), "goals"),
                    Field(Child(fullTime, "away"), "goals"), Field(Child(score, "duration"), "duration"),
                    Field(Child(item, "stage"), "stage"), Field(Child(item, "group"), "group"),
                    Field(Child(item, "lastUpdated"), "timestamp")));
            }
            return new(new(Provider, CompetitionScope, FootballDataStandingsProfile.CompetitionId), FootballDataStandingsProfile.QueryYear,
                new(Provider, "competition-matches-season"), capture, matches.AsReadOnly());
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or OverflowException or ArgumentException)
        { throw Invalid(); }
    }

    private static SourceObservedField Field(JsonElement source, string type)
    {
        if (source.ValueKind == JsonValueKind.Undefined) return new(SourceFieldPresence.Missing);
        if (source.ValueKind == JsonValueKind.Null) return new(SourceFieldPresence.Null);
        string? value = null;
        if (type == "goals" && source.ValueKind == JsonValueKind.Number && source.TryGetInt32(out var goals) && goals >= 0)
            value = goals.ToString(CultureInfo.InvariantCulture);
        if (source.ValueKind == JsonValueKind.String)
        {
            var text = source.GetString();
            if (type == "status" && text is "SCHEDULED" or "TIMED" or "IN_PLAY" or "PAUSED" or "FINISHED" or "POSTPONED" or "CANCELLED" or "SUSPENDED") value = text;
            if (type == "duration" && text == "REGULAR" || type == "stage" && text == "REGULAR_SEASON") value = text;
            // This initial profile has no named groups. Non-null group tokens remain unsupported.
            if (type == "timestamp" && DateTimeOffset.TryParseExact(text, TimestampFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var timestamp) && timestamp.Offset == TimeSpan.Zero)
                value = timestamp.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        }
        return value is null ? new(SourceFieldPresence.Unsupported) : new(SourceFieldPresence.Value, value);
    }

    // Malformed or null containers cannot establish an absent or explicitly-null child field.
    private static JsonElement Child(JsonElement parent, string name) => parent.ValueKind switch
    {
        JsonValueKind.Undefined => default,
        JsonValueKind.Object => parent.TryGetProperty(name, out var value) ? value : default,
        _ => JsonSerializer.SerializeToElement(false)
    };
    private static void Competition(JsonElement competition)
    {
        if (competition.GetProperty("id").GetInt32() != 2021 || competition.GetProperty("code").GetString() != "PL") throw Invalid();
    }
    private static ProviderIdentity Identity(JsonElement value, string scope)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var id) || id <= 0) throw Invalid();
        return new(Provider, scope, id.ToString(CultureInfo.InvariantCulture));
    }
    private static NormalizedSeason Season(JsonElement season)
    {
        if (season.GetProperty("id").GetInt32() != 2502
            || !DateOnly.TryParseExact(season.GetProperty("startDate").GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || !DateOnly.TryParseExact(season.GetProperty("endDate").GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
            || start.Year != 2026 || end.Year != 2027 || end <= start) throw Invalid();
        return new(new(Provider, FootballDataStandingsProfile.SeasonScope, FootballDataStandingsProfile.SeasonId),
            FootballDataStandingsProfile.QueryYear, "2026/27", start, end);
    }
    private static FormatException Invalid() => new("Source match payload does not match the supported observation profile.");
}
