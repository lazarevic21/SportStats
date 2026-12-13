-- P5-1 script 8 (docs/recent-form-priority-5-controlled-capture-plan.md, D-P5-2 (a)):
-- rollback of docs/sql/p5-roles-create.sql: drops sportstats_ingest and
-- sportstats_trial_reader.
--
-- STATUS: written in P5-1, never run. Not part of the normal sequence; running it needs
-- its own user approval with the SHA-256 of this file pinned.
--
-- ORDER: run it only after both P5 databases are dropped (p5-trial-database-drop.sql,
-- p5-probe-database-drop.sql) or after p5-grants-rollback.sql has run in each of them.
--
-- WHAT IT DOES (two explicit transactions, each of which COMMITs):
--   Transaction A (stops new logins):
--   1. Guard: fails closed with a value-free error, before any change, unless the session
--      is connected to postgres as sportstats_test (superuser), PostgreSQL 17, and both
--      roles exist and neither owns anything or holds any privilege in any database
--      (the same dependency checks as step 3, so NOLOGIN is set only when the drop can
--      proceed).
--   2. ALTER ROLE ... NOLOGIN for both, then a postcondition that neither can log in.
--      Committed on its own, so no new session can start between the session check
--      and the drop in transaction B.
--   Transaction B (drops):
--   3. Precondition: both roles exist and are NOLOGIN; neither has a session open (one
--      started before transaction A still counts and stops the script); and,
--      cluster-wide (pg_shdepend and pg_database ACLs), neither role owns anything or
--      holds any privilege in any database.
--   4. DROP ROLE for both. DROP ROLE itself also refuses while any dependency remains.
--   5. Postcondition: neither role exists.
--   Nothing else: no REASSIGN OWNED, no DROP OWNED, no session is terminated, nothing is
--   removed on the roles' behalf. If anything is still attached, the script stops.
--   If transaction B stops, the roles stay NOLOGIN (a safe state). Running this script
--   again repeats A (idempotent) and retries B. Restoring LOGIN is a separate approval.
--
-- RUN (the user, in their own terminal):
--     docker exec -i sportstats-pg-test psql -X -v ON_ERROR_STOP=1 -U sportstats_test -d postgres < docs/sql/p5-roles-drop.sql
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

-- 1. Guard (no change before it passes).
DO
'BEGIN '
'  IF pg_catalog.current_database() <> ''postgres'' THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: connect to the postgres maintenance database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: server major version''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) FROM pg_catalog.pg_roles r '
'       WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) <> 2 THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: roles missing''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s '
'              JOIN pg_catalog.pg_roles r ON r.oid = s.refobjid AND s.refclassid = ''pg_catalog.pg_authid''::pg_catalog.regclass '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: a role still owns objects or holds privileges''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'              CROSS JOIN LATERAL pg_catalog.aclexplode(d.datacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: a role still holds database privileges''; '
'  END IF; '
'END';

-- 2. No new logins.
ALTER ROLE sportstats_ingest NOLOGIN;
ALTER ROLE sportstats_trial_reader NOLOGIN;
DO
'BEGIN '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles r '
'              WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'') AND r.rolcanlogin) THEN '
'    RAISE EXCEPTION ''P5 roles-drop failed: a role can still log in''; '
'  END IF; '
'END';

COMMIT;

-- Transaction B: drop.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SET LOCAL search_path = pg_catalog;

-- 3. Precondition (no change before it passes).
DO
'BEGIN '
'  IF pg_catalog.current_database() <> ''postgres'' OR current_user <> ''sportstats_test'' '
'     OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: target or operator''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) FROM pg_catalog.pg_roles r '
'       WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'') AND NOT r.rolcanlogin) <> 2 THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: roles missing or still able to log in''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_stat_activity a '
'             WHERE a.usename IN (''sportstats_ingest'', ''sportstats_trial_reader'')) THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: a role still has an open session''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s '
'              JOIN pg_catalog.pg_roles r ON r.oid = s.refobjid AND s.refclassid = ''pg_catalog.pg_authid''::pg_catalog.regclass '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: a role still owns objects or holds privileges''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'              CROSS JOIN LATERAL pg_catalog.aclexplode(d.datacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) THEN '
'    RAISE EXCEPTION ''P5 roles-drop precondition failed: a role still holds database privileges''; '
'  END IF; '
'END';

-- 4. Drop.
DROP ROLE sportstats_ingest;
DROP ROLE sportstats_trial_reader;

-- 5. Postcondition (a failure here rolls transaction B back).
DO
'BEGIN '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles r '
'              WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) THEN '
'    RAISE EXCEPTION ''P5 roles-drop postcondition failed: a role still exists''; '
'  END IF; '
'END';

COMMIT;
