\set ON_ERROR_STOP on
\set QUIET on
\set VERBOSITY sqlstate
\set SHOW_CONTEXT never
\pset format unaligned
\pset tuples_only on
\encoding UTF8
-- Required nonsecret psql variables: expected_role, expected_system_identifier.
-- Source must be TCP loopback:5432; restored collector must use Unix socket.
-- Supervisor retains the private interactive prompt; SQLSTATE-only diagnostics
-- and protected stdout avoid printing catalog names or database contents.
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL search_path = pg_catalog;
SET LOCAL statement_timeout = '60s';
SET LOCAL lock_timeout = '5s';
SET LOCAL timezone = 'UTC';
SET LOCAL datestyle = 'ISO, YMD';
SET LOCAL row_security = off;
SELECT current_user = :'expected_role'
 AND session_user = :'expected_role'
 AND current_setting('server_version_num')::int = 180006
 AND current_setting('server_encoding') = 'UTF8'
 AND (SELECT system_identifier::text FROM pg_control_system()) = :'expected_system_identifier'
 AND ((current_database()='sportstats_test' AND inet_server_addr() = '127.0.0.1'::inet AND inet_server_port()=5432)
 OR (current_database()='restore_verify' AND inet_server_addr() IS NULL))
 AS recovery_target_ok \gset
\if :recovery_target_ok
\else
\quit 3
\endif

-- Minimum dump privileges: CONNECT; USAGE on every included schema; SELECT on
-- every table/sequence and large object. No ownership, CREATE, TEMP, DML or
-- migration grants required. ACCESS SHARE locks follow table SELECT.
-- RLS needs superuser/BYPASSRLS or owner without FORCE RLS; pg_dump uses
-- row_security=off. This workflow rejects RLS and large objects altogether.
-- Extra workflow privilege: EXECUTE pg_catalog.pg_control_system() for identity.
-- pg_database_size(current_database()) requires CONNECT; no pg_monitor assumed.
SELECT jsonb_build_object('kind','header','key','format','value','sportstats-privileges-v1');
SELECT jsonb_build_object('kind','section','key','result','value',true);
SELECT has_database_privilege(current_database(),'CONNECT')
 AND NOT EXISTS (
 SELECT 1 FROM pg_namespace n WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema'
 AND NOT has_schema_privilege(n.oid,'USAGE'))
 AND NOT EXISTS (
 SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema'
 AND ((c.relkind IN ('r','p','v','m','f') AND NOT has_table_privilege(c.oid,'SELECT'))
 OR (c.relkind='S' AND NOT has_sequence_privilege(c.oid,'SELECT'))))
 AND NOT EXISTS (SELECT 1 FROM pg_largeobject_metadata WHERE NOT has_largeobject_privilege(oid,'SELECT'))
 AND NOT EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND (c.relrowsecurity OR c.relforcerowsecurity))
 AND NOT EXISTS (SELECT 1 FROM pg_largeobject_metadata)
 AS backup_privileges_ok \gset
\if :backup_privileges_ok
SELECT jsonb_build_object('kind','record','key','result/minimum-dump-and-workflow-coverage','value',true);
\else
-- Intentionally fixed diagnostic; no object, role, row or credential details.
\quit 4
\endif
SELECT jsonb_build_object('kind','end','key','format','value','sportstats-privileges-v1');
ROLLBACK;

