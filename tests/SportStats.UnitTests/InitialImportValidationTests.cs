using System.Text.Json.Nodes;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.InitialImport;
using SportStats.Infrastructure.FootballData;
using Xunit;

namespace SportStats.UnitTests;

public sealed class InitialImportValidationTests
{
    private const string Competition = """{"id":2021,"code":"PL","name":"Premier League"}""";
    private const string Season = """{"id":2502,"startDate":"2026-08-21","endDate":"2027-05-30"}""";
    private static string CompetitionJson => $$$$"""{"id":2021,"code":"PL","name":"Premier League","currentSeason":{{{{Season}}}}}""";
    private static string TeamsJson => $$$$"""{"count":2,"competition":{{{{Competition}}}},"season":{{{{Season}}}},"teams":[{"id":57,"name":"Home"},{"id":65,"name":"Away"}]}""";
    private static JsonObject Matches() => JsonNode.Parse($$$$"""{"competition":{{{{Competition}}}},"resultSet":{"count":1},"matches":[{"id":560542,"competition":{{{{Competition}}}},"season":{{{{Season}}}},"homeTeam":{"id":57,"name":"Home"},"awayTeam":{"id":65,"name":"Away"},"utcDate":"2026-08-21T19:00:00Z","status":"TIMED","matchday":1,"score":{"duration":"REGULAR","fullTime":{"home":null,"away":null}}}]}""")!.AsObject();
    private static InitialImportBundle Normalize(JsonObject matches, string? teams = null, string? competition = null)
    {
        var normalizer = new FootballDataNormalizer();
        return new InitialImportValidator(normalizer, normalizer).Normalize(competition ?? CompetitionJson,
            teams ?? TeamsJson, matches.ToJsonString(), 2026, new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void ValidBundleKeepsExactProviderIdentitiesAndSymbolicParents()
    {
        var bundle = Normalize(Matches());
        var batch = bundle.ToBatch(Guid.NewGuid());
        Assert.Equal("football-data.org", bundle.Competition.Identity.ProviderKey);
        Assert.Equal("competition:PL", bundle.Teams[0].Identity.IdentityScope);
        Assert.Equal("competition:PL/season:2026", bundle.Matches[0].Identity.IdentityScope);
        Assert.Equal("560542", Assert.Single(batch.Matches).Identity.ExternalId);
        Assert.Equal(2, batch.Teams.Count);
    }

    [Theory]
    [InlineData("IN_PLAY")]
    [InlineData("PAUSED")]
    [InlineData("SUSPENDED")]
    [InlineData("CANCELLED")]
    [InlineData("AWARDED")]
    [InlineData("FUTURE_STATUS")]
    [InlineData(" timed ")]
    public void UnsupportedStatusIsRejected(string status)
    {
        var payload = Matches(); payload["matches"]![0]!["status"] = status;
        AssertInvalid("match.statusScoreContract", payload);
    }

    [Theory]
    [InlineData("homeTeam", 999)]
    [InlineData("awayTeam", 57)]
    public void MissingOrSelfParticipantIsRejected(string team, int id)
    {
        var payload = Matches(); payload["matches"]![0]![team]!["id"] = id;
        Assert.Throws<FormatException>(() => Normalize(payload));
    }

    [Fact]
    public void DuplicateTeamIdentityIsRejected()
    {
        var teams = JsonNode.Parse(TeamsJson)!; teams["teams"]![1]!["id"] = 57;
        Assert.Throws<FormatException>(() => Normalize(Matches(), teams.ToJsonString()));
    }

    [Fact]
    public void CrossResponseSeasonDriftIsRejected()
    {
        var teams = JsonNode.Parse(TeamsJson)!; teams["season"]!["id"] = 999;
        Assert.Throws<FormatException>(() => Normalize(Matches(), teams.ToJsonString()));
    }

    [Theory]
    [InlineData("PD")]
    [InlineData("BL1")]
    [InlineData("SA")]
    [InlineData("pl")]
    [InlineData(" PL")]
    public void UnreviewedLeagueConfigurationFailsClosed(string code) =>
        Assert.Throws<ArgumentException>(() => InitialImportProfile.Select(code));

    [Fact]
    public void FinishedZeroScoreIsPreserved()
    {
        var payload = Matches(); var match = payload["matches"]![0]!;
        match["status"] = "FINISHED"; match["score"]!["fullTime"]!["home"] = 0; match["score"]!["fullTime"]!["away"] = 2;
        var result = Assert.Single(Normalize(payload).Matches);
        Assert.Equal(0, result.HomeGoals.Value); Assert.Equal(2, result.AwayGoals.Value);
    }

    [Fact]
    public void MissingScoreNeverBecomesZero()
    {
        var payload = Matches(); var match = payload["matches"]![0]!;
        match["status"] = "FINISHED"; match["score"]!["fullTime"]!.AsObject().Remove("home");
        match["score"]!["fullTime"]!["away"] = 2;
        Assert.Throws<FormatException>(() => Normalize(payload));
    }

    // I1 (P5-4): the full accepted and refused matrix for status, score and duration.
    private static JsonObject Fixture(string status, int? home, int? away, string duration)
    {
        var payload = Matches(); var match = payload["matches"]![0]!.AsObject();
        match["status"] = status;
        var score = match["score"]!.AsObject();
        score["fullTime"]!["home"] = home; score["fullTime"]!["away"] = away;
        switch (duration)
        {
            case "<absent>": score.Remove("duration"); break;
            case "<null>": score["duration"] = null; break;
            default: score["duration"] = duration; break;
        }
        return payload;
    }

    [Theory]
    [InlineData("SCHEDULED", "REGULAR", SportStats.Domain.Football.FootballMatchStatus.Scheduled)]
    [InlineData("SCHEDULED", "<absent>", SportStats.Domain.Football.FootballMatchStatus.Scheduled)]
    [InlineData("SCHEDULED", "<null>", SportStats.Domain.Football.FootballMatchStatus.Scheduled)]
    [InlineData("TIMED", "REGULAR", SportStats.Domain.Football.FootballMatchStatus.Scheduled)]
    [InlineData("TIMED", "<absent>", SportStats.Domain.Football.FootballMatchStatus.Scheduled)]
    [InlineData("TIMED", "<null>", SportStats.Domain.Football.FootballMatchStatus.Scheduled)]
    [InlineData("POSTPONED", "REGULAR", SportStats.Domain.Football.FootballMatchStatus.Postponed)]
    [InlineData("POSTPONED", "<absent>", SportStats.Domain.Football.FootballMatchStatus.Postponed)]
    [InlineData("POSTPONED", "<null>", SportStats.Domain.Football.FootballMatchStatus.Postponed)]
    public void NonFinishedWithNullScoresIsAccepted(string status, string duration, SportStats.Domain.Football.FootballMatchStatus expected)
    {
        var match = Assert.Single(Normalize(Fixture(status, null, null, duration)).Matches);
        Assert.Equal(expected, match.Status);
        Assert.Equal(status, match.ProviderStatus);
        Assert.Null(match.HomeGoals.Value); Assert.Null(match.AwayGoals.Value);
    }

    [Theory]
    [InlineData("SCHEDULED", 1, 0)]
    [InlineData("SCHEDULED", 0, 0)]
    [InlineData("SCHEDULED", 1, null)]
    [InlineData("SCHEDULED", null, 0)]
    [InlineData("TIMED", 0, 0)]
    [InlineData("TIMED", 2, null)]
    [InlineData("POSTPONED", 0, 0)]
    [InlineData("POSTPONED", null, 1)]
    public void NonFinishedWithAnyScoreIsRejected(string status, int? home, int? away) =>
        AssertInvalid("match.statusScoreContract", Fixture(status, home, away, "REGULAR"));

    [Theory]
    [InlineData("SCHEDULED", "EXTRA_TIME")]
    [InlineData("TIMED", "PENALTY_SHOOTOUT")]
    [InlineData("POSTPONED", "EXTRA_TIME")]
    [InlineData("POSTPONED", "regular")]
    public void NonFinishedWithOtherDurationIsRejected(string status, string duration)
    {
        AssertInvalid("match.score.duration", Fixture(status, null, null, duration));
    }

    [Theory]
    [InlineData("<absent>")]
    [InlineData("<null>")]
    [InlineData("EXTRA_TIME")]
    [InlineData("PENALTY_SHOOTOUT")]
    public void FinishedWithoutRegularDurationIsRejected(string duration) =>
        AssertInvalid("match.score.duration", Fixture("FINISHED", 2, 1, duration));

    [Theory]
    [InlineData(2, 1)]
    [InlineData(0, 0)]
    public void FinishedWithBothScoresAndRegularIsAccepted(int home, int away)
    {
        var match = Assert.Single(Normalize(Fixture("FINISHED", home, away, "REGULAR")).Matches);
        Assert.Equal(SportStats.Domain.Football.FootballMatchStatus.Finished, match.Status);
        Assert.Equal(home, match.HomeGoals.Value); Assert.Equal(away, match.AwayGoals.Value);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(2, null)]
    public void FinishedWithoutBothScoresIsRejected(int? home, int? away) =>
        AssertInvalid("match.statusScoreContract", Fixture("FINISHED", home, away, "REGULAR"));

    /// <summary>Normalizes a fixed valid payload, so the validator's own reading of the raw score is what is tested:
    /// the real normalizer refuses a missing score first and would hide it.</summary>
    private sealed class FixedNormalizer(string matches) : IFootballPayloadNormalizer, IFootballMatchObservationNormalizer
    {
        private readonly FootballDataNormalizer inner = new();
        public NormalizedCompetitionSeason NormalizeCompetition(string json, int queryYear) => inner.NormalizeCompetition(json, queryYear);
        public NormalizedTeams NormalizeTeams(string json, int queryYear) => inner.NormalizeTeams(json, queryYear);
        public NormalizedMatches NormalizeMatches(string json, int queryYear) => inner.NormalizeMatches(matches, queryYear);
        public MatchProviderObservations NormalizeMatchObservations(string json, int queryYear, DateTime retrievedAtUtc) =>
            inner.NormalizeMatchObservations(matches, queryYear, retrievedAtUtc);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("null")]
    [InlineData("array")]
    public void MissingScoreObjectIsASanitizedFailure(string shape)
    {
        var payload = Matches(); var match = payload["matches"]![0]!.AsObject();
        if (shape == "missing") match.Remove("score"); else match["score"] = shape == "null" ? null : new JsonArray();
        var normalizer = new FixedNormalizer(Matches().ToJsonString());
        var error = Assert.Throws<FormatException>(() => new InitialImportValidator(normalizer, normalizer).Normalize(CompetitionJson,
            TeamsJson, payload.ToJsonString(), 2026, new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Equal("Invalid import field: match.score.", error.Message);
    }

    private static void AssertInvalid(string field, JsonObject payload) =>
        Assert.Equal("Invalid import field: " + field + ".", Assert.Throws<FormatException>(() => Normalize(payload)).Message);

    [Fact]
    public void MissingUtcDateIsRejected()
    {
        var payload = Fixture("SCHEDULED", null, null, "<absent>"); payload["matches"]![0]!.AsObject().Remove("utcDate");
        Assert.Equal("Invalid provider field: match.utcDate.", Assert.Throws<FormatException>(() => Normalize(payload)).Message);
    }

    [Fact]
    public void KickoffOutsideTheSeasonIsStillRejected()
    {
        var payload = Fixture("POSTPONED", null, null, "<null>"); payload["matches"]![0]!["utcDate"] = "2027-08-01T12:00:00Z";
        AssertInvalid("match.relationships", payload);
    }
}
