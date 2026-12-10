using System.Collections.ObjectModel;
using Microsoft.EntityFrameworkCore;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;

namespace SportStats.Infrastructure.Persistence.Standings;

/// <summary>Disabled reader shell. Neither the query seam nor its synthetic policy asserts source authority.</summary>
public sealed class EfRecentFormReader(SportStatsDbContext context)
{
    internal const string SupportedCutoffMeaning = "observation-as-of";
    internal static bool ReadSafetyVerified => false;

    public Task ReadAsync(StandingsPageRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        throw new InvalidOperationException("Recent Form reading is disabled pending policy approval and PostgreSQL verification.");
    }

    internal async Task<RecentFormReadResult> ReadCoreAsync(StandingsPageRequest request,
        RecentFormReadPolicy policy, DateTime evaluatedAtUtc, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rows = await BuildQuery(request, policy, evaluatedAtUtc).ToListAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return CreateResult(rows, request, cancellationToken);
    }

    // One statement gives snapshot, lifecycle and membership the same MVCC statement snapshot.
    // Unmapped scalar DTOs are never tracked. No entity history is materialized in the application.
    internal IQueryable<RecentFormReadRow> BuildQuery(StandingsPageRequest request,
        RecentFormReadPolicy policy, DateTime evaluatedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(policy);
        if (evaluatedAtUtc.Kind != DateTimeKind.Utc || string.IsNullOrWhiteSpace(policy.PolicyVersion)
            || policy.CutoffMeaning != SupportedCutoffMeaning)
            throw new ArgumentException("An explicit supported synthetic read policy and UTC evaluation are required.");
        return context.Database.SqlQuery<RecentFormReadRow>($"""
            WITH selected AS MATERIALIZED (
              SELECT s.*, season."CompetitionId" AS "SelectedCompetitionId" FROM football.standing_snapshots s
              JOIN platform.seasons season ON season."Id" = s."SeasonId"
              JOIN platform.competitions competition ON competition."Id" = season."CompetitionId"
              JOIN platform.sports sport ON sport."Id" = competition."SportId"
              WHERE s."SeasonId" = {request.SeasonId} AND s."ProviderKey" = 'football-data.org'
                AND s."ProviderCompetitionId" = '2021' AND s."ProviderSeasonId" = '2502' AND s."QueryYear" = 2026
                AND s."TableType" = 'TOTAL' AND s."Scope" = 'REGULAR_SEASON'
                AND s."Stage" = 'REGULAR_SEASON' AND s."Group" IS NULL
                AND competition."Code" = 'PL' AND sport."Code" = 'football'
                AND EXTRACT(YEAR FROM season."StartDate") = 2026
              ORDER BY s."RetrievedAtUtc" DESC, s."Id" DESC LIMIT 1
            ), page AS MATERIALIZED (
              SELECT r."TeamId", r."Position" FROM football.standing_rows r JOIN selected s ON s."Id" = r."SnapshotId"
              ORDER BY r."Position", r."TeamId" OFFSET {request.Offset} LIMIT {request.PageSize}
            ), candidate AS MATERIALIZED (
              SELECT c.* FROM selected s
              JOIN football.season_ingestion_state st ON st."SeasonId" = s."SeasonId"
                AND st."ProviderKey" = s."ProviderKey" AND st."TableType" = s."TableType"
                AND st."Scope" = s."Scope" AND st."Stage" = s."Stage" AND st."GroupKey" = s."GroupKey"
                AND st."CompetitionId" = s."SelectedCompetitionId"
              JOIN football.coverage_checkpoints c ON c."Id" = st."CurrentCheckpointId" AND c."StateId" = st."Id"
                AND c."SnapshotId" = s."Id" AND c."Generation" = st."Generation"
                AND st."ManifestBaselineId" = COALESCE(c."ManifestBaselineId", c."Id")
                AND c."SeasonId" = s."SeasonId" AND c."ProviderKey" = s."ProviderKey"
                AND c."TableType" = s."TableType" AND c."Scope" = s."Scope"
                AND c."StageKey" = s."StageKey" AND c."GroupKey" = s."GroupKey"
                AND c."Stage" = s."Stage" AND c."Group" IS NOT DISTINCT FROM s."Group"
              JOIN football.ingestion_batches b ON b."Id" = c."BatchId" AND b."StateId" = c."StateId"
                AND b."SeasonId" = c."SeasonId" AND b."ProviderKey" = c."ProviderKey"
                AND b."TableType" = c."TableType" AND b."Scope" = c."Scope" AND b."Stage" = c."Stage" AND b."GroupKey" = c."GroupKey"
                AND b."ProviderCompetitionId" = s."ProviderCompetitionId" AND b."ProviderSeasonId" = s."ProviderSeasonId"
                AND b."Outcome" = 1 AND b."FinalGeneration" = c."Generation"
                AND b."BaselineGeneration" = c."MappingGeneration" AND b."FinalGeneration" = b."BaselineGeneration" + 1
                AND b."PolicyVersion" = c."PolicyVersion" AND b."VerifiedAtUtc" = c."VerifiedAtUtc"
              WHERE c."Complete" AND c."Reconciled" AND c."ExpectedMatchCount" = 380
                AND c."InvalidatedAtUtc" IS NULL AND c."InvalidationReason" IS NULL AND c."SuccessorId" IS NULL
                AND c."PolicyVersion" = {policy.PolicyVersion} AND c."CutoffMeaning" = {policy.CutoffMeaning}
                AND c."CutoffUtc" <= c."VerifiedAtUtc" AND c."VerifiedAtUtc" <= {evaluatedAtUtc} AND c."ExpiresAtUtc" > {evaluatedAtUtc}
                AND NOT EXISTS (SELECT 1 FROM football.ingestion_batches adverse WHERE adverse."StateId" = c."StateId"
                  AND adverse."Outcome" = 2)
            ), members AS MATERIALIZED (
              SELECT v."MatchId", v."ProviderMatchId", v."KickoffUtc", v."KickoffPresence", v."HomeTeamId", v."AwayTeamId",
                v."HomeGoals", v."AwayGoals", v."HomeGoalsPresence", v."AwayGoalsPresence", v."Status", v."StatusPresence",
                v."Duration", v."DurationPresence", v."Stage", v."StagePresence", v."Group", v."GroupPresence", v."Disposition",
                v."IdentityScope", v."PolicyVersion", m."CheckpointId" FROM candidate c JOIN football.checkpoint_matches m ON m."CheckpointId" = c."Id"
              JOIN football.match_versions v ON v."Id" = m."MatchVersionId" AND v."StateId" = m."StateId"
                AND v."SeasonId" = m."SeasonId" AND v."ProviderKey" = m."ProviderKey" AND v."MatchId" = m."MatchId"
                AND v."HomeTeamId" = m."HomeTeamId" AND v."AwayTeamId" = m."AwayTeamId"
                AND v."IdentityScope" = m."IdentityScope" AND v."ProviderMatchId" = m."ProviderMatchId"
                AND v."Generation" = m."VersionGeneration"
              WHERE m."StateId" = c."StateId" AND m."SeasonId" = c."SeasonId" AND m."ProviderKey" = c."ProviderKey"
                AND m."CheckpointGeneration" = c."Generation" AND m."VersionGeneration" <= c."Generation"
            ), verified AS MATERIALIZED (
              SELECT c.* FROM candidate c
              WHERE (SELECT count(*) FROM football.checkpoint_matches m WHERE m."CheckpointId" = c."Id") = c."ExpectedMatchCount"
                AND (SELECT count(*) FROM members) = c."ExpectedMatchCount"
                AND NOT EXISTS (SELECT 1 FROM members v WHERE v."Disposition" <> 0 OR v."HomeTeamId" = v."AwayTeamId"
                  OR v."IdentityScope" <> 'competition:PL/season:2026' OR v."PolicyVersion" <> c."PolicyVersion"
                  OR v."Stage" IS DISTINCT FROM 'REGULAR_SEASON' OR v."StagePresence" <> 2
                  OR v."Group" IS NOT NULL OR v."GroupPresence" <> 1
                  OR v."StatusPresence" <> 2 OR v."Status" IS NULL OR v."Status" NOT IN (1,2,3,4,5,6)
                  OR (v."Status" = 3 AND (v."KickoffPresence" <> 2 OR v."KickoffUtc" IS NULL
                    OR v."KickoffUtc" > c."CutoffUtc" OR v."HomeGoalsPresence" <> 2 OR v."AwayGoalsPresence" <> 2
                    OR v."HomeGoals" IS NULL OR v."AwayGoals" IS NULL OR v."HomeGoals" < 0 OR v."AwayGoals" < 0
                    OR v."DurationPresence" <> 2 OR v."Duration" IS DISTINCT FROM 'REGULAR')))
            ), eligible AS MATERIALIZED (
              SELECT v.* FROM members v JOIN verified c ON c."Id" = v."CheckpointId" WHERE v."Status" = 3
            ), perspectives AS (
              SELECT p."TeamId", v."MatchId", v."ProviderMatchId", v."KickoffUtc", v."HomeTeamId", v."AwayTeamId", v."HomeGoals", v."AwayGoals",
                CASE WHEN v."HomeGoals" > v."AwayGoals" THEN 'W' WHEN v."HomeGoals" = v."AwayGoals" THEN 'D' ELSE 'L' END AS "Result"
              FROM page p JOIN eligible v ON v."HomeTeamId" = p."TeamId"
              UNION ALL
              SELECT p."TeamId", v."MatchId", v."ProviderMatchId", v."KickoffUtc", v."HomeTeamId", v."AwayTeamId", v."HomeGoals", v."AwayGoals",
                CASE WHEN v."AwayGoals" > v."HomeGoals" THEN 'W' WHEN v."AwayGoals" = v."HomeGoals" THEN 'D' ELSE 'L' END
              FROM page p JOIN eligible v ON v."AwayTeamId" = p."TeamId"
            ), ranked AS (
              SELECT perspectives.*, row_number() OVER (PARTITION BY "TeamId" ORDER BY "KickoffUtc" DESC, "MatchId"::text COLLATE "C" DESC) AS rank
              FROM perspectives
            )
            SELECT s."Id" AS "SnapshotId", c."Id" AS "CheckpointId", p."TeamId", r."MatchId", r."ProviderMatchId", r."KickoffUtc",
              r."HomeTeamId", r."AwayTeamId", r."HomeGoals", r."AwayGoals", r."Result"
            FROM selected s LEFT JOIN verified c ON true LEFT JOIN page p ON true
            LEFT JOIN ranked r ON r."TeamId" = p."TeamId" AND r.rank <= 5
            ORDER BY p."Position", r."KickoffUtc", r."MatchId"::text COLLATE "C"
            """);
    }

