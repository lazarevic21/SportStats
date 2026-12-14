-- P5-1 script 14 (docs/recent-form-priority-5-controlled-capture-plan.md, conflict K6,
-- "P5-0 addendum, 2026-12-13"): read-only proof that the two P5 roles hold nothing on
-- the existing test database sportstats_test beyond what PUBLIC gives every role.
--
-- WHY A SEPARATE SCRIPT ON sportstats_test: roles are cluster-wide but table, schema and
-- routine catalogs are per database, so the K6 proof can only be read from inside
-- sportstats_test. This is the ONE P5 script whose target is sportstats_test. It is a
-- contract: one SELECT inside BEGIN TRANSACTION READ ONLY ... ROLLBACK. It changes
-- nothing on sportstats_test (no role, grant, ACL or configuration change), as K6
-- requires ("Do not change sportstats_test"). It refuses every other database.
--
-- STATUS: written in P5-1, never run. Its first run is in P5-2, right after
-- p5-roles-create.sql, and again after each p5-grants-provision.sql run. Needs the P5-2
-- approval. Scope: PostgreSQL 17.x only.
--
-- WHAT IT PROVES, for both sportstats_ingest and sportstats_trial_reader:
--   * no effective privilege on any relation, column or sequence in any non-system
--     schema, no function EXECUTE in platform or football, no explicit grant on any
--     function, and no USAGE on platform or football;
--   * no CREATE on any non-system schema, including public;
--   * no explicit ACL entry naming either role in any ACL catalog of sportstats_test,
--     and no explicit entry on the sportstats_test database itself;
--   * neither role owns anything here (large objects included) or anywhere in the cluster
--     (pg_shdepend, row 10), has default privileges, or is a member of any
--     role (so nothing reaches it through sportstats_app or sportstats_test);
--   * and it STATES what PUBLIC still allows here (accepted K6 risk): CONNECT and
--     TEMPORARY on sportstats_test come only through PUBLIC (the database keeps its
--     default ACL; docs/postgres-test-app-role-plan.md:133). Row 9 reports this as an
--     informational PASS when the effective rights equal exactly that. PUBLIC also keeps
--     the default EXECUTE on functions, including the large-object creators
--     (lo_creat, lo_create, lo_from_bytea): a role could store large objects here.
--     Rows 7 and 10 prove that, at the time of the run, neither role owns any.
--
-- Body is one SELECT statement: no DDL/DML, no DO blocks, no set_config, no functions
-- with side effects. It reads no password catalog and no table data. Run it as
-- sportstats_test, in one psql session started with psql -X -q -t -A -F '|' -v ON_ERROR_STOP=1:
--     docker exec -i sportstats-pg-test psql -X -q -t -A -F '|' -v ON_ERROR_STOP=1 -U sportstats_test -d sportstats_test
--   BEGIN TRANSACTION READ ONLY;
--   SET LOCAL search_path = pg_catalog;
--   SET LOCAL standard_conforming_strings = on;
--   SET LOCAL lock_timeout = '5s';
--   SET LOCAL statement_timeout = '60s';
--   \i <this file>
--   ROLLBACK;
-- Output rows: check_id|name|PASS or FAIL|detail. Row 99 (OVERALL) is PASS only if all
-- 10 check rows exist and are PASS. Any SQL error is a FAIL: stop, do not repair.

WITH
p5_roles AS (
  SELECT r.oid, r.rolname::text AS rolname FROM pg_catalog.pg_roles r
  WHERE r.rolname IN ('sportstats_ingest', 'sportstats_trial_reader')),
this_db AS (
  SELECT d.oid, d.datacl FROM pg_catalog.pg_database d WHERE d.datname = pg_catalog.current_database()),
app_rels AS (
  SELECT c.oid FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
  WHERE n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema'
    AND c.relkind IN ('r', 'p', 'v', 'm', 'f')),
