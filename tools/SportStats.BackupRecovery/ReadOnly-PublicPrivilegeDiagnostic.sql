\set ON_ERROR_STOP on
\set QUIET on
\set VERBOSITY sqlstate
\set SHOW_CONTEXT never
\pset format unaligned
\pset tuples_only on
\pset fieldsep '|'
-- Offline-reviewed diagnostic only. Execute solely through the approved operator procedure.
-- The four conflict predicates deliberately match ReadOnly-BackupRoleEligibility.sql.
-- PUBLIC TEMPORARY is accepted under Option A and is not a conflict.
-- No role membership expansion: PUBLIC is exactly ACL grantee OID zero.
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL search_path = pg_catalog;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SET LOCAL idle_in_transaction_session_timeout = '15s';
DO $target$
BEGIN
 IF current_database()<>'sportstats_test' OR current_user<>'postgres' OR session_user<>'postgres'
 OR current_setting('server_version_num')::int<>180006 OR current_setting('server_encoding')<>'UTF8'
 OR inet_server_addr() IS DISTINCT FROM '127.0.0.1'::inet OR inet_server_port() IS DISTINCT FROM 5432
 OR (SELECT system_identifier::text FROM pg_control_system())<>'7695811824955025708'
 OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname=current_user AND rolsuper)
 OR current_setting('transaction_read_only')<>'on'
 OR current_setting('transaction_isolation')<>'repeatable read'
 THEN RAISE EXCEPTION USING ERRCODE='P2901', MESSAGE='Diagnostic target rejected'; END IF;
END
$target$;
-- Reject overflow before emitting any conflict data. The repeated query below
-- observes the same catalog snapshot; keep both predicates identical.
DO $bound$
DECLARE conflict_count bigint;
BEGIN
 WITH conflicts AS (
 SELECT 'DATABASE'::text AS category, d.oid AS object_oid, 0::smallint AS attnum, x.privilege_type, x.is_grantable
 FROM pg_database d CROSS JOIN LATERAL aclexplode(COALESCE(d.datacl,acldefault('d',d.datdba))) x
 WHERE d.datname=current_database() AND x.grantee=0 AND x.privilege_type='CREATE'
 UNION ALL
 SELECT 'SCHEMA', n.oid, 0::smallint, x.privilege_type, x.is_grantable
 FROM pg_namespace n CROSS JOIN LATERAL aclexplode(COALESCE(n.nspacl,acldefault('n',n.nspowner))) x
 WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND x.grantee=0 AND x.privilege_type='CREATE'
 UNION ALL
 SELECT 'RELATION', c.oid, 0::smallint, x.privilege_type, x.is_grantable
 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace CROSS JOIN LATERAL aclexplode(c.relacl) x
 WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND x.grantee=0
 AND (x.is_grantable OR x.privilege_type IN ('INSERT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER','MAINTAIN','USAGE'))
 UNION ALL
 SELECT 'COLUMN', c.oid, a.attnum, x.privilege_type, x.is_grantable
 FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 CROSS JOIN LATERAL aclexplode(a.attacl) x WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema'
 AND x.grantee=0 AND (x.is_grantable OR x.privilege_type IN ('INSERT','UPDATE','REFERENCES'))
 ) SELECT count(*) INTO conflict_count FROM (SELECT 1 FROM conflicts LIMIT 1001) bounded;
 IF conflict_count>1000 THEN
 RAISE EXCEPTION USING ERRCODE='P2903', MESSAGE='Diagnostic output bound exceeded';
 END IF;
END
$bound$;
WITH conflicts AS (
 SELECT 'DATABASE'::text AS category, d.oid AS object_oid, 0::smallint AS attnum, x.privilege_type, x.is_grantable
 FROM pg_database d CROSS JOIN LATERAL aclexplode(COALESCE(d.datacl,acldefault('d',d.datdba))) x
 WHERE d.datname=current_database() AND x.grantee=0 AND x.privilege_type='CREATE'
 UNION ALL
 SELECT 'SCHEMA', n.oid, 0::smallint, x.privilege_type, x.is_grantable
 FROM pg_namespace n CROSS JOIN LATERAL aclexplode(COALESCE(n.nspacl,acldefault('n',n.nspowner))) x
 WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND x.grantee=0 AND x.privilege_type='CREATE'
 UNION ALL
 SELECT 'RELATION', c.oid, 0::smallint, x.privilege_type, x.is_grantable
 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace CROSS JOIN LATERAL aclexplode(c.relacl) x
 WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND x.grantee=0
 AND (x.is_grantable OR x.privilege_type IN ('INSERT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER','MAINTAIN','USAGE'))
 UNION ALL
 SELECT 'COLUMN', c.oid, a.attnum, x.privilege_type, x.is_grantable
 FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 CROSS JOIN LATERAL aclexplode(a.attacl) x WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema'
 AND x.grantee=0 AND (x.is_grantable OR x.privilege_type IN ('INSERT','UPDATE','REFERENCES'))
), output AS (
 SELECT 0 AS sort_group, category, object_oid, attnum, privilege_type, is_grantable,
 'PUBLIC_PRIVILEGE_DIAGNOSTIC_CONFLICT|' || category || '|' || object_oid::text || '|' || attnum::text || '|' ||
 CASE WHEN privilege_type IN ('CREATE','SELECT','INSERT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER','MAINTAIN','USAGE')
 THEN privilege_type ELSE 'OTHER' END || '|' || CASE WHEN is_grantable THEN 't' ELSE 'f' END AS line
 FROM conflicts
 UNION ALL
 SELECT 1, '', 0::oid, 0::smallint, '', false, 'PUBLIC_PRIVILEGE_DIAGNOSTIC_TOTAL|' || count(*)::text FROM conflicts
)
SELECT line FROM output ORDER BY sort_group, category, object_oid, attnum, privilege_type, is_grantable;
ROLLBACK;
-- Completion is emitted only after successful rollback, including for zero conflicts.
SELECT 'PUBLIC_PRIVILEGE_DIAGNOSTIC_COMPLETE';
