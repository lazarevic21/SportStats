using SportStats.Application.Football.Ingestion;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.Persistence.CombinedIngestion;
using Xunit;

namespace SportStats.IntegrationTests;

/// <summary>
/// Offline, database-free checks of the P4 synthetic scope: the real CombinedIngestionOperation must accept it, the
/// adverse replacement must invalidate only, and the calculator must see the intended shapes. These prove the test
/// data, not PostgreSQL behaviour.
/// </summary>
public sealed class RecentFormSyntheticScopeTests
{
    private static RecentFormSyntheticScope Scope() => new(new Sport("football", "Football"));

    [Fact]
    public async Task RealOperationPublishesTheSyntheticScope()
    {
        var scope = Scope();
        var prior = await PostgreSqlTestDatabaseFixture.CapturePriorPublicationAsync(scope, CancellationToken.None);
        Assert.Equal(IngestionBatchOutcome.Published, prior.Stage.Batch.Outcome);
        Assert.Equal(380, prior.Stage.Versions.Count);
        Assert.Equal(380, prior.Stage.Membership.Count);
        Assert.Equal(22, prior.Stage.Versions.Count(v => v.Status == FootballMatchStatus.Finished));
        Assert.Contains(prior.Stage.Versions, v => v.Status == FootballMatchStatus.Postponed);
        Assert.Equal(20, prior.Stage.Standings!.Rows.Count);
        Assert.Equal(RecentFormSyntheticScope.CutoffMeaning, prior.Stage.Checkpoint!.CutoffMeaning);
        Assert.Equal(RecentFormSyntheticScope.CutoffUtc, prior.Stage.Checkpoint.CutoffUtc);
        Assert.NotNull(prior.Stage.Batch.RequestFingerprint);
    }

    [Fact]
    public async Task AdverseReplacementInvalidatesOnlyAgainstThePublishedGeneration()
    {
        var scope = Scope();
        var prior = await PostgreSqlTestDatabaseFixture.CapturePriorPublicationAsync(scope, CancellationToken.None);
        var checkpoint = prior.Stage.Checkpoint!;
        var state = new FootballSeasonIngestionState(scope.StateId, scope.Season, RecentFormSyntheticScope.IngestionScope, 1, checkpoint.Id, checkpoint.Id);
        var capture = new PostgreSqlTestDatabaseFixture.StageCaptureSession(scope, state, checkpoint);
        var (request, evidence) = scope.AdverseReplacement(checkpoint.Id);
        var result = await CombinedIngestionOperation.ExecuteAsync(capture, request, evidence);
        Assert.Equal(CombinedIngestionDisposition.InvalidationOnly, result.Disposition);
        Assert.Equal(2, result.Generation);
        Assert.Equal(IngestionBatchOutcome.InvalidationOnly, capture.Stage!.Batch.Outcome);
        Assert.Null(capture.Stage.Checkpoint);
    }

    [Fact]
    public async Task StaleAndConflictingRequestsAreBuiltAsTheLiveScenariosExpect()
    {
        var scope = Scope();
        var prior = await PostgreSqlTestDatabaseFixture.CapturePriorPublicationAsync(scope, CancellationToken.None);
        var conflicting = prior.Request with { MatchCapture = scope.Capture with { ServerDateUtc = scope.Capture.RetrievedAtUtc } };
        var original = CombinedIngestionCapturePreparation.Prepare(prior.Request);
        var changed = CombinedIngestionCapturePreparation.Prepare(conflicting);
        Assert.NotEqual(original.MatchesCapture, changed.MatchesCapture);
        var stale = new PostgreSqlTestDatabaseFixture.StageCaptureSession(scope,
            new FootballSeasonIngestionState(scope.StateId, scope.Season, RecentFormSyntheticScope.IngestionScope, 1));
        var result = await CombinedIngestionOperation.ExecuteAsync(stale, scope.Request(5003, "p4-stale-batch", 0), scope.Evidence(1));
        Assert.Equal(CombinedIngestionDisposition.StaleGeneration, result.Disposition);
    }

    [Fact]
    public void CalculatorSeesZeroToMoreThanFiveResultsAllOutcomesAndTheTie()
    {
        var scope = Scope();
        var calculation = scope.Calculate();
        Assert.True(calculation.Succeeded);
        int Count(int team) => calculation.ResultsByTeam[scope.Participants[team].TeamId].Count;
        Assert.Equal(5, Count(0));
        Assert.Equal(5, Count(1));
        Assert.Equal(2, Count(2));
        Assert.Equal(1, Count(6));
        Assert.Equal(0, Count(19));
        Assert.Equal(3, calculation.ResultsByTeam.Values.SelectMany(x => x).Select(x => x.Result).Distinct().Count());
        Assert.All(calculation.ResultsByTeam[scope.Participants[0].TeamId], x => Assert.Equal(RecentFormSyntheticScope.TiedKickoffUtc, x.KickoffUtc));
        Assert.Contains(calculation.ResultsByTeam[scope.Participants[1].TeamId], x => x.KickoffUtc == RecentFormSyntheticScope.CutoffUtc);
    }

    [Fact]
    public void IdentifiersAreUniquePerRunAndAcrossTheScope()
    {
        var first = Scope();
        var second = Scope();
        Assert.NotEqual(first.StateId, second.StateId);
        Assert.Equal(380, first.Matches.Select(m => m.Id).Distinct().Count());
        Assert.DoesNotContain(second.Matches.Select(m => m.Id), first.Matches.Select(m => m.Id).Contains);
    }
}
