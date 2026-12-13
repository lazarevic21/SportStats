-- P5-1 script 3 (docs/recent-form-priority-5-controlled-capture-plan.md, "P5-1 scope"):
-- fail-closed precondition that runs immediately before the generated migration script
-- .local/sql-review/p5/baseline-to-20261210212551.nobom.sql, in the same psql call.
--
-- STATUS: written in P5-1, never run. Running it is part of phase P5-2 (migrate), which
-- needs its own user approval per database, with the SHA-256 of this file and of the
-- migration script pinned.
--
-- WHAT IT DOES (one DO statement; it reads catalogs only and changes nothing):
--   Fails closed with a value-free error unless:
--   * the current database is sportstats_ingest_trial or sportstats_commit_probe (never
--     sportstats_test or any other name);
--   * the database carries the P5 marker comment for its own name (so it was created by
--     p5-trial-database-create.sql or p5-probe-database-create.sql) and is owned by
--     sportstats_test;
--   * current_user = session_user = sportstats_test (superuser owner); PostgreSQL 17;
--   * the database is empty of application objects: no platform or football schema, no
--     platform."__EFMigrationsHistory", and no relation in schema public.
--   The migration script is non-idempotent (it applies 0 -> 20261210212551 once), so a
--   second run on the same database is refused here.
--
-- RUN (the user, in their own terminal; <db> is one of the two allowlisted names):
--     cat docs/sql/p5-migrate-precondition.sql .local/sql-review/p5/baseline-to-20261210212551.nobom.sql | docker exec -i sportstats-pg-test psql -X -q -v ON_ERROR_STOP=1 -U sportstats_test -d <db>
--   No -1: the migration script manages its own transactions. If this precondition
--   fails, psql stops before the first migration statement.
-- THIS SCRIPT DOES NOT COMMIT anything (the migration script that follows does).
--
-- Style: ASCII, LF, no BOM, value-free errors. The DO body is adjacent single-quoted
-- literals without comments.

-- No SET statements on purpose: the migration script runs next in this same session and
-- must see the server's default settings, exactly as in the certified F3 application.
-- Every name in the DO body is schema-qualified instead.

\set ON_ERROR_STOP on

DO
'BEGIN '
'  IF pg_catalog.current_database() NOT IN (''sportstats_ingest_trial'', ''sportstats_commit_probe'') THEN '
'    RAISE EXCEPTION ''P5 migrate precondition failed: target database is not allowlisted''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5 migrate precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5 migrate precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5 migrate precondition failed: server major version''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'                  JOIN pg_catalog.pg_roles o ON o.oid = d.datdba '
'                 WHERE d.datname = pg_catalog.current_database() AND o.rolname = ''sportstats_test'' '
'                   AND pg_catalog.shobj_description(d.oid, ''pg_database'') '
'                       = ''sportstats-p5-disposable:'' || pg_catalog.current_database()) THEN '
'    RAISE EXCEPTION ''P5 migrate precondition failed: database marker or owner''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n WHERE n.nspname IN (''platform'', ''football'')) '
'     OR pg_catalog.to_regclass(''platform."__EFMigrationsHistory"'') IS NOT NULL THEN '
'    RAISE EXCEPTION ''P5 migrate precondition failed: database is not empty''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_class c '
'              JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace '
'             WHERE n.nspname = ''public'') THEN '
'    RAISE EXCEPTION ''P5 migrate precondition failed: schema public is not empty''; '
'  END IF; '
'END';
