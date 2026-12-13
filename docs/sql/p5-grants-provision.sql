-- P5-1 script 9 (docs/recent-form-priority-5-controlled-capture-plan.md, D-P5-2 (a)):
-- per-database grants for the two P5 roles on one P5 disposable database.
-- Run it once in sportstats_ingest_trial and once in sportstats_commit_probe.
--
-- STATUS: written in P5-1, never run. Running it is part of P5-2 and needs its own user
-- approval per database, with the SHA-256 of this file pinned.
--
-- PRIVILEGE MATRIX (reasons cited in the plan, "P5-1 record", privilege matrix):
--   sportstats_ingest, on BOTH databases:
--     CONNECT on the current database; USAGE on schemas platform and football
--     SELECT only           platform.sports
--     SELECT, INSERT        platform.competitions, platform.seasons,
--                           platform.competition_external_ids, platform.season_external_ids,
--                           football.teams, football.season_teams, football.team_external_ids,
--                           football.matches, football.match_external_ids,
--                           football.standing_snapshots, football.standing_rows,
--                           football.season_ingestion_state, football.ingestion_batches,
--                           football.match_versions, football.coverage_checkpoints,
--                           football.checkpoint_matches
--     column UPDATE         football.season_ingestion_state ("Generation",
--                           "CurrentCheckpointId", "ManifestBaselineId")
--                           football.coverage_checkpoints ("InvalidatedAtUtc",
--                           "InvalidationReason", "SuccessorId")
--   sportstats_trial_reader, on sportstats_ingest_trial ONLY (nothing on the probe):
--     CONNECT; USAGE on platform and football
--     SELECT only           platform.sports, platform.competitions, platform.seasons,
--                           platform.competition_external_ids, platform.season_external_ids,
--                           football.season_teams, football.team_external_ids,
--                           football.match_external_ids, football.standing_snapshots,
--                           football.standing_rows, football.season_ingestion_state,
--                           football.ingestion_batches, football.match_versions,
--                           football.coverage_checkpoints, football.checkpoint_matches
--   Not granted to either role, anywhere: table-level UPDATE; DELETE, TRUNCATE,
--   REFERENCES, TRIGGER, MAINTAIN; TEMPORARY or CREATE on the database; CREATE on any
--   schema; any privilege on platform."__EFMigrationsHistory"; any UPDATE on
--   match_versions, ingestion_batches or checkpoint_matches; default privileges; grant
--   options. The reader also gets nothing on football.teams and football.matches.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless the
--      database is sportstats_ingest_trial or sportstats_commit_probe with its P5 marker,
--      owned by sportstats_test, with no PUBLIC entry in its ACL; current_user =
--      session_user = sportstats_test (superuser owner); PostgreSQL 17; the migration
--      history has 5 rows with head 20261210212551_IndexedTextByteBounds; the 17
--      application tables exist, owned by sportstats_test; the 6 update columns exist;
--      both roles exist with the p5-roles-create.sql attributes; and neither role yet
--      holds any explicit privilege in this database or on it.
--   2. The grants above. The database-specific part (CONNECT, and everything for the
--      reader) is in one DO block that branches on the database name.
--   3. Postcondition: the effective privileges of both roles equal the matrix exactly,
--      table by table and column by column, in both directions; no sequence or function
--      privilege; database and schema privileges exact.
--
-- RUN (the user, in their own terminal; <db> is one of the two allowlisted names):
--     docker exec -i sportstats-pg-test psql -X -v ON_ERROR_STOP=1 -U sportstats_test -d <db> < docs/sql/p5-grants-provision.sql
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before
-- COMMIT and the server rolls the open transaction back: nothing is granted.
-- Afterwards run docs/sql/p5-grants-contract.sql (read-only) in the same database.
-- ROLLBACK COUNTERPART: docs/sql/p5-grants-rollback.sql (separate approval).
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
'  IF pg_catalog.current_database() NOT IN (''sportstats_ingest_trial'', ''sportstats_commit_probe'') THEN '
'    RAISE EXCEPTION ''P5 grants precondition failed: target database is not allowlisted''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''P5 grants precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''P5 grants precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''P5 grants precondition failed: server major version''; '
'  END IF; '
'  IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'                  JOIN pg_catalog.pg_roles o ON o.oid = d.datdba '
'                 WHERE d.datname = pg_catalog.current_database() AND o.rolname = ''sportstats_test'' '
'                   AND d.datacl IS NOT NULL '
'                   AND pg_catalog.shobj_description(d.oid, ''pg_database'') '
'                       = ''sportstats-p5-disposable:'' || pg_catalog.current_database()) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_database d '
'                 CROSS JOIN LATERAL pg_catalog.aclexplode(d.datacl) x '
'                WHERE d.datname = pg_catalog.current_database() AND x.grantee = 0) THEN '
'    RAISE EXCEPTION ''P5 grants precondition failed: database marker, owner or PUBLIC ACL''; '
'  END IF; '
'  IF pg_catalog.to_regclass(''platform."__EFMigrationsHistory"'') IS NULL THEN '
'    RAISE EXCEPTION ''P5 grants precondition failed: migration history missing''; '
'  END IF; '
'  SELECT pg_catalog.count(*), pg_catalog.max(h."MigrationId")::text '
'    INTO history_rows, history_head '
'    FROM platform."__EFMigrationsHistory" h; '
'  IF history_rows <> 5 OR history_head IS DISTINCT FROM ''20261210212551_IndexedTextByteBounds'' THEN '
'    RAISE EXCEPTION ''P5 grants precondition failed: migration history head''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) '
'        FROM pg_catalog.pg_class c '
'        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace '
'        JOIN pg_catalog.pg_roles o ON o.oid = c.relowner '
'       WHERE c.relkind = ''r'' AND o.rolname = ''sportstats_test'' '
'         AND ((n.nspname = ''platform'' AND c.relname IN (''sports'', ''competitions'', ''seasons'', '
'                 ''competition_external_ids'', ''season_external_ids'')) '
'           OR (n.nspname = ''football'' AND c.relname IN (''teams'', ''season_teams'', ''team_external_ids'', '
'                 ''matches'', ''match_external_ids'', ''standing_snapshots'', ''standing_rows'', '
'                 ''season_ingestion_state'', ''ingestion_batches'', ''match_versions'', '
'                 ''coverage_checkpoints'', ''checkpoint_matches'')))) <> 17 THEN '
'    RAISE EXCEPTION ''P5 grants precondition failed: application tables''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) '
'        FROM pg_catalog.pg_attribute a '
'       WHERE NOT a.attisdropped AND a.attnum > 0 '
'         AND ((a.attrelid = ''football.season_ingestion_state''::pg_catalog.regclass '
'               AND a.attname IN (''Generation'', ''CurrentCheckpointId'', ''ManifestBaselineId'')) '
'           OR (a.attrelid = ''football.coverage_checkpoints''::pg_catalog.regclass '
'               AND a.attname IN (''InvalidatedAtUtc'', ''InvalidationReason'', ''SuccessorId'')))) <> 6 THEN '
'    RAISE EXCEPTION ''P5 grants precondition failed: update columns''; '
'  END IF; '
'  IF (SELECT pg_catalog.count(*) FROM pg_catalog.pg_roles r '
'       WHERE r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole '
'         AND NOT r.rolreplication AND NOT r.rolbypassrls AND NOT r.rolinherit '
'         AND r.rolvaliduntil IS NULL AND r.rolconfig IS NULL '
'         AND ((r.rolname = ''sportstats_ingest'' AND r.rolconnlimit = 3) '
'           OR (r.rolname = ''sportstats_trial_reader'' AND r.rolconnlimit = 2))) <> 2 THEN '
'    RAISE EXCEPTION ''P5 grants precondition failed: roles missing or changed''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_class c CROSS JOIN LATERAL pg_catalog.aclexplode(c.relacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_attribute a CROSS JOIN LATERAL pg_catalog.aclexplode(a.attacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n CROSS JOIN LATERAL pg_catalog.aclexplode(n.nspacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_database d CROSS JOIN LATERAL pg_catalog.aclexplode(d.datacl) x '
'              JOIN pg_catalog.pg_roles r ON r.oid = x.grantee '
'             WHERE d.datname = pg_catalog.current_database() '
'               AND r.rolname IN (''sportstats_ingest'', ''sportstats_trial_reader'')) THEN '
'    RAISE EXCEPTION ''P5 grants precondition failed: privileges already present''; '
'  END IF; '
'END';