act_acl(kind, obj, grantee) AS (
  SELECT 'relation'::text, c.oid::text, x.grantee
    FROM pg_catalog.pg_class c CROSS JOIN LATERAL pg_catalog.aclexplode(c.relacl) x
  UNION ALL SELECT 'column', a.attrelid::text || ':' || a.attnum::text, x.grantee
    FROM pg_catalog.pg_attribute a CROSS JOIN LATERAL pg_catalog.aclexplode(a.attacl) x
  UNION ALL SELECT 'schema', n.nspname::text, x.grantee
    FROM pg_catalog.pg_namespace n CROSS JOIN LATERAL pg_catalog.aclexplode(n.nspacl) x
  UNION ALL SELECT 'routine', p.oid::text, x.grantee
    FROM pg_catalog.pg_proc p CROSS JOIN LATERAL pg_catalog.aclexplode(p.proacl) x
  UNION ALL SELECT 'type', t.oid::text, x.grantee
    FROM pg_catalog.pg_type t CROSS JOIN LATERAL pg_catalog.aclexplode(t.typacl) x
  UNION ALL SELECT 'language', l.lanname::text, x.grantee
    FROM pg_catalog.pg_language l CROSS JOIN LATERAL pg_catalog.aclexplode(l.lanacl) x
  UNION ALL SELECT 'large_object', lo.oid::text, x.grantee
    FROM pg_catalog.pg_largeobject_metadata lo CROSS JOIN LATERAL pg_catalog.aclexplode(lo.lomacl) x
  UNION ALL SELECT 'default_acl', da.oid::text, x.grantee
    FROM pg_catalog.pg_default_acl da CROSS JOIN LATERAL pg_catalog.aclexplode(da.defaclacl) x
  UNION ALL SELECT 'database', 'sportstats_test', x.grantee
    FROM this_db t CROSS JOIN LATERAL pg_catalog.aclexplode(t.datacl) x),
