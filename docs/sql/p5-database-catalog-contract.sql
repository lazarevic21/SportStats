-- P5-1 script 5 (docs/recent-form-priority-5-controlled-capture-plan.md, "P5-1 scope"):
-- read-only PostgreSQL 17 catalog contract for the two P5 disposable databases
-- sportstats_ingest_trial and sportstats_commit_probe, after the migration
-- 0 -> 20261210212551_IndexedTextByteBounds.
--
-- DERIVATION: this file is docs/sql/recent-form-f3-pg17-catalog-contract.sql
-- (SHA-256 1c61b045a10cfd4ee32b46fe4b106dd18d12aca6072a72a29f84fa2a9bdc6445, which
-- PASSED on sportstats_test in F3 phase 5) with exactly these changes:
--   1. this header replaces the F3 header lines 1-39. Its run wrapper repeats F3 lines
--      30-39 and the PG17 notes repeat F3 lines 25-28; the F3 notes from line 40 on are
--      kept verbatim below;
--   2. check 1 (target_identity) accepts only current_database() IN
--      ('sportstats_ingest_trial', 'sportstats_commit_probe') instead of
--      'sportstats_test', also requires current_user = session_user = sportstats_test,
--      and its detail text names the P5 allowlist.
--   Every expected-object list, check-constraint text and history row is unchanged, so
--   a PASS proves the new database has exactly the schema certified in F3.
--   The migration script applied is byte-identical to the F3 baseline script
--   (SHA-256 with BOM c61d71d9edea712c9bb5e19464e37ac56f1327ca7beaa4d11ab7c376d58469c5).
--
-- STATUS: written in P5-1, never run. Its first run is in P5-2, after the migration of
-- each database, and needs the P5-2 approval.
-- Scope: PostgreSQL 17.x only.
-- PG17 semantics used here:
--   * NOT NULL lives only in pg_attribute.attnotnull; PG17 has no contype 'n' rows.
--   * PG17 has no conenforced column; every PG17 constraint is enforced, so
--     enforcement is represented by convalidated plus the version gate.
--
-- Database-level properties (marker comment, owner, PUBLIC revoked, role grants) are
-- not part of this schema contract; docs/sql/p5-grants-contract.sql asserts them.
--
-- Body is one SELECT statement: no DDL/DML, no DO blocks, no set_config, no functions
-- with side effects. It reads no password catalog. Run it as sportstats_test (the
-- superuser owner; the reader role has no access to the migration history), in one psql
-- session started with psql -X -q -t -A -F '|' -v ON_ERROR_STOP=1:
--   BEGIN TRANSACTION READ ONLY;
--   SET LOCAL search_path = pg_catalog;
--   SET LOCAL standard_conforming_strings = on;
--   SET LOCAL lock_timeout = '5s';
--   SET LOCAL statement_timeout = '60s';
--   \i <this file>
--   ROLLBACK;
--
-- Inherited F3 notes (verbatim from line 40 of the F3 contract):
-- PASS = the OVERALL row is true AND every other row is true, except
-- 'check_definition_capture', which is NULL by design. Any SQL error (for example a
-- missing history table) is a FAIL: stop, do not repair.
-- Check-constraint text: check 19 asserts the exact pg_get_constraintdef(oid, false)
-- text of all 75 checks, in both directions.
--   * 28 texts (the 4D checks) were captured from the target on 2026-12-10
--     (PostgreSQL 17.11, inside this wrapper with search_path = pg_catalog) and signed
--     off by the Tech Lead as equivalent to the reviewed source: 26 identical after
--     normalization, and 2 standard PG rewrites (BETWEEN -> >= AND <=, single-value
--     IN -> =, left( -> "left"( ). They are copied unchanged from the 4D contract.
--   * 47 texts (the F3 *_bytes checks) are PREDICTED, NOT CAPTURED. They were derived
--     offline from the script source with the same deparse rules:
--       required  CHECK (octet_length("C") BETWEEN 1 AND N)
--         -> CHECK (((octet_length("C") >= 1) AND (octet_length("C") <= N)))
--       optional  CHECK ("C" IS NULL OR octet_length("C") <= N)
--         -> CHECK ((("C" IS NULL) OR (octet_length("C") <= N)))
--     Parenthesization follows the captured 4D texts: CK_checkpoint_matches_generations
--     and the BETWEEN rewrite inside CK_ingestion_batches_capture (AND form), and
--     CK_matches_away_goals (IS NULL OR form). octet_length stays unquoted and
--     unqualified, as in the captured CK_ingestion_batches_capture.
--     The first run MUST also capture the output of row 90 ('check_definition_capture').
--     Any mismatch in check 19 is a CONTRACT error, to be fixed here (replace the
--     prediction with the captured text after review) before sign-off, never a schema
--     change.
-- Deparse text depends on the PG major version and on search_path. Use only on 17.x
-- and with the wrapper above, otherwise check 19 fails closed. Row
-- 'check_definition_capture' stays as NULL diagnostics.
-- Check 20 (byte_bounds_exact) pins each of the 47 F3 checks to its table and to the one
-- column it bounds, independently of deparse text.
-- Check 21 (database_encoding_utf8): octet_length counts bytes in the server (database)
-- encoding, while the domain bounds (SportStats.Domain.TextByteBounds) count UTF-8 bytes.
-- The DB byte checks only equal the domain bounds on a UTF8 database, so it is asserted.

WITH
exp_history(migration_id, product_version) AS (VALUES
  ('20261012165516_InitialCreate','10.0.12'),
  ('20261019102703_ExternalIdentityUniqueness','10.0.12'),
  ('20261025172836_CompleteStandingsStatistics','10.0.12'),
  ('20261028125731_CanonicalRecentFormPersistence','10.0.12'),
  ('20261210212551_IndexedTextByteBounds','10.0.12')),
exp_columns(nsp, rel, col, typ, not_null) AS (VALUES
 ('platform','__EFMigrationsHistory','MigrationId','character varying(150)',true)
,('platform','__EFMigrationsHistory','ProductVersion','character varying(32)',true)
,('platform','sports','Id','uuid',true)
,('platform','sports','Code','text',true)
,('platform','sports','Name','text',true)
,('football','teams','Id','uuid',true)
,('football','teams','Name','text',true)
,('football','teams','ShortName','text',false)
,('football','teams','CrestUrl','text',false)
,('platform','competitions','Id','uuid',true)
,('platform','competitions','SportId','uuid',true)
,('platform','competitions','Code','text',true)
,('platform','competitions','Name','text',true)
,('football','team_external_ids','Id','uuid',true)
,('football','team_external_ids','ProviderKey','text',true)
,('football','team_external_ids','IdentityScope','text',true)
,('football','team_external_ids','ExternalId','text',true)
,('football','team_external_ids','TeamId','uuid',true)
,('platform','competition_external_ids','Id','uuid',true)
,('platform','competition_external_ids','ProviderKey','text',true)
,('platform','competition_external_ids','IdentityScope','text',true)
,('platform','competition_external_ids','ExternalId','text',true)
,('platform','competition_external_ids','CompetitionId','uuid',true)
,('platform','seasons','Id','uuid',true)
,('platform','seasons','CompetitionId','uuid',true)
,('platform','seasons','Key','text',true)
,('platform','seasons','StartDate','date',false)
,('platform','seasons','EndDate','date',false)
,('platform','season_external_ids','Id','uuid',true)
,('platform','season_external_ids','ProviderKey','text',true)
,('platform','season_external_ids','IdentityScope','text',true)
,('platform','season_external_ids','ExternalId','text',true)
,('platform','season_external_ids','SeasonId','uuid',true)
,('football','season_teams','SeasonId','uuid',true)
,('football','season_teams','TeamId','uuid',true)
,('football','standing_snapshots','Id','uuid',true)
,('football','standing_snapshots','SeasonId','uuid',true)
,('football','standing_snapshots','ProviderKey','text',true)
,('football','standing_snapshots','RetrievedAtUtc','timestamp with time zone',true)
,('football','standing_snapshots','TableType','text',true)
,('football','standing_snapshots','Scope','text',true)
,('football','matches','Id','uuid',true)
,('football','matches','SeasonId','uuid',true)
,('football','matches','HomeTeamId','uuid',true)
,('football','matches','AwayTeamId','uuid',true)
,('football','matches','KickoffUtc','timestamp with time zone',false)
,('football','matches','Status','text',true)
,('football','matches','Matchday','integer',false)
,('football','matches','HomeGoals','integer',false)
,('football','matches','AwayGoals','integer',false)
,('football','standing_rows','SnapshotId','uuid',true)
,('football','standing_rows','TeamId','uuid',true)
,('football','standing_rows','SeasonId','uuid',true)
,('football','standing_rows','Position','integer',true)
,('football','match_external_ids','Id','uuid',true)
,('football','match_external_ids','ProviderKey','text',true)
,('football','match_external_ids','IdentityScope','text',true)
,('football','match_external_ids','ExternalId','text',true)
,('football','match_external_ids','MatchId','uuid',true)
,('football','standing_snapshots','Group','text',false)
,('football','standing_snapshots','ProviderCompetitionId','text',false)
,('football','standing_snapshots','ProviderSeasonId','text',false)
,('football','standing_snapshots','QueryYear','integer',false)
,('football','standing_snapshots','Stage','text',false)
,('football','standing_rows','Draws','integer',false)
,('football','standing_rows','GoalDifference','integer',false)
,('football','standing_rows','GoalsAgainst','integer',false)
,('football','standing_rows','GoalsFor','integer',false)
,('football','standing_rows','Losses','integer',false)
,('football','standing_rows','Played','integer',false)
,('football','standing_rows','Points','integer',false)
,('football','standing_rows','Wins','integer',false)
,('football','standing_snapshots','GroupKey','text',true)
,('football','standing_snapshots','StageKey','text',true)
,('football','checkpoint_matches','CheckpointId','uuid',true)
,('football','checkpoint_matches','MatchId','uuid',true)
,('football','checkpoint_matches','CheckpointGeneration','bigint',true)
,('football','checkpoint_matches','VersionGeneration','bigint',true)
,('football','checkpoint_matches','StateId','uuid',true)
,('football','checkpoint_matches','SeasonId','uuid',true)
,('football','checkpoint_matches','ProviderKey','text',true)
,('football','checkpoint_matches','MatchVersionId','uuid',true)
,('football','checkpoint_matches','HomeTeamId','uuid',true)
,('football','checkpoint_matches','AwayTeamId','uuid',true)
,('football','checkpoint_matches','IdentityScope','text',true)
,('football','checkpoint_matches','ProviderMatchId','text',true)
,('football','coverage_checkpoints','Id','uuid',true)
,('football','coverage_checkpoints','StateId','uuid',true)
,('football','coverage_checkpoints','SeasonId','uuid',true)
,('football','coverage_checkpoints','ProviderKey','text',true)
,('football','coverage_checkpoints','BatchId','uuid',true)
,('football','coverage_checkpoints','SnapshotId','uuid',true)
,('football','coverage_checkpoints','TableType','text',true)
,('football','coverage_checkpoints','Scope','text',true)
,('football','coverage_checkpoints','Stage','text',true)
,('football','coverage_checkpoints','StageKey','text',true)
,('football','coverage_checkpoints','Group','text',false)
,('football','coverage_checkpoints','GroupKey','text',true)
,('football','coverage_checkpoints','Generation','bigint',true)
,('football','coverage_checkpoints','MappingGeneration','bigint',true)
,('football','coverage_checkpoints','ManifestVersion','text',true)
,('football','coverage_checkpoints','ManifestBaselineId','uuid',false)
,('football','coverage_checkpoints','PolicyVersion','text',true)
,('football','coverage_checkpoints','CutoffUtc','timestamp with time zone',true)
,('football','coverage_checkpoints','CutoffMeaning','text',true)
,('football','coverage_checkpoints','VerifiedAtUtc','timestamp with time zone',true)
,('football','coverage_checkpoints','ExpiresAtUtc','timestamp with time zone',true)
,('football','coverage_checkpoints','ExpectedMatchCount','integer',true)
,('football','coverage_checkpoints','Complete','boolean',true)
,('football','coverage_checkpoints','Reconciled','boolean',true)
,('football','coverage_checkpoints','InvalidatedAtUtc','timestamp with time zone',false)
,('football','coverage_checkpoints','InvalidationReason','text',false)
,('football','coverage_checkpoints','SuccessorId','uuid',false)
,('football','season_ingestion_state','Id','uuid',true)
,('football','season_ingestion_state','CompetitionId','uuid',true)
,('football','season_ingestion_state','SeasonId','uuid',true)
,('football','season_ingestion_state','ProviderKey','text',true)
,('football','season_ingestion_state','TableType','text',true)
,('football','season_ingestion_state','Scope','text',true)
,('football','season_ingestion_state','Stage','text',true)
,('football','season_ingestion_state','GroupKey','text',true)
,('football','season_ingestion_state','Generation','bigint',true)
,('football','season_ingestion_state','CurrentCheckpointId','uuid',false)
,('football','season_ingestion_state','ManifestBaselineId','uuid',false)
,('football','ingestion_batches','Id','uuid',true)
,('football','ingestion_batches','StateId','uuid',true)
,('football','ingestion_batches','SeasonId','uuid',true)
,('football','ingestion_batches','ProviderKey','text',true)
,('football','ingestion_batches','IdempotencyKey','text',true)
,('football','ingestion_batches','Stage','text',true)
,('football','ingestion_batches','TableType','text',true)
,('football','ingestion_batches','Scope','text',true)
,('football','ingestion_batches','GroupKey','text',true)
,('football','ingestion_batches','Profile','text',true)
,('football','ingestion_batches','ProviderCompetitionId','text',true)
,('football','ingestion_batches','ProviderSeasonId','text',true)
,('football','ingestion_batches','PolicyVersion','text',true)
,('football','ingestion_batches','MatchObservation','text',true)
,('football','ingestion_batches','MatchEncoding','text',true)
,('football','ingestion_batches','MatchDigest','text',true)
,('football','ingestion_batches','MatchCaptureStartedAtUtc','timestamp with time zone',true)
,('football','ingestion_batches','MatchCaptureCompletedAtUtc','timestamp with time zone',true)
,('football','ingestion_batches','MatchProviderRevision','text',false)
,('football','ingestion_batches','StandingsObservation','text',true)
,('football','ingestion_batches','StandingsEncoding','text',true)
,('football','ingestion_batches','StandingsDigest','text',true)
,('football','ingestion_batches','StandingsCaptureStartedAtUtc','timestamp with time zone',true)
,('football','ingestion_batches','StandingsCaptureCompletedAtUtc','timestamp with time zone',true)
,('football','ingestion_batches','StandingsProviderRevision','text',false)
,('football','ingestion_batches','BaselineGeneration','bigint',true)
,('football','ingestion_batches','FinalGeneration','bigint',true)
,('football','ingestion_batches','Outcome','integer',true)
,('football','ingestion_batches','VerifiedAtUtc','timestamp with time zone',false)
,('football','ingestion_batches','RequestFingerprint','character varying(64)',false)
,('football','match_versions','Id','uuid',true)
,('football','match_versions','StateId','uuid',true)
,('football','match_versions','SeasonId','uuid',true)
,('football','match_versions','ProviderKey','text',true)
,('football','match_versions','BatchId','uuid',true)
,('football','match_versions','MatchId','uuid',true)
,('football','match_versions','HomeTeamId','uuid',true)
,('football','match_versions','AwayTeamId','uuid',true)
,('football','match_versions','IdentityScope','text',true)
,('football','match_versions','ProviderMatchId','text',true)
,('football','match_versions','ObservationIndex','integer',true)
,('football','match_versions','Generation','bigint',true)
,('football','match_versions','PolicyVersion','text',true)
,('football','match_versions','PredecessorId','uuid',false)
,('football','match_versions','Disposition','integer',true)
,('football','match_versions','KickoffUtc','timestamp with time zone',false)
,('football','match_versions','KickoffPresence','integer',true)
,('football','match_versions','Status','integer',false)
,('football','match_versions','StatusPresence','integer',true)
,('football','match_versions','HomeGoals','integer',false)
,('football','match_versions','HomeGoalsPresence','integer',true)
,('football','match_versions','AwayGoals','integer',false)
,('football','match_versions','AwayGoalsPresence','integer',true)
,('football','match_versions','Duration','text',false)
,('football','match_versions','DurationPresence','integer',true)
,('football','match_versions','Stage','text',false)
,('football','match_versions','StagePresence','integer',true)
,('football','match_versions','Group','text',false)
,('football','match_versions','GroupPresence','integer',true)
),
exp_tables AS (SELECT DISTINCT nsp, rel FROM exp_columns),
exp_keys(nsp, rel, conname, contype, cols) AS (VALUES
 ('platform','__EFMigrationsHistory','PK___EFMigrationsHistory','p','MigrationId')
,('platform','sports','PK_sports','p','Id')
,('football','teams','PK_teams','p','Id')
,('platform','competitions','PK_competitions','p','Id')
,('football','team_external_ids','PK_team_external_ids','p','Id')
,('platform','competition_external_ids','PK_competition_external_ids','p','Id')
,('platform','seasons','PK_seasons','p','Id')
,('platform','season_external_ids','PK_season_external_ids','p','Id')
,('football','season_teams','PK_season_teams','p','SeasonId,TeamId')
,('football','standing_snapshots','PK_standing_snapshots','p','Id')
,('football','standing_snapshots','AK_standing_snapshots_Id_SeasonId','u','Id,SeasonId')
,('football','matches','PK_matches','p','Id')
,('football','standing_rows','PK_standing_rows','p','SnapshotId,TeamId')
,('football','match_external_ids','PK_match_external_ids','p','Id')
,('football','standing_snapshots','AK_standing_snapshots_Id_SeasonId_ProviderKey_TableType_Scope_~','u','Id,SeasonId,ProviderKey,TableType,Scope,StageKey,GroupKey')
,('platform','seasons','AK_seasons_Id_CompetitionId','u','Id,CompetitionId')
,('football','matches','AK_matches_Id_SeasonId_HomeTeamId_AwayTeamId','u','Id,SeasonId,HomeTeamId,AwayTeamId')
,('football','checkpoint_matches','PK_checkpoint_matches','p','CheckpointId,MatchId')
,('football','coverage_checkpoints','PK_coverage_checkpoints','p','Id')
,('football','coverage_checkpoints','AK_coverage_checkpoints_Id_StateId_SeasonId_ProviderKey','u','Id,StateId,SeasonId,ProviderKey')
,('football','coverage_checkpoints','AK_coverage_checkpoints_Id_StateId_SeasonId_ProviderKey_Genera~','u','Id,StateId,SeasonId,ProviderKey,Generation')
,('football','season_ingestion_state','PK_season_ingestion_state','p','Id')
,('football','season_ingestion_state','AK_season_ingestion_state_Id_SeasonId_ProviderKey_TableType_Sc~','u','Id,SeasonId,ProviderKey,TableType,Scope,Stage,GroupKey')
,('football','ingestion_batches','PK_ingestion_batches','p','Id')
,('football','ingestion_batches','AK_ingestion_batches_Id_StateId_SeasonId_ProviderKey_FinalGene~','u','Id,StateId,SeasonId,ProviderKey,FinalGeneration')
,('football','ingestion_batches','AK_ingestion_batches_Id_StateId_SeasonId_ProviderKey_TableType~','u','Id,StateId,SeasonId,ProviderKey,TableType,Scope,Stage,GroupKey,FinalGeneration')
,('football','match_versions','PK_match_versions','p','Id')
,('football','match_versions','AK_match_versions_Id_StateId_SeasonId_ProviderKey_MatchId_Home~','u','Id,StateId,SeasonId,ProviderKey,MatchId,HomeTeamId,AwayTeamId,IdentityScope,ProviderMatchId,Generation')
,('football','match_versions','AK_match_versions_Id_StateId_SeasonId_ProviderKey_MatchId_Iden~','u','Id,StateId,SeasonId,ProviderKey,MatchId,IdentityScope,ProviderMatchId')
),
exp_fks(nsp, rel, conname, cols, ref_nsp, ref_rel, ref_cols, deltype) AS (VALUES
 ('platform','competitions','FK_competitions_sports_SportId','SportId','platform','sports','Id','r')
,('football','team_external_ids','FK_team_external_ids_teams_TeamId','TeamId','football','teams','Id','r')
,('platform','competition_external_ids','FK_competition_external_ids_competitions_CompetitionId','CompetitionId','platform','competitions','Id','r')
,('platform','seasons','FK_seasons_competitions_CompetitionId','CompetitionId','platform','competitions','Id','r')
,('platform','season_external_ids','FK_season_external_ids_seasons_SeasonId','SeasonId','platform','seasons','Id','r')
,('football','season_teams','FK_season_teams_seasons_SeasonId','SeasonId','platform','seasons','Id','r')
,('football','season_teams','FK_season_teams_teams_TeamId','TeamId','football','teams','Id','r')
,('football','standing_snapshots','FK_standing_snapshots_seasons_SeasonId','SeasonId','platform','seasons','Id','r')
,('football','matches','FK_matches_season_teams_SeasonId_AwayTeamId','SeasonId,AwayTeamId','football','season_teams','SeasonId,TeamId','r')
,('football','matches','FK_matches_season_teams_SeasonId_HomeTeamId','SeasonId,HomeTeamId','football','season_teams','SeasonId,TeamId','r')
,('football','matches','FK_matches_seasons_SeasonId','SeasonId','platform','seasons','Id','r')
,('football','matches','FK_matches_teams_AwayTeamId','AwayTeamId','football','teams','Id','r')
,('football','matches','FK_matches_teams_HomeTeamId','HomeTeamId','football','teams','Id','r')
,('football','standing_rows','FK_standing_rows_season_teams_SeasonId_TeamId','SeasonId,TeamId','football','season_teams','SeasonId,TeamId','r')
,('football','standing_rows','FK_standing_rows_standing_snapshots_SnapshotId_SeasonId','SnapshotId,SeasonId','football','standing_snapshots','Id,SeasonId','c')
,('football','standing_rows','FK_standing_rows_teams_TeamId','TeamId','football','teams','Id','r')
,('football','match_external_ids','FK_match_external_ids_matches_MatchId','MatchId','football','matches','Id','r')
,('football','coverage_checkpoints','FK_coverage_checkpoints_coverage_checkpoints_ManifestBaselineI~','ManifestBaselineId,StateId,SeasonId,ProviderKey','football','coverage_checkpoints','Id,StateId,SeasonId,ProviderKey','r')
,('football','coverage_checkpoints','FK_coverage_checkpoints_coverage_checkpoints_SuccessorId_State~','SuccessorId,StateId,SeasonId,ProviderKey','football','coverage_checkpoints','Id,StateId,SeasonId,ProviderKey','r')
,('football','coverage_checkpoints','FK_coverage_checkpoints_standing_snapshots_SnapshotId_SeasonId~','SnapshotId,SeasonId,ProviderKey,TableType,Scope,StageKey,GroupKey','football','standing_snapshots','Id,SeasonId,ProviderKey,TableType,Scope,StageKey,GroupKey','r')
,('football','season_ingestion_state','FK_season_ingestion_state_coverage_checkpoints_CurrentCheckpoi~','CurrentCheckpointId,Id,SeasonId,ProviderKey,Generation','football','coverage_checkpoints','Id,StateId,SeasonId,ProviderKey,Generation','r')
,('football','season_ingestion_state','FK_season_ingestion_state_coverage_checkpoints_ManifestBaselin~','ManifestBaselineId,Id,SeasonId,ProviderKey','football','coverage_checkpoints','Id,StateId,SeasonId,ProviderKey','r')
,('football','season_ingestion_state','FK_season_ingestion_state_seasons_SeasonId_CompetitionId','SeasonId,CompetitionId','platform','seasons','Id,CompetitionId','r')
,('football','ingestion_batches','FK_ingestion_batches_season_ingestion_state_StateId_SeasonId_P~','StateId,SeasonId,ProviderKey,TableType,Scope,Stage,GroupKey','football','season_ingestion_state','Id,SeasonId,ProviderKey,TableType,Scope,Stage,GroupKey','r')
,('football','match_versions','FK_match_versions_ingestion_batches_BatchId_StateId_SeasonId_P~','BatchId,StateId,SeasonId,ProviderKey,Generation','football','ingestion_batches','Id,StateId,SeasonId,ProviderKey,FinalGeneration','r')
,('football','match_versions','FK_match_versions_match_versions_PredecessorId_StateId_SeasonI~','PredecessorId,StateId,SeasonId,ProviderKey,MatchId,IdentityScope,ProviderMatchId','football','match_versions','Id,StateId,SeasonId,ProviderKey,MatchId,IdentityScope,ProviderMatchId','r')
,('football','match_versions','FK_match_versions_matches_MatchId_SeasonId_HomeTeamId_AwayTeam~','MatchId,SeasonId,HomeTeamId,AwayTeamId','football','matches','Id,SeasonId,HomeTeamId,AwayTeamId','r')
,('football','match_versions','FK_match_versions_season_teams_SeasonId_AwayTeamId','SeasonId,AwayTeamId','football','season_teams','SeasonId,TeamId','r')
,('football','match_versions','FK_match_versions_season_teams_SeasonId_HomeTeamId','SeasonId,HomeTeamId','football','season_teams','SeasonId,TeamId','r')
,('football','checkpoint_matches','FK_checkpoint_matches_coverage_checkpoints_CheckpointId_StateI~','CheckpointId,StateId,SeasonId,ProviderKey,CheckpointGeneration','football','coverage_checkpoints','Id,StateId,SeasonId,ProviderKey,Generation','r')
,('football','checkpoint_matches','FK_checkpoint_matches_match_versions_MatchVersionId_StateId_Se~','MatchVersionId,StateId,SeasonId,ProviderKey,MatchId,HomeTeamId,AwayTeamId,IdentityScope,ProviderMatchId,VersionGeneration','football','match_versions','Id,StateId,SeasonId,ProviderKey,MatchId,HomeTeamId,AwayTeamId,IdentityScope,ProviderMatchId,Generation','r')
,('football','coverage_checkpoints','FK_coverage_checkpoints_ingestion_batches_BatchId_StateId_Seas~','BatchId,StateId,SeasonId,ProviderKey,TableType,Scope,Stage,GroupKey,Generation','football','ingestion_batches','Id,StateId,SeasonId,ProviderKey,TableType,Scope,Stage,GroupKey,FinalGeneration','r')
),
exp_checks(nsp, rel, conname) AS (VALUES
 ('football','matches','CK_matches_away_goals')
,('football','matches','CK_matches_distinct_teams')
,('football','matches','CK_matches_home_goals')
,('football','checkpoint_matches','CK_checkpoint_matches_distinct_teams')
,('football','checkpoint_matches','CK_checkpoint_matches_generations')
,('football','coverage_checkpoints','CK_coverage_checkpoints_generations')
,('football','coverage_checkpoints','CK_coverage_checkpoints_lifecycle')
,('football','coverage_checkpoints','CK_coverage_checkpoints_scope')
,('football','season_ingestion_state','CK_season_ingestion_state_generation')
,('football','season_ingestion_state','CK_season_ingestion_state_scope')
,('football','ingestion_batches','CK_ingestion_batches_capture')
,('football','ingestion_batches','CK_ingestion_batches_generations')
,('football','ingestion_batches','CK_ingestion_batches_outcome')
,('football','ingestion_batches','CK_ingestion_batches_request_fingerprint')
,('football','match_versions','CK_match_versions_AwayGoalsPresence')
,('football','match_versions','CK_match_versions_duration')
,('football','match_versions','CK_match_versions_DurationPresence')
,('football','match_versions','CK_match_versions_finished')
,('football','match_versions','CK_match_versions_goals')
,('football','match_versions','CK_match_versions_GroupPresence')
,('football','match_versions','CK_match_versions_HomeGoalsPresence')
,('football','match_versions','CK_match_versions_identity')
,('football','match_versions','CK_match_versions_KickoffPresence')
,('football','match_versions','CK_match_versions_stage')
,('football','match_versions','CK_match_versions_StagePresence')
,('football','match_versions','CK_match_versions_status')
,('football','match_versions','CK_match_versions_StatusPresence')
,('football','standing_snapshots','CK_standing_snapshots_scope_keys')
-- F3 (20261210212551_IndexedTextByteBounds): 47 byte-bound checks, extracted mechanically
-- from the new-range script; sorted by schema, table, name.
,('football','checkpoint_matches','CK_checkpoint_matches_IdentityScope_bytes')
,('football','checkpoint_matches','CK_checkpoint_matches_ProviderKey_bytes')
,('football','checkpoint_matches','CK_checkpoint_matches_ProviderMatchId_bytes')
,('football','coverage_checkpoints','CK_coverage_checkpoints_GroupKey_bytes')
,('football','coverage_checkpoints','CK_coverage_checkpoints_Group_bytes')
,('football','coverage_checkpoints','CK_coverage_checkpoints_ProviderKey_bytes')
,('football','coverage_checkpoints','CK_coverage_checkpoints_Scope_bytes')
,('football','coverage_checkpoints','CK_coverage_checkpoints_StageKey_bytes')
,('football','coverage_checkpoints','CK_coverage_checkpoints_Stage_bytes')
,('football','coverage_checkpoints','CK_coverage_checkpoints_TableType_bytes')
,('football','ingestion_batches','CK_ingestion_batches_GroupKey_bytes')
,('football','ingestion_batches','CK_ingestion_batches_IdempotencyKey_bytes')
,('football','ingestion_batches','CK_ingestion_batches_ProviderKey_bytes')
,('football','ingestion_batches','CK_ingestion_batches_Scope_bytes')
,('football','ingestion_batches','CK_ingestion_batches_Stage_bytes')
,('football','ingestion_batches','CK_ingestion_batches_TableType_bytes')
,('football','match_external_ids','CK_match_external_ids_ExternalId_bytes')
,('football','match_external_ids','CK_match_external_ids_IdentityScope_bytes')
,('football','match_external_ids','CK_match_external_ids_ProviderKey_bytes')
,('football','match_versions','CK_match_versions_IdentityScope_bytes')
,('football','match_versions','CK_match_versions_ProviderKey_bytes')
,('football','match_versions','CK_match_versions_ProviderMatchId_bytes')
,('football','matches','CK_matches_Status_bytes')
,('football','season_ingestion_state','CK_season_ingestion_state_GroupKey_bytes')
,('football','season_ingestion_state','CK_season_ingestion_state_ProviderKey_bytes')
,('football','season_ingestion_state','CK_season_ingestion_state_Scope_bytes')
,('football','season_ingestion_state','CK_season_ingestion_state_Stage_bytes')
,('football','season_ingestion_state','CK_season_ingestion_state_TableType_bytes')
,('football','standing_snapshots','CK_standing_snapshots_GroupKey_bytes')
,('football','standing_snapshots','CK_standing_snapshots_Group_bytes')
,('football','standing_snapshots','CK_standing_snapshots_ProviderKey_bytes')
,('football','standing_snapshots','CK_standing_snapshots_Scope_bytes')
,('football','standing_snapshots','CK_standing_snapshots_StageKey_bytes')
,('football','standing_snapshots','CK_standing_snapshots_Stage_bytes')
,('football','standing_snapshots','CK_standing_snapshots_TableType_bytes')
,('football','team_external_ids','CK_team_external_ids_ExternalId_bytes')
,('football','team_external_ids','CK_team_external_ids_IdentityScope_bytes')
,('football','team_external_ids','CK_team_external_ids_ProviderKey_bytes')
,('platform','competition_external_ids','CK_competition_external_ids_ExternalId_bytes')
,('platform','competition_external_ids','CK_competition_external_ids_IdentityScope_bytes')
,('platform','competition_external_ids','CK_competition_external_ids_ProviderKey_bytes')
,('platform','competitions','CK_competitions_Code_bytes')
,('platform','season_external_ids','CK_season_external_ids_ExternalId_bytes')
,('platform','season_external_ids','CK_season_external_ids_IdentityScope_bytes')
,('platform','season_external_ids','CK_season_external_ids_ProviderKey_bytes')
,('platform','seasons','CK_seasons_Key_bytes')
,('platform','sports','CK_sports_Code_bytes')
),
exp_checkdefs(nsp, rel, conname, def) AS (VALUES
 ('football','checkpoint_matches','CK_checkpoint_matches_distinct_teams','CHECK (("HomeTeamId" <> "AwayTeamId"))')
,('football','checkpoint_matches','CK_checkpoint_matches_generations','CHECK ((("VersionGeneration" >= 0) AND ("VersionGeneration" <= "CheckpointGeneration")))')
,('football','coverage_checkpoints','CK_coverage_checkpoints_generations','CHECK ((("Generation" >= 0) AND ("MappingGeneration" >= 0) AND ("ExpectedMatchCount" >= 0)))')
,('football','coverage_checkpoints','CK_coverage_checkpoints_lifecycle','CHECK ((("ExpiresAtUtc" >= "VerifiedAtUtc") AND ((("InvalidatedAtUtc" IS NULL) AND ("InvalidationReason" IS NULL)) OR (("InvalidatedAtUtc" IS NOT NULL) AND ("InvalidationReason" IS NOT NULL) AND (length("InvalidationReason") > 0))) AND (("SuccessorId" IS NULL) OR (("SuccessorId" <> "Id") AND ("InvalidatedAtUtc" IS NOT NULL)))))')
,('football','coverage_checkpoints','CK_coverage_checkpoints_scope',E'CHECK ((("StageKey" =\nCASE\n    WHEN ("Stage" IS NULL) THEN ''N''::text\n    ELSE (''V''::text || "Stage")\nEND) AND ("GroupKey" =\nCASE\n    WHEN ("Group" IS NULL) THEN ''N''::text\n    ELSE (''V''::text || "Group")\nEND)))')
,('football','ingestion_batches','CK_ingestion_batches_capture','CHECK ((("MatchCaptureCompletedAtUtc" >= "MatchCaptureStartedAtUtc") AND ("StandingsCaptureCompletedAtUtc" >= "StandingsCaptureStartedAtUtc") AND ((octet_length("MatchObservation") >= 1) AND (octet_length("MatchObservation") <= 4194304)) AND ((octet_length("StandingsObservation") >= 1) AND (octet_length("StandingsObservation") <= 4194304))))')
,('football','ingestion_batches','CK_ingestion_batches_generations','CHECK ((("BaselineGeneration" >= 0) AND ("FinalGeneration" >= "BaselineGeneration")))')
,('football','ingestion_batches','CK_ingestion_batches_outcome','CHECK (("Outcome" = ANY (ARRAY[0, 1, 2])))')
,('football','ingestion_batches','CK_ingestion_batches_request_fingerprint','CHECK ((("RequestFingerprint" IS NULL) OR (("RequestFingerprint")::text ~ ''^[0-9a-f]{64}$''::text)))')
,('football','match_versions','CK_match_versions_AwayGoalsPresence','CHECK ((("AwayGoalsPresence" = ANY (ARRAY[0, 1, 2, 3])) AND ((("AwayGoalsPresence" = 2) AND ("AwayGoals" IS NOT NULL)) OR (("AwayGoalsPresence" <> 2) AND ("AwayGoals" IS NULL)))))')
,('football','match_versions','CK_match_versions_DurationPresence','CHECK ((("DurationPresence" = ANY (ARRAY[0, 1, 2, 3])) AND ((("DurationPresence" = 2) AND ("Duration" IS NOT NULL)) OR (("DurationPresence" <> 2) AND ("Duration" IS NULL)))))')
,('football','match_versions','CK_match_versions_GroupPresence','CHECK ((("GroupPresence" = ANY (ARRAY[0, 1, 2, 3])) AND ((("GroupPresence" = 2) AND ("Group" IS NOT NULL)) OR (("GroupPresence" <> 2) AND ("Group" IS NULL)))))')
,('football','match_versions','CK_match_versions_HomeGoalsPresence','CHECK ((("HomeGoalsPresence" = ANY (ARRAY[0, 1, 2, 3])) AND ((("HomeGoalsPresence" = 2) AND ("HomeGoals" IS NOT NULL)) OR (("HomeGoalsPresence" <> 2) AND ("HomeGoals" IS NULL)))))')
,('football','match_versions','CK_match_versions_KickoffPresence','CHECK ((("KickoffPresence" = ANY (ARRAY[0, 1, 2, 3])) AND ((("KickoffPresence" = 2) AND ("KickoffUtc" IS NOT NULL)) OR (("KickoffPresence" <> 2) AND ("KickoffUtc" IS NULL)))))')
,('football','match_versions','CK_match_versions_StagePresence','CHECK ((("StagePresence" = ANY (ARRAY[0, 1, 2, 3])) AND ((("StagePresence" = 2) AND ("Stage" IS NOT NULL)) OR (("StagePresence" <> 2) AND ("Stage" IS NULL)))))')
,('football','match_versions','CK_match_versions_StatusPresence','CHECK ((("StatusPresence" = ANY (ARRAY[0, 1, 2, 3])) AND ((("StatusPresence" = 2) AND ("Status" IS NOT NULL)) OR (("StatusPresence" <> 2) AND ("Status" IS NULL)))))')
,('football','match_versions','CK_match_versions_duration','CHECK ((("Duration" IS NULL) OR ("Duration" = ANY (ARRAY[''REGULAR''::text, ''EXTRA_TIME''::text, ''PENALTY_SHOOTOUT''::text]))))')
,('football','match_versions','CK_match_versions_finished','CHECK ((("Status" IS DISTINCT FROM 3) OR (("KickoffUtc" IS NOT NULL) AND ("HomeGoals" IS NOT NULL) AND ("AwayGoals" IS NOT NULL) AND ("Duration" IS NOT NULL) AND ("Duration" = ''REGULAR''::text))))')
,('football','match_versions','CK_match_versions_goals','CHECK (((("HomeGoals" IS NULL) OR ("HomeGoals" >= 0)) AND (("AwayGoals" IS NULL) OR ("AwayGoals" >= 0))))')
,('football','match_versions','CK_match_versions_identity','CHECK ((("HomeTeamId" <> "AwayTeamId") AND ("ObservationIndex" >= 0) AND ("Generation" >= 0) AND (("PredecessorId" IS NULL) OR ("PredecessorId" <> "Id")) AND ("Disposition" = ANY (ARRAY[0, 1]))))')
,('football','match_versions','CK_match_versions_stage','CHECK ((("Stage" IS NULL) OR ("Stage" = ANY (ARRAY[''REGULAR_SEASON''::text, ''GROUP_STAGE''::text, ''LAST_16''::text, ''QUARTER_FINALS''::text, ''SEMI_FINALS''::text, ''FINAL''::text, ''THIRD_PLACE''::text, ''QUALIFICATION''::text, ''PRELIMINARY_ROUND''::text, ''PLAYOFFS''::text]))))')
,('football','match_versions','CK_match_versions_status','CHECK ((("Status" IS NULL) OR ("Status" = ANY (ARRAY[0, 1, 2, 3, 4, 5, 6]))))')
,('football','matches','CK_matches_away_goals','CHECK ((("AwayGoals" IS NULL) OR ("AwayGoals" >= 0)))')
,('football','matches','CK_matches_distinct_teams','CHECK (("HomeTeamId" <> "AwayTeamId"))')
,('football','matches','CK_matches_home_goals','CHECK ((("HomeGoals" IS NULL) OR ("HomeGoals" >= 0)))')
,('football','season_ingestion_state','CK_season_ingestion_state_generation','CHECK (("Generation" >= 0))')
,('football','season_ingestion_state','CK_season_ingestion_state_scope','CHECK ((("Scope" = ''REGULAR_SEASON''::text) AND ("TableType" = ANY (ARRAY[''TOTAL''::text, ''HOME''::text, ''AWAY''::text])) AND ("Stage" = ANY (ARRAY[''REGULAR_SEASON''::text, ''GROUP_STAGE''::text, ''LAST_16''::text, ''QUARTER_FINALS''::text, ''SEMI_FINALS''::text, ''FINAL''::text, ''THIRD_PLACE''::text, ''QUALIFICATION''::text, ''PRELIMINARY_ROUND''::text, ''PLAYOFFS''::text])) AND (("GroupKey" = ''N''::text) OR ("left"("GroupKey", 1) = ''V''::text))))')
,('football','standing_snapshots','CK_standing_snapshots_scope_keys',E'CHECK ((("StageKey" =\nCASE\n    WHEN ("Stage" IS NULL) THEN ''N''::text\n    ELSE (''V''::text || "Stage")\nEND) AND ("GroupKey" =\nCASE\n    WHEN ("Group" IS NULL) THEN ''N''::text\n    ELSE (''V''::text || "Group")\nEND)))')
-- F3: the 47 texts below are PREDICTED, NOT CAPTURED (see header). Derived from the
-- script source by the PG17 deparse rules documented in 4D sections 10-11.
,('football','checkpoint_matches','CK_checkpoint_matches_IdentityScope_bytes','CHECK (((octet_length("IdentityScope") >= 1) AND (octet_length("IdentityScope") <= 128)))')
,('football','checkpoint_matches','CK_checkpoint_matches_ProviderKey_bytes','CHECK (((octet_length("ProviderKey") >= 1) AND (octet_length("ProviderKey") <= 64)))')
,('football','checkpoint_matches','CK_checkpoint_matches_ProviderMatchId_bytes','CHECK (((octet_length("ProviderMatchId") >= 1) AND (octet_length("ProviderMatchId") <= 64)))')
,('football','coverage_checkpoints','CK_coverage_checkpoints_GroupKey_bytes','CHECK (((octet_length("GroupKey") >= 1) AND (octet_length("GroupKey") <= 129)))')
,('football','coverage_checkpoints','CK_coverage_checkpoints_Group_bytes','CHECK ((("Group" IS NULL) OR (octet_length("Group") <= 128)))')
,('football','coverage_checkpoints','CK_coverage_checkpoints_ProviderKey_bytes','CHECK (((octet_length("ProviderKey") >= 1) AND (octet_length("ProviderKey") <= 64)))')
,('football','coverage_checkpoints','CK_coverage_checkpoints_Scope_bytes','CHECK (((octet_length("Scope") >= 1) AND (octet_length("Scope") <= 32)))')
,('football','coverage_checkpoints','CK_coverage_checkpoints_StageKey_bytes','CHECK (((octet_length("StageKey") >= 1) AND (octet_length("StageKey") <= 33)))')
,('football','coverage_checkpoints','CK_coverage_checkpoints_Stage_bytes','CHECK (((octet_length("Stage") >= 1) AND (octet_length("Stage") <= 32)))')
,('football','coverage_checkpoints','CK_coverage_checkpoints_TableType_bytes','CHECK (((octet_length("TableType") >= 1) AND (octet_length("TableType") <= 32)))')
,('football','ingestion_batches','CK_ingestion_batches_GroupKey_bytes','CHECK (((octet_length("GroupKey") >= 1) AND (octet_length("GroupKey") <= 129)))')
,('football','ingestion_batches','CK_ingestion_batches_IdempotencyKey_bytes','CHECK (((octet_length("IdempotencyKey") >= 1) AND (octet_length("IdempotencyKey") <= 384)))')
,('football','ingestion_batches','CK_ingestion_batches_ProviderKey_bytes','CHECK (((octet_length("ProviderKey") >= 1) AND (octet_length("ProviderKey") <= 64)))')
,('football','ingestion_batches','CK_ingestion_batches_Scope_bytes','CHECK (((octet_length("Scope") >= 1) AND (octet_length("Scope") <= 32)))')
,('football','ingestion_batches','CK_ingestion_batches_Stage_bytes','CHECK (((octet_length("Stage") >= 1) AND (octet_length("Stage") <= 32)))')
,('football','ingestion_batches','CK_ingestion_batches_TableType_bytes','CHECK (((octet_length("TableType") >= 1) AND (octet_length("TableType") <= 32)))')
,('football','match_external_ids','CK_match_external_ids_ExternalId_bytes','CHECK (((octet_length("ExternalId") >= 1) AND (octet_length("ExternalId") <= 64)))')
,('football','match_external_ids','CK_match_external_ids_IdentityScope_bytes','CHECK (((octet_length("IdentityScope") >= 1) AND (octet_length("IdentityScope") <= 128)))')
,('football','match_external_ids','CK_match_external_ids_ProviderKey_bytes','CHECK (((octet_length("ProviderKey") >= 1) AND (octet_length("ProviderKey") <= 64)))')
,('football','match_versions','CK_match_versions_IdentityScope_bytes','CHECK (((octet_length("IdentityScope") >= 1) AND (octet_length("IdentityScope") <= 128)))')
,('football','match_versions','CK_match_versions_ProviderKey_bytes','CHECK (((octet_length("ProviderKey") >= 1) AND (octet_length("ProviderKey") <= 64)))')
,('football','match_versions','CK_match_versions_ProviderMatchId_bytes','CHECK (((octet_length("ProviderMatchId") >= 1) AND (octet_length("ProviderMatchId") <= 64)))')
,('football','matches','CK_matches_Status_bytes','CHECK (((octet_length("Status") >= 1) AND (octet_length("Status") <= 32)))')
,('football','season_ingestion_state','CK_season_ingestion_state_GroupKey_bytes','CHECK (((octet_length("GroupKey") >= 1) AND (octet_length("GroupKey") <= 129)))')
,('football','season_ingestion_state','CK_season_ingestion_state_ProviderKey_bytes','CHECK (((octet_length("ProviderKey") >= 1) AND (octet_length("ProviderKey") <= 64)))')
,('football','season_ingestion_state','CK_season_ingestion_state_Scope_bytes','CHECK (((octet_length("Scope") >= 1) AND (octet_length("Scope") <= 32)))')
,('football','season_ingestion_state','CK_season_ingestion_state_Stage_bytes','CHECK (((octet_length("Stage") >= 1) AND (octet_length("Stage") <= 32)))')
,('football','season_ingestion_state','CK_season_ingestion_state_TableType_bytes','CHECK (((octet_length("TableType") >= 1) AND (octet_length("TableType") <= 32)))')
,('football','standing_snapshots','CK_standing_snapshots_GroupKey_bytes','CHECK (((octet_length("GroupKey") >= 1) AND (octet_length("GroupKey") <= 129)))')
,('football','standing_snapshots','CK_standing_snapshots_Group_bytes','CHECK ((("Group" IS NULL) OR (octet_length("Group") <= 128)))')
,('football','standing_snapshots','CK_standing_snapshots_ProviderKey_bytes','CHECK (((octet_length("ProviderKey") >= 1) AND (octet_length("ProviderKey") <= 64)))')
,('football','standing_snapshots','CK_standing_snapshots_Scope_bytes','CHECK (((octet_length("Scope") >= 1) AND (octet_length("Scope") <= 32)))')
,('football','standing_snapshots','CK_standing_snapshots_StageKey_bytes','CHECK (((octet_length("StageKey") >= 1) AND (octet_length("StageKey") <= 33)))')
,('football','standing_snapshots','CK_standing_snapshots_Stage_bytes','CHECK ((("Stage" IS NULL) OR (octet_length("Stage") <= 32)))')
,('football','standing_snapshots','CK_standing_snapshots_TableType_bytes','CHECK (((octet_length("TableType") >= 1) AND (octet_length("TableType") <= 32)))')
,('football','team_external_ids','CK_team_external_ids_ExternalId_bytes','CHECK (((octet_length("ExternalId") >= 1) AND (octet_length("ExternalId") <= 64)))')
,('football','team_external_ids','CK_team_external_ids_IdentityScope_bytes','CHECK (((octet_length("IdentityScope") >= 1) AND (octet_length("IdentityScope") <= 128)))')
,('football','team_external_ids','CK_team_external_ids_ProviderKey_bytes','CHECK (((octet_length("ProviderKey") >= 1) AND (octet_length("ProviderKey") <= 64)))')
,('platform','competition_external_ids','CK_competition_external_ids_ExternalId_bytes','CHECK (((octet_length("ExternalId") >= 1) AND (octet_length("ExternalId") <= 64)))')
,('platform','competition_external_ids','CK_competition_external_ids_IdentityScope_bytes','CHECK (((octet_length("IdentityScope") >= 1) AND (octet_length("IdentityScope") <= 128)))')
,('platform','competition_external_ids','CK_competition_external_ids_ProviderKey_bytes','CHECK (((octet_length("ProviderKey") >= 1) AND (octet_length("ProviderKey") <= 64)))')
,('platform','competitions','CK_competitions_Code_bytes','CHECK (((octet_length("Code") >= 1) AND (octet_length("Code") <= 64)))')
,('platform','season_external_ids','CK_season_external_ids_ExternalId_bytes','CHECK (((octet_length("ExternalId") >= 1) AND (octet_length("ExternalId") <= 64)))')
,('platform','season_external_ids','CK_season_external_ids_IdentityScope_bytes','CHECK (((octet_length("IdentityScope") >= 1) AND (octet_length("IdentityScope") <= 128)))')
,('platform','season_external_ids','CK_season_external_ids_ProviderKey_bytes','CHECK (((octet_length("ProviderKey") >= 1) AND (octet_length("ProviderKey") <= 64)))')
,('platform','seasons','CK_seasons_Key_bytes','CHECK (((octet_length("Key") >= 1) AND (octet_length("Key") <= 32)))')
,('platform','sports','CK_sports_Code_bytes','CHECK (((octet_length("Code") >= 1) AND (octet_length("Code") <= 32)))')
),
-- F3: (table, byte-bound check, the one column its conkey must resolve to); asserted by check 20.
exp_byte_bounds(nsp, rel, conname, col) AS (VALUES
 ('football','checkpoint_matches','CK_checkpoint_matches_IdentityScope_bytes','IdentityScope')
,('football','checkpoint_matches','CK_checkpoint_matches_ProviderKey_bytes','ProviderKey')
,('football','checkpoint_matches','CK_checkpoint_matches_ProviderMatchId_bytes','ProviderMatchId')
,('football','coverage_checkpoints','CK_coverage_checkpoints_GroupKey_bytes','GroupKey')
,('football','coverage_checkpoints','CK_coverage_checkpoints_Group_bytes','Group')
,('football','coverage_checkpoints','CK_coverage_checkpoints_ProviderKey_bytes','ProviderKey')
,('football','coverage_checkpoints','CK_coverage_checkpoints_Scope_bytes','Scope')
,('football','coverage_checkpoints','CK_coverage_checkpoints_StageKey_bytes','StageKey')
,('football','coverage_checkpoints','CK_coverage_checkpoints_Stage_bytes','Stage')
,('football','coverage_checkpoints','CK_coverage_checkpoints_TableType_bytes','TableType')
,('football','ingestion_batches','CK_ingestion_batches_GroupKey_bytes','GroupKey')
,('football','ingestion_batches','CK_ingestion_batches_IdempotencyKey_bytes','IdempotencyKey')
,('football','ingestion_batches','CK_ingestion_batches_ProviderKey_bytes','ProviderKey')
,('football','ingestion_batches','CK_ingestion_batches_Scope_bytes','Scope')
,('football','ingestion_batches','CK_ingestion_batches_Stage_bytes','Stage')
,('football','ingestion_batches','CK_ingestion_batches_TableType_bytes','TableType')
,('football','match_external_ids','CK_match_external_ids_ExternalId_bytes','ExternalId')
,('football','match_external_ids','CK_match_external_ids_IdentityScope_bytes','IdentityScope')
,('football','match_external_ids','CK_match_external_ids_ProviderKey_bytes','ProviderKey')
,('football','match_versions','CK_match_versions_IdentityScope_bytes','IdentityScope')
,('football','match_versions','CK_match_versions_ProviderKey_bytes','ProviderKey')
,('football','match_versions','CK_match_versions_ProviderMatchId_bytes','ProviderMatchId')
,('football','matches','CK_matches_Status_bytes','Status')
,('football','season_ingestion_state','CK_season_ingestion_state_GroupKey_bytes','GroupKey')
,('football','season_ingestion_state','CK_season_ingestion_state_ProviderKey_bytes','ProviderKey')
,('football','season_ingestion_state','CK_season_ingestion_state_Scope_bytes','Scope')
,('football','season_ingestion_state','CK_season_ingestion_state_Stage_bytes','Stage')
,('football','season_ingestion_state','CK_season_ingestion_state_TableType_bytes','TableType')
,('football','standing_snapshots','CK_standing_snapshots_GroupKey_bytes','GroupKey')
,('football','standing_snapshots','CK_standing_snapshots_Group_bytes','Group')
,('football','standing_snapshots','CK_standing_snapshots_ProviderKey_bytes','ProviderKey')
,('football','standing_snapshots','CK_standing_snapshots_Scope_bytes','Scope')
,('football','standing_snapshots','CK_standing_snapshots_StageKey_bytes','StageKey')
,('football','standing_snapshots','CK_standing_snapshots_Stage_bytes','Stage')
,('football','standing_snapshots','CK_standing_snapshots_TableType_bytes','TableType')
,('football','team_external_ids','CK_team_external_ids_ExternalId_bytes','ExternalId')
,('football','team_external_ids','CK_team_external_ids_IdentityScope_bytes','IdentityScope')
,('football','team_external_ids','CK_team_external_ids_ProviderKey_bytes','ProviderKey')
,('platform','competition_external_ids','CK_competition_external_ids_ExternalId_bytes','ExternalId')
,('platform','competition_external_ids','CK_competition_external_ids_IdentityScope_bytes','IdentityScope')
,('platform','competition_external_ids','CK_competition_external_ids_ProviderKey_bytes','ProviderKey')
,('platform','competitions','CK_competitions_Code_bytes','Code')
,('platform','season_external_ids','CK_season_external_ids_ExternalId_bytes','ExternalId')
,('platform','season_external_ids','CK_season_external_ids_IdentityScope_bytes','IdentityScope')
,('platform','season_external_ids','CK_season_external_ids_ProviderKey_bytes','ProviderKey')
,('platform','seasons','CK_seasons_Key_bytes','Key')
,('platform','sports','CK_sports_Code_bytes','Code')
),
exp_indexes(nsp, rel, idxname, isunique, cols) AS (VALUES
 ('platform','competition_external_ids','IX_competition_external_ids_CompetitionId',false,'CompetitionId')
,('platform','competition_external_ids','IX_competition_external_ids_ProviderKey_IdentityScope_External~',false,'ProviderKey,IdentityScope,ExternalId')
,('platform','competitions','IX_competitions_SportId_Code',true,'SportId,Code')
,('football','match_external_ids','IX_match_external_ids_MatchId',false,'MatchId')
,('football','match_external_ids','IX_match_external_ids_ProviderKey_IdentityScope_ExternalId',false,'ProviderKey,IdentityScope,ExternalId')
,('football','matches','IX_matches_AwayTeamId',false,'AwayTeamId')
,('football','matches','IX_matches_HomeTeamId',false,'HomeTeamId')
,('football','matches','IX_matches_SeasonId_AwayTeamId',false,'SeasonId,AwayTeamId')
,('football','matches','IX_matches_SeasonId_HomeTeamId',false,'SeasonId,HomeTeamId')
,('football','matches','IX_matches_SeasonId_KickoffUtc',false,'SeasonId,KickoffUtc')
,('football','matches','IX_matches_SeasonId_Status_KickoffUtc',false,'SeasonId,Status,KickoffUtc')
,('platform','season_external_ids','IX_season_external_ids_ProviderKey_IdentityScope_ExternalId',false,'ProviderKey,IdentityScope,ExternalId')
,('platform','season_external_ids','IX_season_external_ids_SeasonId',false,'SeasonId')
,('football','season_teams','IX_season_teams_TeamId_SeasonId',false,'TeamId,SeasonId')
,('platform','seasons','IX_seasons_CompetitionId_Key',true,'CompetitionId,Key')
,('platform','sports','IX_sports_Code',true,'Code')
,('football','standing_rows','IX_standing_rows_SeasonId_TeamId',false,'SeasonId,TeamId')
,('football','standing_rows','IX_standing_rows_SnapshotId_SeasonId',false,'SnapshotId,SeasonId')
,('football','standing_rows','IX_standing_rows_TeamId',false,'TeamId')
,('football','standing_snapshots','IX_standing_snapshots_SeasonId_ProviderKey_TableType_Scope_Ret~',false,'SeasonId,ProviderKey,TableType,Scope,RetrievedAtUtc')
,('football','team_external_ids','IX_team_external_ids_ProviderKey_IdentityScope_ExternalId',false,'ProviderKey,IdentityScope,ExternalId')
,('football','team_external_ids','IX_team_external_ids_TeamId',false,'TeamId')
,('football','team_external_ids','UX_team_external_ids_identity',true,'ProviderKey,IdentityScope,ExternalId')
,('platform','season_external_ids','UX_season_external_ids_identity',true,'ProviderKey,IdentityScope,ExternalId')
,('football','match_external_ids','UX_match_external_ids_identity',true,'ProviderKey,IdentityScope,ExternalId')
,('platform','competition_external_ids','UX_competition_external_ids_identity',true,'ProviderKey,IdentityScope,ExternalId')
,('football','standing_rows','IX_standing_rows_SnapshotId_Position_TeamId',false,'SnapshotId,Position,TeamId')
,('football','checkpoint_matches','IX_checkpoint_matches_CheckpointId_ProviderKey_IdentityScope_P~',true,'CheckpointId,ProviderKey,IdentityScope,ProviderMatchId')
,('football','checkpoint_matches','IX_checkpoint_matches_CheckpointId_StateId_SeasonId_ProviderKe~',false,'CheckpointId,StateId,SeasonId,ProviderKey,CheckpointGeneration')
,('football','checkpoint_matches','IX_checkpoint_matches_MatchVersionId_StateId_SeasonId_Provider~',false,'MatchVersionId,StateId,SeasonId,ProviderKey,MatchId,HomeTeamId,AwayTeamId,IdentityScope,ProviderMatchId,VersionGeneration')
,('football','coverage_checkpoints','IX_coverage_checkpoints_BatchId_StateId_SeasonId_ProviderKey_T~',false,'BatchId,StateId,SeasonId,ProviderKey,TableType,Scope,Stage,GroupKey,Generation')
,('football','coverage_checkpoints','IX_coverage_checkpoints_ManifestBaselineId_StateId_SeasonId_Pr~',false,'ManifestBaselineId,StateId,SeasonId,ProviderKey')
,('football','coverage_checkpoints','IX_coverage_checkpoints_SnapshotId_SeasonId_ProviderKey_TableT~',false,'SnapshotId,SeasonId,ProviderKey,TableType,Scope,StageKey,GroupKey')
,('football','coverage_checkpoints','IX_coverage_checkpoints_StateId_Generation',true,'StateId,Generation')
,('football','coverage_checkpoints','IX_coverage_checkpoints_SuccessorId_StateId_SeasonId_ProviderK~',false,'SuccessorId,StateId,SeasonId,ProviderKey')
,('football','ingestion_batches','IX_ingestion_batches_StateId_IdempotencyKey',true,'StateId,IdempotencyKey')
,('football','ingestion_batches','IX_ingestion_batches_StateId_SeasonId_ProviderKey_TableType_Sc~',false,'StateId,SeasonId,ProviderKey,TableType,Scope,Stage,GroupKey')
,('football','match_versions','IX_match_versions_BatchId_IdentityScope_ProviderMatchId',true,'BatchId,IdentityScope,ProviderMatchId')
,('football','match_versions','IX_match_versions_BatchId_MatchId',true,'BatchId,MatchId')
,('football','match_versions','IX_match_versions_BatchId_ObservationIndex',true,'BatchId,ObservationIndex')
,('football','match_versions','IX_match_versions_BatchId_StateId_SeasonId_ProviderKey_Generat~',false,'BatchId,StateId,SeasonId,ProviderKey,Generation')
,('football','match_versions','IX_match_versions_MatchId_SeasonId_HomeTeamId_AwayTeamId',false,'MatchId,SeasonId,HomeTeamId,AwayTeamId')
,('football','match_versions','IX_match_versions_PredecessorId_StateId_SeasonId_ProviderKey_M~',false,'PredecessorId,StateId,SeasonId,ProviderKey,MatchId,IdentityScope,ProviderMatchId')
,('football','match_versions','IX_match_versions_SeasonId_AwayTeamId',false,'SeasonId,AwayTeamId')
,('football','match_versions','IX_match_versions_SeasonId_HomeTeamId',false,'SeasonId,HomeTeamId')
,('football','match_versions','IX_match_versions_StateId_MatchId_Generation',false,'StateId,MatchId,Generation')
,('football','season_ingestion_state','IX_season_ingestion_state_CurrentCheckpointId_Id_SeasonId_Prov~',false,'CurrentCheckpointId,Id,SeasonId,ProviderKey,Generation')
,('football','season_ingestion_state','IX_season_ingestion_state_ManifestBaselineId_Id_SeasonId_Provi~',false,'ManifestBaselineId,Id,SeasonId,ProviderKey')
,('football','season_ingestion_state','IX_season_ingestion_state_SeasonId_CompetitionId',false,'SeasonId,CompetitionId')
,('football','season_ingestion_state','IX_season_ingestion_state_SeasonId_ProviderKey_TableType_Scope~',true,'SeasonId,ProviderKey,TableType,Scope,Stage,GroupKey')
),
app_ns AS (
  SELECT oid, nspname FROM pg_catalog.pg_namespace WHERE nspname IN ('platform','football')),
act_tables AS (
  SELECT n.nspname::text AS nsp, c.relname::text AS rel, c.oid, c.relkind, c.relrowsecurity,
         c.relforcerowsecurity, c.relpersistence, c.relispartition
  FROM pg_catalog.pg_class c JOIN app_ns n ON n.oid = c.relnamespace
  WHERE c.relkind NOT IN ('i')),
act_columns AS (
  SELECT t.nsp, t.rel, a.attname::text AS col,
         pg_catalog.format_type(a.atttypid, a.atttypmod) AS typ, a.attnotnull AS not_null,
         a.atthasdef, a.attidentity, a.attgenerated,
         a.attcollation IN (0, 'pg_catalog.default'::pg_catalog.regcollation) AS default_collation
  FROM act_tables t JOIN pg_catalog.pg_attribute a ON a.attrelid = t.oid
  WHERE a.attnum > 0 AND NOT a.attisdropped),
act_cons AS (
  SELECT t.nsp, t.rel, c.oid, c.conname::text AS conname, c.contype::text AS contype,
         c.convalidated, c.condeferrable, c.condeferred, c.conindid,
         c.confdeltype::text AS deltype, c.confupdtype::text AS updtype, c.confmatchtype::text AS matchtype,
         (SELECT string_agg(a.attname::text, ',' ORDER BY k.ord)
            FROM unnest(c.conkey) WITH ORDINALITY k(attnum, ord)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k.attnum) AS cols,
         rn.nspname::text AS ref_nsp, rc.relname::text AS ref_rel,
         (SELECT string_agg(a.attname::text, ',' ORDER BY k.ord)
            FROM unnest(c.confkey) WITH ORDINALITY k(attnum, ord)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = c.confrelid AND a.attnum = k.attnum) AS ref_cols
  FROM act_tables t
  JOIN pg_catalog.pg_constraint c ON c.conrelid = t.oid
  LEFT JOIN pg_catalog.pg_class rc ON rc.oid = c.confrelid
  LEFT JOIN pg_catalog.pg_namespace rn ON rn.oid = rc.relnamespace),
act_indexes AS (
  SELECT t.nsp, t.rel, ic.relname::text AS idxname, i.indisunique AS isunique,
         i.indisvalid, i.indisready, i.indislive, i.indimmediate, am.amname::text AS amname,
         i.indnatts, i.indnkeyatts, i.indexprs IS NULL AS no_exprs, i.indpred IS NULL AS no_pred,
         0 = ALL (i.indoption::int2[]) AS default_options, i.indnullsnotdistinct,
         EXISTS (SELECT 1 FROM pg_catalog.pg_constraint c WHERE c.conindid = i.indexrelid AND c.contype IN ('p','u')) AS constraint_backed,
         (SELECT string_agg(a.attname::text, ',' ORDER BY k.ord)
            FROM unnest(i.indkey::int2[]) WITH ORDINALITY k(attnum, ord)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = k.attnum) AS cols
  FROM act_tables t
  JOIN pg_catalog.pg_index i ON i.indrelid = t.oid
  JOIN pg_catalog.pg_class ic ON ic.oid = i.indexrelid
  JOIN pg_catalog.pg_am am ON am.oid = ic.relam),
checks(ord, check_name, ok, detail) AS (
  SELECT 1, 'target_identity',
         current_database() IN ('sportstats_ingest_trial', 'sportstats_commit_probe')
           AND current_user = 'sportstats_test' AND session_user = 'sportstats_test'
           AND current_setting('server_version_num')::int BETWEEN 170000 AND 179999
           AND NOT pg_catalog.pg_is_in_recovery(),
         'P5 allowlisted database (sportstats_ingest_trial or sportstats_commit_probe), run as sportstats_test, version gate (PG17 only), not in recovery; observed database=' || current_database()
           || ' server_version_num=' || current_setting('server_version_num')
  UNION ALL SELECT 2, 'read_only_transaction',
         current_setting('transaction_read_only') = 'on',
         'operator must wrap in BEGIN TRANSACTION READ ONLY ... ROLLBACK'
  UNION ALL SELECT 3, 'pg17_catalog_shape',
         NOT EXISTS (SELECT 1 FROM pg_catalog.pg_attribute
                     WHERE attrelid = 'pg_catalog.pg_constraint'::regclass AND attname = 'conenforced')
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint c JOIN act_tables t ON t.oid = c.conrelid
                           WHERE c.contype NOT IN ('p','u','f','c')),
         'no conenforced column; app tables carry only p/u/f/c constraints (no PG18 n rows, no exclusion/trigger constraints)'
  UNION ALL SELECT 4, 'schemas_present',
         (SELECT count(*) FROM app_ns) = 2, 'platform and football exist'
  UNION ALL SELECT 5, 'history_exact',
         NOT EXISTS (SELECT migration_id, product_version FROM exp_history
                     EXCEPT SELECT "MigrationId"::text, "ProductVersion"::text FROM platform."__EFMigrationsHistory")
           AND NOT EXISTS (SELECT "MigrationId"::text, "ProductVersion"::text FROM platform."__EFMigrationsHistory"
                           EXCEPT SELECT migration_id, product_version FROM exp_history),
         'exactly the five reviewed history rows, head 20261210212551_IndexedTextByteBounds'
  UNION ALL SELECT 6, 'relations_exact',
         NOT EXISTS (SELECT nsp, rel FROM exp_tables EXCEPT SELECT nsp, rel FROM act_tables)
           AND NOT EXISTS (SELECT nsp, rel FROM act_tables EXCEPT SELECT nsp, rel FROM exp_tables)
           AND NOT EXISTS (SELECT 1 FROM act_tables WHERE relkind <> 'r' OR relrowsecurity OR relforcerowsecurity
                           OR relpersistence <> 'p' OR relispartition),
         'exactly 18 permanent ordinary tables (17 app + history); no views/sequences/partitions/RLS/UNLOGGED; missing=' ||
           coalesce((SELECT string_agg(nsp || '.' || rel, ' ') FROM (SELECT nsp, rel FROM exp_tables EXCEPT SELECT nsp, rel FROM act_tables) d), '') ||
           ' extra=' || coalesce((SELECT string_agg(nsp || '.' || rel, ' ') FROM (SELECT nsp, rel FROM act_tables EXCEPT SELECT nsp, rel FROM exp_tables) d), '')
  UNION ALL SELECT 7, 'columns_exact_type_and_nullability',
         NOT EXISTS (SELECT nsp, rel, col, typ, not_null FROM exp_columns EXCEPT SELECT nsp, rel, col, typ, not_null FROM act_columns)
           AND NOT EXISTS (SELECT nsp, rel, col, typ, not_null FROM act_columns EXCEPT SELECT nsp, rel, col, typ, not_null FROM exp_columns),
         '183 columns, format_type and attnotnull; diffs=' ||
           coalesce((SELECT string_agg(nsp || '.' || rel || '.' || col, ' ') FROM (
             (SELECT nsp, rel, col, typ, not_null FROM exp_columns EXCEPT SELECT nsp, rel, col, typ, not_null FROM act_columns)
             UNION (SELECT nsp, rel, col, typ, not_null FROM act_columns EXCEPT SELECT nsp, rel, col, typ, not_null FROM exp_columns)) d), '')
  UNION ALL SELECT 8, 'no_defaults_identity_generated',
         NOT EXISTS (SELECT 1 FROM act_columns WHERE atthasdef OR attidentity <> '' OR attgenerated <> '' OR NOT default_collation),
         'no column defaults (scope keys have no blanket default), identity or generated columns; default collation only'
  UNION ALL SELECT 9, 'scope_key_columns_required',
         (SELECT count(*) FROM act_columns WHERE nsp = 'football' AND rel = 'standing_snapshots'
            AND col IN ('StageKey','GroupKey') AND typ = 'text' AND not_null) = 2
           AND (SELECT count(*) FROM act_columns WHERE nsp = 'football' AND rel = 'standing_snapshots'
                  AND col IN ('Stage','Group') AND NOT not_null) = 2,
         'StageKey/GroupKey NOT NULL text; original Stage/Group stay nullable'
  UNION ALL SELECT 10, 'primary_and_alternate_keys_exact',
         NOT EXISTS (SELECT nsp, rel, conname, contype, cols FROM exp_keys
                     EXCEPT SELECT nsp, rel, conname, contype, cols FROM act_cons WHERE contype IN ('p','u'))
           AND NOT EXISTS (SELECT nsp, rel, conname, contype, cols FROM act_cons WHERE contype IN ('p','u')
                           EXCEPT SELECT nsp, rel, conname, contype, cols FROM exp_keys)
           AND NOT EXISTS (SELECT 1 FROM act_cons WHERE contype IN ('p','u')
                           AND (NOT convalidated OR condeferrable OR condeferred OR conindid = 0)),
         '29 PK/AK, ordered columns, validated, immediate; includes preserved AK_standing_snapshots_Id_SeasonId'
  UNION ALL SELECT 11, 'foreign_keys_exact',
         NOT EXISTS (SELECT nsp, rel, conname, cols, ref_nsp, ref_rel, ref_cols, deltype FROM exp_fks
                     EXCEPT SELECT nsp, rel, conname, cols, ref_nsp, ref_rel, ref_cols, deltype FROM act_cons WHERE contype = 'f')
           AND NOT EXISTS (SELECT nsp, rel, conname, cols, ref_nsp, ref_rel, ref_cols, deltype FROM act_cons WHERE contype = 'f'
                           EXCEPT SELECT nsp, rel, conname, cols, ref_nsp, ref_rel, ref_cols, deltype FROM exp_fks)
           AND NOT EXISTS (SELECT 1 FROM act_cons WHERE contype = 'f'
                           AND (NOT convalidated OR condeferrable OR condeferred OR updtype <> 'a' OR matchtype <> 's')),
         '32 FKs, ordered composite columns and targets; 31 ON DELETE RESTRICT + 1 CASCADE (standing_rows->standing_snapshots); validated, immediate, MATCH SIMPLE, ON UPDATE NO ACTION'
  UNION ALL SELECT 12, 'restrict_vs_cascade_counts',
         (SELECT count(*) FROM act_cons WHERE contype = 'f' AND deltype = 'r') = 31
           AND (SELECT count(*) FROM act_cons WHERE contype = 'f' AND deltype = 'c'
                AND nsp = 'football' AND rel = 'standing_rows' AND conname = 'FK_standing_rows_standing_snapshots_SnapshotId_SeasonId') = 1
           AND (SELECT count(*) FROM act_cons WHERE contype = 'f' AND deltype NOT IN ('r','c')) = 0,
         'evidence retention is restrictive; the only cascade is the pre-existing standings-row FK'
  -- 75 = 28 (4D) + 47 (F3 *_bytes). Per table, 4D + F3 = total:
  --   football: checkpoint_matches 2+3=5, coverage_checkpoints 3+7=10, ingestion_batches 4+6=10,
  --   match_external_ids 0+3=3, match_versions 13+3=16, matches 3+1=4,
  --   season_ingestion_state 2+5=7, standing_snapshots 1+7=8, team_external_ids 0+3=3;
  --   platform: competition_external_ids 0+3=3, competitions 0+1=1,
  --   season_external_ids 0+3=3, seasons 0+1=1, sports 0+1=1.
  -- Tables without checks: __EFMigrationsHistory, teams, season_teams, standing_rows.
  UNION ALL SELECT 13, 'check_constraints_exact_names_validated',
         NOT EXISTS (SELECT nsp, rel, conname FROM exp_checks EXCEPT SELECT nsp, rel, conname FROM act_cons WHERE contype = 'c')
           AND NOT EXISTS (SELECT nsp, rel, conname FROM act_cons WHERE contype = 'c' EXCEPT SELECT nsp, rel, conname FROM exp_checks)
           AND NOT EXISTS (SELECT 1 FROM act_cons WHERE contype = 'c' AND NOT convalidated),
         '75 named checks (28 4D + 47 F3 _bytes) present and validated; definitions captured below'
  UNION ALL SELECT 14, 'indexes_exact_valid_ready',
         NOT EXISTS (SELECT nsp, rel, idxname, isunique, cols FROM exp_indexes
                     EXCEPT SELECT nsp, rel, idxname, isunique, cols FROM act_indexes WHERE NOT constraint_backed)
           AND NOT EXISTS (SELECT nsp, rel, idxname, isunique, cols FROM act_indexes WHERE NOT constraint_backed
                           EXCEPT SELECT nsp, rel, idxname, isunique, cols FROM exp_indexes)
           AND NOT EXISTS (SELECT 1 FROM act_indexes
                           WHERE NOT indisvalid OR NOT indisready OR NOT indislive OR (isunique AND NOT indimmediate)
                              OR amname <> 'btree' OR NOT no_exprs OR NOT no_pred OR indnatts <> indnkeyatts
                              OR NOT default_options OR indnullsnotdistinct),
         '50 named indexes plus constraint-backed indexes: btree, valid, ready, live, ASC/default options, no predicates/expressions/INCLUDE/NULLS NOT DISTINCT'
  UNION ALL SELECT 15, 'constraint_index_count',
         (SELECT count(*) FROM act_indexes WHERE constraint_backed) = 29
           AND (SELECT count(*) FROM act_indexes) = 79,
         '29 PK/AK backing indexes + 50 named indexes = 79'
  UNION ALL SELECT 16, 'no_user_triggers',
         NOT EXISTS (SELECT 1 FROM pg_catalog.pg_trigger tg JOIN act_tables t ON t.oid = tg.tgrelid WHERE NOT tg.tgisinternal),
         'no non-internal triggers on application tables'
  UNION ALL SELECT 17, 'no_rules_policies_inheritance',
         NOT EXISTS (SELECT 1 FROM pg_catalog.pg_rewrite r JOIN act_tables t ON t.oid = r.ev_class)
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_policy p JOIN act_tables t ON t.oid = p.polrelid)
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_inherits h JOIN act_tables t ON t.oid IN (h.inhrelid, h.inhparent)),
         'no rewrite rules, row-security policies or inheritance on application tables'
  UNION ALL SELECT 18, 'no_routines_or_extra_types',
         NOT EXISTS (SELECT 1 FROM pg_catalog.pg_proc pr JOIN app_ns n ON n.oid = pr.pronamespace)
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_type ty JOIN app_ns n ON n.oid = ty.typnamespace
                           WHERE NOT EXISTS (SELECT 1 FROM act_tables t WHERE t.oid = ty.typrelid)
                             AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_type el JOIN act_tables t ON t.oid = el.typrelid
                                             WHERE el.oid = ty.typelem)),
         'no functions/procedures; only table row types and their array types in platform/football'
  UNION ALL SELECT 19, 'check_definitions_exact',
         NOT EXISTS (SELECT nsp, rel, conname, def FROM exp_checkdefs
                     EXCEPT SELECT nsp, rel, conname, pg_catalog.pg_get_constraintdef(oid, false) FROM act_cons WHERE contype = 'c')
           AND NOT EXISTS (SELECT nsp, rel, conname, pg_catalog.pg_get_constraintdef(oid, false) FROM act_cons WHERE contype = 'c'
                           EXCEPT SELECT nsp, rel, conname, def FROM exp_checkdefs)
           AND (SELECT count(DISTINCT (nsp, rel, conname)) FROM exp_checkdefs) = 75,
         '75 check definitions (28 captured 4D + 47 predicted F3) equal the expected PG17 deparse text; mismatched=' ||
           coalesce((SELECT string_agg(DISTINCT conname, ' ') FROM (
             (SELECT nsp, rel, conname, def FROM exp_checkdefs
              EXCEPT SELECT nsp, rel, conname, pg_catalog.pg_get_constraintdef(oid, false) FROM act_cons WHERE contype = 'c')
             UNION (SELECT nsp, rel, conname, pg_catalog.pg_get_constraintdef(oid, false) FROM act_cons WHERE contype = 'c'
                    EXCEPT SELECT nsp, rel, conname, def FROM exp_checkdefs)) d), '')
  -- 20: each of the 47 F3 checks exists on the expected table, is contype 'c', is validated,
  -- and its conkey resolves to exactly the one expected column (act_cons.cols is the
  -- ordered string_agg of conkey attnames, so equality with a single name excludes any
  -- second column). Reverse direction: no other CK_*_bytes check exists.
  UNION ALL SELECT 20, 'byte_bounds_exact',
         NOT EXISTS (SELECT nsp, rel, conname, col FROM exp_byte_bounds
                     EXCEPT SELECT nsp, rel, conname, cols FROM act_cons WHERE contype = 'c' AND convalidated)
           AND NOT EXISTS (SELECT nsp, rel, conname FROM act_cons WHERE conname LIKE 'CK\_%\_bytes'
                           EXCEPT SELECT nsp, rel, conname FROM exp_byte_bounds)
           AND (SELECT count(DISTINCT (nsp, rel, conname)) FROM exp_byte_bounds) = 47
           AND (SELECT count(*) FROM exp_byte_bounds) = 47,
         '47 F3 byte-bound checks: right table, contype c, validated, conkey = the one bounded column; mismatched=' ||
           coalesce((SELECT string_agg(DISTINCT conname, ' ') FROM (
             (SELECT nsp, rel, conname, col FROM exp_byte_bounds
              EXCEPT SELECT nsp, rel, conname, cols FROM act_cons WHERE contype = 'c' AND convalidated)
             UNION (SELECT nsp, rel, conname, cols FROM act_cons WHERE conname LIKE 'CK\_%\_bytes'
                    AND (nsp, rel, conname) NOT IN (SELECT nsp, rel, conname FROM exp_byte_bounds))) d), '')
  -- 21: octet_length counts bytes in the server (database) encoding; TextByteBounds counts
  -- UTF-8 bytes. The DB byte checks equal the domain bounds only on a UTF8 database.
  UNION ALL SELECT 21, 'database_encoding_utf8',
         (SELECT pg_catalog.pg_encoding_to_char(d.encoding) FROM pg_catalog.pg_database d
            WHERE d.datname = current_database()) = 'UTF8',
         'database encoding must be UTF8 so octet_length bounds equal UTF-8 domain bounds; observed=' ||
           coalesce((SELECT pg_catalog.pg_encoding_to_char(d.encoding)::text FROM pg_catalog.pg_database d
                       WHERE d.datname = current_database()), '')
  UNION ALL SELECT 90, 'check_definition_capture', NULL::boolean,
         (SELECT string_agg(nsp || '.' || rel || '.' || conname || ' => ' || pg_catalog.pg_get_constraintdef(oid, false), E'\n' ORDER BY nsp, rel, conname)
            FROM act_cons WHERE contype = 'c'))
SELECT ord, check_name, ok, detail FROM checks
UNION ALL
SELECT 99, 'OVERALL', bool_and(ok) AND count(*) FILTER (WHERE ok IS NULL) = 1 AND count(*) = 22, 'PASS only if all 21 checks are true and row 90 is present (22 rows)'
FROM checks
ORDER BY 1;
