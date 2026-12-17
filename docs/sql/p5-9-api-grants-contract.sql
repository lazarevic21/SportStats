-- P5-9 script 3 (docs/recent-form-priority-5-p5-9-runbook.md, D-P5-9-1 (a)):
-- read-only contract for sportstats_trial_api on sportstats_ingest_trial, AFTER
-- docs/sql/p5-9-api-grants-provision.sql.
--
-- STATUS: written in P5-9a, never run. Scope: PostgreSQL 17.x only.
--
-- It proves both directions: the 10 grants are present, and every other privilege is
-- absent (effective, via has_*_privilege, and explicit, via aclexplode). It also proves
-- the database identity, the role attributes, and that the role is a member of nothing,
-- owns nothing and holds nothing in any other database. The other two P5 roles are
-- covered by the unchanged p5-grants-contract.sql; sportstats_test by
-- p5-9-sportstats-test-isolation-contract.sql.
--
-- Body is one SELECT statement: no DDL/DML, no DO blocks, no set_config, no functions
-- with side effects. It reads no password catalog and no application table. Run it as
-- sportstats_test, in one psql session (psql -X -q -t -A -F '|' -v ON_ERROR_STOP=1):
--   BEGIN TRANSACTION READ ONLY;
--   SET LOCAL search_path = pg_catalog;
--   SET LOCAL standard_conforming_strings = on;
--   SET LOCAL lock_timeout = '5s';
--   SET LOCAL statement_timeout = '60s';
--   \i <this file>
--   ROLLBACK;
-- Output rows: check_id|name|PASS or FAIL|detail. Row 99 (OVERALL) is PASS only if all
-- 12 check rows exist and are PASS. The detail states the expectation, also on a FAIL.
-- Any SQL error is a FAIL: stop, do not repair.

WITH
this_db AS (
  SELECT d.oid, d.datname::text AS datname, d.datdba, d.datacl
  FROM pg_catalog.pg_database d WHERE d.datname = pg_catalog.current_database()),
op AS (SELECT r.oid FROM pg_catalog.pg_roles r WHERE r.rolname = 'sportstats_test'),
api AS (SELECT r.* FROM pg_catalog.pg_roles r WHERE r.rolname = 'sportstats_trial_api'),
exp_rel(rel) AS (VALUES
  ('platform.sports'), ('platform.competitions'), ('platform.seasons'),
  ('football.teams'), ('football.matches'),
  ('football.standing_snapshots'), ('football.standing_rows')),
