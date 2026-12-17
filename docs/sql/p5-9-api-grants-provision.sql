-- P5-9 script 2 (docs/recent-form-priority-5-p5-9-runbook.md, D-P5-9-1 (a)):
-- grants for sportstats_trial_api on sportstats_ingest_trial, the only database it uses.
--
-- STATUS: written in P5-9a, never run. Needs its own user approval with the SHA-256 of
-- this file pinned.
--
-- WHAT IT GRANTS (10 entries): CONNECT on sportstats_ingest_trial; USAGE on schemas
-- platform and football; SELECT on exactly the 7 relations the five read endpoints query:
--   platform.sports, platform.competitions, platform.seasons,
--   football.teams, football.matches, football.standing_snapshots, football.standing_rows.
-- Nothing else: no write, no other table, no migration history, no TEMPORARY or CREATE,
-- nothing on sportstats_commit_probe or sportstats_test, no change to any other role.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless the
--      database is sportstats_ingest_trial with its P5 marker, owned by sportstats_test,
--      without a PUBLIC entry; operator sportstats_test (superuser); PostgreSQL 17; the
--      migration head as expected; the 7 tables exist, owned by sportstats_test; the role
--      has the p5-9-api-role-create.sql attributes and holds or owns nothing anywhere yet.
--   2. The grants above.
--   3. Postcondition: the effective privileges equal the list exactly, both directions.
--
-- RUN: as sportstats_test on sportstats_ingest_trial, as written in the runbook.
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before
-- COMMIT and the server rolls the open transaction back: nothing is granted.
-- Afterwards run docs/sql/p5-9-api-grants-contract.sql (read-only) in the same database.
-- ROLLBACK COUNTERPART: docs/sql/p5-9-api-grants-rollback.sql (separate approval).
--
-- Style: ASCII, LF, no BOM, every object schema-qualified, search_path = pg_catalog,
-- value-free errors. DO bodies are adjacent single-quoted literals without comments.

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
'  IF pg_catalog.current_database() <> ''sportstats_ingest_trial'' THEN '
'    RAISE EXCEPTION ''P5-9 grants precondition failed: target database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5-9 grants precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5-9 grants precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5-9 grants precondition failed: server major version''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'                  JOIN pg_catalog.pg_roles o ON o.oid = d.datdba '
'                 WHERE d.datname = pg_catalog.current_database() AND o.rolname = ''sportstats_test'' '
'                   AND d.datacl IS NOT NULL '
'                   AND pg_catalog.shobj_description(d.oid, ''pg_database'') '
'                       = ''sportstats-p5-disposable:sportstats_ingest_trial'') '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'                 CROSS JOIN LATERAL pg_catalog.aclexplode(d.datacl) x '
'                WHERE d.datname = pg_catalog.current_database() AND x.grantee = 0) THEN '
'    RAISE EXCEPTION ''P5-9 grants precondition failed: database marker, owner or PUBLIC ACL''; '
'  END IF; '
'  IF pg_catalog.to_regclass(''platform."__EFMigrationsHistory"'') IS NULL THEN '
'    RAISE EXCEPTION ''P5-9 grants precondition failed: migration history missing''; '
'  END IF; '
'  SELECT pg_catalog.count(*), pg_catalog.max(h."MigrationId")::text '
'    INTO history_rows, history_head '
'    FROM platform."__EFMigrationsHistory" h; '
'  IF history_rows <> 5 OR history_head IS DISTINCT FROM ''20261210212551_IndexedTextByteBounds'' THEN '
'    RAISE EXCEPTION ''P5-9 grants precondition failed: migration history head''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) '
'        FROM pg_catalog.pg_class c '
'        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace '
'        JOIN pg_catalog.pg_roles o ON o.oid = c.relowner '
'       WHERE c.relkind = ''r'' AND o.rolname = ''sportstats_test'' '
'         AND ((n.nspname = ''platform'' AND c.relname IN (''sports'', ''competitions'', ''seasons'')) '
'           OR (n.nspname = ''football'' AND c.relname IN (''teams'', ''matches'', '
'                 ''standing_snapshots'', ''standing_rows'')))) <> 7 THEN '
'    RAISE EXCEPTION ''P5-9 grants precondition failed: tables''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) FROM pg_catalog.pg_roles r '
'       WHERE r.rolname = ''sportstats_trial_api'' '
'         AND r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole '
'         AND NOT r.rolreplication AND NOT r.rolbypassrls AND NOT r.rolinherit '
'         AND r.rolconnlimit = 5 AND r.rolvaliduntil IS NULL AND r.rolconfig IS NULL) <> 1 THEN '
'    RAISE EXCEPTION ''P5-9 grants precondition failed: role missing or changed''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s '
'              JOIN pg_catalog.pg_roles r ON r.oid = s.refobjid '
'               AND s.refclassid = ''pg_catalog.pg_authid''::pg_catalog.regclass '
'             WHERE r.rolname = ''sportstats_trial_api'') THEN '
'    RAISE EXCEPTION ''P5-9 grants precondition failed: the role already holds or owns something''; '
'  END IF; '
'END';