checks(ord, check_name, ok, detail) AS (
  SELECT 1, 'target_identity',
         pg_catalog.current_database() = 'sportstats_test'
           AND current_user = 'sportstats_test' AND session_user = 'sportstats_test'
           AND pg_catalog.current_setting('server_version_num')::int BETWEEN 170000 AND 179999
           AND NOT pg_catalog.pg_is_in_recovery()
           AND (SELECT count(*) FROM p5_roles) = 2,
         'database sportstats_test only, run as sportstats_test, PG17 only, not in recovery, both P5 roles exist; observed database='
           || pg_catalog.current_database()
  UNION ALL SELECT 2, 'read_only_transaction',
         pg_catalog.current_setting('transaction_read_only') = 'on',
         'operator must wrap in BEGIN TRANSACTION READ ONLY ... ROLLBACK'
  UNION ALL SELECT 3, 'no_relation_privileges',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM app_rels r CROSS JOIN p5_roles p
                        WHERE pg_catalog.has_table_privilege(p.oid, r.oid,
                              'SELECT, INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN')
                         OR pg_catalog.has_any_column_privilege(p.oid, r.oid, 'SELECT, INSERT, UPDATE, REFERENCES')),
         'no table or column privilege of any kind (explicit or through PUBLIC) on any relation in any non-system schema; relations checked='
           || (SELECT count(*) FROM app_rels)::text
  UNION ALL SELECT 4, 'no_sequence_or_function_privileges',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                      CROSS JOIN p5_roles p
                      WHERE n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema' AND c.relkind = 'S'
                        AND pg_catalog.has_sequence_privilege(p.oid, c.oid, 'USAGE, SELECT, UPDATE'))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_proc f JOIN pg_catalog.pg_namespace n ON n.oid = f.pronamespace
                      CROSS JOIN p5_roles p
                      WHERE n.nspname IN ('platform', 'football')
                        AND pg_catalog.has_function_privilege(p.oid, f.oid, 'EXECUTE')),
         'no sequence USAGE/SELECT/UPDATE in any non-system schema; no function EXECUTE in platform or football (functions '
           || 'elsewhere: no explicit grant, row 6; PUBLIC default EXECUTE is part of the residual, row 9)'
  UNION ALL SELECT 5, 'no_schema_usage_or_create',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n CROSS JOIN p5_roles p
                      WHERE n.nspname IN ('platform', 'football')
                        AND pg_catalog.has_schema_privilege(p.oid, n.oid, 'USAGE'))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n CROSS JOIN p5_roles p
                      WHERE n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema'
                        AND pg_catalog.has_schema_privilege(p.oid, n.oid, 'CREATE')),
         'no USAGE on platform or football; no CREATE on any non-system schema, including public'
  UNION ALL SELECT 6, 'no_explicit_acl_entries',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM act_acl a WHERE a.grantee IN (SELECT oid FROM p5_roles)),
         'no ACL entry naming either role on any relation, column, schema, routine, type, language, large object, '
           || 'default ACL, or on the sportstats_test database; found='
           || (SELECT count(*) FROM act_acl a WHERE a.grantee IN (SELECT oid FROM p5_roles))::text
  UNION ALL SELECT 7, 'owns_nothing_no_default_privileges',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_class c WHERE c.relowner IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n WHERE n.nspowner IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_proc f WHERE f.proowner IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_type t WHERE t.typowner IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_default_acl da WHERE da.defaclrole IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_largeobject_metadata l WHERE l.lomowner IN (SELECT oid FROM p5_roles)),
         'neither role owns a relation, schema, routine, type or large object here, and neither has default privileges'
  UNION ALL SELECT 8, 'no_role_memberships',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m
                      WHERE m.roleid IN (SELECT oid FROM p5_roles) OR m.member IN (SELECT oid FROM p5_roles))
           AND NOT EXISTS (SELECT 1 FROM p5_roles p JOIN pg_catalog.pg_roles e
                              ON e.rolname IN ('sportstats_app', 'sportstats_test')
                           WHERE pg_catalog.pg_has_role(p.oid, e.oid, 'MEMBER')),
         'no membership in either direction; neither role can act as sportstats_app or sportstats_test'
  UNION ALL SELECT 9, 'public_residual_stated',
         EXISTS (SELECT 1 FROM this_db t CROSS JOIN p5_roles p
                  WHERE pg_catalog.has_database_privilege(p.oid, t.oid, 'CONNECT')
                    AND pg_catalog.has_database_privilege(p.oid, t.oid, 'TEMPORARY')
                    AND NOT pg_catalog.has_database_privilege(p.oid, t.oid, 'CREATE')
                  HAVING count(*) = 2)
           AND NOT EXISTS (SELECT 1 FROM this_db t CROSS JOIN LATERAL pg_catalog.aclexplode(t.datacl) x
                            WHERE x.grantee IN (SELECT oid FROM p5_roles)),
         'ACCEPTED K6 RISK: on sportstats_test both roles can CONNECT and create TEMPORARY tables, through PUBLIC only '
           || '(default database ACL, datacl ' || CASE WHEN (SELECT datacl FROM this_db) IS NULL THEN 'NULL' ELSE 'set' END
           || '); no CREATE on the database. Through PUBLIC they also keep the default EXECUTE on functions, including '
           || 'the large-object creators (lo_creat, lo_create, lo_from_bytea); rows 7 and 10 prove they own no large object '
           || 'or other object now. Nothing else (rows 3-8, 10). FAIL here means the residual changed: stop and report'
  UNION ALL SELECT 10, 'cluster_wide_dependencies',
         (SELECT count(*) FROM p5_roles) = 2
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s
                            WHERE s.refclassid = 'pg_catalog.pg_authid'::pg_catalog.regclass
                              AND s.refobjid IN (SELECT oid FROM p5_roles)
                              AND NOT (s.deptype = 'a'
                                AND (s.dbid IN (SELECT d.oid FROM pg_catalog.pg_database d
                                                 WHERE d.datname IN ('sportstats_ingest_trial', 'sportstats_commit_probe'))
                                  OR (s.dbid = 0
                                      AND s.classid = 'pg_catalog.pg_database'::pg_catalog.regclass
                                      AND s.objid IN (SELECT d.oid FROM pg_catalog.pg_database d
                                                       WHERE d.datname IN ('sportstats_ingest_trial', 'sportstats_commit_probe')))))),
         'cluster-wide (pg_shdepend, every database including postgres and template1): neither role owns any object, '
           || 'and privileges are held only in sportstats_ingest_trial and sportstats_commit_probe, including their '
           || 'database CONNECT grants, which PostgreSQL records as shared dependencies with dbid 0'
)
SELECT ord AS check_id, check_name AS name, CASE WHEN ok IS TRUE THEN 'PASS' ELSE 'FAIL' END AS status, detail
FROM checks
UNION ALL
SELECT 99, 'OVERALL',
       CASE WHEN count(*) FILTER (WHERE ok IS TRUE) = 10 AND count(*) = 10 THEN 'PASS' ELSE 'FAIL' END,
       'PASS only if exactly 10 check rows exist and all 10 are PASS'
FROM checks
ORDER BY 1;
