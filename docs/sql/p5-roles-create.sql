-- P5-1 script 7 (docs/recent-form-priority-5-controlled-capture-plan.md, D-P5-2 (a)):
-- creates the two cluster-wide login roles for Priority 5:
--   sportstats_ingest        the ingestion role (bootstrap, state row, combined writer)
--   sportstats_trial_reader  the SELECT-only verification role (P5-7, CommitUnknown lookup)
--
-- STATUS: written in P5-1, never run. Running it is part of P5-2 and needs its own user
-- approval with the SHA-256 of this file pinned.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless the
--      session is connected to the maintenance database postgres; current_user =
--      session_user = sportstats_test (superuser); PostgreSQL 17; and neither role
--      exists.
--   2. CREATE ROLE for both, with PASSWORD NULL: no password is stored, so password-based
--      authentication fails until the user sets one with \password in their own terminal.
--      This holds only where the server's client-authentication rules require a password
--      for these roles; under a password-less rule (for example trust on the local socket)
--      a role could log in anyway. Those rules are outside what this plan may read (R11);
--      the user confirms the method before setting passwords. No password, hash or
--      connection string appears anywhere in this file.
--        sportstats_ingest:       LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION
--                                 NOBYPASSRLS NOINHERIT CONNECTION LIMIT 3
--        sportstats_trial_reader: the same attributes, CONNECTION LIMIT 2
--      CONNECTION LIMIT 3 for the ingestion role: the P5-3 commit probe needs two writer
--      sessions at once (publisher and stale contender) plus one fresh read-only session
--      for the reconnect/lookup checks. The reader needs at most two (P5-7 check session
--      and a reconnect).
--   3. Postcondition: both roles have exactly these attributes, no VALID UNTIL, no
--      per-role or per-database settings, and no membership in any direction.
--   Nothing else: no grant of any kind (database, schema or table grants are made per
--   database by p5-grants-provision.sql), no ownership, no default privileges.
--
-- KNOWN, ACCEPTED (plan conflict K6): roles are cluster-wide. Databases that keep the
-- default ACL (sportstats_test, postgres) give every role CONNECT and TEMPORARY through
-- PUBLIC. The new roles hold no privilege on any schema or table there;
-- docs/sql/p5-sportstats-test-isolation-contract.sql proves it for sportstats_test.
--
-- RUN (the user, in their own terminal):
--     docker exec -i sportstats-pg-test psql -X -v ON_ERROR_STOP=1 -U sportstats_test -d postgres < docs/sql/p5-roles-create.sql
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before
-- COMMIT and the server rolls the open transaction back: no role is created.
-- Then, before any login: the user runs \password sportstats_ingest and
-- \password sportstats_trial_reader in their own psql session (plan, P5-2 order).
-- ROLLBACK COUNTERPART: docs/sql/p5-roles-drop.sql (separate approval).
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
'    RAISE EXCEPTION ''P5 roles-create precondition failed: connect to the postgres maintenance database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5 roles-create precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5 roles-create precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5 roles-create precondition failed: server major version''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles r '
'              WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) THEN '
'    RAISE EXCEPTION ''P5 roles-create precondition failed: a role already exists''; '
'  END IF; '
'END';

-- 2. The roles. PASSWORD NULL: no stored password until the user runs \password.
CREATE ROLE sportstats_ingest LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION
  NOBYPASSRLS NOINHERIT CONNECTION LIMIT 3 PASSWORD NULL;
CREATE ROLE sportstats_trial_reader LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION
  NOBYPASSRLS NOINHERIT CONNECTION LIMIT 2 PASSWORD NULL;

-- 3. Postcondition (a failure here rolls everything back).
DO
'BEGIN '
'  IF (SELECT pg_catalog.count(*) FROM pg_catalog.pg_roles r '
'       WHERE r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole '
'         AND NOT r.rolreplication AND NOT r.rolbypassrls AND NOT r.rolinherit '
'         AND r.rolvaliduntil IS NULL AND r.rolconfig IS NULL '
'         AND ((r.rolname = ''sportstats_ingest'' AND r.rolconnlimit = 3) '
'           OR (r.rolname = ''sportstats_trial_reader'' AND r.rolconnlimit = 2))) <> 2 THEN '
'    RAISE EXCEPTION ''P5 roles-create postcondition failed: role attributes''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m '
'              JOIN pg_catalog.pg_roles r ON r.oid IN (m.roleid, m.member, m.grantor) '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) THEN '
'    RAISE EXCEPTION ''P5 roles-create postcondition failed: role memberships''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_db_role_setting s '
'              JOIN pg_catalog.pg_roles r ON r.oid = s.setrole '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) THEN '
'    RAISE EXCEPTION ''P5 roles-create postcondition failed: role settings''; '
'  END IF; '
'END';

COMMIT;
