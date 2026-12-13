-- P5-1 script 6 (docs/recent-form-priority-5-controlled-capture-plan.md, "P5-1 scope"):
-- seeds the one football sport reference row on a P5 disposable database
-- (sportstats_ingest_trial or sportstats_commit_probe), after its migration.
--
-- DERIVATION: a copy of docs/sql/postgres-test-football-sport-seed.sql (S1). Only the
-- target and operator checks changed: the database must be one of the two P5 names and
-- carry its P5 marker comment, never sportstats_test. The row is the same:
--     platform.sports ("Id", "Code", "Name")
--       = ('015ba232-2a08-448f-a70d-02f3277d1b4e', 'football', 'Football')
--
-- WHY: InitialImport requires exactly one existing sport with Code = 'football'
-- (src/SportStats.Infrastructure/Persistence/InitialImport/EfInitialImportStore.cs:24-25),
-- and no migration seeds it. The ingestion role has SELECT only on platform.sports, so
-- the owner seeds it here.
--
-- STATUS: written in P5-1, never run. Running it is part of P5-2 and needs its own user
-- approval per database, with the SHA-256 of this file pinned.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless the
--      database is sportstats_ingest_trial or sportstats_commit_probe with its P5 marker;
--      current_user = session_user = sportstats_test (superuser owner); PostgreSQL 17;
--      platform."__EFMigrationsHistory" has exactly 5 rows with head
--      20261210212551_IndexedTextByteBounds; platform.sports and platform.competitions
--      are empty.
--   2. Inserts exactly one row into platform.sports.
--   3. Postcondition: platform.sports holds exactly that one row.
--   Nothing else.
--
-- RUN (the user, in their own terminal; <db> is one of the two allowlisted names):
--     docker exec -i sportstats-pg-test psql -X -v ON_ERROR_STOP=1 -U sportstats_test -d <db> < docs/sql/p5-football-sport-seed.sql
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before
-- COMMIT and the server rolls the open transaction back: nothing is inserted.
-- ROLLBACK COUNTERPART: none by design; dropping the disposable database removes it
-- (p5-trial-database-drop.sql / p5-probe-database-drop.sql, separate approvals).
--
-- Style: ASCII, LF, no BOM, every object schema-qualified, search_path = pg_catalog.
-- DO bodies are adjacent single-quoted literals without comments.

\set ON_ERROR_STOP on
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
'  IF pg_catalog.current_database() NOT IN (''sportstats_ingest_trial'', ''sportstats_commit_probe'') THEN '
'    RAISE EXCEPTION ''P5 seed precondition failed: target database is not allowlisted''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5 seed precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5 seed precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5 seed precondition failed: server major version''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'                  WHERE d.datname = pg_catalog.current_database() '
'                    AND pg_catalog.shobj_description(d.oid, ''pg_database'') '
'                        = ''sportstats-p5-disposable:'' || pg_catalog.current_database()) THEN '
'    RAISE EXCEPTION ''P5 seed precondition failed: database marker''; '
'  END IF; '
'  IF pg_catalog.to_regclass(''platform."__EFMigrationsHistory"'') IS NULL '
'     OR pg_catalog.to_regclass(''platform.sports'') IS NULL '
'     OR pg_catalog.to_regclass(''platform.competitions'') IS NULL THEN '
'    RAISE EXCEPTION ''P5 seed precondition failed: required tables missing''; '
'  END IF; '
'  SELECT pg_catalog.count(*), pg_catalog.max(h."MigrationId")::text '
'    INTO history_rows, history_head '
'    FROM platform."__EFMigrationsHistory" h; '
'  IF history_rows <> 5 OR history_head IS DISTINCT FROM ''20261210212551_IndexedTextByteBounds'' THEN '
'    RAISE EXCEPTION ''P5 seed precondition failed: migration history head''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM platform.sports) THEN '
'    RAISE EXCEPTION ''P5 seed precondition failed: platform.sports is not empty''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM platform.competitions) THEN '
'    RAISE EXCEPTION ''P5 seed precondition failed: platform.competitions is not empty''; '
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
'    RAISE EXCEPTION ''P5 seed postcondition failed: platform.sports content''; '
'  END IF; '
'END';

COMMIT;
