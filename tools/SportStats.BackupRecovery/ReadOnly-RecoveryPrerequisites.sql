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

-- Protected inventory only. This file never generates or executes prerequisite
-- DDL. Operator must derive and approve private restore-prerequisites.sql.
SELECT jsonb_build_object('kind','header','key','format','value','sportstats-prerequisites-v1');
SELECT jsonb_build_object('kind','section','key',s,'value',true)
FROM unnest(ARRAY['database','capacity','extension','collation','relation']) s ORDER BY s COLLATE "C";
-- Reject unsupported objects before producing a certifiable inventory.
DO $guard$
BEGIN
 IF EXISTS (SELECT 1 FROM pg_namespace WHERE nspname NOT IN ('platform','football','public','information_schema') AND left(nspname,3)<>'pg_')
 OR EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
   WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND left(n.nspname,3)<>'pg_'
   AND (n.nspname NOT IN ('platform','football') OR c.relkind NOT IN ('r','i','S') OR c.relrowsecurity OR c.relforcerowsecurity OR c.relispartition))
 OR EXISTS (SELECT 1 FROM pg_inherits)
 OR EXISTS (SELECT 1 FROM pg_largeobject_metadata)
 OR EXISTS (SELECT 1 FROM pg_foreign_server)
 OR EXISTS (SELECT 1 FROM pg_publication)
 -- Read only the public, nonsecret identity column; never subconninfo.
 OR EXISTS (SELECT 1 FROM pg_subscription WHERE oid IS NOT NULL)
 OR EXISTS (SELECT 1 FROM pg_event_trigger)
 OR EXISTS (SELECT 1 FROM pg_seclabel)
 OR EXISTS (SELECT 1 FROM pg_shseclabel)
 OR EXISTS (SELECT 1 FROM pg_extension WHERE extname<>'plpgsql')
 OR EXISTS (SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema')
 OR EXISTS (SELECT 1 FROM pg_trigger WHERE NOT tgisinternal)
 OR EXISTS (SELECT 1 FROM pg_rewrite WHERE rulename<>'_RETURN')
 OR EXISTS (SELECT 1 FROM pg_policy)
 OR EXISTS (SELECT 1 FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND
   NOT (t.typtype='c' AND EXISTS(SELECT 1 FROM pg_class c WHERE c.oid=t.typrelid AND c.relkind='r'))
   AND NOT (t.typcategory='A' AND EXISTS(SELECT 1 FROM pg_type base JOIN pg_class c ON c.oid=base.typrelid WHERE base.oid=t.typelem AND base.typtype='c' AND c.relkind='r')))
 OR EXISTS (SELECT 1 FROM pg_collation c JOIN pg_namespace n ON n.oid=c.collnamespace WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema')
 OR EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
   WHERE n.nspname IN ('platform','football') AND c.reltablespace<>0)
 OR EXISTS (SELECT 1 FROM pg_database d JOIN pg_tablespace t ON t.oid=d.dattablespace WHERE d.datname=current_database() AND t.spcname<>'pg_default')
 OR EXISTS (SELECT 1 FROM pg_db_role_setting WHERE setdatabase IN (0,(SELECT oid FROM pg_database WHERE datname=current_database())))
 OR EXISTS (SELECT 1 FROM pg_database d WHERE d.datname=current_database()
   AND d.datcollversion IS DISTINCT FROM pg_database_collation_actual_version(d.oid))
 OR EXISTS (SELECT 1 FROM pg_collation co WHERE co.oid IN
   (SELECT a.attcollation FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid
    JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname IN ('platform','football')
    AND a.attnum>0 AND NOT a.attisdropped AND a.attcollation<>0)
   AND co.collversion IS DISTINCT FROM pg_collation_actual_version(co.oid))
 THEN RAISE EXCEPTION 'Recovery unsupported prerequisite coverage'; END IF;
END
$guard$;
SELECT jsonb_build_object('kind','record','key','database/<database>','value',
 jsonb_build_object('owner',pg_get_userbyid(d.datdba),'encoding',pg_encoding_to_char(d.encoding),
 'provider',d.datlocprovider,'collate',d.datcollate,'ctype',d.datctype,'locale',d.datlocale,
 'icu_rules',d.daticurules,'recorded_collation_version',d.datcollversion,
 'actual_collation_version',pg_database_collation_actual_version(d.oid),
 'tablespace',t.spcname,'connection_limit',d.datconnlimit,'allow_connections',d.datallowconn))
FROM pg_database d JOIN pg_tablespace t ON t.oid=d.dattablespace WHERE d.datname=current_database();
-- Sizes are planning observations, not source/restore equality records. Allow
-- archive overhead, decompression, index build workspace, tmpfs and daemon RAM.
SELECT jsonb_build_object('kind','record','key','capacity/database-bytes','value',pg_database_size(current_database())::text);
SELECT format('SELECT jsonb_build_object(''kind'',''record'',''key'',%L,''value'',count(*)::text) FROM %I.%I;',
 'capacity/rows/'||n.nspname||'.'||c.relname,n.nspname,c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname IN ('platform','football') AND c.relkind='r'
ORDER BY n.nspname COLLATE "C",c.relname COLLATE "C"
\gexec
SELECT jsonb_build_object('kind','record','key','extension/'||e.extname,'value',
 jsonb_build_object('version',e.extversion,'schema',n.nspname,'owner',pg_get_userbyid(e.extowner)))
FROM pg_extension e JOIN pg_namespace n ON n.oid=e.extnamespace ORDER BY e.extname COLLATE "C";
SELECT jsonb_build_object('kind','record','key','collation/'||n.nspname||'.'||c.collname,'value',
 jsonb_build_object('provider',c.collprovider,'deterministic',c.collisdeterministic,'encoding',c.collencoding,
 'collate',c.collcollate,'ctype',c.collctype,'locale',c.colllocale,'icu_rules',c.collicurules,
 'version',c.collversion,'actual_version',pg_collation_actual_version(c.oid)))
FROM pg_collation c JOIN pg_namespace n ON n.oid=c.collnamespace
WHERE c.oid IN (SELECT attcollation FROM pg_attribute a JOIN pg_class r ON r.oid=a.attrelid JOIN pg_namespace rn ON rn.oid=r.relnamespace WHERE rn.nspname IN ('platform','football') AND a.attnum>0 AND NOT a.attisdropped AND a.attcollation<>0)
ORDER BY n.nspname COLLATE "C",c.collname COLLATE "C";
SELECT jsonb_build_object('kind','record','key','relation/'||n.nspname||'.'||c.relname,'value',
 jsonb_build_object('kind',c.relkind,'owner',pg_get_userbyid(c.relowner),'rls',c.relrowsecurity,
 'force_rls',c.relforcerowsecurity,'persistence',c.relpersistence,'replica_identity',c.relreplident,
 'options',c.reloptions,'toast_options',(SELECT tc.reloptions FROM pg_class tc WHERE tc.oid=c.reltoastrelid),'access_method',am.amname))
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace LEFT JOIN pg_am am ON am.oid=c.relam
WHERE n.nspname IN ('platform','football') ORDER BY n.nspname COLLATE "C",c.relname COLLATE "C";
SELECT jsonb_build_object('kind','end','key','format','value','sportstats-prerequisites-v1');
ROLLBACK;

