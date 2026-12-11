-- S1 (docs/postgres-test-app-role-plan.md, "S1: football sport reference row"): seeds the one
-- reference row that the live PostgreSQL tests require on the disposable target database
-- sportstats_test (container sportstats-pg-test, PostgreSQL 17):
--     platform.sports ("Id", "Code", "Name")
--       = ('015ba232-2a08-448f-a70d-02f3277d1b4e', 'football', 'Football')
--
-- WHY: every write-path live test resolves the sport with Code = 'football' and, by design,
-- refuses to insert it (for example CompetitionPostgreSqlScenarios.cs:63-64,
-- MatchPostgreSqlScenarios.cs:40, InitialImportPostgreSqlScenarios.cs:27). No migration seeds
-- it (no HasData/InsertData), and the target's application tables are empty (4D record).
--
-- STATUS: written and reviewed offline, never run. Running it needs its own user approval,
-- with the SHA-256 of this file pinned.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless the
--      database is sportstats_test; current_user = session_user = sportstats_test
--      (superuser owner); the server is PostgreSQL 17; platform."__EFMigrationsHistory" has
--      exactly 5 rows with head 20261210212551_IndexedTextByteBounds; platform.sports is
--      empty; and platform.competitions is empty (so the tests' football/PL scope is free).
--   2. Inserts exactly one row into platform.sports.
--   3. Postcondition: platform.sports holds exactly that one row, byte for byte.
--   Nothing else: no other table, no schema, role, grant, ownership or setting change.
--
-- The Id is fixed (generated once for this script) so the rollback can target exactly this
-- row. Code 'football' is 8 bytes (CK_sports_Code_bytes allows 1..32) and is unique
-- (IX_sports_Code). Name 'Football' matches the API contract examples.
--
-- RUN (operator role sportstats_test, database sportstats_test), the same way as R3:
--     psql -X -v ON_ERROR_STOP=1 -d sportstats_test -U sportstats_test -f <this file>
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before COMMIT
-- and the server rolls the open transaction back: nothing is inserted.
--
-- ROLLBACK COUNTERPART: docs/sql/postgres-test-football-sport-rollback.sql (separate
-- approval).
--
-- Style: ASCII, LF, every object schema-qualified, search_path = pg_catalog. The DO bodies
-- are written as adjacent single-quoted literals, as in the R3 scripts.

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
'    RAISE EXCEPTION ''S1 precondition failed: target database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''S1 precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''S1 precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''S1 precondition failed: server major version''; '
'  END IF; '
'  IF pg_catalog.to_regclass(''platform."__EFMigrationsHistory"'') IS NULL '
'     OR pg_catalog.to_regclass(''platform.sports'') IS NULL '
'     OR pg_catalog.to_regclass(''platform.competitions'') IS NULL THEN '
'    RAISE EXCEPTION ''S1 precondition failed: required tables missing''; '
'  END IF; '
'  SELECT pg_catalog.count(*), pg_catalog.max(h."MigrationId")::text '
'    INTO history_rows, history_head '
'    FROM platform."__EFMigrationsHistory" h; '
'  IF history_rows <> 5 OR history_head IS DISTINCT FROM ''20261210212551_IndexedTextByteBounds'' THEN '
'    RAISE EXCEPTION ''S1 precondition failed: migration history head''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM platform.sports) THEN '
'    RAISE EXCEPTION ''S1 precondition failed: platform.sports is not empty''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM platform.competitions) THEN '
'    RAISE EXCEPTION ''S1 precondition failed: platform.competitions is not empty''; '
'  END IF; '
'END';

-- 2. The reference row.
INSERT INTO platform.sports ("Id", "Code", "Name")
VALUES ('015ba232-2a08-448f-a70d-02f3277d1b4e'::uuid, 'football', 'Football');

-- 3. Postcondition (a failure here rolls everything back).
DO
'BEGIN '
'  IF (SELECT pg_catalog.count(*) FROM platform.sports) <> 1 '
'     OR NOT EXISTS (SELECT 1 FROM platform.sports s '
'                     WHERE s."Id" = ''015ba232-2a08-448f-a70d-02f3277d1b4e''::uuid '
'                       AND s."Code" = ''football'' AND s."Name" = ''Football'') THEN '
'    RAISE EXCEPTION ''S1 postcondition failed: platform.sports content''; '
'  END IF; '
'END';

COMMIT;
