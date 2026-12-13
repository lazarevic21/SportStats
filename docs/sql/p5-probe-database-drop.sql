-- P5-1 script 13 (docs/recent-form-priority-5-controlled-capture-plan.md, D-P5-1 (a),
-- D-P5-7 (a)): drops the disposable database sportstats_commit_probe.
--
-- STATUS: written in P5-1, never run. Running it needs its own user approval with the
-- SHA-256 of this file pinned, and only after P5-8 is recorded (retention: keep
-- everything until the user approves a drop).
--
-- WHAT IT DOES:
--   1. Guard (one DO statement, no change): fails closed with a value-free error unless
--      the session is connected to the maintenance database postgres; current_user =
--      session_user = sportstats_test (superuser); PostgreSQL 17; the database
--      sportstats_commit_probe exists, is owned by sportstats_test, and carries exactly
--      the marker comment that p5-probe-database-create.sql set; and no session is
--      connected to it (client sessions only: DROP DATABASE itself stops autovacuum
--      workers, and a background worker it cannot stop makes the DROP fail safely).
--   2. DROP DATABASE sportstats_commit_probe, by its fixed name (never a variable, never
--      sportstats_test). Without FORCE: if any session connects between the guard and
--      the drop, PostgreSQL refuses the drop and nothing is removed.
--   3. Postcondition: the database no longer exists.
--
-- HOW IT STOPS SAFELY: PostgreSQL forbids DROP DATABASE inside a transaction block, so
--   the guard runs as its own statement first. The file starts with \set ON_ERROR_STOP
--   on and is run with -v ON_ERROR_STOP=1, so a failed guard aborts psql before the
--   drop. DROP DATABASE is atomic by itself. The marker check means a database of the
--   same name that this plan did not create is never dropped.
--
-- RUN (the user, in their own terminal):
--     docker exec -i sportstats-pg-test psql -X -v ON_ERROR_STOP=1 -U sportstats_test -d postgres < docs/sql/p5-probe-database-drop.sql
-- THIS SCRIPT COMMITS (removes the database and everything in it; irreversible).
--
-- Style: ASCII, LF, no BOM, search_path = pg_catalog, value-free errors. DO bodies are
-- adjacent single-quoted literals without comments.

\set ON_ERROR_STOP on
SET search_path = pg_catalog;
SET lock_timeout = '5s';
SET statement_timeout = '60s';

-- 1. Guard (no change before it passes).
DO
'BEGIN '
'  IF pg_catalog.current_database() <> ''postgres'' THEN '
'    RAISE EXCEPTION ''P5 probe-drop guard failed: connect to the postgres maintenance database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5 probe-drop guard failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5 probe-drop guard failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5 probe-drop guard failed: server major version''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'                  JOIN pg_catalog.pg_roles o ON o.oid = d.datdba '
'                 WHERE d.datname = ''sportstats_commit_probe'' AND o.rolname = ''sportstats_test'' '
'                   AND NOT d.datistemplate '
'                   AND pg_catalog.shobj_description(d.oid, ''pg_database'') '
'                       = ''sportstats-p5-disposable:sportstats_commit_probe'') THEN '
'    RAISE EXCEPTION ''P5 probe-drop guard failed: target missing, foreign owner or no P5 marker''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_stat_activity a WHERE a.datname = ''sportstats_commit_probe'' AND a.backend_type = ''client backend'') THEN '
'    RAISE EXCEPTION ''P5 probe-drop guard failed: sessions are connected to the target''; '
'  END IF; '
'END';

-- 2. Drop by fixed name (outside any transaction block, as PostgreSQL requires).
DROP DATABASE sportstats_commit_probe;

-- 3. Postcondition.
DO
'BEGIN '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_database d WHERE d.datname = ''sportstats_commit_probe'') THEN '
'    RAISE EXCEPTION ''P5 probe-drop postcondition failed: database still exists''; '
'  END IF; '
'END';
