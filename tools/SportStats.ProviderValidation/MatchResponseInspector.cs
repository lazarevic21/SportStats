using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SportStats.ProviderValidation;

/// <summary>Bounded, in-memory PL 2026 observation checks. Success is not a coverage attestation.</summary>
public static class MatchResponseInspector
{
    private const int MaximumBytes = 16 * 1024 * 1024;
    private static readonly string[] Statuses =
        ["SCHEDULED", "TIMED", "IN_PLAY", "PAUSED", "FINISHED", "POSTPONED", "CANCELLED", "SUSPENDED"];
    private static readonly string[] UtcFormats =
        ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
         "yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"];

    public static async Task<bool> InspectAsync(string json, int season, TextWriter output,
        string? standingsContextJson = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (season != 2026)
        {
            await output.WriteLineAsync("matches: unsupported source profile; only PL season 2026/provider season 2502 is admitted.");
            return false;
        }
        try
        {
            using var document = Parse(json);
            var root = document.RootElement;
            var competitionValid = Competition(root);
            await output.WriteLineAsync($"competition: requested=PL; expectedId=2021; identityMatches={competitionValid}.");
            if (!Object(root, "resultSet", out var resultSet)
                || !Integer(resultSet, "count", out var reportedCount)
                || !Integer(resultSet, "played", out var reportedPlayed) || reportedPlayed < 0
                || !root.TryGetProperty("matches", out var matches) || matches.ValueKind != JsonValueKind.Array
                || matches.GetArrayLength() > 380)
            {
                await output.WriteLineAsync("matches: missing/invalid resultSet or collection; inspection limit=380.");
                return false;
            }

            var filterValid = false;
            var filterPresent = false;
            if (root.TryGetProperty("filters", out var filters))
            {
                if (filters.ValueKind != JsonValueKind.Object) filterValid = false;
                else if (filters.TryGetProperty("season", out var filterSeason))
                {
                    filterPresent = true;
                    filterValid = filterSeason.ValueKind == JsonValueKind.Number && filterSeason.TryGetInt32(out var year) && year == season
                        || filterSeason.ValueKind == JsonValueKind.String && filterSeason.GetString() == "2026";
                }
                if (filters.ValueKind == JsonValueKind.Object && filters.EnumerateObject().Any(property => property.Name != "season"))
                    filterValid = false;
            }
            await output.WriteLineAsync($"filters: seasonPresent={filterPresent}; consistent={filterValid}; season selection is required and restrictive filters are rejected.");

            var counts = new Diagnostics();
            var ids = new HashSet<int>();
            var pairs = new HashSet<(int Home, int Away)>();
            var teams = new HashSet<int>();
            var totals = new Dictionary<int, TeamTotals>();
            var statuses = Statuses.ToDictionary(value => value, _ => 0, StringComparer.Ordinal);
            (DateOnly Start, DateOnly End)? dates = null;
            foreach (var match in matches.EnumerateArray())
            {
                var previousErrors = counts.Errors;
                if (match.ValueKind != JsonValueKind.Object) { counts.InvalidObjects++; continue; }
                if (!PositiveId(match, "id", out var id)) counts.InvalidMatchIds++;
                else if (!ids.Add(id)) counts.DuplicateMatchIds++;
                if (!Competition(match)) counts.CompetitionMismatches++;
                if (!Season(match, out var start, out var end)) counts.SeasonMismatches++;
                else if (dates.HasValue && dates.Value != (start, end)) counts.SeasonMismatches++;
                else dates = (start, end);
                var kickoff = Timestamp(match, "utcDate");
                if (kickoff != FieldState.Value) counts.InvalidKickoffs++;
                if (kickoff == FieldState.Missing) counts.MissingKickoffs++;
                if (kickoff == FieldState.Null) counts.NullKickoffs++;
                if (!Text(match, "stage", "REGULAR_SEASON")
                    || !match.TryGetProperty("group", out var group) || group.ValueKind != JsonValueKind.Null)
                    counts.ScopeMismatches++;

                var participantsValid = Object(match, "homeTeam", out var homeTeam) && PositiveId(homeTeam, "id", out _)
                    && Object(match, "awayTeam", out var awayTeam) && PositiveId(awayTeam, "id", out _);
                var home = participantsValid ? match.GetProperty("homeTeam").GetProperty("id").GetInt32() : 0;
                var away = participantsValid ? match.GetProperty("awayTeam").GetProperty("id").GetInt32() : 0;
                if (!participantsValid || home == away) counts.InvalidParticipants++;
                else
                {
                    teams.Add(home); teams.Add(away);
                    if (!pairs.Add((home, away))) counts.DuplicateFixtures++;
                    totals.TryAdd(home, new()); totals.TryAdd(away, new());
                }
                var rawStatus = match.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String
                    ? status.GetString() : null;
                if (rawStatus is null || !statuses.ContainsKey(rawStatus))
                {
                    counts.UnsupportedStatuses++;
                    continue;
                }
                statuses[rawStatus]++;
                if (rawStatus != "FINISHED") { counts.ExcludedNonFinished++; continue; }

                var homeScore = Goal(match, "home", out var homeGoals);
                var awayScore = Goal(match, "away", out var awayGoals);
                if (homeScore == FieldState.Missing || awayScore == FieldState.Missing) counts.FinishedMissingScores++;
                if (homeScore == FieldState.Null || awayScore == FieldState.Null) counts.FinishedNullScores++;
                if (homeScore != FieldState.Value || awayScore != FieldState.Value) counts.FinishedUnusableScores++;
                var regular = Object(match, "score", out var score) && Text(score, "duration", "REGULAR");
                if (!regular) counts.FinishedUnverifiedDuration++;
                if (counts.Errors == previousErrors && participantsValid && home != away && kickoff == FieldState.Value && regular
                    && homeScore == FieldState.Value && awayScore == FieldState.Value)
                {
                    counts.EligibleFinished++;
                    totals[home].Add(homeGoals, awayGoals);
                    totals[away].Add(awayGoals, homeGoals);
                }
            }

            var countMatches = reportedCount == matches.GetArrayLength();
            var playedMatches = reportedPlayed == statuses["FINISHED"];
            var fixtureShape = matches.GetArrayLength() == 380 && teams.Count == 20 && pairs.Count == 380;
            await output.WriteLineAsync($"matches: observed={matches.GetArrayLength()}; reported={reportedCount}; countMatches={countMatches}; reportedPlayed={reportedPlayed}; playedMatches={playedMatches}; expectedFixtures=380; expectedTeams=20; observedTeams={teams.Count}; uniqueDirectedFixtures={pairs.Count}; fixtureShapeMatches={fixtureShape}.");
            await output.WriteLineAsync($"identity: invalidObjects={counts.InvalidObjects}; invalidMatchIds={counts.InvalidMatchIds}; duplicateMatchIds={counts.DuplicateMatchIds}; duplicateFixtures={counts.DuplicateFixtures}; invalidParticipants={counts.InvalidParticipants}; competitionMismatches={counts.CompetitionMismatches}; seasonMismatches={counts.SeasonMismatches}; scopeMismatches={counts.ScopeMismatches}.");
            await output.WriteLineAsync($"kickoff: unusable={counts.InvalidKickoffs}; missing={counts.MissingKickoffs}; null={counts.NullKickoffs}.");
            foreach (var status in Statuses) await output.WriteLineAsync($"status {status}: count={statuses[status]}.");
            await output.WriteLineAsync($"eligibility: finished={statuses["FINISHED"]}; usableFinished={counts.EligibleFinished}; excludedNonFinished={counts.ExcludedNonFinished}; unsupportedStatuses={counts.UnsupportedStatuses}; finishedUnusableScores={counts.FinishedUnusableScores}; finishedMissingScores={counts.FinishedMissingScores}; finishedNullScores={counts.FinishedNullScores}; finishedUnverifiedDuration={counts.FinishedUnverifiedDuration}.");

            var contextValid = true;
            if (standingsContextJson is null)
                await output.WriteLineAsync("standings context: not supplied; expectedTeamCount=20 only; team identities and played-result reconciliation unverified.");
            else contextValid = await CompareStandings(standingsContextJson, teams, totals, dates, output);
            var valid = competitionValid && filterValid && countMatches && playedMatches && fixtureShape && counts.Errors == 0 && contextValid;
            await output.WriteLineAsync($"matches: structurallyValid={valid}; coverage=unverified; recentForm=unavailable. Fixture counts and reconciliation are cross-checks, not proof of completeness, freshness, source authority or canonical ingestion.");
            return valid;
        }
        catch (Exception error) when (error is JsonException or FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            await output.WriteLineAsync("matches: malformed response, duplicate properties or invalid context; payload and exception details suppressed; coverage=unverified; recentForm=unavailable.");
            return false;
        }
    }

    private static async Task<bool> CompareStandings(string json, HashSet<int> teams,
        Dictionary<int, TeamTotals> observed, (DateOnly Start, DateOnly End)? matchDates, TextWriter output)
    {
        // Existing inspector diagnostics contain only allowlisted labels and aggregate values.
        // Suppress its output here so this mode has a small constant output bound.
        if (Encoding.UTF8.GetByteCount(json) > MaximumBytes
            || !await StandingsResponseInspector.InspectAsync(json, 2026, TextWriter.Null))
        {
            await output.WriteLineAsync("standings context: invalid structure; reconciliation=False.");
            return false;
        }
        using var document = Parse(json);
        var root = document.RootElement;
        var identityValid = Season(root, out var start, out var end) && matchDates.HasValue && matchDates.Value == (start, end);
        var table = root.GetProperty("standings").EnumerateArray().Single(item => Text(item, "type", "TOTAL")
            && Text(item, "stage", "REGULAR_SEASON") && item.GetProperty("group").ValueKind == JsonValueKind.Null);
        var expected = new HashSet<int>();
        var mismatchedTeams = 0;
        foreach (var row in table.GetProperty("table").EnumerateArray())
        {
            var id = row.GetProperty("team").GetProperty("id").GetInt32();
            expected.Add(id);
            var total = observed.GetValueOrDefault(id) ?? new TeamTotals();
            if (row.GetProperty("playedGames").GetInt32() != total.Played
                || row.GetProperty("won").GetInt32() != total.Wins
                || row.GetProperty("draw").GetInt32() != total.Draws
                || row.GetProperty("lost").GetInt32() != total.Losses
                || row.GetProperty("goalsFor").GetInt32() != total.GoalsFor
                || row.GetProperty("goalsAgainst").GetInt32() != total.GoalsAgainst) mismatchedTeams++;
        }
        var missingTeams = expected.Except(teams).Count();
        var unexpectedTeams = teams.Except(expected).Count();
        var valid = identityValid && expected.Count == 20 && missingTeams == 0 && unexpectedTeams == 0 && mismatchedTeams == 0;
        await output.WriteLineAsync($"standings context: identityMatches={identityValid}; expectedTeams={expected.Count}; missingTeams={missingTeams}; unexpectedTeams={unexpectedTeams}; resultTotalMismatches={mismatchedTeams}; reconciliation={valid}. Cutoff alignment remains unverified; points are not recomputed.");
        return valid;
    }

    private static JsonDocument Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw new FormatException();
        var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        if (document.RootElement.ValueKind != JsonValueKind.Object || Duplicates(document.RootElement))
        { document.Dispose(); throw new FormatException(); }
        return document;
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

    private static bool Competition(JsonElement parent) => Object(parent, "competition", out var value)
        && Integer(value, "id", out var id) && id == 2021 && Text(value, "code", "PL");
    private static bool Season(JsonElement parent, out DateOnly start, out DateOnly end)
    {
        start = end = default;
        return Object(parent, "season", out var value) && Integer(value, "id", out var id) && id == 2502
            && Date(value, "startDate", out start) && Date(value, "endDate", out end)
            && start.Year == 2026 && end.Year == 2027 && end >= start;
    }
    private static bool Date(JsonElement parent, string name, out DateOnly date)
    {
        date = default;
        return parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }
    private static FieldState Timestamp(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return FieldState.Missing;
        if (value.ValueKind == JsonValueKind.Null) return FieldState.Null;
        return value.ValueKind == JsonValueKind.String && DateTimeOffset.TryParseExact(value.GetString(), UtcFormats,
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) && date.Offset == TimeSpan.Zero
            ? FieldState.Value : FieldState.Invalid;
    }
    private static FieldState Goal(JsonElement match, string name, out int goals)
    {
        goals = default;
        if (!match.TryGetProperty("score", out var score)) return FieldState.Missing;
        if (score.ValueKind == JsonValueKind.Null) return FieldState.Null;
        if (score.ValueKind != JsonValueKind.Object) return FieldState.Invalid;
        if (!score.TryGetProperty("fullTime", out var fullTime)) return FieldState.Missing;
        if (fullTime.ValueKind == JsonValueKind.Null) return FieldState.Null;
        if (fullTime.ValueKind != JsonValueKind.Object) return FieldState.Invalid;
        if (!fullTime.TryGetProperty(name, out var value)) return FieldState.Missing;
        if (value.ValueKind == JsonValueKind.Null) return FieldState.Null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out goals) && goals >= 0 ? FieldState.Value : FieldState.Invalid;
    }
    private static bool Object(JsonElement parent, string name, out JsonElement value) =>
        parent.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;
    private static bool Text(JsonElement parent, string name, string expected) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() == expected;
    private static bool PositiveId(JsonElement parent, string name, out int value) => Integer(parent, name, out value) && value > 0;
    private static bool Integer(JsonElement parent, string name, out int value)
    {
        value = default;
        return parent.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
    }
    private enum FieldState { Missing, Null, Invalid, Value }
    private sealed class TeamTotals
    {
        public int Played, Wins, Draws, Losses;
        public long GoalsFor, GoalsAgainst;
        public void Add(int scored, int conceded)
        {
            Played++; GoalsFor += scored; GoalsAgainst += conceded;
            if (scored > conceded) Wins++; else if (scored == conceded) Draws++; else Losses++;
        }
    }
    private sealed class Diagnostics
    {
        public int InvalidObjects, InvalidMatchIds, DuplicateMatchIds, DuplicateFixtures, InvalidParticipants;
        public int CompetitionMismatches, SeasonMismatches, ScopeMismatches, InvalidKickoffs, MissingKickoffs, NullKickoffs;
        public int ExcludedNonFinished, UnsupportedStatuses, EligibleFinished;
        public int FinishedUnusableScores, FinishedMissingScores, FinishedNullScores, FinishedUnverifiedDuration;
        public int Errors => InvalidObjects + InvalidMatchIds + DuplicateMatchIds + DuplicateFixtures + InvalidParticipants
            + CompetitionMismatches + SeasonMismatches + ScopeMismatches + InvalidKickoffs + UnsupportedStatuses
            + FinishedUnusableScores + FinishedUnverifiedDuration;
    }
}
