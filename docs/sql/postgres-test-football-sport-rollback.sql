-- S1 rollback (docs/postgres-test-app-role-plan.md, "S1: football sport reference row"):
-- removes the reference row inserted by docs/sql/postgres-test-football-sport-seed.sql from
-- the disposable target database sportstats_test (PostgreSQL 17).
--
-- STATUS: written and reviewed offline, never run. Running it needs its own user approval,
-- with the SHA-256 of this file pinned.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless the
--      database is sportstats_test; current_user = session_user = sportstats_test
--      (superuser owner); the server is PostgreSQL 17; platform.sports holds exactly one
--      row and it is the seeded row (Id 015ba232-2a08-448f-a70d-02f3277d1b4e, Code
--      'football', Name 'Football'); and platform.competitions is empty, so no committed
--      row references the sport. (Live tests never commit, so this holds after test runs.)
--   2. Deletes exactly that row, by Id.
--   3. Postcondition: platform.sports is empty.
--   Nothing else.
--
-- RUN (operator role sportstats_test, database sportstats_test):
--     psql -X -v ON_ERROR_STOP=1 -d sportstats_test -U sportstats_test -f <this file>
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before COMMIT
-- and the server rolls the open transaction back: nothing is deleted.
--
-- Style: ASCII, LF, every object schema-qualified, search_path = pg_catalog.

BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SET LOCAL search_path = pg_catalog;

-- 1. Precondition (no change before it passes).
DO
'BEGIN '
'  IF pg_catalog.current_database() <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''S1 rollback precondition failed: target database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''S1 rollback precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''S1 rollback precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''S1 rollback precondition failed: server major version''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) FROM platform.sports) <> 1 '
'     OR NOT EXISTS (SELECT 1 FROM platform.sports s '
'                     WHERE s."Id" = ''015ba232-2a08-448f-a70d-02f3277d1b4e''::uuid '
'                       AND s."Code" = ''football'' AND s."Name" = ''Football'') THEN '
'    RAISE EXCEPTION ''S1 rollback precondition failed: platform.sports is not exactly the seeded row''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM platform.competitions) THEN '
'    RAISE EXCEPTION ''S1 rollback precondition failed: platform.competitions is not empty''; '
'  END IF; '
'END';

-- 2. Delete exactly the seeded row.
DELETE FROM platform.sports WHERE "Id" = '015ba232-2a08-448f-a70d-02f3277d1b4e'::uuid;

-- 3. Postcondition.
DO
'BEGIN '
'  IF EXISTS (SELECT 1 FROM platform.sports) THEN '
'    RAISE EXCEPTION ''S1 rollback postcondition failed: platform.sports is not empty''; '
'  END IF; '
'END';

COMMIT;
