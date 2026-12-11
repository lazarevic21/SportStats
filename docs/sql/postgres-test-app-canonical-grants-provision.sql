-- P4-1 (docs/recent-form-priority-4-runtime-verification-plan.md, decision D-P4-2 (a)):
-- narrow grants on the 5 canonical Recent Form tables to the live-test login role
-- sportstats_app, on the disposable target database sportstats_test
-- (container sportstats-pg-test, PostgreSQL 17).
--
-- STATUS: written in P4-1, never run. Running it is phase P4-2, which needs its own
-- user approval with the SHA-256 of this file pinned.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless
--      the database is sportstats_test; current_user = session_user = sportstats_test
--      (superuser owner); the server is PostgreSQL 17; platform."__EFMigrationsHistory"
--      has exactly 5 rows with head 20261210212551_IndexedTextByteBounds; the role
--      sportstats_app exists with exactly the R3 attributes; the 5 canonical tables
--      exist as ordinary tables owned by sportstats_test; the 6 update columns exist
--      on the tables named below; and sportstats_app holds no table or column
--      privilege on any of the 5 tables (the R3/D2(a) state).
--   2. Grants:
--        SELECT, INSERT on the 5 canonical tables
--        UPDATE ("Generation", "CurrentCheckpointId", "ManifestBaselineId")
--          on football.season_ingestion_state    (state.Advance; the FOR UPDATE row lock)
--        UPDATE ("InvalidatedAtUtc", "InvalidationReason", "SuccessorId")
--          on football.coverage_checkpoints      (set-based invalidation)
--   3. Postcondition: fails closed (the whole transaction rolls back) unless the
--      effective privileges on the 5 tables are exactly those, column by column.
--   Nothing else. No table-level UPDATE anywhere. No DELETE, TRUNCATE, REFERENCES,
--   TRIGGER or MAINTAIN. No privilege of any kind on platform."__EFMigrationsHistory".
--   No change to the role, its attributes, the 12 legacy-table grants, ownership,
--   RLS, PUBLIC, default privileges or server configuration.
--
-- WHY THESE PRIVILEGES (worktree phase/complete-standings; full derivation in the plan):
--   * The only UPDATE/lock paths in src are EfCombinedIngestionSession.cs:47
--     (SELECT ... FOR UPDATE on season_ingestion_state; PostgreSQL requires UPDATE on
--     at least one column for a row lock) and :193 (ExecuteUpdate of the 3 checkpoint
--     columns). state.Advance (src/SportStats.Domain/Football/CanonicalPersistence.cs:
--     69-71) changes exactly Generation, CurrentCheckpointId, ManifestBaselineId.
--   * Generation is the state's concurrency token, so EF's UPDATE filters on it; this
--     needs SELECT, which the table-level SELECT covers.
--   * Immutable evidence (match_versions, ingestion_batches, checkpoint_matches) gets
--     no UPDATE at all; the P4 tests assert 42501 for it.
--   * INSERT on season_ingestion_state is for fixture seeding of the generation-zero
--     scope state inside rolled-back test transactions.
--   * FK checks on INSERT run with the table owner's rights; no REFERENCES is needed.
--   A 42501 in the P4-4 live run is new evidence for review, never a reason to widen
--   these grants without a new review.
--
-- RUN (operator role sportstats_test, database sportstats_test; host/port as usual):
--     docker exec -i sportstats-pg-test psql -X -v ON_ERROR_STOP=1 -U sportstats_test -d sportstats_test < <this file>
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before
-- COMMIT and the server rolls the open transaction back: nothing is granted.
-- Afterwards run docs/sql/postgres-test-app-canonical-grants-contract.sql (read-only).
-- It supersedes docs/sql/postgres-test-app-role-contract.sql, whose checks 8 and 9
-- assert the pre-P4 state and fail by design once this script has run.
--
-- ROLLBACK COUNTERPART: docs/sql/postgres-test-app-canonical-grants-rollback.sql
-- (revokes exactly these grants, returning to the R3 state; separate approval).
--
-- Style: ASCII, LF, every object schema-qualified, search_path = pg_catalog. The DO
-- bodies are adjacent single-quoted literals and contain no comments.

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
'    RAISE EXCEPTION ''P4-2 precondition failed: target database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P4-2 precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P4-2 precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P4-2 precondition failed: server major version''; '
'  END IF; '
'  IF pg_catalog.to_regclass(''platform."__EFMigrationsHistory"'') IS NULL THEN '
'    RAISE EXCEPTION ''P4-2 precondition failed: migration history missing''; '
'  END IF; '
'  SELECT pg_catalog.count(*), pg_catalog.max(h."MigrationId")::text '
'    INTO history_rows, history_head '
'    FROM platform."__EFMigrationsHistory" h; '
'  IF history_rows <> 5 OR history_head IS DISTINCT FROM ''20261210212551_IndexedTextByteBounds'' THEN '
'    RAISE EXCEPTION ''P4-2 precondition failed: migration history head''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles r '
'                  WHERE r.rolname = ''sportstats_app'' '
'                    AND r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb '
'                    AND NOT r.rolcreaterole AND NOT r.rolreplication AND NOT r.rolbypassrls '
'                    AND NOT r.rolinherit AND r.rolconnlimit = 4 AND r.rolvaliduntil IS NULL '
'                    AND r.rolconfig IS NULL) THEN '
'    RAISE EXCEPTION ''P4-2 precondition failed: application role missing or changed''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) '
'        FROM pg_catalog.pg_class c '
'        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace '
'        JOIN pg_catalog.pg_roles o ON o.oid = c.relowner '
'       WHERE c.relkind = ''r'' AND n.nspname = ''football'' '
'         AND o.rolname = ''sportstats_test'' '
'         AND c.relname IN (''season_ingestion_state'', ''ingestion_batches'', ''match_versions'', '
'                           ''coverage_checkpoints'', ''checkpoint_matches'')) <> 5 THEN '
'    RAISE EXCEPTION ''P4-2 precondition failed: canonical tables''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) '
'        FROM pg_catalog.pg_attribute a '
'       WHERE NOT a.attisdropped AND a.attnum > 0 '
'         AND ((a.attrelid = ''football.season_ingestion_state''::pg_catalog.regclass '
'               AND a.attname IN (''Generation'', ''CurrentCheckpointId'', ''ManifestBaselineId'')) '
'           OR (a.attrelid = ''football.coverage_checkpoints''::pg_catalog.regclass '
'               AND a.attname IN (''InvalidatedAtUtc'', ''InvalidationReason'', ''SuccessorId'')))) <> 6 THEN '
'    RAISE EXCEPTION ''P4-2 precondition failed: update columns''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles r '
'              CROSS JOIN (VALUES (''football.season_ingestion_state''), (''football.ingestion_batches''), '
'                                 (''football.match_versions''), (''football.coverage_checkpoints''), '
'                                 (''football.checkpoint_matches'')) t(rel) '
'             WHERE r.rolname = ''sportstats_app'' '
'               AND (pg_catalog.has_table_privilege(r.oid, t.rel, '
'                      ''SELECT, INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN'') '
'                    OR pg_catalog.has_any_column_privilege(r.oid, t.rel, ''SELECT, INSERT, UPDATE, REFERENCES''))) THEN '
'    RAISE EXCEPTION ''P4-2 precondition failed: canonical privileges already present''; '
'  END IF; '
'END';

