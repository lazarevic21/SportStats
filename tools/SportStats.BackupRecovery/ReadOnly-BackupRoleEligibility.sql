\set ON_ERROR_STOP on
\set QUIET on
\set VERBOSITY sqlstate
\set SHOW_CONTEXT never
\pset format unaligned
\pset tuples_only on
-- Administrator-only pre-provisioning eligibility; no role is created here.
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL search_path = pg_catalog;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
DO $eligibility$
BEGIN
 IF current_database()<>'sportstats_test' OR current_user<>'postgres' OR session_user<>'postgres'
 OR current_setting('server_version_num')::int<>180006 OR current_setting('server_encoding')<>'UTF8'
 OR inet_server_addr() IS DISTINCT FROM '127.0.0.1'::inet OR inet_server_port() IS DISTINCT FROM 5432
 OR (SELECT system_identifier::text FROM pg_control_system())<>'7695811824955025708'
 OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname=current_user AND rolsuper)
 THEN RAISE EXCEPTION USING ERRCODE='P2901', MESSAGE='Backup role eligibility target rejected'; END IF;
 -- Inherited PUBLIC TEMPORARY is accepted; permanent CREATE remains prohibited.
 IF EXISTS (SELECT 1 FROM pg_database d CROSS JOIN LATERAL aclexplode(COALESCE(d.datacl,acldefault('d',d.datdba))) x
  WHERE d.datname=current_database() AND x.grantee=0 AND x.privilege_type='CREATE')
 OR EXISTS (SELECT 1 FROM pg_namespace n CROSS JOIN LATERAL aclexplode(COALESCE(n.nspacl,acldefault('n',n.nspowner))) x
  WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND x.grantee=0 AND x.privilege_type='CREATE')
 OR EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace CROSS JOIN LATERAL aclexplode(c.relacl) x
  WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND x.grantee=0
  AND (x.is_grantable OR x.privilege_type IN ('INSERT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER','MAINTAIN','USAGE')))
 OR EXISTS (SELECT 1 FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
  CROSS JOIN LATERAL aclexplode(a.attacl) x WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema'
  AND x.grantee=0 AND (x.is_grantable OR x.privilege_type IN ('INSERT','UPDATE','REFERENCES')))
 THEN RAISE EXCEPTION USING ERRCODE='P2902', MESSAGE='Backup role PUBLIC eligibility rejected'; END IF;
END
$eligibility$;
SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname='sportstats_backup') AS backup_role_exists \gset
\if :backup_role_exists
\set backup_role_require_reads false
\ir BackupRole-Contract.sql
SELECT 'BACKUP_ROLE_ELIGIBILITY_PASS_EXISTING_PROFILE';
\else
SELECT 'BACKUP_ROLE_ELIGIBILITY_PASS_ROLE_ABSENT';
\endif
-- A pass is not permission to create the role or a full backup-readiness audit.
ROLLBACK;