    internal static bool IsCheckpointEligible(FootballStandingSnapshot snapshot, FootballSeasonIngestionState state,
        FootballCoverageCheckpoint checkpoint, FootballIngestionBatch batch, RecentFormReadPolicy policy,
        DateTime now, int membershipCount, bool unresolvedCorrections) => now.Kind == DateTimeKind.Utc
        && policy.CutoffMeaning == SupportedCutoffMeaning && !string.IsNullOrWhiteSpace(policy.PolicyVersion)
        && snapshot.ProviderKey == "football-data.org" && snapshot.ProviderCompetitionId == "2021"
        && snapshot.ProviderSeasonId == "2502" && snapshot.QueryYear == 2026 && snapshot.TableType == "TOTAL"
        && snapshot.Scope == "REGULAR_SEASON" && snapshot.Stage == "REGULAR_SEASON" && snapshot.Group is null
        && state.SeasonId == snapshot.SeasonId && state.CompetitionId == snapshot.Season.CompetitionId && state.ProviderKey == snapshot.ProviderKey
        && state.TableType == snapshot.TableType && state.Scope == snapshot.Scope && state.Stage == snapshot.Stage && state.GroupKey == snapshot.GroupKey
        && state.CurrentCheckpointId == checkpoint.Id && state.Generation == checkpoint.Generation && state.Id == checkpoint.StateId
        && state.ManifestBaselineId == (checkpoint.ManifestBaselineId ?? checkpoint.Id)
        && checkpoint.SnapshotId == snapshot.Id && checkpoint.SeasonId == snapshot.SeasonId && checkpoint.ProviderKey == snapshot.ProviderKey
        && checkpoint.TableType == snapshot.TableType && checkpoint.Scope == snapshot.Scope && checkpoint.StageKey == snapshot.StageKey && checkpoint.GroupKey == snapshot.GroupKey
        && checkpoint.Stage == snapshot.Stage && checkpoint.Group == snapshot.Group
        && checkpoint.BatchId == batch.Id && batch.StateId == state.Id && batch.SeasonId == snapshot.SeasonId && batch.ProviderKey == snapshot.ProviderKey
        && batch.TableType == snapshot.TableType && batch.Scope == snapshot.Scope && batch.Stage == snapshot.Stage && batch.GroupKey == snapshot.GroupKey
        && batch.ProviderCompetitionId == snapshot.ProviderCompetitionId && batch.ProviderSeasonId == snapshot.ProviderSeasonId
        && batch.Outcome == IngestionBatchOutcome.Published && batch.FinalGeneration == checkpoint.Generation
        && batch.BaselineGeneration == checkpoint.MappingGeneration && batch.FinalGeneration > 0 && batch.FinalGeneration - 1 == batch.BaselineGeneration
        && batch.PolicyVersion == checkpoint.PolicyVersion && batch.VerifiedAtUtc == checkpoint.VerifiedAtUtc
        && checkpoint.Complete && checkpoint.Reconciled && checkpoint.ExpectedMatchCount == RecentFormCalculator.MaximumMatches
        && membershipCount == checkpoint.ExpectedMatchCount && !unresolvedCorrections
        && checkpoint.InvalidatedAtUtc is null && checkpoint.InvalidationReason is null && checkpoint.SuccessorId is null
        && checkpoint.PolicyVersion == policy.PolicyVersion && checkpoint.CutoffMeaning == policy.CutoffMeaning
        && checkpoint.CutoffUtc <= checkpoint.VerifiedAtUtc && checkpoint.VerifiedAtUtc <= now && now < checkpoint.ExpiresAtUtc;

