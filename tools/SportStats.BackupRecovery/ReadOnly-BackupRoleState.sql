\set ON_ERROR_STOP on
\set QUIET on
\set VERBOSITY sqlstate
\set SHOW_CONTEXT never
\pset format unaligned
\pset tuples_only on
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL search_path = pg_catalog;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
DO $target$
BEGIN
 IF current_database()<>'sportstats_test' OR current_user<>session_user OR current_user NOT IN ('postgres','sportstats_backup')
 OR current_setting('server_version_num')::int<>180006
 OR current_setting('server_encoding')<>'UTF8'
 OR inet_server_addr() IS DISTINCT FROM '127.0.0.1'::inet OR inet_server_port() IS DISTINCT FROM 5432
 OR (SELECT system_identifier::text FROM pg_control_system())<>'7695811824955025708'
 THEN RAISE EXCEPTION 'Backup role verification target rejected'; END IF;
END
$target$;
\set backup_role_require_reads true
\ir BackupRole-Contract.sql
-- Counts reveal the cluster-level PUBLIC access limitation without listing DB names.
SELECT 'BACKUP_ROLE_OTHER_DATABASE_CONNECT_COUNT='||count(*)::text FROM pg_database
 WHERE datname<>current_database() AND datallowconn AND has_database_privilege('sportstats_backup',oid,'CONNECT');
SELECT 'BACKUP_ROLE_OTHER_DATABASE_TEMP_COUNT='||count(*)::text FROM pg_database
 WHERE datname<>current_database() AND datallowconn AND has_database_privilege('sportstats_backup',oid,'TEMPORARY');
SELECT 'BACKUP_ROLE_STATE_PASS';
ROLLBACK;
