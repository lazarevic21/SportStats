using System.Text.Json;
using SportStats.Application.Football.Ingestion;
using SportStats.Infrastructure.Persistence.CombinedIngestion;

namespace SportStats.ControlledIngestion;

internal enum LookupOutcome { Committed, NotCommitted, Conflict }

/// <summary>G5 in the tool: read-only, no lock, no write. The same classification as the P5-3 probe.</summary>
internal static class BatchLookup
{
    /// <summary>The operation's own formula (CombinedIngestionOperation.cs:41-45), over the same internal helpers.</summary>
    internal static string ExpectedFingerprint(CombinedIngestionRequest request, CombinedIngestionApprovedEvidence approved)
    {
        var captured = CombinedIngestionOperation.PrepareCapture(request);
        return CombinedIngestionCapturePreparation.Digest(JsonSerializer.Serialize(new
        {
            request.StateId, request.BatchId, request.IdempotencyKey, request.BaselineGeneration,
            captured.MatchesCapture, captured.StandingsCapture, Approval = approved
        }));
    }

    internal static LookupOutcome Classify(IReadOnlyList<BatchRecord> rows, string fingerprint) => rows.Count switch
    {
        0 => LookupOutcome.NotCommitted,
        1 when string.Equals(rows[0].RequestFingerprint, fingerprint, StringComparison.Ordinal) => LookupOutcome.Committed,
        _ => LookupOutcome.Conflict
    };

    /// <summary>Bootstrap decision: all identities present, none present, or a partial state that needs a person.</summary>
    internal static LookupOutcome ClassifyBootstrap(BootstrapCounts counts) =>
        counts.Complete ? LookupOutcome.Committed : counts.None ? LookupOutcome.NotCommitted : LookupOutcome.Conflict;
}
