-- P5-9 script 1 (docs/recent-form-priority-5-p5-9-runbook.md, D-P5-9-1 (a)):
-- create sportstats_trial_api, the read role of the local API on sportstats_ingest_trial.
--
-- STATUS: written in P5-9a, never run. Needs its own user approval with the SHA-256 of
-- this file pinned.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless it
--      runs in postgres as sportstats_test (superuser), on PostgreSQL 17, and the role
--      does not exist yet.
--   2. CREATE ROLE: LOGIN, no elevated attribute, NOINHERIT, CONNECTION LIMIT 5 (the
--      API pool is capped at 4), PASSWORD NULL until the user runs \password.
--   3. Postcondition: attributes exact; no membership; no per-role setting.
--   Nothing else: no grant, and no change to any existing role. Roles are cluster-wide:
--   p5-9-sportstats-test-isolation-contract.sql proves it holds nothing on sportstats_test.
--
-- RUN: as sportstats_test on database postgres, as written in the runbook.
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before
-- COMMIT and the server rolls the open transaction back: no role is created.
-- ROLLBACK COUNTERPART: docs/sql/p5-9-api-role-drop.sql (separate approval).
--
-- Style: ASCII, LF, no BOM, search_path = pg_catalog, value-free errors. DO bodies are
-- adjacent single-quoted literals without comments.

\set ON_ERROR_STOP on
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SET LOCAL search_path = pg_catalog;

-- 1. Precondition (no change before it passes).
DO
'BEGIN '
'  IF pg_catalog.current_database() <> ''postgres'' THEN '
'    RAISE EXCEPTION ''P5-9 role-create precondition failed: connect to the postgres maintenance database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5-9 role-create precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5-9 role-create precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5-9 role-create precondition failed: server major version''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname = ''sportstats_trial_api'') THEN '
'    RAISE EXCEPTION ''P5-9 role-create precondition failed: the role already exists''; '
'  END IF; '
'END';

-- 2. The role. PASSWORD NULL: no stored password until the user runs \password.
CREATE ROLE sportstats_trial_api LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION
  NOBYPASSRLS NOINHERIT CONNECTION LIMIT 5 PASSWORD NULL;

-- 3. Postcondition (a failure here rolls everything back).
DO
'BEGIN '
'  IF (SELECT pg_catalog.count(*) FROM pg_catalog.pg_roles r '
'       WHERE r.rolname = ''sportstats_trial_api'' '
'         AND r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole '
'         AND NOT r.rolreplication AND NOT r.rolbypassrls AND NOT r.rolinherit '
'         AND r.rolconnlimit = 5 AND r.rolvaliduntil IS NULL AND r.rolconfig IS NULL) <> 1 THEN '
'    RAISE EXCEPTION ''P5-9 role-create postcondition failed: role attributes''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m '
'              JOIN pg_catalog.pg_roles r ON r.oid IN (m.roleid, m.member, m.grantor) '
'             WHERE r.rolname = ''sportstats_trial_api'') THEN '
'    RAISE EXCEPTION ''P5-9 role-create postcondition failed: role memberships''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_db_role_setting s '
'              JOIN pg_catalog.pg_roles r ON r.oid = s.setrole '
'             WHERE r.rolname = ''sportstats_trial_api'') THEN '
'    RAISE EXCEPTION ''P5-9 role-create postcondition failed: role settings''; '
'  END IF; '
'END';

COMMIT;
