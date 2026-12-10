using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.Standings;
using Xunit;

namespace SportStats.UnitTests;

/// <summary>Synthetic evidence and connection-rejecting translation; no PostgreSQL execution claims.</summary>
public sealed class RecentFormReaderTests
{
    private static readonly DateTime Now = new(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly RecentFormReadPolicy Policy = new("synthetic-policy", "observation-as-of");

    [Fact]
    public async Task DisabledPublicEntryNeverAttemptsAConnectionAndHonorsCancellation()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        var reader = new EfRecentFormReader(context);
        var request = new StandingsPageRequest(Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync(request));
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(request, source.Token));
        Assert.Equal(0, guard.Attempts);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task InternalReadHonorsPreCancellationBeforeQueryExecution()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new EfRecentFormReader(context)
            .ReadCoreAsync(new(Guid.NewGuid()), Policy, Now, source.Token));
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void UnsupportedCutoffAndNonUtcEvaluationNeverBuildAnExecutableQuery()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        var reader = new EfRecentFormReader(context);
        Assert.Throws<ArgumentException>(() => reader.BuildQuery(new(Guid.NewGuid()),
            Policy with { CutoffMeaning = "kickoff-only" }, Now));
        Assert.Throws<ArgumentException>(() => reader.BuildQuery(new(Guid.NewGuid()), Policy,
            DateTime.SpecifyKind(Now, DateTimeKind.Unspecified)));
        Assert.Equal(0, guard.Attempts);
    }

    [Fact]
    public void SingleStatementQueryRanksOnlyVisibleTeamsAndPinsExactImmutableEvidenceOffline()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        var reader = new EfRecentFormReader(context);
        var sql = reader.BuildQuery(new(Guid.NewGuid(), 2, 3), Policy, Now).ToQueryString();
        foreach (var token in new[] { "standing_snapshots", "standing_rows", "season_ingestion_state",
                     "coverage_checkpoints", "checkpoint_matches", "match_versions", "UNION ALL",
                     "ROW_NUMBER", "PARTITION BY", "Generation", "SnapshotId", "ExpiresAtUtc", "InvalidatedAtUtc" })
            Assert.Contains(token, sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FOR UPDATE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("INSERT INTO", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UPDATE football", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("r.rank <= 5", sql);
        Assert.Contains("\"MatchId\"::text COLLATE \"C\" DESC", sql);
        // These inspect SQL shape only; no fixture is ranked by PostgreSQL offline.
        Assert.True(sql.IndexOf("LIMIT 1", StringComparison.Ordinal) < sql.IndexOf("candidate AS", StringComparison.Ordinal));
        Assert.Equal(0, guard.Attempts);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Fact]
    public void PolicyValuesStayParametersEvenWhenTheyContainSqlSyntax()
    {
        var guard = new RejectConnection();
        using var context = Context(guard);
        const string maliciousPolicy = "policy'; SELECT pg_sleep(60); --";
        using var command = new EfRecentFormReader(context).BuildQuery(new(Guid.NewGuid()),
            Policy with { PolicyVersion = maliciousPolicy }, Now).CreateDbCommand();
        Assert.DoesNotContain(maliciousPolicy, command.CommandText);
        Assert.Contains(command.Parameters.Cast<DbParameter>(), parameter => Equals(parameter.Value, maliciousPolicy));
        Assert.Equal(0, guard.Attempts);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void VerifiedCoverageAllowsZeroThroughFiveResultsPerPageTeam(int count)
    {
        var snapshot = Guid.NewGuid();
        var checkpoint = Guid.NewGuid();
        var team = Guid.NewGuid();
        var rows = count == 0 ? new[] { Row(snapshot, checkpoint, team) }
            : Enumerable.Range(0, count).Select(index => Row(snapshot, checkpoint, team, index)).ToArray();
        var result = EfRecentFormReader.CreateResult(rows, new(Guid.NewGuid(), 1, 1));
        Assert.True(result.CoverageVerified);
        Assert.Equal(count, result.ResultsByTeam[team].Count);
    }

    [Fact]
    public void TooManyMatchesOrTeamsRejectRatherThanExposePartialResults()
    {
        var snapshot = Guid.NewGuid();
        var checkpoint = Guid.NewGuid();
        var team = Guid.NewGuid();
        var rows = Enumerable.Range(0, 6).Select(index => Row(snapshot, checkpoint, team, index)).ToArray();
        Assert.False(EfRecentFormReader.CreateResult(rows, new(Guid.NewGuid(), 1, 1)).CoverageVerified);
        Assert.False(EfRecentFormReader.CreateResult(new[] { Row(snapshot, checkpoint, team),
            Row(snapshot, checkpoint, Guid.NewGuid()) }, new(Guid.NewGuid(), 1, 1)).CoverageVerified);
    }

    [Fact]
    public void MissingCoverageOrMixedSnapshotsAndCheckpointsNeverExposePartialResults()
    {
        var snapshot = Guid.NewGuid();
        var checkpoint = Guid.NewGuid();
        var team = Guid.NewGuid();
        Assert.False(EfRecentFormReader.CreateResult(Array.Empty<RecentFormReadRow>(), new(Guid.NewGuid())).CoverageVerified);
        var row = Row(snapshot, checkpoint, team, 0);
        row.CheckpointId = null;
        Assert.False(EfRecentFormReader.CreateResult(new[] { row }, new(Guid.NewGuid())).CoverageVerified);
        foreach (var mixSnapshot in new[] { false, true })
        {
            var first = Row(snapshot, checkpoint, team, 0);
            var second = Row(mixSnapshot ? Guid.NewGuid() : snapshot,
                mixSnapshot ? checkpoint : Guid.NewGuid(), team, 1);
            var result = EfRecentFormReader.CreateResult(new[] { first, second }, new(Guid.NewGuid()));
            Assert.False(result.CoverageVerified);
            Assert.Empty(result.ResultsByTeam);
        }
    }

    [Fact]
    public void DuplicateMatchesAndIncorrectPerspectiveRejectWholeResult()
    {
        var snapshot = Guid.NewGuid();
        var checkpoint = Guid.NewGuid();
        var team = Guid.NewGuid();
        var first = Row(snapshot, checkpoint, team, 0);
        Assert.False(EfRecentFormReader.CreateResult(new[] { first, first }, new(Guid.NewGuid())).CoverageVerified);
        first.Result = "L";
        Assert.False(EfRecentFormReader.CreateResult(new[] { first }, new(Guid.NewGuid())).CoverageVerified);
    }

    [Fact]
    public void ResultsUseAscendingKickoffThenCanonicalGuidOrdering()
    {
        var snapshot = Guid.NewGuid();
        var checkpoint = Guid.NewGuid();
        var team = Guid.NewGuid();
        var first = Row(snapshot, checkpoint, team, 1);
        var second = Row(snapshot, checkpoint, team, 2);
        var third = Row(snapshot, checkpoint, team, 3);
        first.KickoffUtc = second.KickoffUtc = Now.AddHours(-1);
        first.MatchId = Guid.Parse("7fffffff-ffff-ffff-ffff-ffffffffffff");
        second.MatchId = Guid.Parse("80000000-0000-0000-0000-000000000000");
        third.KickoffUtc = Now;
        var result = EfRecentFormReader.CreateResult(new[] { third, second, first }, new(Guid.NewGuid()));
        Assert.True(result.CoverageVerified);
        Assert.Equal(new[] { first.MatchId!.Value, second.MatchId!.Value, third.MatchId!.Value },
            result.ResultsByTeam[team].Select(match => match.MatchId));
    }

    [Fact]
    public void HomeAwayAndDrawOutcomesArePreservedWithoutChangingPublicContract()
    {
        var snapshot = Guid.NewGuid();
        var checkpoint = Guid.NewGuid();
        var home = Guid.NewGuid();
        var away = Guid.NewGuid();
        var h = Row(snapshot, checkpoint, home, 0);
        h.HomeTeamId = home; h.AwayTeamId = away; h.HomeGoals = 2; h.AwayGoals = 1; h.Result = "W";
        var a = Row(snapshot, checkpoint, away, 0);
        a.MatchId = h.MatchId; a.HomeTeamId = home; a.AwayTeamId = away; a.HomeGoals = 2; a.AwayGoals = 1; a.Result = "L";
        var d = Row(snapshot, checkpoint, home, 1);
        d.HomeTeamId = away; d.AwayTeamId = home; d.HomeGoals = d.AwayGoals = 0; d.Result = "D";
        var result = EfRecentFormReader.CreateResult(new[] { h, a, d }, new(Guid.NewGuid()));
        Assert.True(result.CoverageVerified);
        Assert.Equal(new[] { "W", "D" }, result.ResultsByTeam[home].Select(match => match.Result));
        Assert.Equal("L", Assert.Single(result.ResultsByTeam[away]).Result);
        var wire = new StandingRowResponse(1, new(home, "Synthetic"));
        Assert.Equal("unavailable", wire.RecentForm.Availability);
        Assert.Equal("match_coverage_unverified", wire.RecentForm.Reason);
        Assert.Null(wire.RecentForm.Results);
    }

    private static RecentFormReadRow Row(Guid snapshot, Guid checkpoint, Guid team, int? index = null) => new()
    {
        SnapshotId = snapshot, CheckpointId = checkpoint, TeamId = team,
        MatchId = index.HasValue ? Guid.NewGuid() : null,
        ProviderMatchId = index.HasValue ? (101 + index).ToString() : null,
        KickoffUtc = index.HasValue ? Now.AddHours(-10 + index.Value) : null,
        HomeTeamId = index.HasValue ? team : null, AwayTeamId = index.HasValue ? Guid.NewGuid() : null,
        HomeGoals = index.HasValue ? 2 : null, AwayGoals = index.HasValue ? 1 : null,
        Result = index.HasValue ? "W" : null
    };

    [Fact]
    public void ExactCurrentCheckpointWithCompleteMembershipIsEligible()
    {
        var f = new Fixture();
        Assert.True(Eligible(f));
        Assert.True(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
    }

    [Theory]
    [InlineData("SnapshotId")]
    [InlineData("StateId")]
    [InlineData("SeasonId")]
    [InlineData("ProviderKey")]
    [InlineData("TableType")]
    [InlineData("Scope")]
    [InlineData("Stage")]
    [InlineData("GroupKey")]
    [InlineData("StageKey")]
    [InlineData("Generation")]
    [InlineData("MappingGeneration")]
    [InlineData("PolicyVersion")]
    [InlineData("CutoffMeaning")]
    [InlineData("BatchId")]
    public void CheckpointCannotCrossAnExactEvidenceBoundary(string property)
    {
        var f = new Fixture();
        Mutate(f.Checkpoint, property);
        Assert.False(Eligible(f));
    }

    [Theory]
    [InlineData("SeasonId")]
    [InlineData("ProviderKey")]
    [InlineData("TableType")]
    [InlineData("Scope")]
    [InlineData("Stage")]
    [InlineData("GroupKey")]
    [InlineData("StageKey")]
    [InlineData("ProviderCompetitionId")]
    [InlineData("ProviderSeasonId")]
    public void SelectedSnapshotScopeMustMatchEvidence(string property)
    {
        var f = new Fixture();
        Mutate(f.Snapshot, property);
        Assert.False(Eligible(f));
    }

    [Theory]
    [InlineData("CurrentCheckpointId")]
    [InlineData("SeasonId")]
    [InlineData("ProviderKey")]
    [InlineData("Generation")]
    [InlineData("TableType")]
    [InlineData("Scope")]
    [InlineData("Stage")]
    [InlineData("GroupKey")]
    public void CurrentStateMustMatchSelectedCheckpoint(string property)
    {
        var f = new Fixture();
        Mutate(f.State, property);
        Assert.False(Eligible(f));
    }

    [Fact]
    public void MissingPointerMembershipCorrectionsInvalidationAndExpiryRejectCoverage()
    {
        var f = new Fixture();
        Assert.False(Eligible(f, membershipCount: 379));
        Assert.False(Eligible(f, corrections: true));
        Assert.False(Eligible(f, now: f.Checkpoint.ExpiresAtUtc));
        Assert.False(Eligible(f, now: f.Checkpoint.ExpiresAtUtc.AddTicks(1)));
        Set(f.State, "CurrentCheckpointId", null);
        Assert.False(Eligible(f));
        f = new Fixture();
        f.Checkpoint.Invalidate(Now, "synthetic-correction");
        Assert.False(Eligible(f));
        f = new Fixture();
        Set(f.Checkpoint, "SuccessorId", Guid.NewGuid());
        Assert.False(Eligible(f));
    }

    [Theory]
    [InlineData("Complete")]
    [InlineData("Reconciled")]
    public void VerificationFlagsAreRequired(string property)
    {
        var f = new Fixture();
        Set(f.Checkpoint, property, false);
        Assert.False(Eligible(f));
    }

    [Theory]
    [InlineData("CheckpointId")]
    [InlineData("CheckpointGeneration")]
    [InlineData("VersionGeneration")]
    [InlineData("StateId")]
    [InlineData("SeasonId")]
    [InlineData("ProviderKey")]
    [InlineData("MatchId")]
    [InlineData("MatchVersionId")]
    [InlineData("HomeTeamId")]
    [InlineData("AwayTeamId")]
    [InlineData("IdentityScope")]
    [InlineData("ProviderMatchId")]
    public void OnlyExplicitExactImmutableMembershipCanContribute(string property)
    {
        var f = new Fixture();
        Mutate(f.Membership, property);
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
    }

    [Theory]
    [InlineData(FootballMatchStatus.Unknown)]
    [InlineData(FootballMatchStatus.Scheduled)]
    [InlineData(FootballMatchStatus.Live)]
    [InlineData(FootballMatchStatus.Postponed)]
    [InlineData(FootballMatchStatus.Cancelled)]
    [InlineData(FootballMatchStatus.Suspended)]
    public void UnfinishedAndIneligibleStatusesNeverContribute(FootballMatchStatus status)
    {
        var f = new Fixture();
        Set(f.Version, "Status", status);
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
    }

    [Theory]
    [InlineData("KickoffPresence")]
    [InlineData("StatusPresence")]
    [InlineData("HomeGoalsPresence")]
    [InlineData("AwayGoalsPresence")]
    [InlineData("DurationPresence")]
    public void FinishedEvidenceRequiresKnownSourceFields(string property)
    {
        var f = new Fixture();
        Set(f.Version, property, SourceFieldPresence.Unsupported);
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
    }

    [Theory]
    [InlineData("HomeGoals", -1)]
    [InlineData("AwayGoals", -1)]
    [InlineData("HomeGoals", null)]
    [InlineData("AwayGoals", null)]
    public void FullTimeGoalsMustBeCompleteAndNonnegative(string property, int? value)
    {
        var f = new Fixture();
        Set(f.Version, property, value);
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("EXTRA_TIME")]
    [InlineData("PENALTY_SHOOTOUT")]
    public void OnlyRegularDurationContributes(string? duration)
    {
        var f = new Fixture();
        Set(f.Version, "Duration", duration);
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
    }

    [Fact]
    public void CutoffIsInclusiveButFutureNullAndNonUtcKickoffsAreIneligible()
    {
        var f = new Fixture();
        Set(f.Version, "KickoffUtc", f.Checkpoint.CutoffUtc);
        Assert.True(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
        Set(f.Version, "KickoffUtc", f.Checkpoint.CutoffUtc.AddTicks(1));
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
        Set(f.Version, "KickoffUtc", null);
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
        Set(f.Version, "KickoffUtc", DateTime.SpecifyKind(Now, DateTimeKind.Unspecified));
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
    }

    [Fact]
    public void FutureGenerationsAndRetractedVersionsCannotContribute()
    {
        var f = new Fixture();
        Set(f.Version, "Generation", f.Checkpoint.Generation + 1);
        Set(f.Membership, "VersionGeneration", f.Version.Generation);
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
        f = new Fixture();
        Set(f.Version, "Disposition", MatchVersionDisposition.Retracted);
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
    }

    [Fact]
    public void ExplicitlyRetainedOlderVersionIsValidButMembershipGenerationMustMatchIt()
    {
        var f = new Fixture();
        Set(f.Version, "Generation", 0L);
        Set(f.Membership, "VersionGeneration", 0L);
        Assert.True(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
        Set(f.Membership, "VersionGeneration", 1L);
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
    }

    [Fact]
    public void MembershipCannotAuthorizeWrongProfileIdentityScopeOrVersionPolicy()
    {
        var f = new Fixture();
        Set(f.Version, "IdentityScope", "different-profile");
        Set(f.Membership, "IdentityScope", "different-profile");
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
        f = new Fixture();
        Set(f.Version, "PolicyVersion", "different-policy");
        Assert.False(EfRecentFormReader.IsVersionEligible(f.Membership, f.Version, f.Checkpoint));
    }

    private static bool Eligible(Fixture f, int membershipCount = 380, bool corrections = false, DateTime? now = null) =>
        EfRecentFormReader.IsCheckpointEligible(f.Snapshot, f.State, f.Checkpoint, f.Batch, Policy,
            now ?? Now, membershipCount, corrections);

    private static void Mutate(object target, string property)
    {
        var current = target.GetType().GetProperty(property)!.GetValue(target);
        Set(target, property, current switch
        {
            Guid => Guid.NewGuid(), long value => value + 1, string => "different-boundary",
            _ => throw new InvalidOperationException("Unsupported synthetic mutation.")
        });
    }

    private static void Set(object target, string property, object? value) =>
        target.GetType().GetProperty(property)!.SetValue(target, value);

    private sealed class Fixture
    {
        public Fixture()
        {
            var season = new Season(new Competition(new Sport("football", "Football"), "PL", "Premier League"),
                "2026/27", new(2026, 8, 1), new(2027, 6, 1));
            State = new(Guid.NewGuid(), season, new("football-data.org", "TOTAL", "REGULAR_SEASON", null));
            var capture = new FootballSourceCapture("{}", "synthetic-json", "synthetic-digest", Now, Now);
            Batch = new(Guid.NewGuid(), State, "synthetic-key", "synthetic-profile", "2021", "2502",
                Policy.PolicyVersion, capture, capture, 0, 1, IngestionBatchOutcome.Published, Now);
            Snapshot = new(season, State.ProviderKey, Now, "TOTAL", "REGULAR_SEASON", "REGULAR_SEASON", null, "2021", "2502", 2026);
            Checkpoint = new(Guid.NewGuid(), Batch, Snapshot, 0, "synthetic-manifest", Now,
                Policy.CutoffMeaning, Now, Now.AddMinutes(5), 380, true, true);
            State.Advance(0, Checkpoint, Checkpoint.Id);
            var match = new FootballMatch(season, new(season, new FootballTeam("Home")), new(season, new FootballTeam("Away")));
            Version = new(Guid.NewGuid(), Batch, match, "competition:PL/season:2026", "101", 0,
                new(Now.AddHours(-1), SourceFieldPresence.Value, FootballMatchStatus.Finished, SourceFieldPresence.Value,
                    2, SourceFieldPresence.Value, 1, SourceFieldPresence.Value, "REGULAR", SourceFieldPresence.Value,
                    "REGULAR_SEASON", SourceFieldPresence.Value, null, SourceFieldPresence.Null));
            Membership = new(Checkpoint, Version);
        }
        public FootballSeasonIngestionState State { get; }
        public FootballIngestionBatch Batch { get; }
        public FootballStandingSnapshot Snapshot { get; }
        public FootballCoverageCheckpoint Checkpoint { get; }
        public FootballMatchVersion Version { get; }
        public FootballCheckpointMatch Membership { get; }
    }

    private static SportStatsDbContext Context(RejectConnection guard) => new(
        new DbContextOptionsBuilder<SportStatsDbContext>()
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
