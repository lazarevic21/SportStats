using System.Text.Json.Nodes;
using SportStats.ProviderValidation;
using Xunit;

namespace SportStats.UnitTests;

public sealed class ObservationArtifactV2Tests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);
    private const string Sensitive = "private-marker-never-emit";

    [Theory]
    [InlineData("utcDate", "Kickoff")]
    [InlineData("status", "Status")]
    [InlineData("lastUpdated", "ProviderUpdated")]
    [InlineData("duration", "Duration")]
    [InlineData("home", "HomeGoals")]
    [InlineData("away", "AwayGoals")]
    public void AllFourSourcePresenceStatesRemainDistinct(string source, string target)
    {
        foreach (var state in new[] { "Missing", "Null", "Value", "Unsupported" })
        {
            var payload = Payload();
            var match = payload["matches"]![0]!.AsObject();
            var parent = source is "duration" ? match["score"]!.AsObject()
                : source is "home" or "away" ? match["score"]!["fullTime"]!.AsObject() : match;
            if (state == "Missing") parent.Remove(source);
            else if (state == "Null") parent[source] = null;
            else if (state == "Unsupported") parent[source] = Sensitive;
            else if (source == "lastUpdated") parent[source] = "2026-10-27T11:00:00Z";
            var artifact = Project(payload);
            var field = (FieldObservation)typeof(ObservationMatchV2).GetProperty(target)!.GetValue(artifact.Matches![0])!;
            Assert.Equal(state, field.State);
            if (state != "Value") Assert.Null(field.Value);
            Assert.Equal(state == "Unsupported" ? "unsupported_value" : null, field.ReasonCode);
            Assert.DoesNotContain(Sensitive, ObservationArtifactV2Codec.Serialize(artifact));
        }
    }

    [Theory]
    [InlineData("score", "Missing", "Missing")]
    [InlineData("score", "Null", "Unsupported")]
    [InlineData("score", "Invalid", "Unsupported")]
    [InlineData("fullTime", "Missing", "Missing")]
    [InlineData("fullTime", "Null", "Unsupported")]
    [InlineData("fullTime", "Invalid", "Unsupported")]
    public void ParentContainersDoNotInventChildNullOrAbsence(string container, string sourceState, string expected)
    {
        var payload = Payload();
        var match = payload["matches"]![0]!.AsObject();
        var parent = container == "score" ? match : match["score"]!.AsObject();
        if (sourceState == "Missing") parent.Remove(container);
        else parent[container] = sourceState == "Null" ? null : JsonValue.Create(Sensitive);
        var artifact = Project(payload);
        Assert.Equal(expected, artifact.Matches![0].HomeGoals.State);
        Assert.Equal(expected, artifact.Matches[0].AwayGoals.State);
        Assert.DoesNotContain(Sensitive, ObservationArtifactV2Codec.Serialize(artifact));
    }

    [Fact]
    public void IncompleteFinishedFieldsRemainObservationsWithoutInventedCoverage()
    {
        var payload = Payload();
        payload["matches"]![0]!["status"] = "FINISHED";
        payload["matches"]![0]!["score"]!["fullTime"]!.AsObject().Remove("home");
        payload["resultSet"]!["played"] = 1;
        var artifact = Project(payload);
        Assert.Equal("FINISHED", artifact.Matches![0].Status.Value);
        Assert.Equal("Missing", artifact.Matches[0].HomeGoals.State);
        Assert.DoesNotContain("verified", ObservationArtifactV2Codec.Serialize(artifact), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("competitionId")]
    [InlineData("seasonId")]
    [InlineData("queryYear")]
    [InlineData("scope")]
    [InlineData("sourceEndpoint")]
    [InlineData("schemaVersion")]
    public void InvalidArtifactIdentityAndScopeAreRejected(string field)
    {
        var node = JsonNode.Parse(ObservationArtifactV2Codec.Serialize(Project(Payload())))!;
        node[field] = field is "competitionId" or "seasonId" or "queryYear" or "schemaVersion" ? JsonValue.Create(99) : JsonValue.Create(Sensitive);
        var error = Assert.Throws<FormatException>(() => ObservationArtifactV2Codec.Parse(node.ToJsonString()));
        Assert.DoesNotContain(Sensitive, error.ToString());
        Assert.Null(error.InnerException);
    }

    [Theory]
    [InlineData("competition")]
    [InlineData("season")]
    [InlineData("participant")]
    [InlineData("scope")]
    [InlineData("duplicateFixture")]
    [InlineData("duplicatePair")]
    [InlineData("played")]
    public void InconsistentSourceIdentitiesAndCountsAreRejected(string defect)
    {
        var payload = Payload();
        var match = payload["matches"]![0]!;
        switch (defect)
        {
            case "competition": match["competition"]!["id"] = 99; break;
            case "season": match["season"]!["id"] = 99; break;
            case "participant": match["awayTeam"]!["id"] = match["homeTeam"]!["id"]!.DeepClone(); break;
            case "scope": match["stage"] = "GROUP_STAGE"; break;
            case "duplicateFixture": payload["matches"]![1]!["id"] = match["id"]!.DeepClone(); break;
            case "duplicatePair": payload["matches"]![1]!["awayTeam"]!["id"] = match["awayTeam"]!["id"]!.DeepClone(); break;
            default: payload["resultSet"]!["played"] = 80; break;
        }
        Assert.Throws<FormatException>(() => Project(payload));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"schemaVersion\":2,\"schemaVersion\":2}")]
    public void MalformedArtifactsHaveOnlySanitizedErrors(string json)
    {
        var error = Assert.Throws<FormatException>(() => ObservationArtifactV2Codec.Parse(json));
        Assert.Equal("Invalid sanitized version-2 observation artifact.", error.Message);
        Assert.Null(error.InnerException);
    }

    [Fact]
    public void UnknownMembersAndDuplicateSourceMembersAreRejected()
    {
        var artifact = JsonNode.Parse(ObservationArtifactV2Codec.Serialize(Project(Payload())))!;
        artifact["token"] = Sensitive;
        Assert.Throws<FormatException>(() => ObservationArtifactV2Codec.Parse(artifact.ToJsonString()));
        var source = Payload().ToJsonString().Replace("\"status\":\"SCHEDULED\"", "\"status\":\"SCHEDULED\",\"status\":\"FINISHED\"", StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => ObservationArtifactV2Codec.FromMatches(source, Now.AddSeconds(-1), Now));
    }

    [Fact]
    public void SerializationAndDigestIgnoreFixtureOrderButDetectFieldTampering()
    {
        var artifact = Project(Payload());
        var reversed = artifact with { Matches = artifact.Matches!.Reverse().ToArray() };
        Assert.Equal(ObservationArtifactV2Codec.Serialize(artifact), ObservationArtifactV2Codec.Serialize(reversed));
        Assert.Equal(ObservationArtifactV2Codec.ComputeDigest(artifact), ObservationArtifactV2Codec.ComputeDigest(reversed));
        var matches = artifact.Matches!.ToArray();
        matches[0] = matches[0] with { HomeGoals = matches[0].HomeGoals with { Value = "1" } };
        Assert.NotEqual(ObservationArtifactV2Codec.ComputeDigest(artifact), ObservationArtifactV2Codec.ComputeDigest(artifact with { Matches = matches }));
        Assert.Equal(ObservationArtifactV2Codec.Serialize(artifact), ObservationArtifactV2Codec.Serialize(ObservationArtifactV2Codec.Parse(ObservationArtifactV2Codec.Serialize(artifact))));
    }

    [Theory]
    [InlineData("capture")]
    [InlineData("updated")]
    [InlineData("server")]
    [InlineData("offset")]
    public void ImpossibleTimestampOrderOrNonUtcCaptureRejects(string defect)
    {
        var payload = Payload();
        if (defect == "updated") payload["matches"]![0]!["lastUpdated"] = "2026-10-28T12:00:00Z";
        Assert.Throws<FormatException>(() => ObservationArtifactV2Codec.FromMatches(payload.ToJsonString(),
            defect == "capture" ? Now.AddSeconds(1) : defect == "offset" ? Now.ToOffset(TimeSpan.FromHours(1)) : Now.AddSeconds(-1),
            Now, defect == "server" ? Now.AddHours(1) : null));
    }

    [Fact]
    public void CanonicalEncodingHasAnIndependentFixedSha256Vector()
    {
        // Independently encoded fixed-property-order JSON, UTF-8, default JSON escaping,
        // and SS-PROVIDER-OBS/2 plus LF prefix. This pins the digest format across changes.
        var source = Payload();
        var first = source["matches"]![0]!.DeepClone();
        source["matches"] = new JsonArray(first);
        source["resultSet"]!["count"] = 1;
        Assert.Equal("334c295427212210d4932e9fe522fe80a84f1070401453c2660ba520ac3bca93",
            ObservationArtifactV2Codec.ComputeDigest(Project(source)));
    }

    [Fact]
    public async Task ExistingV1WorkflowStillAdmitsItsOwnSchemaOnly()
    {
        var payload = Payload().ToJsonString();
        var v1 = await ReconciliationArtifactCodec.FromMatchesAsync(payload, Now.AddSeconds(-1), Now);
        var json = ReconciliationArtifactCodec.Serialize(v1);
        Assert.Equal(1, ReconciliationArtifactCodec.Parse(json).SchemaVersion);
        Assert.Throws<FormatException>(() => ObservationArtifactV2Codec.Parse(json));
        Assert.Throws<System.Text.Json.JsonException>(() => ReconciliationArtifactCodec.Parse(ObservationArtifactV2Codec.Serialize(Project(Payload()))));
    }

    [Fact]
    public void StandingProjectionPreservesOfficialPointsWithoutNames()
    {
        var rows = new JsonArray();
        for (var id = 1; id <= 20; id++) rows.Add(new JsonObject
        {
            ["team"] = new JsonObject { ["id"] = id, ["name"] = Sensitive }, ["position"] = id,
            ["playedGames"] = 0, ["won"] = 0, ["draw"] = 0, ["lost"] = 0,
            ["goalsFor"] = 0, ["goalsAgainst"] = 0, ["goalDifference"] = 0, ["points"] = -1
        });
        var match = Payload()["matches"]![0]!;
        var source = new JsonObject
        {
            ["competition"] = match["competition"]!.DeepClone(), ["season"] = match["season"]!.DeepClone(),
            ["standings"] = new JsonArray(new JsonObject { ["type"] = "TOTAL", ["stage"] = "REGULAR_SEASON", ["group"] = null, ["table"] = rows })
        };
        var artifact = ObservationArtifactV2Codec.FromStandings(source.ToJsonString(), Now.AddSeconds(-1), Now);
        Assert.All(artifact.Standings!, row => Assert.Equal(-1, row.Points));
        Assert.DoesNotContain(Sensitive, ObservationArtifactV2Codec.Serialize(artifact));
    }

    private static JsonObject Payload() => MatchResponseInspectorTests.FullSchedule();
    private static ObservationArtifactV2 Project(JsonObject payload) => ObservationArtifactV2Codec.FromMatches(payload.ToJsonString(), Now.AddSeconds(-1), Now);
}
