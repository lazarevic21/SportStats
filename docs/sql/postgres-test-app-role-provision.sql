-- R2 (docs/postgres-test-app-role-plan.md): provisioning script for the least-privilege
-- live-test login role sportstats_app on the disposable target database sportstats_test
-- (container sportstats-pg-test, PostgreSQL 17).
--
-- STATUS: written and reviewed offline in R2, never run. Running it is phase R3. R3 needs
-- its own user approval, with the SHA-256 of this file pinned.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless
--      the database is sportstats_test; current_user = session_user = sportstats_test
--      (superuser, per the R1 record); the server is PostgreSQL 17; the role
--      sportstats_app does not exist; platform."__EFMigrationsHistory" has exactly
--      5 rows with head 20261210212551_IndexedTextByteBounds; and all 12 target
--      (legacy) tables exist as ordinary tables owned by sportstats_test.
--   2. Creates sportstats_app: LOGIN, NOSUPERUSER, NOCREATEDB, NOCREATEROLE,
--      NOREPLICATION, NOBYPASSRLS, NOINHERIT, CONNECTION LIMIT 4, PASSWORD NULL.
--   3. Grants CONNECT and TEMPORARY on database sportstats_test, USAGE on schemas
--      platform and football, and SELECT, INSERT, UPDATE on the 12 legacy tables.
--   4. Postcondition: fails closed (the whole transaction rolls back) unless the role
--      has exactly the attributes above, has no role memberships in either direction,
--      and owns nothing in any database.
--   Nothing else. No grant on the 5 canonical Recent Form tables (user decision D2(a)):
--   football.checkpoint_matches, football.coverage_checkpoints,
--   football.ingestion_batches, football.match_versions, football.season_ingestion_state.
--   No grant on platform."__EFMigrationsHistory". No default privileges (ALTER DEFAULT
--   PRIVILEGES is not used): every future table needs its own reviewed grant step.
--   No ownership change, no RLS change, no PUBLIC change, no server/HBA change.
--
-- PASSWORD: this script sets NO password and no file, argument, transcript or report
-- ever contains one. PASSWORD NULL means password authentication for sportstats_app
-- fails until the operator sets it. After R3, in phase R4, the operator sets it
-- themselves in their own terminal, in an interactive psql session as sportstats_test:
--     \password sportstats_app
-- (psql prompts twice without echo and sends only a hashed verifier to the server).
-- The private connection string also stays with the operator (plan, Rules).
--
-- RUN (operator, own terminal; role sportstats_test, database sportstats_test):
--     psql -X -v ON_ERROR_STOP=1 -d sportstats_test -U sportstats_test -f <this file>
-- (host/port options as the operator already uses them; not recorded here).
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before
-- COMMIT and the server rolls the open transaction back: nothing is created.
-- After a successful run, run docs/sql/postgres-test-app-role-contract.sql (read-only).
--
-- ROLLBACK COUNTERPART: docs/sql/postgres-test-app-role-rollback.sql (revokes exactly the
-- grants below and drops the role; separate review and approval before it is run).
--
-- CONNECTION LIMIT 4, derived from the live tests (worktree phase/complete-standings):
--   * No xunit.runner.json exists and no assembly-level CollectionBehavior is set.
--     All 11 live test classes (Trait Category=PostgreSQLLive) carry
--     [Collection("Rollback-only PostgreSQL")], and that collection is declared with
--     DisableParallelization = true
--     (tests/SportStats.IntegrationTests/CompetitionPersistencePostgreSqlTests.cs:5).
--     So xUnit runs the live tests one at a time, never in parallel with each other.
--   * Each test opens one fixture: PostgreSqlTestDatabaseFixture.OpenAsync, one physical
--     connection (Pooling = false, PostgreSqlTestDatabaseFixture.cs:106; no idle pool),
--     disposed by "await using" at the end of the test.
--   * The contention scenarios open exactly one more verified fixture (a contender)
--     while the owner's connection is open:
--       MatchPostgreSqlContentionScenarios.cs:36, TeamPostgreSqlContentionScenarios.cs:34,
--       PostgreSqlLockContentionScenario.cs:23, InitialImportPostgreSqlScenarios.cs:94
--     (the InitialImport contender runs CreationReplay, which opens nothing further).
--     No Task.WhenAll, Parallel or extra threads open connections.
--   * Offline guard tests use Port=1 and never reach the server (e.g.
--     PostgreSqlTestDatabaseGuardTests.cs:49, ApiStartupTests.cs:21).
--   Peak = 2 concurrent sportstats_app sessions. Headroom: +1 for the previous test's
--   backend that may still be exiting (the limit counts backends until they leave the
--   process array), +1 for one manual login check by the operator in R4/R5.
--   Limit = 2 + 1 + 1 = 4. A run that needs more is new evidence for review, not a
--   reason to raise the limit silently.
--
-- REVOKE ALL ON DATABASE sportstats_test FROM sportstats_app is deliberately NOT used.
-- The precondition proves the role does not exist, and it is created in this same
-- transaction, so it holds no privilege that the REVOKE could remove: it would be a
-- no-op. Note (R1 record): the database ACL is NULL (the default), so PUBLIC already
-- gives every role CONNECT and TEMPORARY on sportstats_test. The explicit GRANT below
-- does not change sportstats_app's effective rights today; it documents them and keeps
-- them if PUBLIC is ever revoked. The GRANT turns the NULL ACL into an explicit one
-- (owner + PUBLIC defaults + sportstats_app). Tightening PUBLIC is out of scope.
--
-- Style: ASCII, LF, every object schema-qualified, search_path = pg_catalog. The DO
-- bodies are written as adjacent single-quoted literals (SQL continuation across a
-- newline), so no literal contains a raw newline; they contain no comments.

BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SET LOCAL search_path = pg_catalog;

-- 1. Precondition (no change before it passes).
DO
'DECLARE '
'  history_rows bigint; '
'  history_head text; '
'BEGIN '
'  IF pg_catalog.current_database() <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''R3 precondition failed: target database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''R3 precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''R3 precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''R3 precondition failed: server major version''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname = ''sportstats_app'') THEN '
'    RAISE EXCEPTION ''R3 precondition failed: application role already exists''; '
'  END IF; '
'  IF pg_catalog.to_regclass(''platform."__EFMigrationsHistory"'') IS NULL THEN '
'    RAISE EXCEPTION ''R3 precondition failed: migration history missing''; '
'  END IF; '
'  SELECT pg_catalog.count(*), pg_catalog.max(h."MigrationId")::text '
'    INTO history_rows, history_head '
'    FROM platform."__EFMigrationsHistory" h; '
'  IF history_rows <> 5 OR history_head IS DISTINCT FROM ''20261210212551_IndexedTextByteBounds'' THEN '
'    RAISE EXCEPTION ''R3 precondition failed: migration history head''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) '
'        FROM pg_catalog.pg_class c '
'        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace '
'        JOIN pg_catalog.pg_roles o ON o.oid = c.relowner '
'       WHERE c.relkind = ''r'' '
'         AND o.rolname = ''sportstats_test'' '
'         AND (n.nspname::text, c.relname::text) IN ( '
'           (''platform'', ''sports''), '
'           (''platform'', ''competitions''), '
'           (''platform'', ''seasons''), '
'           (''platform'', ''competition_external_ids''), '
'           (''platform'', ''season_external_ids''), '
'           (''football'', ''teams''), '
'           (''football'', ''season_teams''), '
'           (''football'', ''team_external_ids''), '
'           (''football'', ''matches''), '
'           (''football'', ''match_external_ids''), '
'           (''football'', ''standing_snapshots''), '
'           (''football'', ''standing_rows''))) <> 12 THEN '
'    RAISE EXCEPTION ''R3 precondition failed: target tables''; '
'  END IF; '
'END';

-- 2. The role. No password, ever (PASSWORD NULL); see the header.
CREATE ROLE sportstats_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION
  NOBYPASSRLS NOINHERIT CONNECTION LIMIT 4 PASSWORD NULL;

-- 3. Grants, exactly as in the plan's Design section (minus the no-op REVOKE; see header).
GRANT CONNECT, TEMPORARY ON DATABASE sportstats_test TO sportstats_app;
GRANT USAGE ON SCHEMA platform, football TO sportstats_app;
GRANT SELECT, INSERT, UPDATE ON TABLE
  platform.sports, platform.competitions, platform.seasons,
  platform.competition_external_ids, platform.season_external_ids,
  football.teams, football.season_teams, football.team_external_ids,
  football.matches, football.match_external_ids,
  football.standing_snapshots, football.standing_rows
  TO sportstats_app;

-- 4. Postcondition (a failure here rolls everything back).
-- pg_shdepend deptypes o/a/i/r always reference a role, so refobjid identifies the role.
DO
'BEGIN '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles r '
'                  WHERE r.rolname = ''sportstats_app'' '
'                    AND r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb '
'                    AND NOT r.rolcreaterole AND NOT r.rolreplication AND NOT r.rolbypassrls '
'                    AND NOT r.rolinherit AND r.rolconnlimit = 4 AND r.rolvaliduntil IS NULL '
'                    AND r.rolconfig IS NULL) THEN '
'    RAISE EXCEPTION ''R3 postcondition failed: role attributes''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m '
'               JOIN pg_catalog.pg_roles r ON r.oid IN (m.roleid, m.member) '
'              WHERE r.rolname = ''sportstats_app'') THEN '
'    RAISE EXCEPTION ''R3 postcondition failed: role membership''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s '
'               JOIN pg_catalog.pg_roles r ON r.oid = s.refobjid '
'              WHERE r.rolname = ''sportstats_app'' AND s.deptype IN (''o'', ''i'', ''r'')) THEN '
'    RAISE EXCEPTION ''R3 postcondition failed: role owns or is bound to objects''; '
'  END IF; '
'END';

COMMIT;
