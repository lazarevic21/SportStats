namespace SportStats.Application.Football.Coverage;

public enum EvidenceState { Unverified, Verified, Rejected, Invalidated }
public enum CoverageState { Unverified, Rejected, Stale, Invalidated, EligibleForAtomicCommit }

public sealed record CoverageScope(string ProviderKey, string ProviderCompetitionId, string ProviderSeasonId,
    int QueryYear, Guid CompetitionId, Guid SeasonId, string TableType, string Scope, string Stage, string? Group);

/// <summary>Round-robin rules are caller-selected policy, never inferred from observed fixture counts.
/// Other tournament topologies require a separately reviewed manifest policy.</summary>
public sealed record CoverageProfile(CoverageScope Scope, int ExpectedTeams, int ExpectedFixtures,
    int FixturesPerDirectedPair, TimeSpan MaximumVerificationAge)
{
    // Proposed configurable offline age policy; not a measured provider freshness guarantee.
    public static CoverageProfile PremierLeague2026(Guid competitionId, Guid seasonId) => new(
        new("football-data.org", "2021", "2502", 2026, competitionId, seasonId,
            "TOTAL", "REGULAR_SEASON", "REGULAR_SEASON", null), 20, 380, 1, TimeSpan.FromMinutes(5));
}

public sealed record ParticipantMapping(string ProviderTeamId, Guid TeamId);
public sealed record FixtureIdentity(string ProviderMatchId, Guid MatchId, string ProviderHomeTeamId,
    string ProviderAwayTeamId, Guid HomeTeamId, Guid AwayTeamId);

/// <summary>Verification is a trusted-adapter assertion about this exact field bundle.
/// Observation/revision identifiers are retained only when actually supplied. No ID is synthesized.</summary>
public sealed record MatchProvenance(Guid ObservationId, string SourceIdentity, string? ProviderObservationId,
    string? ProviderRevisionId, string CanonicalVersion, DateTime RetrievedAtUtc, DateTime? ProviderUpdatedAtUtc,
    EvidenceState State, bool KickoffVerified, bool StatusVerified, bool FullTimeScoreVerified,
    bool DurationVerified, Guid? SupersedesObservationId = null, string? RejectionCode = null);

public sealed record CanonicalMatchEvidence(CoverageScope Scope, FixtureIdentity Identity,
    DateTime? KickoffUtc, string? Status, int? HomeGoals, int? AwayGoals, string? Duration,
    MatchProvenance? Provenance);

/// <summary>Canonical validation time is distinct from transport retrieval time.
/// Version must identify an immutable complete canonical read; a timestamp is insufficient.</summary>
public sealed record CanonicalFreshness(string CanonicalVersion, DateTime VerifiedAtUtc,
    EvidenceState State, Guid VerificationId);

public sealed record StandingStatistics(Guid TeamId, int Played, int Wins, int Draws, int Losses,
    int GoalsFor, int GoalsAgainst, int GoalDifference);

public sealed record CoverageSnapshot(Guid SnapshotId, CoverageScope Scope, string CanonicalVersion,
    DateTime CutoffUtc, EvidenceState State, IReadOnlyList<StandingStatistics> Rows);

public sealed record FixtureManifest(Guid ManifestId, CoverageScope Scope, string CanonicalVersion,
    EvidenceState State, IReadOnlyList<ParticipantMapping> Participants, IReadOnlyList<FixtureIdentity> Fixtures);

/// <summary>Pure validation input. Lists are snapshotted during validation and never retained in results.</summary>
public sealed record CoverageRequest(CoverageProfile Profile, FixtureManifest Manifest, CoverageSnapshot Snapshot,
    IReadOnlyList<CanonicalMatchEvidence> Observations, CanonicalFreshness Freshness,
    string CurrentCanonicalVersion, DateTime EvaluatedAtUtc, bool Invalidated = false);

public sealed record TeamReconciliation(Guid TeamId, long Played, long Wins, long Draws, long Losses,
    long GoalsFor, long GoalsAgainst, long GoalDifference, bool MatchesStanding);

/// <summary>Eligibility is only an in-memory precondition for a future atomic commit.
/// It is neither a persisted checkpoint nor permission to expose Recent Form.</summary>
public sealed record CoverageValidation(CoverageState State, IReadOnlyList<string> Reasons,
    IReadOnlyList<TeamReconciliation> Teams, Guid SnapshotId, Guid ManifestId,
    string? CanonicalVersion, DateTime CutoffUtc)
{
    public bool EligibleForAtomicCommit => State == CoverageState.EligibleForAtomicCommit;
    public bool AuthorizesPublicRecentForm => false;
}
