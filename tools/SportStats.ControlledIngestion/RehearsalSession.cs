using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.FootballData;
using SportStats.Infrastructure.Persistence.CombinedIngestion;

namespace SportStats.ControlledIngestion;

internal sealed record RehearsalResult(CombinedIngestionDisposition Disposition, string? Reason, bool ReachedCommit,
    string? StagedFingerprint, string ExpectedFingerprint, CoverageDiagnosis? Coverage = null);

/// <summary>Dry-run rehearsal: the real CombinedIngestionOperation over an in-memory session with placeholder ids.
/// No DbContext, no connection, no transaction. Commit only records that it was reached.</summary>
internal sealed class RehearsalSession : ICombinedIngestionSession
{
    private readonly FootballSeasonIngestionState state;
    private readonly CombinedIngestionReadSet readSet;
    private CombinedIngestionStage? staged;
    internal bool ReachedCommit { get; private set; }
    internal string? StagedFingerprint => staged?.Batch.RequestFingerprint;

    internal RehearsalSession(FootballSeasonIngestionState state, CombinedIngestionReadSet readSet)
    {
        this.state = state;
        this.readSet = readSet;
    }

    public Task BeginAsync(CancellationToken token) => Task.CompletedTask;
    public Task<FootballSeasonIngestionState?> LockStateAsync(Guid stateId, CancellationToken token) =>
        Task.FromResult<FootballSeasonIngestionState?>(stateId == state.Id ? state : null);
    public Task<FootballIngestionBatch?> FindBatchAsync(Guid stateId, string idempotencyKey, CancellationToken token) =>
        Task.FromResult<FootballIngestionBatch?>(null);
    public Task<CombinedIngestionReadSet> RereadIdentityAsync(FootballSeasonIngestionState value, SourcePreservingMatches matches,
        CancellationToken token) => Task.FromResult(readSet);
    public Task StageAsync(CombinedIngestionStage stage, CancellationToken token) { staged = stage; return Task.CompletedTask; }
    public Task SaveAsync(CancellationToken token) => Task.CompletedTask;
    public Task FinalizeAsync(FootballSeasonIngestionState value, CombinedIngestionFinalization finalization, CancellationToken token) =>
        Task.CompletedTask;
    public Task CommitAsync(CancellationToken token) { ReachedCommit = true; return Task.CompletedTask; }
    public Task RollbackAsync(CancellationToken token) => Task.CompletedTask;
    public void ClearTracking() { }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>Builds placeholder canonical rows for the captured fixtures and runs the real operation.</summary>
    internal static async Task<RehearsalResult> RunAsync(CapturedResponse standingsCapture, CapturedResponse matchesCapture,
        DateTime verifiedAtUtc, CancellationToken token)
    {
        SourcePreservingMatches projection;
        NormalizedStandings standings;
        try
        {
            projection = SourcePreservingMatchProjection.Project(matchesCapture.Json, matchesCapture.Metadata);
            standings = new FootballDataStandingsNormalizer().Normalize(standingsCapture.Json, FootballDataStandingsProfile.QueryYear,
                standingsCapture.CompletedAtUtc);
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            return new(CombinedIngestionDisposition.Rejected, "capture_not_projectable", false, null, string.Empty);
        }
        var providerTeams = projection.Matches.SelectMany(x => new[] { x.HomeTeam.ExternalId, x.AwayTeam.ExternalId })
            .Concat(standings.Rows.Select(x => x.ProviderTeamId)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (providerTeams.Length != 20)
            return new(CombinedIngestionDisposition.Rejected, "capture_teams_not_20", false, null, string.Empty);
        var sport = new Sport(Guid.NewGuid(), "football", "Football");
        var competition = new Competition(Guid.NewGuid(), sport, "PL", "Rehearsal competition");
        var season = new Season(Guid.NewGuid(), competition, "2026/27", standings.SeasonStart, standings.SeasonEnd);
        var participants = providerTeams.Select((id, index) => new CombinedParticipantMapping(id,
            new FootballSeasonTeam(season, new FootballTeam(Guid.NewGuid(), $"rehearsal-team-{index + 1}")))).ToArray();
        var byProvider = participants.ToDictionary(x => x.ProviderTeamId, x => x.Participant, StringComparer.Ordinal);
        var matches = projection.Matches.Select(x => new CombinedMatchMapping(x.Identity.ExternalId,
            new FootballMatch(Guid.NewGuid(), season, byProvider[x.HomeTeam.ExternalId], byProvider[x.AwayTeam.ExternalId]), null)).ToArray();
        var state = new FootballSeasonIngestionState(Guid.NewGuid(), season, EfTrialDatabase.IngestionScope);
        var scope = new EvidenceScope(state.Id, 0, competition.Id, season.Id,
            participants.ToDictionary(x => x.ProviderTeamId, x => x.Participant.TeamId, StringComparer.Ordinal),
            matches.ToDictionary(x => x.ProviderMatchId, x => new ScopeMatch(x.Match.Id, x.Match.HomeTeamId, x.Match.AwayTeamId),
                StringComparer.Ordinal));
        BuiltEvidence built;
        try
        {
            built = EvidenceBuilder.Build(scope, standingsCapture, matchesCapture, Guid.NewGuid(), "p5-rehearsal",
                verifiedAtUtc, verifiedAtUtc);
        }
        catch (EvidenceRejectedException rejected)
        {
            return new(CombinedIngestionDisposition.Rejected, rejected.Code, false, null, string.Empty);
        }
        var session = new RehearsalSession(state, new(season, participants, matches, [], null));
        var result = await CombinedIngestionOperation.ExecuteAsync(session, built.Request, built.Evidence, token);
        string expected;
        try { expected = BatchLookup.ExpectedFingerprint(built.Request, built.Evidence); }
        catch (ArgumentException) { expected = string.Empty; }
        return new(result.Disposition, result.Reason, session.ReachedCommit, session.StagedFingerprint, expected,
            result.Reason == "coverage_not_eligible" ? CoverageDiagnosis.Explain(built.Evidence.Coverage) : null);
    }
}
