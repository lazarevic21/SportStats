using System.Text;
using SportStats.Application.Football.Coverage;
using SportStats.Application.Football.Standings;
using SportStats.Domain;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.Persistence;
using Xunit;

namespace SportStats.UnitTests;

/// <summary>Offline checks of the F3 UTF-8 byte bounds. No database is contacted.</summary>
public sealed class TextByteBoundsTests
{
    private static readonly DateTime Utc = new(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = new(2026, 10, 27, 12, 0, 0, DateTimeKind.Utc);
    private static Guid Id(int value) => Guid.Parse($"00000000-0000-0000-0000-{value:D12}");

    // ---- 1. Constants and Within ----

    [Fact]
    public void ConstantsHaveTheExactPlannedValues()
    {
        Assert.Equal(64, TextByteBounds.ProviderKey);
        Assert.Equal(128, TextByteBounds.IdentityScope);
        Assert.Equal(64, TextByteBounds.ExternalId);
        Assert.Equal(64, TextByteBounds.ProviderMatchId);
        Assert.Equal(32, TextByteBounds.ScopeToken);
        Assert.Equal(33, TextByteBounds.StageKey);
        Assert.Equal(128, TextByteBounds.Group);
        Assert.Equal(129, TextByteBounds.GroupKey);
        Assert.Equal(384, TextByteBounds.IdempotencyKey);
        Assert.Equal(32, TextByteBounds.SportCode);
        Assert.Equal(64, TextByteBounds.CompetitionCode);
        Assert.Equal(32, TextByteBounds.SeasonKey);
        Assert.Equal(32, TextByteBounds.MatchStatus);
    }

    [Fact]
    public void EncodedKeyBoundsAddExactlyTheOneByteMarker()
    {
        Assert.Equal(TextByteBounds.ScopeToken + 1, TextByteBounds.StageKey);
        Assert.Equal(TextByteBounds.Group + 1, TextByteBounds.GroupKey);
        Assert.Equal(1, Encoding.UTF8.GetByteCount("N"));
        Assert.Equal(1, Encoding.UTF8.GetByteCount("V"));
    }

    [Fact]
    public void WithinRejectsNullAndCountsAsciiBytesInclusively()
    {
        Assert.False(TextByteBounds.Within(null, 64));
        Assert.True(TextByteBounds.Within("", 64));
        Assert.True(TextByteBounds.Within(new string('a', 64), 64));
        Assert.False(TextByteBounds.Within(new string('a', 65), 64));
    }

    [Fact]
    public void WithinCountsUtf8BytesNotUtf16Chars()
    {
        Assert.Equal(2, Encoding.UTF8.GetByteCount("é"));
        Assert.Equal(3, Encoding.UTF8.GetByteCount("€"));
        Assert.True(TextByteBounds.Within(Repeat("€", 21), 64));   // 63 bytes, 21 chars
        Assert.False(TextByteBounds.Within(Repeat("€", 22), 64));  // 66 bytes, 22 chars
        Assert.True(TextByteBounds.Within(Repeat("é", 32), 64));   // 64 bytes
        Assert.False(TextByteBounds.Within(Repeat("é", 32) + "a", 64));
    }

    // ---- 2. DomainGuard-backed sites (public constructors; DomainGuard is internal to Domain) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SportCodeIsBoundedInUtf8Bytes(bool multiByte)
    {
        var (atLimit, over) = Values(TextByteBounds.SportCode, multiByte);
        Assert.Equal(atLimit, new Sport(atLimit, "Synthetic").Code);
        AssertRejected(() => new Sport(over, "Synthetic"), over, TextByteBounds.SportCode, "code");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompetitionCodeIsBoundedInUtf8Bytes(bool multiByte)
    {
        var sport = new Sport("football", "Football");
        var (atLimit, over) = Values(TextByteBounds.CompetitionCode, multiByte);
        Assert.Equal(atLimit, new Competition(sport, atLimit, "Synthetic").Code);
        AssertRejected(() => new Competition(sport, over, "Synthetic"), over, TextByteBounds.CompetitionCode, "code");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeasonKeyIsBoundedInUtf8Bytes(bool multiByte)
    {
        var competition = new Competition(new Sport("football", "Football"), "PL", "Premier League");
        var (atLimit, over) = Values(TextByteBounds.SeasonKey, multiByte);
        Assert.Equal(atLimit, new Season(competition, atLimit, new(2026, 8, 1), new(2027, 6, 1)).Key);
        AssertRejected(() => new Season(competition, over, new(2026, 8, 1), new(2027, 6, 1)), over, TextByteBounds.SeasonKey, "key");
    }

    [Theory]
    [InlineData("providerKey", TextByteBounds.ProviderKey, false)]
    [InlineData("providerKey", TextByteBounds.ProviderKey, true)]
    [InlineData("tableType", TextByteBounds.ScopeToken, false)]
    [InlineData("scope", TextByteBounds.ScopeToken, false)]
    [InlineData("stage", TextByteBounds.ScopeToken, false)]
    [InlineData("stage", TextByteBounds.ScopeToken, true)]
    [InlineData("group", TextByteBounds.Group, false)]
    [InlineData("group", TextByteBounds.Group, true)]
    public void StandingSnapshotTextIsBoundedInUtf8Bytes(string field, int bound, bool multiByte)
    {
        var season = FootballSeason();
        var (atLimit, over) = Values(bound, multiByte);
        FootballStandingSnapshot Build(string value) => new(Guid.NewGuid(), season,
            field == "providerKey" ? value : "football-data.org", Utc,
            field == "tableType" ? value : "TOTAL", field == "scope" ? value : "REGULAR_SEASON",
            field == "stage" ? value : "REGULAR_SEASON", field == "group" ? value : null, "2021", "2502", 2026);

        var accepted = Build(atLimit);
        var stored = field switch
        {
            "providerKey" => accepted.ProviderKey,
            "tableType" => accepted.TableType,
            "scope" => accepted.Scope,
            "stage" => accepted.Stage,
            _ => accepted.Group
        };
        Assert.Equal(atLimit, stored);
        AssertRejected(() => Build(over), over, bound, field);
    }

    [Fact]
    public void StandingSnapshotStageKeyAndGroupKeyAtTheBoundFitTheirEncodedBounds()
    {
        var stage = new string('s', TextByteBounds.ScopeToken);
        var group = Repeat("é", TextByteBounds.Group / 2);
        var snapshot = new FootballStandingSnapshot(Guid.NewGuid(), FootballSeason(), "football-data.org", Utc,
            "TOTAL", "REGULAR_SEASON", stage, group);
        Assert.Equal(TextByteBounds.StageKey, Encoding.UTF8.GetByteCount(snapshot.StageKey));
        Assert.Equal(TextByteBounds.GroupKey, Encoding.UTF8.GetByteCount(snapshot.GroupKey));
        var nulls = new FootballStandingSnapshot(Guid.NewGuid(), FootballSeason(), "football-data.org", Utc, "TOTAL", "REGULAR_SEASON");
        Assert.Equal("N", nulls.StageKey);
        Assert.Equal("N", nulls.GroupKey);
    }

    // ---- 2. CanonicalPersistenceGuard-backed sites ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanonicalStateProviderKeyIsBoundedInUtf8Bytes(bool multiByte)
    {
        var season = FootballSeason();
        var (atLimit, over) = Values(TextByteBounds.ProviderKey, multiByte);
        Assert.Equal(atLimit, State(season, atLimit).ProviderKey);
        AssertRejected(() => State(season, over), over, TextByteBounds.ProviderKey, "scope");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanonicalStateGroupIsBoundedInUtf8Bytes(bool multiByte)
    {
        var season = FootballSeason();
        var (atLimit, over) = Values(TextByteBounds.Group, multiByte);
        Assert.Equal("V" + atLimit, State(season, group: atLimit).GroupKey);
        AssertRejected(() => State(season, group: over), over, TextByteBounds.Group, "scope");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BatchIdempotencyKeyIsBoundedInUtf8Bytes(bool multiByte)
    {
        var state = State(FootballSeason());
        var (atLimit, over) = Values(TextByteBounds.IdempotencyKey, multiByte);
        Assert.Equal(atLimit, Batch(state, atLimit).IdempotencyKey);
        AssertRejected(() => Batch(state, over), over, TextByteBounds.IdempotencyKey, "idempotencyKey");
    }

    [Theory]
    [InlineData("identityScope", TextByteBounds.IdentityScope, false)]
    [InlineData("identityScope", TextByteBounds.IdentityScope, true)]
    [InlineData("providerMatchId", TextByteBounds.ProviderMatchId, false)]
    [InlineData("providerMatchId", TextByteBounds.ProviderMatchId, true)]
    public void MatchVersionIdentityTextIsBoundedInUtf8Bytes(string field, int bound, bool multiByte)
    {
        var season = FootballSeason();
        var match = new FootballMatch(season, new(season, new FootballTeam("Home")), new(season, new FootballTeam("Away")));
        var batch = Batch(State(season), "synthetic-idempotency");
        var (atLimit, over) = Values(bound, multiByte);
        FootballMatchVersion Build(string value) => new(Guid.NewGuid(), batch, match,
            field == "identityScope" ? value : "fixture", field == "providerMatchId" ? value : "001-A", 0, Fields());

        var accepted = Build(atLimit);
        Assert.Equal(atLimit, field == "identityScope" ? accepted.IdentityScope : accepted.ProviderMatchId);
        AssertRejected(() => Build(over), over, bound, field);
    }

    // ---- 2. IdentityGuard (Infrastructure, internal; exercised through every external-identity entity) ----

    [Theory]
    [InlineData("providerKey", TextByteBounds.ProviderKey, false)]
    [InlineData("providerKey", TextByteBounds.ProviderKey, true)]
    [InlineData("identityScope", TextByteBounds.IdentityScope, false)]
    [InlineData("identityScope", TextByteBounds.IdentityScope, true)]
    [InlineData("externalId", TextByteBounds.ExternalId, false)]
    [InlineData("externalId", TextByteBounds.ExternalId, true)]
    public void ExternalIdentityTextIsBoundedInUtf8Bytes(string field, int bound, bool multiByte)
    {
        var (atLimit, over) = Values(bound, multiByte);
        var builders = new Func<string, string, string, object>[]
        {
            (p, s, e) => new CompetitionExternalIdentity(Guid.NewGuid(), p, s, e, Guid.NewGuid()),
            (p, s, e) => new SeasonExternalIdentity(Guid.NewGuid(), p, s, e, Guid.NewGuid()),
            (p, s, e) => new FootballTeamExternalIdentity(Guid.NewGuid(), p, s, e, Guid.NewGuid()),
            (p, s, e) => new FootballMatchExternalIdentity(Guid.NewGuid(), p, s, e, Guid.NewGuid()),
        };
        foreach (var build in builders)
        {
            object Build(string value) => build(field == "providerKey" ? value : "football-data.org",
                field == "identityScope" ? value : "competition:PL", field == "externalId" ? value : "2021");
            Assert.NotNull(Build(atLimit));
            AssertRejected(() => Build(over), over, bound, field);
        }
    }

    // ---- 3. Trim semantics ----

    [Fact]
    public void DomainGuardBoundAppliesToTheTrimmedStoredValue()
    {
        var atLimit = new string('c', TextByteBounds.SportCode);
        var sport = new Sport("  " + atLimit + "\t ", "Synthetic");
        Assert.Equal(atLimit, sport.Code);
        AssertRejected(() => new Sport("  " + atLimit + "c ", "Synthetic"), atLimit + "c", TextByteBounds.SportCode, "code");

        var stage = new string('s', TextByteBounds.ScopeToken);
        var snapshot = new FootballStandingSnapshot(Guid.NewGuid(), FootballSeason(), " football-data.org ", Utc,
            "TOTAL", "REGULAR_SEASON", "  " + stage + "  ");
        Assert.Equal(stage, snapshot.Stage);
        Assert.Equal("football-data.org", snapshot.ProviderKey);
    }

    [Fact]
    public void CanonicalGuardDoesNotTrimSoSurroundingWhitespaceCountsTowardTheBound()
    {
        var season = FootballSeason();
        var withSpace = new string('p', TextByteBounds.ProviderKey - 1) + " ";
        Assert.Equal(withSpace, State(season, withSpace).ProviderKey);
        var overWithSpace = new string('p', TextByteBounds.ProviderKey) + " ";
        AssertRejected(() => State(season, overWithSpace), overWithSpace, TextByteBounds.ProviderKey, "scope");
    }

    // ---- 4. Empty group stays legal ----

    [Fact]
    public void EmptyGroupIsLegalAndDistinctFromNullGroup()
    {
        var season = FootballSeason();
        var empty = State(season, group: "");
        var none = State(season, group: null);
        Assert.Equal("V", empty.GroupKey);
        Assert.Equal("N", none.GroupKey);
        Assert.NotEqual(empty.GroupKey, none.GroupKey);

        var widest = State(season, group: new string('g', TextByteBounds.Group));
        Assert.Equal(TextByteBounds.GroupKey, Encoding.UTF8.GetByteCount(widest.GroupKey));
        Assert.Throws<ArgumentException>(() => State(season, group: new string('g', TextByteBounds.Group + 1)));
    }

    // ---- 5. CoverageValidator (public API) ----

    [Theory]
    [InlineData("providerKey", TextByteBounds.ProviderKey)]
    [InlineData("tableType", TextByteBounds.ScopeToken)]
    [InlineData("scope", TextByteBounds.ScopeToken)]
    [InlineData("stage", TextByteBounds.ScopeToken)]
    [InlineData("group", TextByteBounds.Group)]
    public void CoverageScopeTokensUseTheirByteBounds(string field, int bound)
    {
        CoverageScope With(CoverageScope scope, string value) => field switch
        {
            "providerKey" => scope with { ProviderKey = value },
            "tableType" => scope with { TableType = value },
            "scope" => scope with { Scope = value },
            "stage" => scope with { Stage = value },
            _ => scope with { Group = value }
        };
        var atLimit = CoverageValidator.Validate(WithScope(Valid(), s => With(s, new string('a', bound))));
        Assert.DoesNotContain("invalid_scope", atLimit.Reasons);
        Assert.DoesNotContain("scope_mismatch", atLimit.Reasons);

        var over = CoverageValidator.Validate(WithScope(Valid(), s => With(s, new string('a', bound + 1))));
        Assert.Contains("invalid_scope", over.Reasons);
        Assert.DoesNotContain("scope_mismatch", over.Reasons);
        Assert.False(over.EligibleForAtomicCommit);
        Assert.False(over.AuthorizesPublicRecentForm);
    }

    [Fact]
    public void CoverageBaselineRequestRemainsEligible()
    {
        var result = CoverageValidator.Validate(Valid());
        Assert.True(result.EligibleForAtomicCommit);
        Assert.Empty(result.Reasons);
    }

    [Fact]
    public void CoverageFixtureProviderMatchIdUsesItsByteBound()
    {
        var atLimit = CoverageValidator.Validate(WithProviderMatchId(Valid(), new string('9', TextByteBounds.ProviderMatchId)));
        Assert.True(atLimit.EligibleForAtomicCommit);
        Assert.DoesNotContain("manifest_identity_invalid", atLimit.Reasons);
        Assert.DoesNotContain("observation_identity_invalid", atLimit.Reasons);

        var over = CoverageValidator.Validate(WithProviderMatchId(Valid(), new string('9', TextByteBounds.ProviderMatchId + 1)));
        Assert.False(over.EligibleForAtomicCommit);
        Assert.Contains("manifest_identity_invalid", over.Reasons);
        Assert.Contains("observation_identity_invalid", over.Reasons);
    }

    // ---- 6. No regression for real values ----

    [Fact]
    public void ProductionValuesAreWithinTheirBounds()
    {
        Assert.True(TextByteBounds.Within(FootballDataStandingsProfile.ProviderKey, TextByteBounds.ProviderKey));
        Assert.True(TextByteBounds.Within(FootballDataStandingsProfile.SeasonScope, TextByteBounds.IdentityScope));
        Assert.True(TextByteBounds.Within(FootballDataStandingsProfile.CompetitionScope, TextByteBounds.IdentityScope));
        Assert.True(TextByteBounds.Within(FootballDataStandingsProfile.CompetitionId, TextByteBounds.ExternalId));
        Assert.True(TextByteBounds.Within(FootballDataStandingsProfile.SeasonId, TextByteBounds.ExternalId));
        Assert.True(TextByteBounds.Within("PL", TextByteBounds.CompetitionCode));
        Assert.True(TextByteBounds.Within("2026/27", TextByteBounds.SeasonKey));
        Assert.True(TextByteBounds.Within("football", TextByteBounds.SportCode));

        var season = new Season(new Competition(new Sport("football", "Football"), "PL", "Premier League"),
            "2026/27", new(2026, 8, 1), new(2027, 6, 1));
        foreach (var stage in new[] { "REGULAR_SEASON", "QUARTER_FINALS", "PRELIMINARY_ROUND" })
            Assert.Equal(stage, new FootballSeasonIngestionState(Guid.NewGuid(), season,
                new(FootballDataStandingsProfile.ProviderKey, "TOTAL", stage, null)).Stage);
        Assert.Equal(FootballDataStandingsProfile.ProviderKey, new CompetitionExternalIdentity(Guid.NewGuid(),
            FootballDataStandingsProfile.ProviderKey, FootballDataStandingsProfile.SeasonScope,
            FootballDataStandingsProfile.SeasonId, Guid.NewGuid()).ProviderKey);
    }

    [Fact]
    public void WidestLegacyIdempotencyKeyFitsTheByteBound()
    {
        var widest = new string('￿', 128);
        Assert.Equal(TextByteBounds.IdempotencyKey, Encoding.UTF8.GetByteCount(widest));
        Assert.True(TextByteBounds.Within(widest, TextByteBounds.IdempotencyKey));
        Assert.Equal(widest, Batch(State(FootballSeason()), widest).IdempotencyKey);
    }

    // ---- 7. Index tuple budget ----

    [Fact]
    public void WorstCaseAlternateKeyTuplesStayUnderTheBtreeLimit()
    {
        const int btreeMaximum = 2704;
        var matchVersions = TupleBytes([Uuid, Uuid, Uuid, Uuid, Uuid, Uuid,
            Text(TextByteBounds.ProviderKey), Text(TextByteBounds.IdentityScope), Text(TextByteBounds.ProviderMatchId), Bigint]);
        var ingestionBatches = TupleBytes([Uuid, Uuid, Uuid,
            Text(TextByteBounds.ProviderKey), Text(TextByteBounds.ScopeToken), Text(TextByteBounds.ScopeToken),
            Text(TextByteBounds.ScopeToken), Text(TextByteBounds.GroupKey), Bigint]);
        Assert.Equal(384, matchVersions);
        Assert.Equal(368, ingestionBatches);
        Assert.True(matchVersions < btreeMaximum);
        Assert.True(ingestionBatches < btreeMaximum);
    }

    private readonly record struct Column(int Length, int Align);
    private static readonly Column Uuid = new(16, 1);
    private static readonly Column Bigint = new(8, 8);
    private static Column Text(int bytes) => bytes <= 126 ? new(bytes + 1, 1) : new(bytes + 4, 4);
    private static int AlignUp(int offset, int align) => (offset + align - 1) / align * align;
    private static int TupleBytes(Column[] columns)
    {
        var offset = 8; // index tuple header
        foreach (var column in columns) offset = AlignUp(offset, column.Align) + column.Length;
        return AlignUp(offset, 8); // MAXALIGN
    }

    // ---- Helpers ----

    private static string Repeat(string unit, int count) => string.Concat(Enumerable.Repeat(unit, count));

    /// <summary>A value of exactly <paramref name="bytes"/> UTF-8 bytes and one of bytes + 1.
    /// The multi-byte form uses 'é' (2 bytes) so its char count is half its byte count.</summary>
    private static (string AtLimit, string Over) Values(int bytes, bool multiByte)
    {
        if (!multiByte) return (new string('x', bytes), new string('x', bytes + 1));
        var atLimit = Repeat("é", bytes / 2) + (bytes % 2 == 1 ? "x" : "");
        var over = atLimit + "x";
        Assert.Equal(bytes, Encoding.UTF8.GetByteCount(atLimit));
        Assert.Equal(bytes + 1, Encoding.UTF8.GetByteCount(over));
        Assert.True(over.Length <= bytes); // a char-counting guard would accept it
        return (atLimit, over);
    }

    private static void AssertRejected(Func<object?> action, string value, int bound, string parameter)
    {
        var error = Assert.Throws<ArgumentException>(action);
        Assert.Equal(parameter, error.ParamName);
        Assert.DoesNotContain(value, error.Message, StringComparison.Ordinal);
        Assert.Contains(bound.ToString(System.Globalization.CultureInfo.InvariantCulture), error.Message, StringComparison.Ordinal);
        Assert.Contains("UTF-8 bytes", error.Message, StringComparison.Ordinal);
    }

    private static Season FootballSeason() =>
        new(new Competition(new Sport("football", "Football"), "PL", "Premier League"), "2026/27", new(2026, 8, 1), new(2027, 6, 1));

    private static FootballSeasonIngestionState State(Season season, string provider = "football-data.org", string? group = null) =>
        new(Guid.NewGuid(), season, new(provider, "TOTAL", "REGULAR_SEASON", group));

    private static FootballIngestionBatch Batch(FootballSeasonIngestionState state, string idempotency) =>
        new(Guid.NewGuid(), state, idempotency, "synthetic-profile", "2021", "2502", "unapproved-storage-policy",
            new("{}", "synthetic-json", "synthetic-digest", Utc, Utc), new("{}", "synthetic-json", "synthetic-digest", Utc, Utc),
            0, 1, IngestionBatchOutcome.Recorded);

    private static MatchVersionFields Fields() => new(Utc, SourceFieldPresence.Value,
        FootballMatchStatus.Scheduled, SourceFieldPresence.Value, null, SourceFieldPresence.Missing,
        null, SourceFieldPresence.Null, null, SourceFieldPresence.Null,
        "REGULAR_SEASON", SourceFieldPresence.Value, null, SourceFieldPresence.Null);

    /// <summary>Applies one scope change everywhere so only the scope's own validity differs.</summary>
    private static CoverageRequest WithScope(CoverageRequest request, Func<CoverageScope, CoverageScope> change)
    {
        var scope = change(request.Profile.Scope);
        return request with
        {
            Profile = request.Profile with { Scope = scope },
            Manifest = request.Manifest with { Scope = scope },
            Snapshot = request.Snapshot with { Scope = scope },
            Observations = request.Observations.Select(o => o with { Scope = scope }).ToArray()
        };
    }

    /// <summary>Changes the first fixture's provider match id in the manifest and its observation alike.</summary>
    private static CoverageRequest WithProviderMatchId(CoverageRequest request, string providerMatchId)
    {
        var first = request.Manifest.Fixtures[0];
        var changed = first with { ProviderMatchId = providerMatchId };
        return request with
        {
            Manifest = request.Manifest with { Fixtures = request.Manifest.Fixtures.Select(f => f == first ? changed : f).ToArray() },
            Observations = request.Observations.Select(o => o.Identity == first ? o with { Identity = changed } : o).ToArray()
        };
    }

    /// <summary>Same shape as the valid request in CoverageCheckpointTests (private there).</summary>
    private static CoverageRequest Valid()
    {
        var scope = new CoverageScope("football-data.org", "2021", "2502", 2026, Id(10), Id(11),
            "TOTAL", "REGULAR_SEASON", "REGULAR_SEASON", null);
        FixtureIdentity[] fixtures = [new("101", Id(21), "1", "2", Id(1), Id(2)),
            new("102", Id(22), "2", "1", Id(2), Id(1))];
        var matches = fixtures.Select((fixture, index) => new CanonicalMatchEvidence(scope, fixture,
            Now.AddDays(-2 + index), "FINISHED", 1, 0, "REGULAR",
            new(Id(31 + index), "season-matches", null, null, "v1", Now.AddMinutes(-1), null,
                EvidenceState.Verified, true, true, true, true))).ToArray();
        return new(new(scope, 2, 2, 1, TimeSpan.FromMinutes(5)),
            new(Id(40), scope, "v1", EvidenceState.Verified,
                [new("1", Id(1)), new("2", Id(2))], fixtures),
            new(Id(41), scope, "v1", Now.AddMinutes(-2), EvidenceState.Verified,
                [new(Id(1), 2, 1, 0, 1, 1, 1, 0), new(Id(2), 2, 1, 0, 1, 1, 1, 0)]),
            matches, new("v1", Now.AddMinutes(-1), EvidenceState.Verified, Id(42)), "v1", Now);
    }
}
