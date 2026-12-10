namespace SportStats.Application.Football.Ingestion;

/// <summary>Capture input only. No caller assertion enables ingestion or authenticates this source.</summary>
public sealed record CombinedIngestionRequest(Guid StateId, Guid BatchId, string IdempotencyKey,
    long BaselineGeneration, string MatchesJson, SourceCaptureMetadata MatchCapture,
    string StandingsJson, SourceCaptureMetadata StandingsCapture);

public enum CombinedIngestionDisposition
{
    Published, InvalidationOnly, AlreadyApplied, Rejected, StaleGeneration, CommitUnknown, CleanupUnknown
}

/// <summary>CommitUnknown requires an authoritative batch lookup before retry; no automatic retry is implied.</summary>
public sealed record CombinedIngestionResult(CombinedIngestionDisposition Disposition, Guid BatchId,
    string IdempotencyKey, long? Generation = null, Guid? CheckpointId = null, string? Reason = null);