-- 2. The grants.
GRANT CONNECT ON DATABASE sportstats_ingest_trial TO sportstats_trial_api;
GRANT USAGE ON SCHEMA platform, football TO sportstats_trial_api;
GRANT SELECT ON TABLE
  platform.sports, platform.competitions, platform.seasons,
  football.teams, football.matches, football.standing_snapshots, football.standing_rows
  TO sportstats_trial_api;

-- 3. Postcondition (a failure here rolls everything back).
DO
'DECLARE '
'  api oid := (SELECT r.oid FROM pg_catalog.pg_roles r WHERE r.rolname = ''sportstats_trial_api''); '
'  bad bigint; '
'BEGIN '
'  WITH exp(rel) AS (VALUES '
'    (''platform.sports''), (''platform.competitions''), (''platform.seasons''), '
'    (''football.teams''), (''football.matches''), '
'    (''football.standing_snapshots''), (''football.standing_rows'')), '
'  rels AS (SELECT c.oid, e.rel IS NOT NULL AS sel '
'             FROM pg_catalog.pg_class c '
'             JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace '
'             LEFT JOIN exp e ON pg_catalog.to_regclass(e.rel) = c.oid '
'            WHERE n.nspname NOT LIKE ''pg\_%'' AND n.nspname <> ''information_schema'' '
'              AND c.relkind IN (''r'', ''p'', ''v'', ''m'', ''f'')) '
'  SELECT pg_catalog.count(*) INTO bad FROM rels '
'   WHERE pg_catalog.has_table_privilege(api, rels.oid, ''SELECT'') IS DISTINCT FROM rels.sel '
'      OR pg_catalog.has_table_privilege(api, rels.oid, ''INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN'') '
'      OR pg_catalog.has_any_column_privilege(api, rels.oid, ''INSERT, UPDATE, REFERENCES'') '
'      OR (NOT rels.sel AND pg_catalog.has_any_column_privilege(api, rels.oid, ''SELECT'')); '
'  IF bad <> 0 THEN '
'    RAISE EXCEPTION ''P5-9 grants postcondition failed: relation privileges''; '
'  END IF; '
'  IF NOT pg_catalog.has_database_privilege(api, pg_catalog.current_database(), ''CONNECT'') '
'     OR pg_catalog.has_database_privilege(api, pg_catalog.current_database(), ''TEMPORARY, CREATE'') THEN '
'    RAISE EXCEPTION ''P5-9 grants postcondition failed: database privileges''; '
'  END IF; '
'  IF NOT pg_catalog.has_schema_privilege(api, ''platform'', ''USAGE'') '
'     OR NOT pg_catalog.has_schema_privilege(api, ''football'', ''USAGE'') '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n '
'                 WHERE n.nspname NOT LIKE ''pg\_%'' AND n.nspname <> ''information_schema'' '
'                   AND pg_catalog.has_schema_privilege(api, n.oid, ''CREATE'')) THEN '
'    RAISE EXCEPTION ''P5-9 grants postcondition failed: schema privileges''; '
'  END IF; '
'END';

COMMIT;
