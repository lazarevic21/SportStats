using System.Text.Json.Nodes;
using SportStats.Application.Football.Ingestion;
using SportStats.Domain.Football;
using SportStats.Infrastructure.FootballData;
using Xunit;

namespace SportStats.UnitTests;

public sealed class SourcePreservingMatchProjectionTests
{
    private static readonly DateTime Captured = new(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly SourceCaptureMetadata Capture = new(Captured.AddSeconds(-3), Captured);
    private static JsonObject Payload() => JsonNode.Parse("""
        {"competition":{"id":2021,"code":"PL"},"matches":[{
        "id":123,"competition":{"id":2021,"code":"PL"},
        "season":{"id":2502,"startDate":"2026-08-21","endDate":"2027-05-30"},
        "homeTeam":{"id":57},"awayTeam":{"id":65},"stage":"REGULAR_SEASON","group":null,
        "utcDate":"2026-10-20T12:00:00Z","status":"FINISHED",
        "score":{"duration":"REGULAR","fullTime":{"home":0,"away":2}}}]}
        """)!.AsObject();
    private static JsonObject Match(JsonObject source) => source["matches"]![0]!.AsObject();
    private static SourcePreservingMatch Project(JsonObject source) => Assert.Single(
        SourcePreservingMatchProjection.Project(source.ToJsonString(), Capture).Matches);

    [Fact]
    public void MissingNullZeroAndUnsupportedRemainDistinct()
    {
        var source = Payload();
        var fullTime = Match(source)["score"]!["fullTime"]!.AsObject();
        Assert.Equal("0", Project(source).HomeGoals.Value);
        fullTime.Remove("home");
        Assert.Equal(SourceFieldPresence.Missing, Project(source).HomeGoals.Presence);
        Assert.Null(Project(source).HomeGoals.Value);
        fullTime["home"] = null;
        Assert.Equal(SourceFieldPresence.Null, Project(source).HomeGoals.Presence);
        Assert.Null(Project(source).HomeGoals.Value);
        fullTime["home"] = "untrusted secret source text";
        Assert.Equal(SourceFieldPresence.Unsupported, Project(source).HomeGoals.Presence);
        Assert.Null(Project(source).HomeGoals.Value);
    }

    [Theory]
    [InlineData("score")]
    [InlineData("fullTime")]
    public void NullContainersDoNotInventNullChildEvidence(string container)
    {
        var source = Payload();
        var parent = container == "score" ? Match(source) : Match(source)["score"]!.AsObject();
        parent[container] = null;
        Assert.Equal(SourceFieldPresence.Unsupported, Project(source).HomeGoals.Presence);
        parent.Remove(container);
        Assert.Equal(SourceFieldPresence.Missing, Project(source).HomeGoals.Presence);
    }

    [Theory]
    [InlineData("utcDate")]
    [InlineData("status")]
    [InlineData("stage")]
    [InlineData("group")]
    [InlineData("lastUpdated")]
    public void EveryMetadataFieldPreservesMissingAndNull(string member)
    {
        var source = Payload();
        Match(source).Remove(member);
        Assert.Equal(SourceFieldPresence.Missing, Field(Project(source), member).Presence);
        Match(source)[member] = null;
        Assert.Equal(SourceFieldPresence.Null, Field(Project(source), member).Presence);
    }

    [Theory]
    [InlineData("home")]
    [InlineData("away")]
    [InlineData("duration")]
    [InlineData("utcDate")]
    public void FinishedStructuralEvidenceRequiresCompleteBundle(string member)
    {
        var source = Payload();
        Assert.True(Project(source).HasCompleteFinishedFields);
        var parent = member is "home" or "away" ? Match(source)["score"]!["fullTime"]!.AsObject()
            : member == "duration" ? Match(source)["score"]!.AsObject() : Match(source);
        parent[member] = null;
        Assert.False(Project(source).HasCompleteFinishedFields);
    }

    [Fact]
    public void UnfinishedNullFieldsAreStoredWithoutAcceptanceOrFabricatedRevisions()
    {
        var source = Payload();
        Match(source)["status"] = "TIMED";
        Match(source)["score"]!["duration"] = null;
        Match(source)["score"]!["fullTime"]!["home"] = null;
        var observation = SourcePreservingMatchProjection.Project(source.ToJsonString(), Capture);
        Assert.Same(Capture, observation.Capture);
        Assert.Null(observation.Capture.ProviderRevisionId);
        Assert.Null(observation.Capture.ProviderObservationId);
        Assert.False(Assert.Single(observation.Matches).HasCompleteFinishedFields);
        Assert.Equal(SourceFieldPresence.Null, observation.Matches[0].HomeGoals.Presence);
        Assert.Equal("competition:PL/season:2026", observation.Matches[0].Identity.IdentityScope);
    }

    [Fact]
    public void InvalidOrConflictingProviderIdentitiesFailWithoutRawDiagnostics()
    {
        var source = Payload();
        Match(source)["awayTeam"]!["id"] = 57;
        Assert.Throws<FormatException>(() => Project(source));
        source = Payload();
        Match(source)["season"]!["id"] = 999;
        Assert.Throws<FormatException>(() => Project(source));
        source = Payload();
        Match(source).Remove("homeTeam");
        Assert.Throws<FormatException>(() => Project(source));
        source = Payload();
        source["matches"]!.AsArray().Add(Match(source).DeepClone());
        Assert.Throws<FormatException>(() => Project(source));
    }

    [Fact]
    public void CaptureTimesMustBeUtcAndOrderedButDoNotImplyFreshness()
    {
        Assert.Throws<ArgumentException>(() => SourcePreservingMatchProjection.Project(Payload().ToJsonString(),
            new(Captured, Captured.AddSeconds(-1))));
        var actual = new SourceCaptureMetadata(Captured.AddHours(-1), Captured, Captured.AddDays(-1), "real-observation", "real-revision");
        Assert.Equal(actual, SourcePreservingMatchProjection.Project(Payload().ToJsonString(), actual).Capture);
    }

    [Fact]
    public void UnsupportedDurationAndStatusNeverBecomeFinishedEvidence()
    {
        var source = Payload();
        Match(source)["score"]!["duration"] = "EXTRA_TIME";
        Assert.Equal(SourceFieldPresence.Unsupported, Project(source).Duration.Presence);
        Assert.False(Project(source).HasCompleteFinishedFields);
        Match(source)["status"] = "NEW_PROVIDER_STATUS";
        Assert.Equal(SourceFieldPresence.Unsupported, Project(source).Status.Presence);
    }

    [Fact]
    public void ProviderIdentityAndSeasonContractsMatchExistingNormalizer()
    {
        var source = Payload();
        source["competition"]!["name"] = "Premier League";
        source["resultSet"] = new JsonObject { ["count"] = 1 };
        Match(source)["competition"]!["name"] = "Premier League";
        Match(source)["homeTeam"]!["name"] = "Home";
        Match(source)["awayTeam"]!["name"] = "Away";
        var existing = Assert.Single(new FootballDataNormalizer().NormalizeMatches(source.ToJsonString(), 2026).Matches);
        var projected = Project(source);
        Assert.Equal(existing.Identity, projected.Identity);
        Assert.Equal(existing.Season, projected.Season);
        Assert.Equal(existing.HomeTeam, projected.HomeTeam);
        Assert.Equal(existing.AwayTeam, projected.AwayTeam);
    }

    [Fact]
    public void ConflictingQueryYearAndDuplicateMembersAreRejected()
    {
        var source = Payload();
        source["filters"] = new JsonObject { ["season"] = 2025 };
        Assert.Throws<FormatException>(() => Project(source));
        source["filters"]!["season"] = 2026;
        Assert.True(Project(source).HasCompleteFinishedFields);
        Assert.Throws<FormatException>(() => SourcePreservingMatchProjection.Project(
            source.ToJsonString().Replace("\"id\":123", "\"id\":123,\"id\":124", StringComparison.Ordinal), Capture));
    }

    private static SourceObservedField Field(SourcePreservingMatch match, string member) => member switch
    {
        "utcDate" => match.KickoffUtc, "status" => match.Status, "stage" => match.Stage,
        "group" => match.Group, _ => match.ProviderUpdatedAtUtc
    };
}
