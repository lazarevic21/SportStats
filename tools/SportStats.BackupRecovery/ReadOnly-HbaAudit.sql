\set ON_ERROR_STOP on
\set QUIET on
\set VERBOSITY sqlstate
\set SHOW_CONTEXT never
\pset format unaligned
\pset tuples_only on
-- Observation only: never certifies effective authentication or provisioning readiness.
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
 OR EXISTS (SELECT 1 FROM pg_roles WHERE rolname='sportstats_backup')
 OR current_setting('transaction_read_only')<>'on'
 OR current_setting('transaction_isolation')<>'repeatable read'
 THEN RAISE EXCEPTION USING ERRCODE='P2911', MESSAGE='HBA audit target rejected'; END IF;
END
$target$;
-- A repeatable-read transaction does not freeze files. Read this filesystem-backed
-- view once, then derive all observations and bounds from its materialized result.
-- It describes current parsed files, not necessarily the last loaded HBA state.
-- Never emit paths, token names, authentication options (which may contain secrets),
-- or parser error text. Source IDs are observation-local, not persistent identities.
WITH r AS MATERIALIZED (
 SELECT * FROM pg_hba_file_rules LIMIT 257
), stats AS (
 SELECT count(*) AS total,
 count(*)=count(DISTINCT rule_number)
 AND count(*)=max(rule_number) AND min(rule_number)=1
 AND bool_and(COALESCE(error IS NULL AND rule_number>0 AND line_number>0
  AND file_name IS NOT NULL AND file_name<>''
  AND type IN ('local','host','hostssl','hostnossl','hostgssenc','hostnogssenc')
  AND cardinality(database)>0 AND cardinality(user_name)>0
  AND array_position(database,NULL) IS NULL AND array_position(user_name,NULL) IS NULL
  AND auth_method IS NOT NULL AND auth_method<>''
  AND (type='local' OR address IS NOT NULL),false)) AS valid
 FROM r
), classified AS (
 SELECT rule_number, dense_rank() OVER (ORDER BY file_name COLLATE "C") AS source_id,
 line_number, type,
 CASE WHEN database=ARRAY['sportstats_test'] THEN 'TARGET'
  WHEN database=ARRAY['all'] THEN 'ALL'
  WHEN cardinality(database)=1 AND database[1] !~ '^[/+@]'
   AND database[1] NOT IN ('sameuser','samerole','samegroup','replication') THEN 'OTHER'
  ELSE 'COMPLEX' END AS dbclass,
 CASE WHEN user_name=ARRAY['sportstats_backup'] THEN 'TARGET'
  WHEN user_name=ARRAY['all'] THEN 'ALL'
  WHEN cardinality(user_name)=1 AND user_name[1] !~ '^[/+@]' THEN 'OTHER'
  ELSE 'COMPLEX' END AS userclass,
 CASE WHEN type='local' THEN 'LOCAL'
  WHEN address='127.0.0.1' AND netmask='255.255.255.255' THEN 'IPV4_LOOPBACK_EXACT'
  WHEN address='::1' AND netmask='ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff' THEN 'IPV6_LOOPBACK_EXACT'
  WHEN address='0.0.0.0' AND netmask='0.0.0.0' THEN 'IPV4_ANY'
  WHEN address='::' AND netmask='::' THEN 'IPV6_ANY'
  WHEN netmask IS NOT NULL THEN 'OTHER'
  ELSE 'COMPLEX' END AS addrclass,
 CASE auth_method WHEN 'scram-sha-256' THEN 'SCRAM' WHEN 'reject' THEN 'REJECT' ELSE 'OTHER' END AS authclass,
 CASE WHEN COALESCE(cardinality(options),0)=0 THEN 'NONE' ELSE 'PRESENT' END AS optionclass
 FROM r
), output AS (
 SELECT 0 AS sort_group, 0 AS rule_order,
 'HBA_SETTINGS|' || CASE WHEN current_setting('ssl')='on' THEN 't' ELSE 'f' END || '|' ||
 CASE WHEN current_setting('unix_socket_directories')<>'' THEN 't' ELSE 'f' END || '|' ||
 CASE WHEN current_setting('password_encryption')='scram-sha-256' THEN 't' ELSE 'f' END AS line
 UNION ALL
 SELECT 1, rule_number, 'HBA_RULE|' || rule_number::text || '|' || source_id::text || '|' || line_number::text || '|' ||
 type || '|' || dbclass || '|' || userclass || '|' || addrclass || '|' || authclass || '|' || optionclass FROM classified
 UNION ALL
 SELECT 2, 0, 'HBA_TOTAL|' || total::text FROM stats
 UNION ALL
 SELECT 3, 0, 'HBA_REVIEW_REQUIRED'
)
SELECT line FROM (
 SELECT sort_group,rule_order,line FROM output CROSS JOIN stats WHERE total BETWEEN 1 AND 256 AND valid IS TRUE
 UNION ALL
 SELECT 0,0,'HBA_INPUT_REJECTED' FROM stats WHERE total NOT BETWEEN 1 AND 256 OR valid IS DISTINCT FROM TRUE
) bounded_output ORDER BY sort_group,rule_order;
ROLLBACK;
-- Emitted only after successful rollback; REVIEW_REQUIRED remains mandatory.
SELECT 'HBA_AUDIT_COMPLETE';
