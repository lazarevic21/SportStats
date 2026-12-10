using SportStats.Application.Football.Coverage;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;

namespace SportStats.Infrastructure.Persistence.CombinedIngestion;

internal sealed record CombinedParticipantMapping(string ProviderTeamId, FootballSeasonTeam Participant);
internal sealed record CombinedMatchMapping(string ProviderMatchId, FootballMatch Match, Guid? PredecessorId,
    FootballMatchVersion? PreviousVersion = null);
internal sealed record CombinedIngestionReadSet(Season? Season,
    IReadOnlyList<CombinedParticipantMapping> Participants, IReadOnlyList<CombinedMatchMapping> Matches,
    IReadOnlyList<FootballCheckpointMatch> ManifestMembers, FootballCoverageCheckpoint? CurrentCheckpoint);

/// <summary>Internal test seam only. No producer authenticates these assertions in production.
/// Activation requires independent source/null/correction policy implementation and review.</summary>
internal sealed record CombinedIngestionApprovedEvidence(CoverageRequest Coverage, string PolicyVersion,
    string ManifestVersion, string CutoffMeaning, DateTime ExpiresAtUtc,
    CombinedIngestionAdverseEvidence? Adverse = null);

/// <summary>Only a future independently authenticated authority may supply this exact-target assertion.
/// An uploaded reason, digest or Verified flag is not authentication.</summary>
internal sealed record CombinedIngestionAdverseEvidence(Guid StateId, long BaselineGeneration,
    Guid CheckpointId, string MatchDigest, string StandingsDigest, string PolicyVersion, string Reason);

internal sealed record CombinedIngestionStage(FootballIngestionBatch Batch,
    IReadOnlyList<FootballMatchVersion> Versions, PreparedStandingsImport? Standings,
    FootballCoverageCheckpoint? Checkpoint, IReadOnlyList<FootballCheckpointMatch> Membership);

internal sealed record CombinedIngestionFinalization(long ExpectedGeneration, long NewGeneration,
    Guid? CheckpointId, Guid? ManifestBaselineId, DateTime InvalidatedAtUtc, string Reason);

/// <summary>Dedicated-context outer transaction seam; synthetic implementations prove orchestration only.</summary>
internal interface ICombinedIngestionSession
{
    Task BeginAsync(CancellationToken token);
    Task<FootballSeasonIngestionState?> LockStateAsync(Guid stateId, CancellationToken token);
    Task<FootballIngestionBatch?> FindBatchAsync(Guid stateId, string idempotencyKey, CancellationToken token);
    Task<CombinedIngestionReadSet> RereadIdentityAsync(FootballSeasonIngestionState state,
        SourcePreservingMatches matches, CancellationToken token);
    Task StageAsync(CombinedIngestionStage stage, CancellationToken token);
    Task SaveAsync(CancellationToken token);
    Task FinalizeAsync(FootballSeasonIngestionState state, CombinedIngestionFinalization finalization,
        CancellationToken token);
    Task CommitAsync(CancellationToken token);
    Task RollbackAsync(CancellationToken token);
    void ClearTracking();
    ValueTask DisposeAsync();
}
