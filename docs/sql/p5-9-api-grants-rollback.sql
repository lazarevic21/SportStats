-- P5-9 script 5 (docs/recent-form-priority-5-p5-9-runbook.md, D-P5-9-1 (a)):
-- rollback of docs/sql/p5-9-api-grants-provision.sql on sportstats_ingest_trial.
--
-- STATUS: written in P5-9a, never run. Needs its own user approval with the SHA-256 of
-- this file pinned. Run it before p5-9-api-role-drop.sql while the trial database still
-- exists; dropping the database removes these grants as well.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless the
--      database is sportstats_ingest_trial with its P5 marker; operator sportstats_test
--      (superuser); PostgreSQL 17; the role exists and has no open session.
--   2. Revokes exactly what the provision script granted.
--   3. Postcondition: the role has no shared dependency left anywhere and cannot CONNECT.
--   Nothing else: no other role, owner, PUBLIC or schema change.
--
-- RUN: as sportstats_test on sportstats_ingest_trial.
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
'  IF pg_catalog.current_database() <> ''sportstats_ingest_trial'' THEN '
'    RAISE EXCEPTION ''P5-9 grants-rollback precondition failed: target database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5-9 grants-rollback precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5-9 grants-rollback precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5-9 grants-rollback precondition failed: server major version''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'                  WHERE d.datname = pg_catalog.current_database() '
'                    AND pg_catalog.shobj_description(d.oid, ''pg_database'') '
'                        = ''sportstats-p5-disposable:sportstats_ingest_trial'') THEN '
'    RAISE EXCEPTION ''P5-9 grants-rollback precondition failed: database marker''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname = ''sportstats_trial_api'') THEN '
'    RAISE EXCEPTION ''P5-9 grants-rollback precondition failed: role missing''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_stat_activity a WHERE a.usename = ''sportstats_trial_api'') THEN '
'    RAISE EXCEPTION ''P5-9 grants-rollback precondition failed: the role has an open session''; '
'  END IF; '
'END';

-- 2. Revoke exactly what was granted.
REVOKE ALL PRIVILEGES ON TABLE
  platform.sports, platform.competitions, platform.seasons,
  football.teams, football.matches, football.standing_snapshots, football.standing_rows
  FROM sportstats_trial_api;
REVOKE USAGE ON SCHEMA platform, football FROM sportstats_trial_api;
REVOKE CONNECT ON DATABASE sportstats_ingest_trial FROM sportstats_trial_api;

-- 3. Postcondition (a failure here rolls everything back).
DO
'BEGIN '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s '
'              JOIN pg_catalog.pg_roles r ON r.oid = s.refobjid '
'               AND s.refclassid = ''pg_catalog.pg_authid''::pg_catalog.regclass '
'             WHERE r.rolname = ''sportstats_trial_api'') '
'     OR pg_catalog.has_database_privilege(''sportstats_trial_api'', ''sportstats_ingest_trial'', ''CONNECT'') THEN '
'    RAISE EXCEPTION ''P5-9 grants-rollback postcondition failed: privileges remain''; '
'  END IF; '
'END';

COMMIT;
