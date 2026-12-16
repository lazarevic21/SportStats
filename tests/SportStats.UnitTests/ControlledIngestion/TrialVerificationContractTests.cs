using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SportStats.ControlledIngestion;
using SportStats.Domain.Football;
using SportStats.Infrastructure.Persistence.CombinedIngestion;
using Xunit;

namespace SportStats.UnitTests.ControlledIngestion;

/// <summary>Offline checks of docs/sql/p5-7-trial-verification-contract.sql: what it assumes about the retained evidence, and
/// which tables it reads. The SQL itself is not executed here.</summary>
public sealed class TrialVerificationContractTests
{
    private static string Sql() => Document("sql", "p5-7-trial-verification-contract.sql");

    /// <summary>Line endings are normalized: a checkout may write CRLF. The runbook itself checks the exact bytes.</summary>
    private static string Document(params string[] path)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SportStats.slnx"))) directory = directory.Parent;
        return File.ReadAllText(Path.Combine([directory!.FullName, "docs", .. path])).Replace("\r\n", "\n");
    }

    private static string Code() => Regex.Replace(Sql(), "--[^\n]*", "");

    private static HashSet<string> Quoted(string after)
    {
        var code = Code();
        var start = code.IndexOf(after, StringComparison.Ordinal);
        Assert.True(start >= 0, after);
        var list = code[(start + after.Length)..];
        return Regex.Matches(list[..list.IndexOf(')')], "'([^']*)'").Select(x => x.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    }

    private static CombinedIngestionCapture Capture()
    {
        var captures = new SyntheticCaptures();
        var start = SyntheticCaptures.Start.AddTicks(1234567);
        return CombinedIngestionCapturePreparation.Prepare(new(Guid.NewGuid(), Guid.NewGuid(), "k", 0, captures.MatchesJson,
            new(start, start.AddSeconds(1), SyntheticCaptures.Start), captures.StandingsJson, new(start, start.AddSeconds(1), SyntheticCaptures.Start)));
    }

    private static IEnumerable<(string? Key, string? Text)> Walk(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(x => Walk(x.Value).Prepend((x.Name, null))),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Walk),
        JsonValueKind.String => [(null, element.GetString())],
        _ => []
    };

    [Fact]
    public void TheAllowlistsAcceptRealEvidenceAndRefuseANameOrAUrl()
    {
        var keys = Quoted("WHERE k NOT IN (");
        var words = Quoted("AND (n #>> '{}') NOT IN (");
        var pattern = Regex.Match(Code(), "!~ '([^']+)'").Groups[1].Value;
        bool Allowed(string text) => Regex.IsMatch(text, pattern) || words.Contains(text);
        var capture = Capture();
        foreach (var observation in new[] { capture.MatchesCapture.Observation, capture.StandingsCapture.Observation })
        {
            using var document = JsonDocument.Parse(observation);
            foreach (var (key, text) in Walk(document.RootElement))
            {
                if (key is not null) Assert.Contains(key, keys);
                if (text is not null) Assert.True(Allowed(text), text);
            }
        }
        foreach (var text in new[] { SyntheticCaptures.TeamName(1), "Arsenal FC", "https://api.football-data.org/v4/competitions/PL", "127.0.0.1", "X-Auth-Token" })
            Assert.False(Allowed(text), text);
    }

    [Fact]
    public void TheEvidenceHasTheShapeTheContractReads()
    {
        var capture = Capture();
        using var matches = JsonDocument.Parse(capture.MatchesCapture.Observation);
        using var standings = JsonDocument.Parse(capture.StandingsCapture.Observation);
        var first = matches.RootElement.GetProperty("Matches")[0];
        Assert.Equal(380, matches.RootElement.GetProperty("Matches").GetArrayLength());
        Assert.Equal("1000", first.GetProperty("Identity").GetProperty("ExternalId").GetString());
        Assert.Equal("competition:PL/season:2026", first.GetProperty("Identity").GetProperty("IdentityScope").GetString());
        Assert.Equal("101", first.GetProperty("HomeTeam").GetProperty("ExternalId").GetString());
        foreach (var name in new[] { "KickoffUtc", "Status", "HomeGoals", "AwayGoals", "Duration", "Stage" })
            Assert.Equal((int)SourceFieldPresence.Value, first.GetProperty(name).GetProperty("Presence").GetInt32());
        Assert.Equal((int)SourceFieldPresence.Null, first.GetProperty("Group").GetProperty("Presence").GetInt32());
        Assert.Equal("competition-matches-season", matches.RootElement.GetProperty("Source").GetProperty("Endpoint").GetString());
        Assert.Equal(2026, matches.RootElement.GetProperty("QueryYear").GetInt32());
        foreach (var root in new[] { matches.RootElement, standings.RootElement })
            foreach (var name in new[] { "RequestStartedAtUtc", "RetrievedAtUtc" })
                Assert.EndsWith("Z", root.GetProperty("Capture").GetProperty(name).GetString());
        var row = standings.RootElement.GetProperty("Standings").GetProperty("Rows")[0];
        foreach (var name in new[] { "Position", "Played", "Wins", "Draws", "Losses", "GoalsFor", "GoalsAgainst", "GoalDifference", "Points" })
            Assert.Equal(JsonValueKind.Number, row.GetProperty(name).ValueKind);
        Assert.Equal(JsonValueKind.String, row.GetProperty("ProviderTeamId").ValueKind);
        Assert.Equal(("source-preserving-matches-v1", "source-preserving-standings-v1"), (capture.MatchesCapture.Encoding, capture.StandingsCapture.Encoding));
        Assert.Contains("'" + capture.MatchesCapture.Encoding + "'", Code());
        Assert.Contains("'" + capture.StandingsCapture.Encoding + "'", Code());
    }

    [Fact]
    public void ThePinnedPolicyValuesAndEnumsAreTheOnesTheToolWrites()
    {
        foreach (var value in new[] { EvidenceBuilder.PolicyVersion, EvidenceBuilder.ManifestVersion, EvidenceBuilder.CutoffMeaning, TargetConfiguration.Marker,
            TargetConfiguration.Database, TargetConfiguration.ReaderRole })
            Assert.Contains("'" + value + "'", Code());
        Assert.Equal(TimeSpan.FromHours(24), EvidenceBuilder.Validity);
        Assert.Equal((1, 3, 4, 1, 0), ((int)FootballMatchStatus.Scheduled, (int)FootballMatchStatus.Finished, (int)FootballMatchStatus.Postponed,
            (int)IngestionBatchOutcome.Published, (int)MatchVersionDisposition.Observed));
    }

    /// <summary>The runbook stops on a wrong hash, so a pin that was not updated after an edit must fail here first.</summary>
    [Fact]
    public void EveryHashPinnedInThePlanIsTheHashOfThisFile()
    {
        var hash = CombinedIngestionCapturePreparation.Digest(Sql());
        var pins = Regex.Matches(Document("recent-form-priority-5-controlled-capture-plan.md"),
            "p5-7-trial-verification-contract\\.sql[^\n]{0,80}?([0-9a-f]{64})").Select(x => x.Groups[1].Value);
        Assert.All(pins, x => Assert.Equal(hash, x));
    }

    [Fact]
    public void ItIsOneAsciiSelectOverTablesTheTrialReaderMayRead()
    {
        var sql = Sql();
        Assert.All(sql, x => Assert.True(x < 128 && x != '\r'));
        var code = Code();
        var bare = Regex.Replace(code, "'[^']*'", "''");
        Assert.Single(bare, x => x == ';');
        Assert.DoesNotMatch(new Regex("\\b(INSERT|UPDATE|DELETE|MERGE|TRUNCATE|CREATE|ALTER|DROP|GRANT|REVOKE|COPY|DO|CALL|SET|INTO)\\b"), bare);
        Assert.Equal([
            "football.checkpoint_matches", "football.coverage_checkpoints", "football.ingestion_batches", "football.match_external_ids",
            "football.match_versions", "football.season_ingestion_state", "football.season_teams", "football.standing_rows",
            "football.standing_snapshots", "football.team_external_ids", "platform.competition_external_ids", "platform.competitions",
            "platform.season_external_ids", "platform.seasons", "platform.sports"
        ], Regex.Matches(code, "\\b(?:football|platform)\\.[a-z_]+").Select(x => x.Value).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(Enumerable.Range(1, 21), Regex.Matches(code, "SELECT ([0-9]+), '[a-z_]+',").Select(x => int.Parse(x.Groups[1].Value)));
        Assert.Equal(bare.Count(x => x == '('), bare.Count(x => x == ')'));
    }
}
