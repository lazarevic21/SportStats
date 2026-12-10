using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.CombinedIngestion;
using Xunit;

namespace SportStats.UnitTests;

/// <summary>Offline query/model/staging assertions. No PostgreSQL constraint, locking or atomicity proof.</summary>
public sealed class EfCombinedIngestionSessionTests
{
    [Fact]
    public void ScopeLockQueryUsesAParameterAndForUpdateWithoutConnecting()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        var session = new EfCombinedIngestionSession(context);
        var sql = session.BuildStateLockQuery(Guid.NewGuid()).ToQueryString();
        Assert.Contains("FOR UPDATE", sql);
        Assert.Contains("WHERE \"Id\" = @p0", sql);
        Assert.Contains("football.season_ingestion_state", sql);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void AuthoritativeQueriesRetainExactScopeAndBoundsWithoutWholeHistoryMaterialization()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        var session = new EfCombinedIngestionSession(context);
        var (state, _, _, _) = Fixture();
        var season = session.BuildSeasonQuery(state).Take(2).ToQueryString();
        Assert.Contains("season_external_ids", season);
        Assert.Contains("competition_external_ids", season);
        Assert.Contains("competition:PL/season:2026", season);
        Assert.Contains("2502", season);
        Assert.Contains("2021", season);
        var participants = session.BuildParticipantQuery(state, ["1", "2"]).Take(21).ToQueryString();
        Assert.Contains("team_external_ids", participants);
        Assert.Contains("season_teams", participants);
        Assert.Contains("competition:PL", participants);
        var seasonMembership = session.BuildSeasonMembershipQuery(state).Take(21).ToQueryString();
        Assert.Contains("season_teams", seasonMembership);
        Assert.Contains("SeasonId", seasonMembership);
        Assert.Contains("LIMIT", seasonMembership);
        Assert.DoesNotContain("team_external_ids", seasonMembership);
        var matches = session.BuildMatchQuery(state, ["101"]).Take(381).ToQueryString();
        Assert.Contains("match_external_ids", matches);
        Assert.Contains("competition:PL/season:2026", matches);
        foreach (var sql in new[] { season, participants, matches })
        {
            Assert.Contains("ProviderKey", sql);
            Assert.Contains("SeasonId", sql);
            Assert.Contains("LIMIT", sql);
        }
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void PredecessorsIncludeLatestPersistedHistoryEvenWithoutCurrentCheckpoint()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        var session = new EfCombinedIngestionSession(context);
        var (state, _, match, _) = Fixture();
        Assert.Null(state.CurrentCheckpointId);
        var sql = session.BuildPredecessorQuery(state, [match.Id]).Take(381).ToQueryString();
        Assert.Contains("NOT EXISTS", sql);
        Assert.Contains("Generation", sql);
        Assert.Contains("StateId", sql);
        Assert.Contains("MatchId", sql);
        Assert.Contains("LIMIT", sql);
        Assert.DoesNotContain("coverage_checkpoints", sql);
        Assert.DoesNotContain("checkpoint_matches", sql);
        Assert.Equal(0, guard.Attempts);
        Assert.Contains(context.Model.FindEntityType(typeof(FootballMatchVersion))!.GetIndexes(), index =>
            index.Properties.Select(p => p.Name).SequenceEqual(new[] { "StateId", "MatchId", "Generation" }));
    }

    [Fact]
    public void StagingAddsOnlyNewEvidenceAndRetainsExistingIdentityGraphsAsUnchanged()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        var session = new EfCombinedIngestionSession(context);
        var (state, season, match, participant) = Fixture();
        var capture = new FootballSourceCapture("{}", "synthetic-json", "synthetic-digest", Utc, Utc);
        var batch = new FootballIngestionBatch(Guid.NewGuid(), state, "batch-key", "synthetic-profile", "2021", "2502",
            "unapproved-policy", capture, capture, 0, 1, IngestionBatchOutcome.Published, Utc, new string('a', 64));
        var version = new FootballMatchVersion(Guid.NewGuid(), batch, match, "competition:PL/season:2026", "101", 0,
            new(Utc, SourceFieldPresence.Value, FootballMatchStatus.Scheduled, SourceFieldPresence.Value,
                null, SourceFieldPresence.Null, null, SourceFieldPresence.Missing, null, SourceFieldPresence.Null,
                "REGULAR_SEASON", SourceFieldPresence.Value, null, SourceFieldPresence.Null));
        var snapshot = new FootballStandingSnapshot(season, "football-data.org", Utc, "TOTAL", "REGULAR_SEASON",
            "REGULAR_SEASON", null, "2021", "2502", 2026);
        var row = new FootballStandingRow(snapshot, participant, 1, 0, 0, 0, 0, 0, 0, 0, 0);
        var checkpoint = new FootballCoverageCheckpoint(Guid.NewGuid(), batch, snapshot, 0, "synthetic-manifest", Utc,
            "unapproved-cutoff", Utc, Utc.AddHours(1), 380, false, false);
        var member = new FootballCheckpointMatch(checkpoint, version);
        session.StageRows(new(batch, [version], new(snapshot, [row]), checkpoint, [member]));
        Assert.All(context.ChangeTracker.Entries().Where(entry => entry.Entity is Season or Competition or Sport or FootballTeam),
            entry => Assert.Equal(EntityState.Unchanged, entry.State));
        foreach (var entity in new object[] { batch, version, snapshot, row, checkpoint, member })
            Assert.Equal(EntityState.Added, context.Entry(entity).State);
        Assert.DoesNotContain(context.ChangeTracker.Entries(), entry => entry.Entity is FootballMatch or FootballSeasonTeam);
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public async Task AdapterRequiresOwnedTransactionBeforeReadingOrSaving()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        var session = new EfCombinedIngestionSession(context);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.LockStateAsync(Guid.NewGuid(), default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.FindBatchAsync(Guid.NewGuid(), "key", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SaveAsync(default));
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void RequestFingerprintIsOptionalForLegacyRowsButBoundedAndImmutableWhenSupplied()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        var property = context.Model.FindEntityType(typeof(FootballIngestionBatch))!.FindProperty("RequestFingerprint")!;
        Assert.True(property.IsNullable);
        Assert.Equal(64, property.GetMaxLength());
        Assert.Equal(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Throw, property.GetAfterSaveBehavior());
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void FullSeasonMembershipMustExactlyMatchAllTwentyResolvedParticipants()
    {
        var (_, season, _, _) = Fixture();
        var participants = Enumerable.Range(1, 20).Select(i => new CombinedParticipantMapping(i.ToString(),
            new FootballSeasonTeam(season, new FootballTeam($"Synthetic {i}")))).ToArray();
        var exact = participants.Select(x => x.Participant.TeamId).ToArray();
        Assert.True(EfCombinedIngestionSession.HasExactMembership(exact, participants));
        Assert.False(EfCombinedIngestionSession.HasExactMembership(exact.Append(Guid.NewGuid()).ToArray(), participants));
        Assert.False(EfCombinedIngestionSession.HasExactMembership(exact.Take(19).ToArray(), participants));
        Assert.False(EfCombinedIngestionSession.HasExactMembership(exact.Skip(1).Append(Guid.NewGuid()).ToArray(), participants));
    }

    [Fact]
    public void DuplicateLatestPredecessorsReturnReplacementConflictWithoutThrowingAwayAdversePath()
    {
        var (state, _, match, _) = Fixture();
        var capture = new FootballSourceCapture("{}", "synthetic-json", "synthetic-digest", Utc, Utc);
        var batch = new FootballIngestionBatch(Guid.NewGuid(), state, "batch-key", "synthetic-profile", "2021", "2502",
            "unapproved-policy", capture, capture, 0, 1, IngestionBatchOutcome.Published);
        var fields = new MatchVersionFields(Utc, SourceFieldPresence.Value, FootballMatchStatus.Scheduled, SourceFieldPresence.Value,
            null, SourceFieldPresence.Null, null, SourceFieldPresence.Null, null, SourceFieldPresence.Null,
            "REGULAR_SEASON", SourceFieldPresence.Value, null, SourceFieldPresence.Null);
        var first = new FootballMatchVersion(Guid.NewGuid(), batch, match, "competition:PL/season:2026", "101", 0, fields);
        var second = new FootballMatchVersion(Guid.NewGuid(), batch, match, "competition:PL/season:2026", "101", 1, fields);
        var canonical = new[] { new EfCombinedIngestionSession.CanonicalMatchRow("101", match) };
        Assert.Single(EfCombinedIngestionSession.BindPredecessors(canonical, [first]));
        Assert.Empty(EfCombinedIngestionSession.BindPredecessors(canonical, [first, second]));
    }

    private static readonly DateTime Utc = new(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);
    private static (FootballSeasonIngestionState, Season, FootballMatch, FootballSeasonTeam) Fixture()
    {
        var season = new Season(new Competition(new Sport("football", "Football"), "PL", "Premier League"),
            "2026/27", new(2026, 8, 21), new(2027, 5, 30));
        var home = new FootballSeasonTeam(season, new FootballTeam("Home"));
        var away = new FootballSeasonTeam(season, new FootballTeam("Away"));
        var state = new FootballSeasonIngestionState(Guid.NewGuid(), season,
            new("football-data.org", "TOTAL", "REGULAR_SEASON", null));
        return (state, season, new FootballMatch(season, home, away), home);
    }

    private static SportStatsDbContext Context(RejectConnection guard) => new(new DbContextOptionsBuilder<SportStatsDbContext>()
        .UseNpgsql("Host=offline.invalid;Database=synthetic;Username=synthetic").AddInterceptors(guard).Options);

    private sealed class RejectConnection : DbConnectionInterceptor
    {
        public int Attempts { get; private set; }
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        { Attempts++; throw new InvalidOperationException("Offline test forbids connections."); }
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        { Attempts++; throw new InvalidOperationException("Offline test forbids connections."); }
    }
}