rels AS (
  SELECT c.oid, n.nspname::text AS nsp, c.relname::text AS rel, e.rel IS NOT NULL AS listed
  FROM pg_catalog.pg_class c
  JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
  LEFT JOIN exp_rel e ON pg_catalog.to_regclass(e.rel) = c.oid
  WHERE n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema' AND c.relkind IN ('r', 'p', 'v', 'm', 'f')),
rel_priv AS (
  SELECT r.nsp, r.rel,
         pg_catalog.has_table_privilege(a.oid, r.oid, 'SELECT') = r.listed
           AND NOT pg_catalog.has_table_privilege(a.oid, r.oid, 'INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN')
           AND NOT pg_catalog.has_any_column_privilege(a.oid, r.oid, 'INSERT, UPDATE, REFERENCES')
           AND (r.listed OR NOT pg_catalog.has_any_column_privilege(a.oid, r.oid, 'SELECT')) AS ok
  FROM rels r CROSS JOIN api a),
act_acl(kind, obj, priv, grantor, is_grantable) AS (
  SELECT 'relation'::text, n.nspname::text || '.' || c.relname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
    CROSS JOIN LATERAL pg_catalog.aclexplode(c.relacl) x WHERE x.grantee IN (SELECT oid FROM api)
  UNION ALL
  SELECT 'column', c.oid::pg_catalog.regclass::text || '.' || a.attname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_attribute a JOIN pg_catalog.pg_class c ON c.oid = a.attrelid
    CROSS JOIN LATERAL pg_catalog.aclexplode(a.attacl) x WHERE x.grantee IN (SELECT oid FROM api)
  UNION ALL
  SELECT 'schema', n.nspname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_namespace n CROSS JOIN LATERAL pg_catalog.aclexplode(n.nspacl) x
   WHERE x.grantee IN (SELECT oid FROM api)
  UNION ALL
  SELECT 'database', d.datname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_database d CROSS JOIN LATERAL pg_catalog.aclexplode(d.datacl) x
   WHERE x.grantee IN (SELECT oid FROM api)
  UNION ALL
  SELECT 'routine', p.oid::pg_catalog.regprocedure::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_proc p CROSS JOIN LATERAL pg_catalog.aclexplode(p.proacl) x
   WHERE x.grantee IN (SELECT oid FROM api)
  UNION ALL
  SELECT 'type', t.oid::pg_catalog.regtype::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_type t CROSS JOIN LATERAL pg_catalog.aclexplode(t.typacl) x
   WHERE x.grantee IN (SELECT oid FROM api)
  UNION ALL
  SELECT 'language', l.lanname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_language l CROSS JOIN LATERAL pg_catalog.aclexplode(l.lanacl) x
   WHERE x.grantee IN (SELECT oid FROM api)
  UNION ALL
  SELECT 'tablespace', s.spcname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_tablespace s CROSS JOIN LATERAL pg_catalog.aclexplode(s.spcacl) x
   WHERE x.grantee IN (SELECT oid FROM api)
  UNION ALL
  SELECT 'large_object', lo.oid::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_largeobject_metadata lo CROSS JOIN LATERAL pg_catalog.aclexplode(lo.lomacl) x
   WHERE x.grantee IN (SELECT oid FROM api)
  UNION ALL
  SELECT 'parameter', pa.parname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_parameter_acl pa CROSS JOIN LATERAL pg_catalog.aclexplode(pa.paracl) x
   WHERE x.grantee IN (SELECT oid FROM api)
  UNION ALL
  SELECT 'default_acl', da.oid::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_default_acl da CROSS JOIN LATERAL pg_catalog.aclexplode(da.defaclacl) x
   WHERE x.grantee IN (SELECT oid FROM api)),
exp_acl(kind, obj, priv) AS (
  SELECT 'relation'::text, e.rel, 'SELECT'::text FROM exp_rel e
  UNION ALL SELECT 'schema', s.nsp, 'USAGE' FROM (VALUES ('platform'), ('football')) s(nsp)
  UNION ALL SELECT 'database', 'sportstats_ingest_trial', 'CONNECT'),
checks(ord, check_name, ok, detail) AS (
  SELECT 1, 'target_identity',
         pg_catalog.current_database() = 'sportstats_ingest_trial'
           AND current_user = 'sportstats_test' AND session_user = 'sportstats_test'
           AND pg_catalog.current_setting('server_version_num')::int BETWEEN 170000 AND 179999
           AND NOT pg_catalog.pg_is_in_recovery()
           AND (SELECT count(*) FROM api) = 1,
         'database sportstats_ingest_trial, run as sportstats_test, PG17 only, not in recovery, the role exists; observed database='
           || pg_catalog.current_database()
  UNION ALL SELECT 2, 'read_only_transaction',
         pg_catalog.current_setting('transaction_read_only') = 'on',
         'operator must wrap in BEGIN TRANSACTION READ ONLY ... ROLLBACK'
  UNION ALL SELECT 3, 'database_identity',
         EXISTS (SELECT 1 FROM this_db t
                  WHERE t.datdba IN (SELECT oid FROM op) AND t.datacl IS NOT NULL
                    AND pg_catalog.shobj_description(t.oid, 'pg_database') = 'sportstats-p5-disposable:' || t.datname)
           AND NOT EXISTS (SELECT 1 FROM this_db t CROSS JOIN LATERAL pg_catalog.aclexplode(t.datacl) x WHERE x.grantee = 0),
         'owner sportstats_test; P5 marker comment for this name; explicit ACL with no PUBLIC entry'
  UNION ALL SELECT 4, 'role_attributes_exact',
         EXISTS (SELECT 1 FROM api r WHERE r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole
                    AND NOT r.rolreplication AND NOT r.rolbypassrls AND NOT r.rolinherit AND r.rolconnlimit = 5
                    AND r.rolvaliduntil IS NULL AND r.rolconfig IS NULL)
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_db_role_setting s WHERE s.setrole IN (SELECT oid FROM api)),
         'LOGIN, CONNECTION LIMIT 5; not SUPERUSER/CREATEDB/CREATEROLE/REPLICATION/BYPASSRLS; NOINHERIT; no VALID UNTIL, no settings'
  UNION ALL SELECT 5, 'no_role_memberships',
         (SELECT count(*) FROM api) = 1
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m
                            WHERE m.roleid IN (SELECT oid FROM api) OR m.member IN (SELECT oid FROM api)
                               OR m.grantor IN (SELECT oid FROM api)),
         'no pg_auth_members row in either direction'
  UNION ALL SELECT 6, 'database_privileges_effective',
         EXISTS (SELECT 1 FROM api a CROSS JOIN this_db t
                  WHERE pg_catalog.has_database_privilege(a.oid, t.oid, 'CONNECT')
                    AND NOT pg_catalog.has_database_privilege(a.oid, t.oid, 'TEMPORARY, CREATE'))
           AND NOT EXISTS (SELECT 1 FROM api a CROSS JOIN pg_catalog.pg_database d
                            WHERE d.datname = 'sportstats_commit_probe'
                              AND pg_catalog.has_database_privilege(a.oid, d.oid, 'CONNECT, TEMPORARY, CREATE')),
         'trial database: CONNECT true, TEMPORARY and CREATE false; sportstats_commit_probe, if it exists: nothing'
  UNION ALL SELECT 7, 'schema_privileges_effective',
         EXISTS (SELECT 1 FROM api a
                  WHERE pg_catalog.has_schema_privilege(a.oid, 'platform', 'USAGE')
                    AND pg_catalog.has_schema_privilege(a.oid, 'football', 'USAGE'))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n CROSS JOIN api a
                            WHERE n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema'
                              AND pg_catalog.has_schema_privilege(a.oid, n.oid, 'CREATE')),
         'USAGE on platform and football; CREATE on no non-system schema, including public'
  UNION ALL SELECT 8, 'relation_privileges_exact',
         (SELECT count(*) FROM rels WHERE listed) = 7
           AND (SELECT count(*) FROM rel_priv) = (SELECT count(*) FROM rels)
           AND NOT EXISTS (SELECT 1 FROM rel_priv WHERE ok IS NOT TRUE),
         'SELECT only, on exactly the 7 listed relations; nothing on any other relation, migration history included; relations checked='
           || (SELECT count(*) FROM rels)::text || ' failing='
           || coalesce((SELECT string_agg(nsp || '.' || rel, ' ' ORDER BY nsp, rel) FROM rel_priv WHERE ok IS NOT TRUE), '')
  UNION ALL SELECT 9, 'no_sequence_or_function_privileges',
         (SELECT count(*) FROM api) = 1
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                      CROSS JOIN api a
                      WHERE n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema' AND c.relkind = 'S'
                        AND pg_catalog.has_sequence_privilege(a.oid, c.oid, 'USAGE, SELECT, UPDATE'))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_proc f JOIN pg_catalog.pg_namespace n ON n.oid = f.pronamespace
                      CROSS JOIN api a
                      WHERE n.nspname IN ('platform', 'football')
                        AND pg_catalog.has_function_privilege(a.oid, f.oid, 'EXECUTE')),
         'no sequence privilege in any non-system schema; no function EXECUTE in platform or football'
  UNION ALL SELECT 10, 'explicit_acl_entries_exact',
         NOT EXISTS (SELECT kind, obj, priv FROM exp_acl EXCEPT SELECT kind, obj, priv FROM act_acl)
           AND NOT EXISTS (SELECT kind, obj, priv FROM act_acl EXCEPT SELECT kind, obj, priv FROM exp_acl)
           AND (SELECT count(*) FROM act_acl) = 10
           AND NOT EXISTS (SELECT 1 FROM act_acl WHERE is_grantable OR grantor NOT IN (SELECT oid FROM op)),
         'explicit grants: exactly 10 (7 SELECT, 2 USAGE, 1 CONNECT); database grants are read cluster-wide; grantor '
           || 'sportstats_test, none grantable; observed=' || (SELECT count(*) FROM act_acl)::text
           || ' missing=' || coalesce((SELECT string_agg(kind || ':' || obj || ':' || priv, ' ' ORDER BY kind, obj, priv)
                FROM (SELECT kind, obj, priv FROM exp_acl EXCEPT SELECT kind, obj, priv FROM act_acl) m), '')
           || ' extra=' || coalesce((SELECT string_agg(kind || ':' || obj || ':' || priv, ' ' ORDER BY kind, obj, priv)
                FROM (SELECT kind, obj, priv FROM act_acl EXCEPT SELECT kind, obj, priv FROM exp_acl) m), '')
  UNION ALL SELECT 11, 'owns_nothing_cluster_wide',
         (SELECT count(*) FROM api) = 1
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s
                            WHERE s.refclassid = 'pg_catalog.pg_authid'::pg_catalog.regclass
                              AND s.refobjid IN (SELECT oid FROM api) AND s.deptype <> 'a')
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_default_acl da WHERE da.defaclrole IN (SELECT oid FROM api)),
         'the only shared dependencies of the role are ACL entries: it owns no object in any database and has no default privileges'
  UNION ALL SELECT 12, 'privileges_in_trial_only',
         (SELECT count(*) FROM api) = 1
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s CROSS JOIN this_db t
                            WHERE s.refclassid = 'pg_catalog.pg_authid'::pg_catalog.regclass
                              AND s.refobjid IN (SELECT oid FROM api)
                              AND NOT (s.dbid = t.oid
                                OR (s.dbid = 0 AND s.classid = 'pg_catalog.pg_database'::pg_catalog.regclass
                                    AND s.objid = t.oid))),
         'no explicit privilege in or on any database other than the trial database'
)
SELECT ord AS check_id, check_name AS name, CASE WHEN ok IS TRUE THEN 'PASS' ELSE 'FAIL' END AS status, detail
FROM checks
UNION ALL
SELECT 99, 'OVERALL',
       CASE WHEN count(*) FILTER (WHERE ok IS TRUE) = 12 AND count(*) = 12 THEN 'PASS' ELSE 'FAIL' END,
       'PASS only if exactly 12 check rows exist and all 12 are PASS'
FROM checks
ORDER BY 1;
