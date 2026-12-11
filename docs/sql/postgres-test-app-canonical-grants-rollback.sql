-- P4-1 (docs/recent-form-priority-4-runtime-verification-plan.md): rollback for
-- docs/sql/postgres-test-app-canonical-grants-provision.sql on the disposable target
-- database sportstats_test (PostgreSQL 17).
--
-- STATUS: written in P4-1, never run. Running it needs its own user approval with the
-- SHA-256 of this file pinned. It is not part of the normal P4 sequence; it exists so
-- the grants can be withdrawn exactly.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed, before any change, unless the database is
--      sportstats_test, run as sportstats_test (superuser owner), PostgreSQL 17, and the
--      role sportstats_app exists.
--   2. Revokes exactly the P4 grants: SELECT, INSERT on the 5 canonical tables, and
--      the column UPDATE on the 6 named columns. Revoking a privilege that is not held
--      is a no-op in PostgreSQL, so a partial earlier state is also cleaned up.
--   3. Postcondition: fails closed (everything rolls back) unless sportstats_app holds
--      no table or column privilege of any kind on the 5 canonical tables again
--      (the R3/D2(a) state).
--   Nothing else: the role, its attributes, its 12 legacy-table grants, schema and
--   database grants stay. The role is NOT dropped (that is
--   docs/sql/postgres-test-app-role-rollback.sql, a separate step).
--
-- RUN (operator role sportstats_test, database sportstats_test):
--     docker exec -i sportstats-pg-test psql -X -v ON_ERROR_STOP=1 -U sportstats_test -d sportstats_test < <this file>
-- THIS SCRIPT COMMITS. Afterwards docs/sql/postgres-test-app-role-contract.sql (the R3
-- contract, read-only) must pass again with all 12 checks. Live tests that need the
-- canonical grants then fail closed with 42501, by design.
-- A session of sportstats_app that is open at the time keeps working only until its
-- next statement on these tables; the revoke takes effect immediately for new checks.
--
-- Style: ASCII, LF, every object schema-qualified, search_path = pg_catalog. The DO
-- bodies are adjacent single-quoted literals and contain no comments.

BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SET LOCAL search_path = pg_catalog;

-- 1. Precondition (no change before it passes).
DO
'BEGIN '
'  IF pg_catalog.current_database() <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P4 rollback precondition failed: target database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P4 rollback precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P4 rollback precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P4 rollback precondition failed: server major version''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname = ''sportstats_app'') THEN '
'    RAISE EXCEPTION ''P4 rollback precondition failed: application role missing''; '
'  END IF; '
'END';

-- 2. Revoke exactly the P4 grants.
REVOKE UPDATE ("Generation", "CurrentCheckpointId", "ManifestBaselineId")
  ON TABLE football.season_ingestion_state FROM sportstats_app;
REVOKE UPDATE ("InvalidatedAtUtc", "InvalidationReason", "SuccessorId")
  ON TABLE football.coverage_checkpoints FROM sportstats_app;
REVOKE SELECT, INSERT ON TABLE
  football.season_ingestion_state, football.ingestion_batches, football.match_versions,
  football.coverage_checkpoints, football.checkpoint_matches
  FROM sportstats_app;

-- 3. Postcondition (a failure here rolls everything back).
DO
'BEGIN '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles r '
'              CROSS JOIN (VALUES (''football.season_ingestion_state''), (''football.ingestion_batches''), '
'                                 (''football.match_versions''), (''football.coverage_checkpoints''), '
'                                 (''football.checkpoint_matches'')) t(rel) '
'             WHERE r.rolname = ''sportstats_app'' '
'               AND (pg_catalog.has_table_privilege(r.oid, t.rel, '
'                      ''SELECT, INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN'') '
'                    OR pg_catalog.has_any_column_privilege(r.oid, t.rel, ''SELECT, INSERT, UPDATE, REFERENCES''))) THEN '
'    RAISE EXCEPTION ''P4 rollback postcondition failed: canonical privileges remain''; '
'  END IF; '
'END';

COMMIT;