    internal static bool IsVersionEligible(FootballCheckpointMatch membership, FootballMatchVersion version,
        FootballCoverageCheckpoint checkpoint) => membership.CheckpointId == checkpoint.Id && membership.CheckpointGeneration == checkpoint.Generation
        && membership.StateId == checkpoint.StateId && membership.SeasonId == checkpoint.SeasonId && membership.ProviderKey == checkpoint.ProviderKey
        && version.Id == membership.MatchVersionId && version.StateId == membership.StateId && version.SeasonId == membership.SeasonId
        && version.ProviderKey == membership.ProviderKey && version.MatchId == membership.MatchId && version.HomeTeamId == membership.HomeTeamId
        && version.AwayTeamId == membership.AwayTeamId && version.IdentityScope == membership.IdentityScope && version.ProviderMatchId == membership.ProviderMatchId
        && version.Generation == membership.VersionGeneration && version.Generation >= 0 && version.Generation <= checkpoint.Generation
        && version.HomeTeamId != version.AwayTeamId && version.Disposition == MatchVersionDisposition.Observed
        && version.IdentityScope == "competition:PL/season:2026" && version.PolicyVersion == checkpoint.PolicyVersion
        && version.Stage == "REGULAR_SEASON" && version.StagePresence == SourceFieldPresence.Value
        && version.Group is null && version.GroupPresence == SourceFieldPresence.Null
        && version.Status == FootballMatchStatus.Finished && version.StatusPresence == SourceFieldPresence.Value
        && version.KickoffPresence == SourceFieldPresence.Value && version.KickoffUtc is DateTime kickoff && kickoff.Kind == DateTimeKind.Utc && kickoff <= checkpoint.CutoffUtc
        && version.HomeGoalsPresence == SourceFieldPresence.Value && version.AwayGoalsPresence == SourceFieldPresence.Value
        && version.HomeGoals is >= 0 && version.AwayGoals is >= 0 && version.DurationPresence == SourceFieldPresence.Value && version.Duration == "REGULAR";

