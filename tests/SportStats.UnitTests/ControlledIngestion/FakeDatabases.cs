using SportStats.Application.Football.IdentityResolution;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.InitialImport;
using SportStats.ControlledIngestion;
using SportStats.Domain.Football;
using SportStats.Infrastructure.Persistence.CombinedIngestion;

namespace SportStats.UnitTests.ControlledIngestion;

/// <summary>Records every database action by name. Writes are exactly C1, C2 and C3. No database is contacted.</summary>
internal sealed class FakeTrialDatabase : ITrialDatabase
{
    internal static readonly IReadOnlySet<string> WriteOperations = new HashSet<string>(StringComparer.Ordinal)
        { "apply-bootstrap", "insert-state", "execute" };

    private readonly Queue<ScopeSnapshot> scopes = new();
    internal SyntheticCaptures.Canonical Canonical { get; } = new();
    internal List<string> Operations { get; } = [];
    internal IEnumerable<string> Writes => Operations.Where(WriteOperations.Contains);
    internal Exception? VerifyFailure { get; init; }
    internal Exception? ApplyFailure { get; init; }
    internal InitialImportResult? ApplyResult { get; init; }
    internal InitialImportResult? PreviewResult { get; init; }
    internal Exception? InsertFailure { get; init; }
    internal Exception? ExecuteFailure { get; init; }
    internal CombinedIngestionResult? ExecuteOverride { get; init; }
    internal BatchRecord? LookupRow { get; set; }
    internal Guid? InsertedStateId { get; private set; }
    internal CombinedIngestionRequest? ExecutedRequest { get; private set; }
    internal CombinedIngestionApprovedEvidence? ExecutedEvidence { get; private set; }
    internal string? StagedFingerprint { get; private set; }
    internal bool CloseFails { get; init; }
    internal (Guid StateId, string Key)? LookupArguments { get; private set; }
    /// <summary>Runs after an action is recorded; tests use it to move the clock during that action.</summary>
    internal Action<string>? OnOperation { get; set; }
    private void Record(string operation) { Operations.Add(operation); OnOperation?.Invoke(operation); }

    /// <summary>Scopes returned by successive reads; the last one repeats.</summary>
    internal FakeTrialDatabase Scopes(params ScopeSnapshot[] values)
    {
        foreach (var value in values) scopes.Enqueue(value);
        return this;
    }

    private ScopeSnapshot NextScope() => scopes.Count > 1 ? scopes.Dequeue() : scopes.Count == 1 ? scopes.Peek() : ScopeSnapshot.Nothing;

    public Task VerifyTargetAsync(CancellationToken token)
    {
        Record("verify");
        return VerifyFailure is null ? Task.CompletedTask : Task.FromException(VerifyFailure);
    }

    public Task<ScopeSnapshot> ReadScopeAsync(CancellationToken token) { Record("read-scope"); return Task.FromResult(NextScope()); }

    public Task<Guid> ResolveFootballSportIdAsync(CancellationToken token) { Record("resolve-sport"); return Task.FromResult(Guid.NewGuid()); }

    public Task<InitialImportResult> PreviewBootstrapAsync(IdentityResolutionBatch batch, CancellationToken token)
    {
        Record("preview-bootstrap");
        return Task.FromResult(PreviewResult ?? new InitialImportResult(false,
            [new("Competitions", 1, 0, 0, 0), new("Teams", 20, 0, 0, 0), new("Matches", 380, 0, 0, 0)], []));
    }

    public Task<BatchRecord?> FindBatchReadOnlyAsync(Guid stateId, string idempotencyKey, CancellationToken token)
    {
        Record("find-batch-read-only");
        LookupArguments = (stateId, idempotencyKey);
        return Task.FromResult(LookupRow);
    }

    public Task<InitialImportResult> ApplyBootstrapAsync(IdentityResolutionBatch batch, CancellationToken token)
    {
        Record("apply-bootstrap");
        if (ApplyFailure is not null) return Task.FromException<InitialImportResult>(ApplyFailure);
        return Task.FromResult(ApplyResult ?? new InitialImportResult(true, [new("Teams", 20, 0, 0, 0)], []));
    }

    public Task InsertStateAsync(Guid stateId, Guid seasonId, CancellationToken token)
    {
        Record("insert-state");
        if (InsertFailure is not null) return Task.FromException(InsertFailure);
        InsertedStateId = stateId;
        return Task.CompletedTask;
    }

    /// <summary>Runs the real operation over an in-memory session holding the canonical rows, unless overridden.</summary>
    public async Task<CombinedRun> ExecuteAsync(CombinedIngestionRequest request, CombinedIngestionApprovedEvidence evidence,
        CancellationToken token)
    {
        Record("execute");
        ExecutedRequest = request;
        ExecutedEvidence = evidence;
        if (ExecuteFailure is not null) throw ExecuteFailure;
        if (ExecuteOverride is not null)
            return new(ExecuteOverride with { BatchId = request.BatchId, IdempotencyKey = request.IdempotencyKey }, CloseFails);
        var state = new FootballSeasonIngestionState(request.StateId, Canonical.SeasonEntity, EfTrialDatabase.IngestionScope);
        var session = new RehearsalSession(state, new(Canonical.SeasonEntity,
            Canonical.Participants.Select(x => new CombinedParticipantMapping(x.Key, x.Value)).ToArray(),
            Canonical.Matches.Select(x => new CombinedMatchMapping(x.Key, x.Value, null)).ToArray(), [], null));
        var result = await CombinedIngestionOperation.ExecuteAsync(session, request, evidence, token);
        StagedFingerprint = session.StagedFingerprint;
        return new(result, CloseFails);
    }
}

internal sealed class FakeReaderDatabase : IReaderDatabase
{
    internal List<string> Operations { get; } = [];
    internal BootstrapCounts Counts { get; init; } = new(0, 0, 0, 0, 0, 0);
    internal IReadOnlyList<BatchRecord> Rows { get; init; } = [];
    internal (Guid StateId, string Key)? LookupArguments { get; private set; }
    public Task VerifyTargetAsync(CancellationToken token) { Operations.Add("verify"); return Task.CompletedTask; }
    public Task<BootstrapCounts> CountBootstrapAsync(CancellationToken token) { Operations.Add("count-bootstrap"); return Task.FromResult(Counts); }
    public Task<IReadOnlyList<BatchRecord>> FindBatchesAsync(Guid stateId, string idempotencyKey, CancellationToken token)
    {
        Operations.Add("find-batches");
        LookupArguments = (stateId, idempotencyKey);
        return Task.FromResult(Rows);
    }

    internal RecentFormEvidence? RecentForm { get; init; }
    internal Guid? RecentFormState { get; private set; }
    public Task<RecentFormEvidence?> ReadRecentFormAsync(Guid stateId, CancellationToken token)
    {
        Operations.Add("read-recent-form");
        RecentFormState = stateId;
        return Task.FromResult(RecentForm);
    }
}