-- 2a. Ingestion role: the same on both databases.
GRANT USAGE ON SCHEMA platform, football TO sportstats_ingest;
GRANT SELECT ON TABLE platform.sports TO sportstats_ingest;
GRANT SELECT, INSERT ON TABLE
  platform.competitions, platform.seasons, platform.competition_external_ids,
  platform.season_external_ids,
  football.teams, football.season_teams, football.team_external_ids,
  football.matches, football.match_external_ids,
  football.standing_snapshots, football.standing_rows,
  football.season_ingestion_state, football.ingestion_batches, football.match_versions,
  football.coverage_checkpoints, football.checkpoint_matches
  TO sportstats_ingest;
GRANT UPDATE ("Generation", "CurrentCheckpointId", "ManifestBaselineId")
  ON TABLE football.season_ingestion_state TO sportstats_ingest;
GRANT UPDATE ("InvalidatedAtUtc", "InvalidationReason", "SuccessorId")
  ON TABLE football.coverage_checkpoints TO sportstats_ingest;

-- 2b. Database-specific part: CONNECT, and the reader on the trial database only.
DO
'BEGIN '
'  IF pg_catalog.current_database() = ''sportstats_ingest_trial'' THEN '
'    GRANT CONNECT ON DATABASE sportstats_ingest_trial TO sportstats_ingest, sportstats_trial_reader; '
'    GRANT USAGE ON SCHEMA platform, football TO sportstats_trial_reader; '
'    GRANT SELECT ON TABLE '
'      platform.sports, platform.competitions, platform.seasons, '
'      platform.competition_external_ids, platform.season_external_ids, '
'      football.season_teams, football.team_external_ids, football.match_external_ids, '
'      football.standing_snapshots, football.standing_rows, '
'      football.season_ingestion_state, football.ingestion_batches, football.match_versions, '
'      football.coverage_checkpoints, football.checkpoint_matches '
'      TO sportstats_trial_reader; '
'  ELSIF pg_catalog.current_database() = ''sportstats_commit_probe'' THEN '
'    GRANT CONNECT ON DATABASE sportstats_commit_probe TO sportstats_ingest; '
'  ELSE '
'    RAISE EXCEPTION ''P5 grants failed: target database is not allowlisted''; '
'  END IF; '
'END';

