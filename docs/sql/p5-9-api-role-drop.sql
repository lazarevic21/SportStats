-- P5-9 script 6 (docs/recent-form-priority-5-p5-9-runbook.md, D-P5-9-1 (a)):
-- rollback of docs/sql/p5-9-api-role-create.sql: drops sportstats_trial_api.
--
-- STATUS: written in P5-9a, never run. Needs its own user approval with the SHA-256 of
-- this file pinned.
--
-- ORDER: only after p5-9-api-grants-rollback.sql, or after the trial database is dropped.
--
-- WHAT IT DOES (two explicit transactions, each of which COMMITs):
--   Transaction A: guard (postgres database, operator sportstats_test, PostgreSQL 17, the
--     role exists and holds or owns nothing in any database), then NOLOGIN. Committed on
--     its own, so that no new session can start before the drop.
--   Transaction B: the role is NOLOGIN, has no open session and still holds nothing; then
--     DROP ROLE; then a postcondition that the role is gone. DROP ROLE itself also
--     refuses while any dependency remains.
--   Nothing else: no REASSIGN OWNED, no DROP OWNED, no session is terminated. If
--   transaction B stops, the role stays NOLOGIN (a safe state) and the script can be rerun.
--
-- RUN: as sportstats_test on database postgres.
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before the
-- COMMIT of the open transaction and the server rolls that transaction back.
--
-- Style: ASCII, LF, no BOM, search_path = pg_catalog, value-free errors. DO bodies are
-- adjacent single-quoted literals without comments.

\set ON_ERROR_STOP on

-- Transaction A: stop new logins.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SET LOCAL search_path = pg_catalog;
DO
'BEGIN '
'  IF pg_catalog.current_database() <> ''postgres'' THEN '
'    RAISE EXCEPTION ''P5-9 role-drop precondition failed: connect to the postgres maintenance database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5-9 role-drop precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5-9 role-drop precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5-9 role-drop precondition failed: server major version''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname = ''sportstats_trial_api'') THEN '
'    RAISE EXCEPTION ''P5-9 role-drop precondition failed: role missing''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s '
'              JOIN pg_catalog.pg_roles r ON r.oid = s.refobjid '
'               AND s.refclassid = ''pg_catalog.pg_authid''::pg_catalog.regclass '
'             WHERE r.rolname = ''sportstats_trial_api'') THEN '
'    RAISE EXCEPTION ''P5-9 role-drop precondition failed: the role still owns or holds something''; '
'  END IF; '
'END';
ALTER ROLE sportstats_trial_api NOLOGIN;
COMMIT;

-- Transaction B: drop.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SET LOCAL search_path = pg_catalog;
DO
'BEGIN '
'  IF pg_catalog.current_database() <> ''postgres'' OR current_user <> ''sportstats_test'' '
'     OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5-9 role-drop precondition failed: target or operator''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles r '
'                  WHERE r.rolname = ''sportstats_trial_api'' AND NOT r.rolcanlogin) THEN '
'    RAISE EXCEPTION ''P5-9 role-drop precondition failed: role missing or still able to log in''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_stat_activity a WHERE a.usename = ''sportstats_trial_api'') THEN '
'    RAISE EXCEPTION ''P5-9 role-drop precondition failed: the role has an open session''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s '
'              JOIN pg_catalog.pg_roles r ON r.oid = s.refobjid '
'               AND s.refclassid = ''pg_catalog.pg_authid''::pg_catalog.regclass '
'             WHERE r.rolname = ''sportstats_trial_api'') THEN '
'    RAISE EXCEPTION ''P5-9 role-drop precondition failed: the role still owns or holds something''; '
'  END IF; '
'END';
DROP ROLE sportstats_trial_api;
DO
'BEGIN '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname = ''sportstats_trial_api'') THEN '
'    RAISE EXCEPTION ''P5-9 role-drop postcondition failed: the role still exists''; '
'  END IF; '
'END';
COMMIT;