    internal static RecentFormReadResult CreateResult(IReadOnlyList<RecentFormReadRow> rows, StandingsPageRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var empty = new ReadOnlyDictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>>(new Dictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>>());
        if (rows.Count == 0) return new(null, null, false, empty);
        var snapshot = rows[0].SnapshotId;
        var checkpoint = rows[0].CheckpointId;
        RecentFormReadResult Failure() => new(snapshot, null, false, empty);
        if (!checkpoint.HasValue || snapshot == Guid.Empty || rows.Count > Math.Max(1, request.PageSize * 5)) return Failure();
        var results = new Dictionary<Guid, List<CalculatedRecentFormResult>>();
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (row.SnapshotId != snapshot || row.CheckpointId != checkpoint) return Failure();
            if (row.TeamId is not Guid team) { if (rows.Count != 1 || row.MatchId.HasValue) return Failure(); continue; }
            if (team == Guid.Empty) return Failure();
            if (!results.TryGetValue(team, out var list)) results.Add(team, list = []);
            if (row.MatchId is not Guid match) { if (list.Count != 0) return Failure(); continue; }
            if (match == Guid.Empty || row.KickoffUtc is not DateTime kickoff || kickoff.Kind != DateTimeKind.Utc
                || row.HomeTeamId is not Guid home || row.AwayTeamId is not Guid away || home == away
                || (team != home && team != away) || row.HomeGoals is not >= 0 || row.AwayGoals is not >= 0
                || string.IsNullOrWhiteSpace(row.ProviderMatchId) || list.Count >= 5 || list.Any(x => x.MatchId == match)) return Failure();
            var goals = team == home ? row.HomeGoals.Value : row.AwayGoals.Value;
            var against = team == home ? row.AwayGoals.Value : row.HomeGoals.Value;
            var outcome = goals > against ? "W" : goals == against ? "D" : "L";
            if (row.Result != outcome) return Failure();
            list.Add(new(match, row.ProviderMatchId, kickoff, home, away, row.HomeGoals.Value, row.AwayGoals.Value, outcome));
        }
        if (results.Count > request.PageSize) return Failure();
        return new(snapshot, checkpoint, true, new ReadOnlyDictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>>(
            results.ToDictionary(x => x.Key, x => (IReadOnlyList<CalculatedRecentFormResult>)Array.AsReadOnly(
                x.Value.OrderBy(y => y.KickoffUtc).ThenBy(y => y.MatchId).ToArray()))));
    }
}

internal sealed record RecentFormReadPolicy(string PolicyVersion, string CutoffMeaning);
internal sealed record RecentFormReadResult(Guid? SnapshotId, Guid? CheckpointId, bool CoverageVerified,
    IReadOnlyDictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>> ResultsByTeam);
internal sealed class RecentFormReadRow
{
    public Guid SnapshotId { get; set; }
    public Guid? CheckpointId { get; set; }
    public Guid? TeamId { get; set; }
    public Guid? MatchId { get; set; }
    public string? ProviderMatchId { get; set; }
    public DateTime? KickoffUtc { get; set; }
    public Guid? HomeTeamId { get; set; }
    public Guid? AwayTeamId { get; set; }
    public int? HomeGoals { get; set; }
    public int? AwayGoals { get; set; }
    public string? Result { get; set; }
}
