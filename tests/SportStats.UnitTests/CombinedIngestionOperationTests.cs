using System.Globalization;
using SportStats.Application.Football.Coverage;
using SportStats.Application.Football.Ingestion;
using SportStats.Domain.Football;
using SportStats.Infrastructure.Persistence.CombinedIngestion;
using Xunit;

namespace SportStats.UnitTests;

/// <summary>Synthetic lifecycle assertions, not proof of PostgreSQL transactions, locking or constraints.</summary>
public sealed class CombinedIngestionOperationTests
{
    [Fact]
    public async Task UntrustedInputCannotBeginATransactionOrWriteInvalidation()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), null);
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.DoesNotContain("begin", session.Events);
        Assert.Empty(session.Committed);
    }

    [Fact]
    public async Task CompleteSyntheticReadSetStages380ExactMembersAndCommitsOnce()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.Published, result.Disposition);
        var stage = Assert.Single(session.Committed);
        Assert.Equal(IngestionBatchOutcome.Published, stage.Batch.Outcome);
        Assert.Equal(380, stage.Versions.Count);
        Assert.Equal(380, stage.Membership.Count);
        Assert.Equal(20, stage.Standings!.Rows.Count);
        Assert.Equal(300, stage.Versions.Count(version => version.Status != FootballMatchStatus.Finished));
        Assert.All(stage.Versions.Where(version => version.Status != FootballMatchStatus.Finished), version =>
        {
            Assert.Null(version.HomeGoals);
            Assert.Null(version.AwayGoals);
            Assert.Equal(SourceFieldPresence.Null, version.HomeGoalsPresence);
        });
        Assert.Equal(fixture.Fixtures.Select(identity => identity.MatchId).Order(), stage.Membership.Select(member => member.MatchId).Order());
        Assert.All(stage.Membership, member => Assert.Equal(stage.Checkpoint!.Id, member.CheckpointId));
        Assert.Equal(1, result.Generation);
        Assert.Equal(1, session.Events.Count(value => value == "commit"));
        Assert.True(session.Events.IndexOf("lock") < session.Events.IndexOf("reread"));
        Assert.True(session.Events.IndexOf("stage") < session.Events.IndexOf("finalize"));
        Assert.True(session.Events.IndexOf("finalize") < session.Events.IndexOf("commit"));
    }

    [Fact]
    public async Task ChangedGenerationRejectsCapturedBatchWithoutRereadingOrStaging()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture, generation: 1);
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.StaleGeneration, result.Disposition);
        Assert.DoesNotContain("reread", session.Events);
        Assert.DoesNotContain("stage", session.Events);
        Assert.Contains("rollback", session.Events);
        Assert.Empty(session.Committed);
    }

    [Fact]
    public async Task SecondSyntheticWriterWithSameCapturedBaselineCannotOverwriteFirstCommit()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var request = Request(fixture);
        var first = await CombinedIngestionOperation.ExecuteAsync(session, request, Evidence(fixture));
        var second = await CombinedIngestionOperation.ExecuteAsync(session, request with
        {
            BatchId = CombinedIngestionTestFixture.Id(9000), IdempotencyKey = "synthetic-competing-batch"
        }, Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.Published, first.Disposition);
        Assert.Equal(CombinedIngestionDisposition.StaleGeneration, second.Disposition);
        Assert.Single(session.Committed);
        Assert.Equal(1, session.Events.Count(value => value == "commit"));
    }

    [Fact]
    public async Task IdenticalRetryReturnsExistingBatchEvenAfterGenerationAdvanced()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var request = Request(fixture);
        var first = await CombinedIngestionOperation.ExecuteAsync(session, request, Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.Published, first.Disposition);
        var priorCount = session.Committed.Count;
        var retry = await CombinedIngestionOperation.ExecuteAsync(session, request, Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.AlreadyApplied, retry.Disposition);
        Assert.Equal(first.Generation, retry.Generation);
        Assert.Equal(priorCount, session.Committed.Count);
    }

    [Fact]
    public async Task SameIdempotencyKeyWithDifferentCaptureIsRejectedWithoutSecondCommit()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var request = Request(fixture);
        await CombinedIngestionOperation.ExecuteAsync(session, request, Evidence(fixture));
        var altered = request with { BatchId = CombinedIngestionTestFixture.Id(9001) };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, altered, Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.Single(session.Committed);
    }

    [Theory]
    [InlineData("missing-team")]
    [InlineData("duplicate-team")]
    [InlineData("missing-match")]
    [InlineData("conflicting-match")]
    public async Task IncompleteOrConflictingAuthoritativeMappingsRejectAllWrites(string failure)
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        session.ReadSet = failure switch
        {
            "missing-team" => session.ReadSet with { Participants = session.ReadSet.Participants.Skip(1).ToArray() },
            "duplicate-team" => session.ReadSet with { Participants = [.. session.ReadSet.Participants.Skip(1), session.ReadSet.Participants[1]] },
            "missing-match" => session.ReadSet with { Matches = session.ReadSet.Matches.Skip(1).ToArray() },
            _ => session.ReadSet with { Matches = [session.ReadSet.Matches[0] with { ProviderMatchId = "9999" }, .. session.ReadSet.Matches.Skip(1)] }
        };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.Empty(session.Committed);
        Assert.DoesNotContain("stage", session.Events);
        Assert.DoesNotContain("finalize", session.Events);
    }

    [Fact]
    public async Task PartialManifestCannotPublishFromSuccessfulArithmetic()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var evidence = Evidence(fixture);
        evidence = evidence with { Coverage = evidence.Coverage with { Manifest = evidence.Coverage.Manifest with { Fixtures = fixture.Fixtures.Take(379).ToArray() } } };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), evidence);
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.Empty(session.Committed);
    }

    [Fact]
    public async Task StandingsReconciliationFailureWithoutTrustedAdverseEvidenceRollsBack()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var request = Request(fixture);
        request = request with { StandingsJson = request.StandingsJson.Replace("\"goalsFor\":0", "\"goalsFor\":1").Replace("\"goalDifference\":0", "\"goalDifference\":1") };
        var evidence = Evidence(fixture);
        var result = await CombinedIngestionOperation.ExecuteAsync(session, request, evidence);
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.Empty(session.Committed);
        Assert.DoesNotContain("finalize", session.Events);
    }

    [Fact]
    public async Task VerifiedFlagsCannotSubstituteForExactSourceScoreBinding()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var evidence = Evidence(fixture);
        evidence = evidence with { Coverage = evidence.Coverage with { Observations =
            [evidence.Coverage.Observations[0] with { HomeGoals = 9 }, .. evidence.Coverage.Observations.Skip(1)] } };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), evidence);
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.DoesNotContain("stage", session.Events);
        Assert.Empty(session.Committed);
    }

    [Theory]
    [InlineData("source")]
    [InlineData("time")]
    [InlineData("duration")]
    [InlineData("revision")]
    public async Task PublicationRequiresGenuineSourceCaptureAndDurationAgreement(string changed)
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var evidence = Evidence(fixture);
        var first = evidence.Coverage.Observations[0];
        var altered = changed switch
        {
            "source" => first with { Provenance = first.Provenance! with { SourceIdentity = "different-endpoint" } },
            "time" => first with { Provenance = first.Provenance! with { RetrievedAtUtc = fixture.Capture.RequestStartedAtUtc } },
            "duration" => first with { Duration = "EXTRA_TIME" },
            _ => first with { Provenance = first.Provenance! with { ProviderRevisionId = "invented-revision" } }
        };
        evidence = evidence with { Coverage = evidence.Coverage with { Observations = [altered, .. evidence.Coverage.Observations.Skip(1)] } };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), evidence);
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.Empty(session.Committed);
        Assert.DoesNotContain("stage", session.Events);
    }

    [Fact]
    public async Task MalformedObservationWithApprovalStillCannotBeginOrInvalidate()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture) with { MatchesJson = "{malformed" }, Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.DoesNotContain("begin", session.Events);
        Assert.Empty(session.Committed);
    }

    [Fact]
    public async Task PersistedObservationDropsUnsupportedRawContentsWithoutInventingProviderRevision()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var request = Request(fixture) with { MatchesJson = fixture.MatchJson.Replace("\"id\":1,", "\"unrecognized\":\"synthetic-private-text\",\"id\":1,", StringComparison.Ordinal) };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, request, Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.Published, result.Disposition);
        var batch = Assert.Single(session.Committed).Batch;
        Assert.DoesNotContain("synthetic-private-text", batch.MatchObservation);
        Assert.Null(batch.MatchProviderRevision);
        Assert.Null(batch.StandingsProviderRevision);
        Assert.Equal(CombinedIngestionCapturePreparation.Digest(batch.MatchObservation), batch.MatchDigest);
    }

    [Theory]
    [InlineData("baseline")]
    [InlineData("capture")]
    [InlineData("policy")]
    public async Task IdempotencyCannotHideDifferentBaselineCaptureOrPolicy(string changed)
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var request = Request(fixture);
        var evidence = Evidence(fixture);
        await CombinedIngestionOperation.ExecuteAsync(session, request, evidence);
        if (changed == "baseline") request = request with { BaselineGeneration = 1 };
        if (changed == "capture") request = request with { MatchCapture = fixture.Capture with { ServerDateUtc = fixture.Capture.RetrievedAtUtc } };
        if (changed == "policy") evidence = evidence with { PolicyVersion = "different-policy" };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, request, evidence);
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.Single(session.Committed);
    }

    [Fact]
    public async Task PrecommitCancellationRollsBackWithIndependentCleanupToken()
    {
        var fixture = new CombinedIngestionTestFixture();
        using var cancellation = new CancellationTokenSource();
        var session = new Session(fixture) { AfterStage = cancellation.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture), cancellation.Token));
        Assert.Empty(session.Committed);
        Assert.DoesNotContain("commit", session.Events);
        Assert.Contains("rollback", session.Events);
        Assert.NotEqual(cancellation.Token, session.RollbackToken);
        Assert.False(session.RollbackToken.IsCancellationRequested);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommitResponseFailureIncludingCancellationReportsUnknownWithoutRetry(bool cancellation)
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture) { CommitFailure = cancellation ? new OperationCanceledException() : new InvalidOperationException("Synthetic transport failure") };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.CommitUnknown, result.Disposition);
        Assert.Equal(Request(fixture).BatchId, result.BatchId);
        Assert.Equal(Request(fixture).IdempotencyKey, result.IdempotencyKey);
        Assert.Equal(1, session.Events.Count(value => value == "begin"));
        Assert.Equal(1, session.Events.Count(value => value == "commit"));
    }

    [Fact]
    public async Task CommitAppliedButResponseLostRequiresCallerLookupInsteadOfBlindSecondBatch()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture) { FailAfterCommitApplied = true };
        var request = Request(fixture);
        var result = await CombinedIngestionOperation.ExecuteAsync(session, request, Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.CommitUnknown, result.Disposition);
        Assert.Equal("authoritative_batch_lookup_required", result.Reason);
        Assert.Single(session.Committed);
        Assert.Equal(1, session.Events.Count(value => value == "commit"));
        // A separate explicit retry simulates the caller's authoritative same-key lookup.
        var resolved = await CombinedIngestionOperation.ExecuteAsync(session, request, Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.AlreadyApplied, resolved.Disposition);
        Assert.Single(session.Committed);
    }

    [Fact]
    public async Task SaveFailureRollsBackWithoutPublishingAnyStagedRows()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture) { FailSave = true };
        await Assert.ThrowsAsync<FormatException>(() => CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture)));
        Assert.Empty(session.Committed);
        Assert.Contains("rollback", session.Events);
        Assert.DoesNotContain("commit", session.Events);
        Assert.Equal(new[] { "clear", "dispose" }, session.Events.TakeLast(2));
    }

    [Fact]
    public async Task UnconfirmedRollbackReportsCleanupUnknownInsteadOfRejectionOrSuccess()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture) { FailSave = true, FailRollback = true };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.CleanupUnknown, result.Disposition);
        Assert.Empty(session.Committed);
        Assert.DoesNotContain("commit", session.Events);
    }

    [Theory]
    [InlineData("begin", false)]
    [InlineData("lock", false)]
    [InlineData("reread", false)]
    [InlineData("stage", false)]
    [InlineData("save", false)]
    [InlineData("finalize", false)]
    [InlineData("begin", true)]
    [InlineData("lock", true)]
    [InlineData("reread", true)]
    [InlineData("stage", true)]
    [InlineData("save", true)]
    [InlineData("finalize", true)]
    public async Task EveryPrecommitFailureOrCancellationAttemptsRollbackAndDisposal(string phase, bool canceled)
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture) { FailAt = phase, ThrowCancellation = canceled };
        if (canceled)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture)));
        else
            await Assert.ThrowsAsync<FormatException>(() => CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture)));
        Assert.Empty(session.Committed);
        Assert.DoesNotContain("commit", session.Events);
        Assert.Contains("rollback", session.Events);
        Assert.Equal(new[] { "clear", "dispose" }, session.Events.TakeLast(2));
    }

    [Theory]
    [InlineData("clear")]
    [InlineData("dispose")]
    public async Task PostcommitCleanupFailureCannotReportConfirmedPublication(string phase)
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture) { FailAt = phase };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture));
        Assert.Equal(CombinedIngestionDisposition.CommitUnknown, result.Disposition);
        Assert.Single(session.Committed);
        Assert.Contains("dispose", session.Events);
    }

    [Theory]
    [InlineData("clear")]
    [InlineData("dispose")]
    public async Task CancellationWithFailedCleanupReportsUnconfirmedCleanup(string phase)
    {
        var fixture = new CombinedIngestionTestFixture();
        using var cancellation = new CancellationTokenSource();
        var session = new Session(fixture) { AfterStage = cancellation.Cancel, FailAt = phase };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture), cancellation.Token);
        Assert.Equal(CombinedIngestionDisposition.CleanupUnknown, result.Disposition);
        Assert.Empty(session.Committed);
        Assert.DoesNotContain("commit", session.Events);
        Assert.Contains("rollback", session.Events);
        Assert.Contains("dispose", session.Events);
    }

    [Fact]
    public async Task VerificationCannotPredateEitherCompletedCapture()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        var evidence = Evidence(fixture);
        evidence = evidence with { Coverage = evidence.Coverage with { Freshness = evidence.Coverage.Freshness with
            { VerifiedAtUtc = fixture.Capture.RequestStartedAtUtc } } };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), evidence);
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.DoesNotContain("begin", session.Events);
        Assert.Empty(session.Committed);
    }

    [Fact]
    public async Task BoundAuthenticatedAdverseEvidenceCommitsInvalidationOnlyWhenReplacementCannotReconcile()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture));
        var obsolete = session.ReadSet.CurrentCheckpoint!;
        var (request, evidence) = AdverseReplacement(fixture, obsolete);
        var result = await CombinedIngestionOperation.ExecuteAsync(session, request, evidence);
        Assert.Equal(CombinedIngestionDisposition.InvalidationOnly, result.Disposition);
        Assert.Equal(2, result.Generation);
        Assert.Null(result.CheckpointId);
        var invalidation = session.Committed[1];
        Assert.Equal(IngestionBatchOutcome.InvalidationOnly, invalidation.Batch.Outcome);
        Assert.Null(invalidation.Checkpoint);
        Assert.Null(invalidation.Standings);
        Assert.Empty(invalidation.Membership);
        Assert.Equal("synthetic-authenticated-adverse", obsolete.InvalidationReason);
        Assert.Null(session.CurrentCheckpointId);
        Assert.Equal(obsolete.Id, session.ManifestBaselineId);
    }

    [Fact]
    public async Task UntrustedCorrectionCannotInvalidatePreviouslyPublishedCoverage()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture));
        var obsolete = session.ReadSet.CurrentCheckpoint!;
        var (request, _) = AdverseReplacement(fixture, obsolete);
        var result = await CombinedIngestionOperation.ExecuteAsync(session, request, null);
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.Single(session.Committed);
        Assert.Null(obsolete.InvalidatedAtUtc);
        Assert.Equal(obsolete.Id, session.CurrentCheckpointId);
    }

    [Fact]
    public async Task AuthenticatedAdverseInvalidationDoesNotDependOnDuplicateReplacementClaims()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture));
        var obsolete = session.ReadSet.CurrentCheckpoint!;
        var (request, evidence) = AdverseReplacement(fixture, obsolete);
        evidence = evidence with { Coverage = evidence.Coverage with { Manifest = evidence.Coverage.Manifest with
            { Fixtures = [evidence.Coverage.Manifest.Fixtures[0], .. evidence.Coverage.Manifest.Fixtures.Skip(2), evidence.Coverage.Manifest.Fixtures[0]] } } };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, request, evidence);
        Assert.Equal(CombinedIngestionDisposition.InvalidationOnly, result.Disposition);
        Assert.Null(session.CurrentCheckpointId);
        Assert.NotNull(obsolete.InvalidatedAtUtc);
        Assert.Equal(IngestionBatchOutcome.InvalidationOnly, session.Committed[1].Batch.Outcome);
    }

    [Fact]
    public async Task OldUnchangedFieldsCannotRepublishCoverageAfterAuthenticatedInvalidationWithoutCorrectionClosure()
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture));
        var obsolete = session.ReadSet.CurrentCheckpoint!;
        var (adverseRequest, adverseEvidence) = AdverseReplacement(fixture, obsolete);
        var invalidated = await CombinedIngestionOperation.ExecuteAsync(session, adverseRequest, adverseEvidence);
        Assert.Equal(CombinedIngestionDisposition.InvalidationOnly, invalidated.Disposition);
        var recapture = Request(fixture) with { BatchId = CombinedIngestionTestFixture.Id(5003),
            IdempotencyKey = "synthetic-recapture-without-correction-closure", BaselineGeneration = 2 };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, recapture, Evidence(fixture, 3));
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.Equal("correction_policy_unresolved", result.Reason);
        Assert.Equal(2, session.Committed.Count);
        Assert.Null(session.CurrentCheckpointId);
        Assert.Equal(obsolete.Id, session.ManifestBaselineId);
        Assert.Equal(2, session.Events.Count(value => value == "commit"));
    }

    [Theory]
    [InlineData("checkpoint")]
    [InlineData("digest")]
    [InlineData("generation")]
    public async Task AdverseAssertionMustBindTheExactTargetGenerationAndSourcePair(string changed)
    {
        var fixture = new CombinedIngestionTestFixture();
        var session = new Session(fixture);
        await CombinedIngestionOperation.ExecuteAsync(session, Request(fixture), Evidence(fixture));
        var obsolete = session.ReadSet.CurrentCheckpoint!;
        var (request, evidence) = AdverseReplacement(fixture, obsolete);
        evidence = evidence with { Adverse = changed switch
        {
            "checkpoint" => evidence.Adverse! with { CheckpointId = CombinedIngestionTestFixture.Id(9999) },
            "digest" => evidence.Adverse! with { MatchDigest = new string('0', 64) },
            _ => evidence.Adverse! with { BaselineGeneration = 0 }
        } };
        var result = await CombinedIngestionOperation.ExecuteAsync(session, request, evidence);
        Assert.Equal(CombinedIngestionDisposition.Rejected, result.Disposition);
        Assert.Single(session.Committed);
        Assert.Null(obsolete.InvalidatedAtUtc);
    }

    private static (CombinedIngestionRequest Request, CombinedIngestionApprovedEvidence Evidence) AdverseReplacement(
        CombinedIngestionTestFixture fixture, FootballCoverageCheckpoint checkpoint)
    {
        var request = Request(fixture) with { BatchId = CombinedIngestionTestFixture.Id(5002), IdempotencyKey = "synthetic-adverse-batch", BaselineGeneration = 1,
            StandingsJson = fixture.StandingsJson.Replace("\"goalsFor\":0", "\"goalsFor\":1").Replace("\"goalDifference\":0", "\"goalDifference\":1") };
        var evidence = Evidence(fixture, 2);
        evidence = evidence with { Coverage = evidence.Coverage with { Snapshot = evidence.Coverage.Snapshot with { Rows =
            evidence.Coverage.Snapshot.Rows.Select(row => row with { GoalsFor = 1, GoalDifference = 1 }).ToArray() } } };
        var capture = CombinedIngestionCapturePreparation.Prepare(request);
        return (request, evidence with { Adverse = new(request.StateId, request.BaselineGeneration, checkpoint.Id,
            capture.MatchesCapture.Digest, capture.StandingsCapture.Digest, evidence.PolicyVersion, "synthetic-authenticated-adverse") });
    }

    private static CombinedIngestionRequest Request(CombinedIngestionTestFixture fixture) => new(
        CombinedIngestionTestFixture.Id(5000), CombinedIngestionTestFixture.Id(5001), "synthetic-batch-key", 0,
        fixture.MatchJson, fixture.Capture, fixture.StandingsJson, fixture.Capture);

    private static CombinedIngestionApprovedEvidence Evidence(CombinedIngestionTestFixture fixture, int generation = 1)
    {
        var version = CombinedIngestionOperation.CanonicalVersion(CombinedIngestionTestFixture.Id(5000), generation);
        var profile = CoverageProfile.PremierLeague2026(fixture.Season.CompetitionId, fixture.Season.Id);
        var participants = fixture.Participants.Select((participant, index) => new ParticipantMapping((index + 1).ToString(CultureInfo.InvariantCulture), participant.TeamId)).ToArray();
        var observations = fixture.Fixtures.Select((identity, index) => new CanonicalMatchEvidence(profile.Scope, identity,
            index < 80 ? CombinedIngestionTestFixture.Now.AddDays(-1) : CombinedIngestionTestFixture.Now.AddDays(1),
            index < 80 ? "FINISHED" : "TIMED", index < 80 ? 0 : null, index < 80 ? 0 : null,
            index < 80 ? "REGULAR" : null, new(CombinedIngestionTestFixture.Id(generation * 10000 + 3000 + index), "competition-matches-season", null, null,
                version, fixture.Capture.RetrievedAtUtc, null, EvidenceState.Verified, true, true, true, true))).ToArray();
        var rows = fixture.Standings.Rows.Select((row, index) => new StandingStatistics(fixture.Participants[index].TeamId,
            row.Played, row.Wins, row.Draws, row.Losses, row.GoalsFor, row.GoalsAgainst, row.GoalDifference)).ToArray();
        return new(new(profile, new(CombinedIngestionTestFixture.Id(generation * 10000 + 4000), profile.Scope, version, EvidenceState.Verified, participants, fixture.Fixtures),
            new(CombinedIngestionTestFixture.Id(generation * 10000 + 4001), profile.Scope, version, CombinedIngestionTestFixture.Now.AddMinutes(-2), EvidenceState.Verified, rows),
            observations, new(version, CombinedIngestionTestFixture.Now, EvidenceState.Verified, CombinedIngestionTestFixture.Id(4002)),
            version, CombinedIngestionTestFixture.Now), "synthetic-policy", "synthetic-manifest", "synthetic-observation-cutoff", CombinedIngestionTestFixture.Now.AddMinutes(5));
    }

    private sealed class Session : ICombinedIngestionSession
    {
        private readonly CombinedIngestionTestFixture fixture;
        private FootballSeasonIngestionState state;
        private CombinedIngestionStage? pending;
        private CombinedIngestionFinalization? finalization;
        internal List<string> Events { get; } = [];
        internal List<CombinedIngestionStage> Committed { get; } = [];
        internal CombinedIngestionReadSet ReadSet { get; set; }
        internal Action? AfterStage { get; init; }
        internal Exception? CommitFailure { get; init; }
        internal bool FailAfterCommitApplied { get; init; }
        internal bool FailSave { get; init; }
        internal bool FailRollback { get; init; }
        internal string? FailAt { get; init; }
        internal bool ThrowCancellation { get; init; }
        internal CancellationToken RollbackToken { get; private set; }
        internal Guid? CurrentCheckpointId => state.CurrentCheckpointId;
        internal Guid? ManifestBaselineId => state.ManifestBaselineId;

        internal Session(CombinedIngestionTestFixture fixture, long generation = 0)
        {
            this.fixture = fixture;
            state = new(CombinedIngestionTestFixture.Id(5000), fixture.Season, new("football-data.org", "TOTAL", "REGULAR_SEASON", null), generation);
            ReadSet = new(fixture.Season,
                fixture.Participants.Select((participant, index) => new CombinedParticipantMapping((index + 1).ToString(CultureInfo.InvariantCulture), participant)).ToArray(),
                fixture.Matches.Select((match, index) => new CombinedMatchMapping((index + 1).ToString(CultureInfo.InvariantCulture), match, null)).ToArray(), [], null);
        }
        public Task BeginAsync(CancellationToken token) { Events.Add("begin"); Fault("begin", token); return Task.CompletedTask; }
        public Task<FootballSeasonIngestionState?> LockStateAsync(Guid stateId, CancellationToken token) { Events.Add("lock"); Fault("lock", token); return Task.FromResult<FootballSeasonIngestionState?>(state.Id == stateId ? state : null); }
        public Task<FootballIngestionBatch?> FindBatchAsync(Guid stateId, string idempotencyKey, CancellationToken token)
        {
            Events.Add("find");
            return Task.FromResult(Committed.Select(stage => stage.Batch).SingleOrDefault(batch => batch.StateId == stateId && batch.IdempotencyKey == idempotencyKey));
        }
        public Task<CombinedIngestionReadSet> RereadIdentityAsync(FootballSeasonIngestionState value, SourcePreservingMatches matches, CancellationToken token) { Events.Add("reread"); Fault("reread", token); return Task.FromResult(ReadSet); }
        public Task StageAsync(CombinedIngestionStage stage, CancellationToken token) { Events.Add("stage"); Fault("stage", token); pending = stage; AfterStage?.Invoke(); return Task.CompletedTask; }
        public Task SaveAsync(CancellationToken token) { Events.Add("save"); Fault("save", token); token.ThrowIfCancellationRequested(); if (FailSave) throw new FormatException("Synthetic save failure"); return Task.CompletedTask; }
        public Task FinalizeAsync(FootballSeasonIngestionState value, CombinedIngestionFinalization next, CancellationToken token) { Events.Add("finalize"); Fault("finalize", token); finalization = next; return Task.CompletedTask; }
        public Task CommitAsync(CancellationToken token)
        {
            Events.Add("commit");
            if (CommitFailure is not null) throw CommitFailure;
            if (pending is not null)
            {
                Committed.Add(pending);
                if (finalization is not null)
                {
                    ReadSet.CurrentCheckpoint?.Invalidate(finalization.InvalidatedAtUtc, finalization.Reason, pending.Checkpoint);
                    state = new(state.Id, fixture.Season, new(state.ProviderKey, state.TableType, state.Stage, null, state.Scope),
                        finalization.NewGeneration, finalization.CheckpointId, finalization.ManifestBaselineId);
                }
                ReadSet = ReadSet with { CurrentCheckpoint = pending.Checkpoint,
                    ManifestMembers = ReadSet.ManifestMembers.Count == 0 ? pending.Membership : ReadSet.ManifestMembers,
                    Matches = pending.Versions.Count == 0 ? ReadSet.Matches : ReadSet.Matches.Select(mapping =>
                    {
                        var version = pending.Versions.Single(v => v.MatchId == mapping.Match.Id);
                        return mapping with { PredecessorId = version.Id, PreviousVersion = version };
                    }).ToArray() };
            }
            pending = null;
            finalization = null;
            if (FailAfterCommitApplied) throw new InvalidOperationException("Synthetic commit acknowledgement lost");
            return Task.CompletedTask;
        }
        public Task RollbackAsync(CancellationToken token) { Events.Add("rollback"); RollbackToken = token; if (FailRollback) throw new FormatException("Synthetic rollback failure"); pending = null; finalization = null; return Task.CompletedTask; }
        public void ClearTracking() { Events.Add("clear"); Fault("clear", default); }
        public ValueTask DisposeAsync() { Events.Add("dispose"); Fault("dispose", default); return ValueTask.CompletedTask; }
        private void Fault(string phase, CancellationToken token)
        {
            if (FailAt != phase) return;
            if (ThrowCancellation) throw new OperationCanceledException(token);
            throw new FormatException("Synthetic lifecycle failure");
        }
    }
}
