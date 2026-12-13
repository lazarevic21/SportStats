-- P5-1 script 10 (docs/recent-form-priority-5-controlled-capture-plan.md, D-P5-2 (a)):
-- read-only contract for the two P5 roles on one P5 disposable database, AFTER
-- docs/sql/p5-grants-provision.sql. Run it in sportstats_ingest_trial and in
-- sportstats_commit_probe.
--
-- STATUS: written in P5-1, never run. Its first runs are in P5-2 and need the P5-2
-- approval. Scope: PostgreSQL 17.x only (MAINTAIN is a PG17 table privilege).
--
-- It proves both directions: every privilege in the matrix of p5-grants-provision.sql
-- is present, and every other privilege is absent (effective, via has_*_privilege, and
-- explicit, via aclexplode over every ACL catalog of this database plus the shared
-- pg_database). It also proves the database identity (marker, owner, PUBLIC revoked),
-- the role attributes, no memberships, no ownership and no default privileges.
-- The roles' position on sportstats_test (plan conflict K6) is proven separately by
-- docs/sql/p5-sportstats-test-isolation-contract.sql, because catalogs are per database.
--
-- Body is one SELECT statement: no DDL/DML, no DO blocks, no set_config, no functions
-- with side effects. It reads no password catalog and prints no row data (only counts,
-- names of catalog objects and the migration head). Run it as sportstats_test (the
-- superuser owner), in one psql session started with
-- psql -X -q -t -A -F '|' -v ON_ERROR_STOP=1:
--   BEGIN TRANSACTION READ ONLY;
--   SET LOCAL search_path = pg_catalog;
--   SET LOCAL standard_conforming_strings = on;
--   SET LOCAL lock_timeout = '5s';
--   SET LOCAL statement_timeout = '60s';
--   \i <this file>
--   ROLLBACK;
-- Output rows: check_id|name|PASS or FAIL|detail. The run passes only if row 99
-- (OVERALL) is PASS; it is PASS only if all 16 check rows exist and are PASS. Any SQL
-- error is a FAIL: stop, do not repair.

WITH
this_db AS (
  SELECT d.oid, d.datname::text AS datname, d.datdba, d.datacl,
         d.datname = 'sportstats_ingest_trial' AS is_trial
  FROM pg_catalog.pg_database d WHERE d.datname = pg_catalog.current_database()),
op AS (SELECT r.oid FROM pg_catalog.pg_roles r WHERE r.rolname = 'sportstats_test'),
ing AS (SELECT r.* FROM pg_catalog.pg_roles r WHERE r.rolname = 'sportstats_ingest'),
rdr AS (SELECT r.* FROM pg_catalog.pg_roles r WHERE r.rolname = 'sportstats_trial_reader'),
p5_roles AS (SELECT oid FROM ing UNION ALL SELECT oid FROM rdr),
exp_rel(rel, i_sel, i_ins, r_sel) AS (VALUES
  ('platform.sports', true, false, true),
  ('platform.competitions', true, true, true),
  ('platform.seasons', true, true, true),
  ('platform.competition_external_ids', true, true, true),
  ('platform.season_external_ids', true, true, true),
  ('football.teams', true, true, false),
  ('football.season_teams', true, true, true),
  ('football.team_external_ids', true, true, true),
  ('football.matches', true, true, false),
  ('football.match_external_ids', true, true, true),
  ('football.standing_snapshots', true, true, true),
  ('football.standing_rows', true, true, true),
  ('football.season_ingestion_state', true, true, true),
  ('football.ingestion_batches', true, true, true),
  ('football.match_versions', true, true, true),
  ('football.coverage_checkpoints', true, true, true),
  ('football.checkpoint_matches', true, true, true),
  ('platform."__EFMigrationsHistory"', false, false, false)),
exp_update_col(rel, col) AS (VALUES
  ('football.season_ingestion_state', 'Generation'),
  ('football.season_ingestion_state', 'CurrentCheckpointId'),
  ('football.season_ingestion_state', 'ManifestBaselineId'),
  ('football.coverage_checkpoints', 'InvalidatedAtUtc'),
  ('football.coverage_checkpoints', 'InvalidationReason'),
  ('football.coverage_checkpoints', 'SuccessorId')),
