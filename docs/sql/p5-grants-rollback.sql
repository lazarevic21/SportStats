-- P5-1 script 11 (docs/recent-form-priority-5-controlled-capture-plan.md, D-P5-2 (a)):
-- rollback of docs/sql/p5-grants-provision.sql on one P5 disposable database.
--
-- STATUS: written in P5-1, never run. Not part of the normal sequence: dropping the
-- database removes its grants anyway. Run it only to keep a database but withdraw the
-- roles, or before p5-roles-drop.sql while a P5 database still exists. Needs its own
-- user approval with the SHA-256 of this file pinned.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless the
--      database is sportstats_ingest_trial or sportstats_commit_probe with its P5
--      marker; current_user = session_user = sportstats_test (superuser owner);
--      PostgreSQL 17; both roles exist.
--   2. Revokes exactly what the provision script granted: every privilege on the 17
--      application tables (a table-level REVOKE also removes the column-level UPDATE
--      grants), USAGE on platform and football, and CONNECT on this database, from both
--      roles.
--   3. Postcondition: neither role holds any explicit ACL entry on any relation,
--      column, schema, routine or type in this database, nor on this database itself,
--      and neither can CONNECT to it.
--   Nothing else: no role, owner, PUBLIC or schema change.
--
-- RUN (the user, in their own terminal; <db> is one of the two allowlisted names):
--     docker exec -i sportstats-pg-test psql -X -v ON_ERROR_STOP=1 -U sportstats_test -d <db> < docs/sql/p5-grants-rollback.sql
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before
-- COMMIT and the server rolls the open transaction back: nothing is revoked.
--
-- Style: ASCII, LF, no BOM, every object schema-qualified, search_path = pg_catalog,
-- value-free errors. DO bodies are adjacent single-quoted literals without comments.

\set ON_ERROR_STOP on
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SET LOCAL search_path = pg_catalog;

-- 1. Precondition (no change before it passes).
DO
'BEGIN '
'  IF pg_catalog.current_database() NOT IN (''sportstats_ingest_trial'', ''sportstats_commit_probe'') THEN '
'    RAISE EXCEPTION ''P5 grants-rollback precondition failed: target database is not allowlisted''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5 grants-rollback precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5 grants-rollback precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5 grants-rollback precondition failed: server major version''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'                  WHERE d.datname = pg_catalog.current_database() '
'                    AND pg_catalog.shobj_description(d.oid, ''pg_database'') '
'                        = ''sportstats-p5-disposable:'' || pg_catalog.current_database()) THEN '
'    RAISE EXCEPTION ''P5 grants-rollback precondition failed: database marker''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) FROM pg_catalog.pg_roles r '
'       WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) <> 2 THEN '
'    RAISE EXCEPTION ''P5 grants-rollback precondition failed: roles missing''; '
'  END IF; '
'END';

-- 2. Revoke exactly what was granted.
REVOKE ALL PRIVILEGES ON TABLE
  platform.sports, platform.competitions, platform.seasons,
  platform.competition_external_ids, platform.season_external_ids,
  football.teams, football.season_teams, football.team_external_ids,
  football.matches, football.match_external_ids,
  football.standing_snapshots, football.standing_rows,
  football.season_ingestion_state, football.ingestion_batches, football.match_versions,
  football.coverage_checkpoints, football.checkpoint_matches
  FROM sportstats_ingest, sportstats_trial_reader;
REVOKE USAGE ON SCHEMA platform, football FROM sportstats_ingest, sportstats_trial_reader;
DO
'BEGIN '
'  IF pg_catalog.current_database() = ''sportstats_ingest_trial'' THEN '
'    REVOKE CONNECT ON DATABASE sportstats_ingest_trial FROM sportstats_ingest, sportstats_trial_reader; '
'  ELSIF pg_catalog.current_database() = ''sportstats_commit_probe'' THEN '
'    REVOKE CONNECT ON DATABASE sportstats_commit_probe FROM sportstats_ingest, sportstats_trial_reader; '
'  ELSE '
'    RAISE EXCEPTION ''P5 grants-rollback failed: target database is not allowlisted''; '
'  END IF; '
'END';

-- 3. Postcondition (a failure here rolls everything back).
DO
'BEGIN '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_class c CROSS JOIN LATERAL pg_catalog.aclexplode(c.relacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_attribute a CROSS JOIN LATERAL pg_catalog.aclexplode(a.attacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n CROSS JOIN LATERAL pg_catalog.aclexplode(n.nspacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_proc p CROSS JOIN LATERAL pg_catalog.aclexplode(p.proacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_type t CROSS JOIN LATERAL pg_catalog.aclexplode(t.typacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_database d CROSS JOIN LATERAL pg_catalog.aclexplode(d.datacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE d.datname = pg_catalog.current_database() '
'               AND r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_roles r '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'') '
'               AND pg_catalog.has_database_privilege(r.oid, pg_catalog.current_database(), ''CONNECT'')) THEN '
'    RAISE EXCEPTION ''P5 grants-rollback postcondition failed: privileges remain''; '
'  END IF; '
'END';

COMMIT;