-- 2. Grants, exactly as in decision D-P4-2 (a).
GRANT SELECT, INSERT ON TABLE
  football.season_ingestion_state, football.ingestion_batches, football.match_versions,
  football.coverage_checkpoints, football.checkpoint_matches
  TO sportstats_app;
GRANT UPDATE ("Generation", "CurrentCheckpointId", "ManifestBaselineId")
  ON TABLE football.season_ingestion_state TO sportstats_app;
GRANT UPDATE ("InvalidatedAtUtc", "InvalidationReason", "SuccessorId")
  ON TABLE football.coverage_checkpoints TO sportstats_app;

-- 3. Postcondition (a failure here rolls everything back).
DO
'BEGIN '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles r '
'              CROSS JOIN (VALUES (''football.season_ingestion_state''), (''football.ingestion_batches''), '
'                                 (''football.match_versions''), (''football.coverage_checkpoints''), '
'                                 (''football.checkpoint_matches'')) t(rel) '
'             WHERE r.rolname = ''sportstats_app'' '
'               AND (NOT pg_catalog.has_table_privilege(r.oid, t.rel, ''SELECT'') '
'                    OR NOT pg_catalog.has_table_privilege(r.oid, t.rel, ''INSERT'') '
'                    OR pg_catalog.has_table_privilege(r.oid, t.rel, '
'                         ''UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN'') '
'                    OR pg_catalog.has_any_column_privilege(r.oid, t.rel, ''REFERENCES''))) THEN '
'    RAISE EXCEPTION ''P4-2 postcondition failed: table privileges''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles r '
'               CROSS JOIN pg_catalog.pg_attribute a '
'              WHERE r.rolname = ''sportstats_app'' AND NOT a.attisdropped AND a.attnum > 0 '
'                AND a.attrelid IN (''football.season_ingestion_state''::pg_catalog.regclass, '
'                                   ''football.ingestion_batches''::pg_catalog.regclass, '
'                                   ''football.match_versions''::pg_catalog.regclass, '
'                                   ''football.coverage_checkpoints''::pg_catalog.regclass, '
'                                   ''football.checkpoint_matches''::pg_catalog.regclass) '
'                AND pg_catalog.has_column_privilege(r.oid, a.attrelid, a.attnum, ''UPDATE'') '
'                    IS DISTINCT FROM ( '
'                      (a.attrelid = ''football.season_ingestion_state''::pg_catalog.regclass '
'                        AND a.attname IN (''Generation'', ''CurrentCheckpointId'', ''ManifestBaselineId'')) '
'                      OR (a.attrelid = ''football.coverage_checkpoints''::pg_catalog.regclass '
'                        AND a.attname IN (''InvalidatedAtUtc'', ''InvalidationReason'', ''SuccessorId'')))) THEN '
'    RAISE EXCEPTION ''P4-2 postcondition failed: column update privileges''; '
'  END IF; '
'END';

COMMIT;