-- 3. Postcondition (a failure here rolls everything back).
DO
'DECLARE '
'  is_trial boolean := pg_catalog.current_database() = ''sportstats_ingest_trial''; '
'  ing oid := (SELECT r.oid FROM pg_catalog.pg_roles r WHERE r.rolname = ''sportstats_ingest''); '
'  rdr oid := (SELECT r.oid FROM pg_catalog.pg_roles r WHERE r.rolname = ''sportstats_trial_reader''); '
'  bad bigint; '
'BEGIN '
'  WITH exp(rel, i_sel, i_ins, r_sel) AS (VALUES '
'    (''platform.sports'', true, false, true), '
'    (''platform.competitions'', true, true, true), '
'    (''platform.seasons'', true, true, true), '
'    (''platform.competition_external_ids'', true, true, true), '
'    (''platform.season_external_ids'', true, true, true), '
'    (''football.teams'', true, true, false), '
'    (''football.season_teams'', true, true, true), '
'    (''football.team_external_ids'', true, true, true), '
'    (''football.matches'', true, true, false), '
'    (''football.match_external_ids'', true, true, true), '
'    (''football.standing_snapshots'', true, true, true), '
'    (''football.standing_rows'', true, true, true), '
'    (''football.season_ingestion_state'', true, true, true), '
'    (''football.ingestion_batches'', true, true, true), '
'    (''football.match_versions'', true, true, true), '
'    (''football.coverage_checkpoints'', true, true, true), '
'    (''football.checkpoint_matches'', true, true, true), '
'    (''platform."__EFMigrationsHistory"'', false, false, false)), '
'  rels AS (SELECT c.oid, e.i_sel, e.i_ins, e.r_sel '
'             FROM pg_catalog.pg_class c '
'             JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace '
'             LEFT JOIN exp e ON pg_catalog.to_regclass(e.rel) = c.oid '
'            WHERE n.nspname NOT LIKE ''pg\_%'' AND n.nspname <> ''information_schema'' '
'              AND c.relkind IN (''r'', ''p'', ''v'', ''m'', ''f'')) '
'  SELECT pg_catalog.count(*) INTO bad FROM rels '
'   WHERE pg_catalog.has_table_privilege(ing, rels.oid, ''SELECT'') IS DISTINCT FROM coalesce(rels.i_sel, false) '
'      OR pg_catalog.has_table_privilege(ing, rels.oid, ''INSERT'') IS DISTINCT FROM coalesce(rels.i_ins, false) '
'      OR pg_catalog.has_table_privilege(ing, rels.oid, ''UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN'') '
'      OR pg_catalog.has_any_column_privilege(ing, rels.oid, ''REFERENCES'') '
'      OR (NOT coalesce(rels.i_sel, false) AND pg_catalog.has_any_column_privilege(ing, rels.oid, ''SELECT'')) '
'      OR (NOT coalesce(rels.i_ins, false) AND pg_catalog.has_any_column_privilege(ing, rels.oid, ''INSERT'')) '
'      OR pg_catalog.has_table_privilege(rdr, rels.oid, ''SELECT'') IS DISTINCT FROM (is_trial AND coalesce(rels.r_sel, false)) '
'      OR pg_catalog.has_table_privilege(rdr, rels.oid, ''INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN'') '
'      OR pg_catalog.has_any_column_privilege(rdr, rels.oid, ''INSERT, UPDATE, REFERENCES'') '
'      OR (NOT (is_trial AND coalesce(rels.r_sel, false)) AND pg_catalog.has_any_column_privilege(rdr, rels.oid, ''SELECT'')); '
'  IF bad <> 0 OR (SELECT pg_catalog.count(*) FROM pg_catalog.pg_class c '
'                    JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace '
'                   WHERE n.nspname IN (''platform'', ''football'') AND c.relkind = ''r'') <> 18 THEN '
'    RAISE EXCEPTION ''P5 grants postcondition failed: relation privileges''; '
'  END IF; '
'  SELECT pg_catalog.count(*) INTO bad '
'    FROM pg_catalog.pg_attribute a '
'    JOIN pg_catalog.pg_class c ON c.oid = a.attrelid '
'    JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace '
'   WHERE n.nspname IN (''platform'', ''football'') AND c.relkind = ''r'' '
'     AND a.attnum > 0 AND NOT a.attisdropped '
'     AND (pg_catalog.has_column_privilege(ing, a.attrelid, a.attnum, ''UPDATE'') IS DISTINCT FROM ( '
'            (a.attrelid = ''football.season_ingestion_state''::pg_catalog.regclass '
'              AND a.attname IN (''Generation'', ''CurrentCheckpointId'', ''ManifestBaselineId'')) '
'            OR (a.attrelid = ''football.coverage_checkpoints''::pg_catalog.regclass '
'              AND a.attname IN (''InvalidatedAtUtc'', ''InvalidationReason'', ''SuccessorId''))) '
'          OR pg_catalog.has_column_privilege(rdr, a.attrelid, a.attnum, ''UPDATE'')); '
'  IF bad <> 0 THEN '
'    RAISE EXCEPTION ''P5 grants postcondition failed: column update privileges''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace '
'              WHERE n.nspname NOT LIKE ''pg\_%'' AND n.nspname <> ''information_schema'' AND c.relkind = ''S'' '
'                AND (pg_catalog.has_sequence_privilege(ing, c.oid, ''USAGE, SELECT, UPDATE'') '
'                  OR pg_catalog.has_sequence_privilege(rdr, c.oid, ''USAGE, SELECT, UPDATE''))) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace '
'              WHERE n.nspname IN (''platform'', ''football'') '
'                AND (pg_catalog.has_function_privilege(ing, p.oid, ''EXECUTE'') '
'                  OR pg_catalog.has_function_privilege(rdr, p.oid, ''EXECUTE''))) THEN '
'    RAISE EXCEPTION ''P5 grants postcondition failed: sequence or function privileges''; '
'  END IF; '
'  IF NOT pg_catalog.has_database_privilege(ing, pg_catalog.current_database(), ''CONNECT'') '
'     OR pg_catalog.has_database_privilege(ing, pg_catalog.current_database(), ''TEMPORARY'') '
'     OR pg_catalog.has_database_privilege(ing, pg_catalog.current_database(), ''CREATE'') '
'     OR pg_catalog.has_database_privilege(rdr, pg_catalog.current_database(), ''CONNECT'') IS DISTINCT FROM is_trial '
'     OR pg_catalog.has_database_privilege(rdr, pg_catalog.current_database(), ''TEMPORARY'') '
'     OR pg_catalog.has_database_privilege(rdr, pg_catalog.current_database(), ''CREATE'') THEN '
'    RAISE EXCEPTION ''P5 grants postcondition failed: database privileges''; '
'  END IF; '
'  IF NOT pg_catalog.has_schema_privilege(ing, ''platform'', ''USAGE'') '
'     OR NOT pg_catalog.has_schema_privilege(ing, ''football'', ''USAGE'') '
'     OR pg_catalog.has_schema_privilege(rdr, ''platform'', ''USAGE'') IS DISTINCT FROM is_trial '
'     OR pg_catalog.has_schema_privilege(rdr, ''football'', ''USAGE'') IS DISTINCT FROM is_trial '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n '
'                 WHERE n.nspname NOT LIKE ''pg\_%'' AND n.nspname <> ''information_schema'' '
'                   AND (pg_catalog.has_schema_privilege(ing, n.oid, ''CREATE'') '
'                     OR pg_catalog.has_schema_privilege(rdr, n.oid, ''CREATE''))) THEN '
'    RAISE EXCEPTION ''P5 grants postcondition failed: schema privileges''; '
'  END IF; '
'END';

COMMIT;
