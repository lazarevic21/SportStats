-- P5-1 script 2 (docs/recent-form-priority-5-controlled-capture-plan.md, D-P5-5 (a)):
-- creates the disposable synthetic commit-probe database sportstats_commit_probe in the
-- existing container sportstats-pg-test (PostgreSQL 17).
--
-- STATUS: written in P5-1, never run. Running it is phase P5-2 and needs its own user
-- approval with the SHA-256 of this file pinned.
--
-- WHAT IT DOES:
--   1. Guard (one DO statement, no change): fails closed with a value-free error unless
--      the session is connected to the maintenance database postgres; current_user =
--      session_user = sportstats_test (superuser); the server is PostgreSQL 17; the
--      database sportstats_test exists (its encoding/locale is the reference); and no
--      database named sportstats_commit_probe exists yet.
--   2. CREATE DATABASE sportstats_commit_probe OWNER sportstats_test (from template1, as
--      the image created sportstats_test). PostgreSQL forbids CREATE DATABASE inside a
--      transaction block, so it runs on its own. It is atomic by itself: it either
--      creates the whole database or nothing.
--   3. One transaction: marks the database with a fixed comment (the drop script
--      refuses any database without it) and revokes every PUBLIC privilege on it
--      (CONNECT, TEMPORARY), then a postcondition: owner sportstats_test, the marker,
--      no PUBLIC entry in its ACL, and the same encoding, collation, ctype and locale
--      provider as sportstats_test.
--   Nothing else: no role, grant, schema or table is created here, and sportstats_test
--   is only read (one pg_database row, a shared catalog).
--
-- HOW IT STOPS SAFELY: the file starts with \set ON_ERROR_STOP on and is run with
--   -v ON_ERROR_STOP=1. A failed guard aborts psql before CREATE DATABASE. If CREATE
--   DATABASE fails, nothing exists and psql stops. If step 3 fails, its transaction
--   rolls back and psql stops: the database then exists without marker or REVOKE, and
--   a rerun is refused by the guard (target exists). Recovery is then a separately
--   approved manual DROP DATABASE by the user, because the drop script requires the
--   marker. Nothing is repaired automatically.
--
-- RUN (the user, in their own terminal; no credentials in the command):
--     docker exec -i sportstats-pg-test psql -X -v ON_ERROR_STOP=1 -U sportstats_test -d postgres < docs/sql/p5-probe-database-create.sql
-- THIS SCRIPT COMMITS (creates a database).
-- ROLLBACK COUNTERPART: docs/sql/p5-probe-database-drop.sql (separate approval).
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
'    RAISE EXCEPTION ''P5 probe-create guard failed: connect to the postgres maintenance database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5 probe-create guard failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5 probe-create guard failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5 probe-create guard failed: server major version''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d WHERE d.datname = ''sportstats_test'') THEN '
'    RAISE EXCEPTION ''P5 probe-create guard failed: reference database missing''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_database d WHERE d.datname = ''sportstats_commit_probe'') THEN '
'    RAISE EXCEPTION ''P5 probe-create guard failed: target database already exists''; '
'  END IF; '
'END';

-- 2. The database (outside any transaction block, as PostgreSQL requires).
CREATE DATABASE sportstats_commit_probe OWNER sportstats_test;

-- 3. Marker, PUBLIC revoke and postcondition, in one transaction.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SET LOCAL search_path = pg_catalog;
COMMENT ON DATABASE sportstats_commit_probe IS 'sportstats-p5-disposable:sportstats_commit_probe';
REVOKE ALL ON DATABASE sportstats_commit_probe FROM PUBLIC;
DO
'BEGIN '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'                  JOIN pg_catalog.pg_roles o ON o.oid = d.datdba '
'                  JOIN pg_catalog.pg_database ref ON ref.datname = ''sportstats_test'' '
'                 WHERE d.datname = ''sportstats_commit_probe'' AND o.rolname = ''sportstats_test'' '
'                   AND d.encoding = ref.encoding AND d.datcollate = ref.datcollate '
'                   AND d.datctype = ref.datctype AND d.datlocprovider = ref.datlocprovider '
'                   AND d.datlocale IS NOT DISTINCT FROM ref.datlocale '
'                   AND d.datallowconn AND NOT d.datistemplate '
'                   AND pg_catalog.shobj_description(d.oid, ''pg_database'') '
'                       = ''sportstats-p5-disposable:sportstats_commit_probe'') THEN '
'    RAISE EXCEPTION ''P5 probe-create postcondition failed: database identity''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'              CROSS JOIN LATERAL pg_catalog.aclexplode(d.datacl) x '
'             WHERE d.datname = ''sportstats_commit_probe'' AND x.grantee = 0) '
'     OR (SELECT d.datacl IS NULL FROM pg_catalog.pg_database d WHERE d.datname = ''sportstats_commit_probe'') THEN '
'    RAISE EXCEPTION ''P5 probe-create postcondition failed: PUBLIC still has database privileges''; '
'  END IF; '
'END';
COMMIT;