rels AS (
  SELECT c.oid, n.nspname::text AS nsp, c.relname::text AS rel, c.relkind,
         e.rel IS NOT NULL AS listed,
         coalesce(e.i_sel, false) AS i_sel, coalesce(e.i_ins, false) AS i_ins,
         coalesce(e.r_sel, false) AND (SELECT is_trial FROM this_db) AS r_sel
  FROM pg_catalog.pg_class c
  JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
  LEFT JOIN exp_rel e ON pg_catalog.to_regclass(e.rel) = c.oid
  WHERE n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema' AND c.relkind IN ('r', 'p', 'v', 'm', 'f')),
rel_priv AS (
  SELECT r.nsp, r.rel, r.listed,
         pg_catalog.has_table_privilege(i.oid, r.oid, 'SELECT') = r.i_sel
           AND pg_catalog.has_table_privilege(i.oid, r.oid, 'INSERT') = r.i_ins
           AND NOT pg_catalog.has_table_privilege(i.oid, r.oid, 'UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN')
           AND NOT pg_catalog.has_any_column_privilege(i.oid, r.oid, 'REFERENCES')
           AND (r.i_sel OR NOT pg_catalog.has_any_column_privilege(i.oid, r.oid, 'SELECT'))
           AND (r.i_ins OR NOT pg_catalog.has_any_column_privilege(i.oid, r.oid, 'INSERT')) AS ingest_ok,
         pg_catalog.has_table_privilege(d.oid, r.oid, 'SELECT') = r.r_sel
           AND NOT pg_catalog.has_table_privilege(d.oid, r.oid, 'INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN')
           AND NOT pg_catalog.has_any_column_privilege(d.oid, r.oid, 'INSERT, UPDATE, REFERENCES')
           AND (r.r_sel OR NOT pg_catalog.has_any_column_privilege(d.oid, r.oid, 'SELECT')) AS reader_ok
  FROM rels r CROSS JOIN ing i CROSS JOIN rdr d),
col_priv AS (
  SELECT r.nsp || '.' || r.rel || '.' || a.attname::text AS col,
         pg_catalog.has_column_privilege(i.oid, r.oid, a.attnum, 'UPDATE') AS ingest_update,
         pg_catalog.has_column_privilege(d.oid, r.oid, a.attnum, 'UPDATE') AS reader_update,
         EXISTS (SELECT 1 FROM exp_update_col u
                  WHERE pg_catalog.to_regclass(u.rel) = r.oid AND u.col = a.attname::text) AS expected
  FROM rels r
  JOIN pg_catalog.pg_attribute a ON a.attrelid = r.oid AND a.attnum > 0 AND NOT a.attisdropped
  CROSS JOIN ing i CROSS JOIN rdr d),
act_acl(kind, obj, grantee, priv, grantor, is_grantable) AS (
  SELECT 'relation'::text, n.nspname::text || '.' || c.relname::text, x.grantee, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
    CROSS JOIN LATERAL pg_catalog.aclexplode(c.relacl) x WHERE x.grantee IN (SELECT oid FROM p5_roles)
  UNION ALL
  SELECT 'column', c.oid::pg_catalog.regclass::text || '.' || a.attname::text, x.grantee, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_attribute a JOIN pg_catalog.pg_class c ON c.oid = a.attrelid
    CROSS JOIN LATERAL pg_catalog.aclexplode(a.attacl) x WHERE x.grantee IN (SELECT oid FROM p5_roles)
  UNION ALL
  SELECT 'schema', n.nspname::text, x.grantee, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_namespace n CROSS JOIN LATERAL pg_catalog.aclexplode(n.nspacl) x
   WHERE x.grantee IN (SELECT oid FROM p5_roles)
  UNION ALL
  SELECT 'database', d.datname::text, x.grantee, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_database d CROSS JOIN LATERAL pg_catalog.aclexplode(d.datacl) x
   WHERE x.grantee IN (SELECT oid FROM p5_roles)
  UNION ALL
  SELECT 'routine', p.oid::pg_catalog.regprocedure::text, x.grantee, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_proc p CROSS JOIN LATERAL pg_catalog.aclexplode(p.proacl) x
   WHERE x.grantee IN (SELECT oid FROM p5_roles)
  UNION ALL
  SELECT 'type', t.oid::pg_catalog.regtype::text, x.grantee, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_type t CROSS JOIN LATERAL pg_catalog.aclexplode(t.typacl) x
   WHERE x.grantee IN (SELECT oid FROM p5_roles)
  UNION ALL
  SELECT 'language', l.lanname::text, x.grantee, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_language l CROSS JOIN LATERAL pg_catalog.aclexplode(l.lanacl) x
   WHERE x.grantee IN (SELECT oid FROM p5_roles)
  UNION ALL
  SELECT 'tablespace', s.spcname::text, x.grantee, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_tablespace s CROSS JOIN LATERAL pg_catalog.aclexplode(s.spcacl) x
   WHERE x.grantee IN (SELECT oid FROM p5_roles)
  UNION ALL
  SELECT 'large_object', lo.oid::text, x.grantee, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_largeobject_metadata lo CROSS JOIN LATERAL pg_catalog.aclexplode(lo.lomacl) x
   WHERE x.grantee IN (SELECT oid FROM p5_roles)
  UNION ALL
  SELECT 'parameter', pa.parname::text, x.grantee, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_parameter_acl pa CROSS JOIN LATERAL pg_catalog.aclexplode(pa.paracl) x
   WHERE x.grantee IN (SELECT oid FROM p5_roles)
  UNION ALL
  SELECT 'default_acl', da.oid::text, x.grantee, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_default_acl da CROSS JOIN LATERAL pg_catalog.aclexplode(da.defaclacl) x
   WHERE x.grantee IN (SELECT oid FROM p5_roles)),
exp_acl(kind, obj, role_name, priv) AS (
  SELECT 'relation'::text, e.rel, 'sportstats_ingest'::text, 'SELECT'::text FROM exp_rel e WHERE e.i_sel
  UNION ALL SELECT 'relation', e.rel, 'sportstats_ingest', 'INSERT' FROM exp_rel e WHERE e.i_ins
  UNION ALL SELECT 'column', u.rel || '.' || u.col, 'sportstats_ingest', 'UPDATE' FROM exp_update_col u
  UNION ALL SELECT 'schema', s.nsp, 'sportstats_ingest', 'USAGE' FROM (VALUES ('platform'), ('football')) s(nsp)
  UNION ALL SELECT 'database', (SELECT datname FROM this_db), 'sportstats_ingest', 'CONNECT'
  UNION ALL SELECT 'relation', e.rel, 'sportstats_trial_reader', 'SELECT' FROM exp_rel e
             WHERE e.r_sel AND (SELECT is_trial FROM this_db)
  UNION ALL SELECT 'schema', s.nsp, 'sportstats_trial_reader', 'USAGE' FROM (VALUES ('platform'), ('football')) s(nsp)
             WHERE (SELECT is_trial FROM this_db)
  UNION ALL SELECT 'database', 'sportstats_ingest_trial', 'sportstats_trial_reader', 'CONNECT'
             WHERE (SELECT is_trial FROM this_db)),
act_acl_local AS (
  SELECT a.kind, a.obj, r.rolname::text AS role_name, a.priv, a.grantor, a.is_grantable
  FROM act_acl a JOIN pg_catalog.pg_roles r ON r.oid = a.grantee
  WHERE a.kind <> 'database' OR a.obj = (SELECT datname FROM this_db)),
checks(ord, check_name, ok, detail) AS (
  SELECT 1, 'target_identity',
         pg_catalog.current_database() IN ('sportstats_ingest_trial', 'sportstats_commit_probe')
           AND current_user = 'sportstats_test' AND session_user = 'sportstats_test'
           AND pg_catalog.current_setting('server_version_num')::int BETWEEN 170000 AND 179999
           AND NOT pg_catalog.pg_is_in_recovery(),
         'database is a P5 name, run as sportstats_test, PG17 only, not in recovery; observed database='
           || pg_catalog.current_database() || ' server_version_num=' || pg_catalog.current_setting('server_version_num')
  UNION ALL SELECT 2, 'read_only_transaction',
         pg_catalog.current_setting('transaction_read_only') = 'on',
         'operator must wrap in BEGIN TRANSACTION READ ONLY ... ROLLBACK'
  UNION ALL SELECT 3, 'database_identity',
         EXISTS (SELECT 1 FROM this_db t
                  WHERE t.datdba IN (SELECT oid FROM op) AND t.datacl IS NOT NULL
                    AND pg_catalog.shobj_description(t.oid, 'pg_database') = 'sportstats-p5-disposable:' || t.datname)
           AND NOT EXISTS (SELECT 1 FROM this_db t CROSS JOIN LATERAL pg_catalog.aclexplode(t.datacl) x WHERE x.grantee = 0),
         'owner sportstats_test; P5 marker comment for this name; explicit ACL with no PUBLIC entry (PUBLIC has no CONNECT/TEMPORARY)'
  UNION ALL SELECT 4, 'role_attributes_exact',
         EXISTS (SELECT 1 FROM ing r WHERE r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole
                    AND NOT r.rolreplication AND NOT r.rolbypassrls AND NOT r.rolinherit AND r.rolconnlimit = 3
                    AND r.rolvaliduntil IS NULL AND r.rolconfig IS NULL)
           AND EXISTS (SELECT 1 FROM rdr r WHERE r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole
                    AND NOT r.rolreplication AND NOT r.rolbypassrls AND NOT r.rolinherit AND r.rolconnlimit = 2
                    AND r.rolvaliduntil IS NULL AND r.rolconfig IS NULL)
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_db_role_setting s WHERE s.setrole IN (SELECT oid FROM p5_roles)),
         'sportstats_ingest LOGIN, CONNECTION LIMIT 3; sportstats_trial_reader LOGIN, CONNECTION LIMIT 2; both not '
           || 'SUPERUSER/CREATEDB/CREATEROLE/REPLICATION/BYPASSRLS, NOINHERIT, no VALID UNTIL, no settings'
  UNION ALL SELECT 5, 'no_role_memberships',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m
                            WHERE m.roleid IN (SELECT oid FROM p5_roles) OR m.member IN (SELECT oid FROM p5_roles)
                               OR m.grantor IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles e CROSS JOIN p5_roles p
                            WHERE (e.rolsuper OR e.rolcreatedb OR e.rolcreaterole OR e.rolbypassrls)
                              AND pg_catalog.pg_has_role(p.oid, e.oid, 'MEMBER')),
         'no pg_auth_members row in either direction; no elevated role reachable via MEMBER'
  UNION ALL SELECT 6, 'database_privileges_effective',
         EXISTS (SELECT 1 FROM ing i CROSS JOIN rdr d CROSS JOIN this_db t
                  WHERE pg_catalog.has_database_privilege(i.oid, t.oid, 'CONNECT')
                    AND NOT pg_catalog.has_database_privilege(i.oid, t.oid, 'TEMPORARY')
                    AND NOT pg_catalog.has_database_privilege(i.oid, t.oid, 'CREATE')
                    AND pg_catalog.has_database_privilege(d.oid, t.oid, 'CONNECT') = t.is_trial
                    AND NOT pg_catalog.has_database_privilege(d.oid, t.oid, 'TEMPORARY')
                    AND NOT pg_catalog.has_database_privilege(d.oid, t.oid, 'CREATE')),
         'ingest: CONNECT true, TEMPORARY false, CREATE false; reader: CONNECT true only on sportstats_ingest_trial, '
           || 'TEMPORARY false, CREATE false'
  UNION ALL SELECT 7, 'schema_privileges_effective',
         EXISTS (SELECT 1 FROM ing i CROSS JOIN rdr d CROSS JOIN this_db t
                  WHERE pg_catalog.has_schema_privilege(i.oid, 'platform', 'USAGE')
                    AND pg_catalog.has_schema_privilege(i.oid, 'football', 'USAGE')
                    AND pg_catalog.has_schema_privilege(d.oid, 'platform', 'USAGE') = t.is_trial
                    AND pg_catalog.has_schema_privilege(d.oid, 'football', 'USAGE') = t.is_trial)
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n CROSS JOIN p5_roles p
                            WHERE n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema'
                              AND pg_catalog.has_schema_privilege(p.oid, n.oid, 'CREATE')),
         'USAGE on platform/football: ingest true, reader true only on the trial database; CREATE false for both '
           || 'on every non-system schema, including public'
  UNION ALL SELECT 8, 'ingest_relation_privileges_exact',
         (SELECT count(*) FROM p5_roles) = 2 AND (SELECT count(*) FROM rels WHERE listed) = 18
           AND NOT EXISTS (SELECT 1 FROM rel_priv WHERE NOT ingest_ok),
         '18 listed relations present; ingest has exactly the matrix (SELECT, INSERT as listed; never table UPDATE, '
           || 'DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN) and nothing on any other relation; failing='
           || coalesce((SELECT string_agg(nsp || '.' || rel, ' ' ORDER BY nsp, rel) FROM rel_priv WHERE NOT ingest_ok), '')
  UNION ALL SELECT 9, 'ingest_column_update_exact',
         (SELECT count(*) FROM col_priv WHERE expected) = 6
           AND NOT EXISTS (SELECT 1 FROM col_priv WHERE ingest_update IS DISTINCT FROM expected),
         'column UPDATE true exactly on season_ingestion_state(Generation, CurrentCheckpointId, ManifestBaselineId) and '
           || 'coverage_checkpoints(InvalidatedAtUtc, InvalidationReason, SuccessorId); false on every other column '
           || '(match_versions, ingestion_batches, checkpoint_matches immutable); failing='
           || coalesce((SELECT string_agg(col, ' ' ORDER BY col) FROM col_priv WHERE ingest_update IS DISTINCT FROM expected), '')
  UNION ALL SELECT 10, 'reader_privileges_exact',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM rel_priv WHERE NOT reader_ok)
           AND NOT EXISTS (SELECT 1 FROM col_priv WHERE reader_update),
         'reader: SELECT only, on the 15 listed relations, on the trial database only (nothing on the probe); no '
           || 'INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN anywhere; failing='
           || coalesce((SELECT string_agg(nsp || '.' || rel, ' ' ORDER BY nsp, rel) FROM rel_priv WHERE NOT reader_ok), '')
  UNION ALL SELECT 11, 'no_sequence_or_function_privileges',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                      CROSS JOIN p5_roles p
                      WHERE n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema' AND c.relkind = 'S'
                        AND pg_catalog.has_sequence_privilege(p.oid, c.oid, 'USAGE, SELECT, UPDATE'))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_proc f JOIN pg_catalog.pg_namespace n ON n.oid = f.pronamespace
                      CROSS JOIN p5_roles p
                      WHERE n.nspname IN ('platform', 'football')
                        AND pg_catalog.has_function_privilege(p.oid, f.oid, 'EXECUTE')),
         'no sequence USAGE/SELECT/UPDATE in any non-system schema and no function EXECUTE in platform or football for '
           || 'either role (functions elsewhere: no explicit grant, check 12; PUBLIC default EXECUTE, including the '
           || 'large-object creators, is the accepted residual; check 14 proves no large object is owned)'
  UNION ALL SELECT 12, 'explicit_acl_entries_exact',
         NOT EXISTS (SELECT kind, obj, role_name, priv FROM exp_acl
                     EXCEPT SELECT kind, obj, role_name, priv FROM act_acl_local)
           AND NOT EXISTS (SELECT kind, obj, role_name, priv FROM act_acl_local
                     EXCEPT SELECT kind, obj, role_name, priv FROM exp_acl)
           AND (SELECT count(*) FROM act_acl_local) = (SELECT count(*) FROM exp_acl)
           AND NOT EXISTS (SELECT 1 FROM act_acl_local WHERE is_grantable OR grantor NOT IN (SELECT oid FROM op)),
         'explicit grants in this database (and on it) equal the matrix exactly: trial 60 (ingest 42, reader 18), '
           || 'probe 42 (ingest only); grantor sportstats_test, none grantable; observed='
           || (SELECT count(*) FROM act_acl_local)::text || ' expected=' || (SELECT count(*) FROM exp_acl)::text
           || ' missing=' || coalesce((SELECT string_agg(kind || ':' || obj || ':' || role_name || ':' || priv, ' ' ORDER BY kind, obj, role_name, priv)
                FROM (SELECT kind, obj, role_name, priv FROM exp_acl EXCEPT SELECT kind, obj, role_name, priv FROM act_acl_local) m), '')
           || ' extra=' || coalesce((SELECT string_agg(kind || ':' || obj || ':' || role_name || ':' || priv, ' ' ORDER BY kind, obj, role_name, priv)
                FROM (SELECT kind, obj, role_name, priv FROM act_acl_local EXCEPT SELECT kind, obj, role_name, priv FROM exp_acl) m), '')
  UNION ALL SELECT 13, 'database_acl_scope',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM act_acl a JOIN pg_catalog.pg_roles r ON r.oid = a.grantee
                      WHERE a.kind = 'database'
                        AND NOT ((r.rolname = 'sportstats_ingest' AND a.obj IN ('sportstats_ingest_trial', 'sportstats_commit_probe')
                                  AND a.priv = 'CONNECT')
                              OR (r.rolname = 'sportstats_trial_reader' AND a.obj = 'sportstats_ingest_trial'
                                  AND a.priv = 'CONNECT'))),
         'cluster-wide: explicit database grants to the P5 roles exist only as ingest CONNECT on the two P5 databases '
           || 'and reader CONNECT on the trial database (PUBLIC defaults elsewhere: see the isolation contract)'
  UNION ALL SELECT 14, 'roles_own_nothing',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_class c WHERE c.relowner IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n WHERE n.nspowner IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_proc f WHERE f.proowner IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_type t WHERE t.typowner IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d WHERE d.datdba IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_tablespace s WHERE s.spcowner IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_largeobject_metadata l WHERE l.lomowner IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s
                            WHERE s.refclassid = 'pg_catalog.pg_authid'::pg_catalog.regclass
                              AND s.refobjid IN (SELECT oid FROM p5_roles) AND s.deptype IN ('o', 'i', 'r')),
         'no object of any kind owned by either role in this database or cluster-wide (pg_shdepend owner/initacl/policy)'
  UNION ALL SELECT 15, 'no_default_privileges',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_default_acl da WHERE da.defaclrole IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM act_acl WHERE kind = 'default_acl'),
         'no ALTER DEFAULT PRIVILEGES by or for either role'
  UNION ALL SELECT 16, 'history_head_and_public_acl',
         (SELECT count(*) FROM platform."__EFMigrationsHistory") = 5
           AND (SELECT max(h."MigrationId")::text FROM platform."__EFMigrationsHistory" h)
               = '20261210212551_IndexedTextByteBounds'
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n CROSS JOIN LATERAL pg_catalog.aclexplode(n.nspacl) x
                            WHERE n.nspname IN ('platform', 'football') AND x.grantee = 0)
           AND NOT EXISTS (SELECT 1 FROM rels r JOIN pg_catalog.pg_class c ON c.oid = r.oid
                            CROSS JOIN LATERAL pg_catalog.aclexplode(c.relacl) x
                            WHERE r.nsp IN ('platform', 'football') AND x.grantee = 0),
         'migration history 5 rows, head 20261210212551_IndexedTextByteBounds; PUBLIC has no entry on platform, '
           || 'football or their relations; observed rows=' || (SELECT count(*) FROM platform."__EFMigrationsHistory")::text)
SELECT ord AS check_id, check_name AS name, CASE WHEN ok IS TRUE THEN 'PASS' ELSE 'FAIL' END AS status, detail
FROM checks
UNION ALL
SELECT 99, 'OVERALL',
       CASE WHEN count(*) FILTER (WHERE ok IS TRUE) = 16 AND count(*) = 16 THEN 'PASS' ELSE 'FAIL' END,
       'PASS only if exactly 16 check rows exist and all 16 are PASS'
FROM checks
ORDER BY 1;
