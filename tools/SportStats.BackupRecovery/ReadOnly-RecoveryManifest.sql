\set ON_ERROR_STOP on
\set QUIET on
\set VERBOSITY sqlstate
\set SHOW_CONTEXT never
\pset format unaligned
\pset tuples_only on
\encoding UTF8
-- Requires an explicitly pinned psql connection, private output file and stopped
-- writers. No source rows are emitted, but digests remain protected evidence.
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL search_path = pg_catalog;
SET LOCAL statement_timeout = '60s';
SET LOCAL lock_timeout = '5s';
SET LOCAL timezone = 'UTC';
SET LOCAL datestyle = 'ISO, YMD';
SET LOCAL intervalstyle = 'iso_8601';
SET LOCAL extra_float_digits = 3;
SET LOCAL bytea_output = 'hex';
SET LOCAL row_security = off;
SELECT current_user = :'expected_role' AND session_user = :'expected_role'
 AND (SELECT system_identifier::text FROM pg_control_system()) = :'expected_system_identifier'
 AND ((current_database()='sportstats_test' AND inet_server_addr()='127.0.0.1'::inet AND inet_server_port()=5432)
 OR (current_database()='restore_verify' AND inet_server_addr() IS NULL))
 AS recovery_target_ok \gset
\if :recovery_target_ok
\else
\quit 3
\endif
DO $guard$
DECLARE subject text; duplicates boolean;
BEGIN
 IF current_database() NOT IN ('sportstats_test','restore_verify')
 OR current_setting('server_version_num')::int <> 180006
 OR current_setting('server_encoding') <> 'UTF8'
 OR to_regclass('platform."__EFMigrationsHistory"') IS NULL
 OR to_regclass('platform.competition_external_ids') IS NULL
 OR to_regclass('platform.season_external_ids') IS NULL
 OR to_regclass('football.team_external_ids') IS NULL
 OR to_regclass('football.match_external_ids') IS NULL
 THEN RAISE EXCEPTION 'Recovery manifest target/version/required relation mismatch'; END IF;
 -- This collector covers the present simple application schema only. New user
 -- schemas, views, partitioning, foreign tables and custom types need a reviewed
 -- collector extension; never silently omit them or claim complete coverage.
 IF EXISTS (SELECT 1 FROM pg_namespace WHERE nspname NOT IN ('platform','football','public','information_schema') AND left(nspname,3)<>'pg_')
 OR EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
   WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname NOT LIKE 'pg_toast%'
   AND n.nspname NOT LIKE 'pg_temp%'
   AND (n.nspname NOT IN ('platform','football') OR c.relkind NOT IN ('r','i','S')))
 OR EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
   WHERE n.nspname IN ('platform','football') AND (c.relrowsecurity OR c.relforcerowsecurity OR c.relispartition))
 OR EXISTS (SELECT 1 FROM pg_inherits i JOIN pg_class c ON c.oid=i.inhrelid
   JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname IN ('platform','football'))
 OR EXISTS (SELECT 1 FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid
   JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_type t ON t.oid=a.atttypid
   JOIN pg_namespace tn ON tn.oid=t.typnamespace
   WHERE n.nspname IN ('platform','football') AND c.relkind='r' AND a.attnum>0 AND NOT a.attisdropped
   AND (tn.nspname <> 'pg_catalog' OR a.atttypid NOT IN
     ('uuid'::regtype,'text'::regtype,'varchar'::regtype,'int4'::regtype,'date'::regtype,'timestamptz'::regtype)))
 OR EXISTS (SELECT 1 FROM pg_largeobject_metadata)
 THEN RAISE EXCEPTION 'Recovery manifest unsupported object coverage; stop for review'; END IF;
 IF (SELECT array_agg("MigrationId" ORDER BY "MigrationId") FROM platform."__EFMigrationsHistory")
 IS DISTINCT FROM ARRAY['20261012165516_InitialCreate']::varchar(150)[]
 OR EXISTS (SELECT 1 FROM platform."__EFMigrationsHistory" WHERE "ProductVersion" IS DISTINCT FROM '10.0.12')
 THEN RAISE EXCEPTION 'Recovery manifest baseline history mismatch'; END IF;
 FOREACH subject IN ARRAY ARRAY['platform.competition_external_ids','platform.season_external_ids','football.team_external_ids','football.match_external_ids']
 LOOP
  EXECUTE format('SELECT EXISTS (SELECT 1 FROM %s GROUP BY "ProviderKey","IdentityScope","ExternalId" HAVING count(*)>1)',subject) INTO duplicates;
  IF duplicates THEN RAISE EXCEPTION 'Recovery manifest duplicate identities'; END IF;
 END LOOP;
 IF to_regclass('platform."UX_competition_external_ids_identity"') IS NOT NULL
 OR to_regclass('platform."UX_season_external_ids_identity"') IS NOT NULL
 OR to_regclass('football."UX_team_external_ids_identity"') IS NOT NULL
 OR to_regclass('football."UX_match_external_ids_identity"') IS NOT NULL
 THEN RAISE EXCEPTION 'Recovery manifest unexpected migrated baseline'; END IF;
END
$guard$;
SELECT jsonb_build_object('kind','header','key','format','value','sportstats-data-v2');
SELECT jsonb_build_object('kind','section','key',s,'value',true)
FROM unnest(ARRAY['counts','rows','columns','indexes','constraints','sequences']) s ORDER BY s COLLATE "C";
-- Exact table names and counts, followed by duplicate-preserving sorted SHA256
-- row digests. JSONB canonicalizes key order; settings above fix text encodings.
-- Every row and column participates, including history. This is a restore-only
-- baseline; a later migration comparison must separate its expected history row.
SELECT format('SELECT jsonb_build_object(''kind'',''record'',''key'',%L,''value'',count(*)::text) FROM %I.%I;',
 'counts/'||n.nspname||'.'||c.relname,n.nspname,c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname IN ('platform','football') AND c.relkind='r'
ORDER BY n.nspname COLLATE "C", c.relname COLLATE "C"
\gexec
SELECT format('SELECT jsonb_build_object(''kind'',''record'',''key'',%L||digest,''value'',true) FROM (SELECT encode(sha256(convert_to(to_jsonb(t)::text,''UTF8'')),''hex'') AS digest FROM %I.%I t) row_digests ORDER BY digest COLLATE "C";',
 'rows/'||n.nspname||'.'||c.relname||'/',n.nspname,c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname IN ('platform','football') AND c.relkind='r'
ORDER BY n.nspname COLLATE "C", c.relname COLLATE "C"
\gexec
-- Stable logical catalog subset, excluding OIDs, statistics and storage sizes.
SELECT jsonb_build_object('kind','record','key','columns/'||n.nspname||'.'||c.relname||'/'||a.attname,'value',jsonb_build_array(format_type(a.atttypid,a.atttypmod),a.attnotnull,a.attidentity,a.attgenerated,pg_get_expr(d.adbin,d.adrelid),cn.nspname||'.'||co.collname))
FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
LEFT JOIN pg_collation co ON co.oid=a.attcollation LEFT JOIN pg_namespace cn ON cn.oid=co.collnamespace
WHERE n.nspname IN ('platform','football') AND c.relkind='r' AND a.attnum>0 AND NOT a.attisdropped
ORDER BY n.nspname COLLATE "C",c.relname COLLATE "C",a.attname COLLATE "C";
SELECT jsonb_build_object('kind','record','key','indexes/'||n.nspname||'.'||c.relname,'value',jsonb_build_array(pg_get_indexdef(i.indexrelid),i.indisunique,i.indisvalid,i.indisready,i.indislive,i.indimmediate))
FROM pg_index i JOIN pg_class c ON c.oid=i.indexrelid JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname IN ('platform','football') ORDER BY n.nspname COLLATE "C",c.relname COLLATE "C";
-- NOT NULL names can be regenerated on restore; identify these by definition,
-- preserving multiplicity and all enforcement/inheritance flags.
SELECT line FROM (SELECT jsonb_build_object('kind','record','key','constraints/'||n.nspname||'.'||c.relname||'/'||CASE WHEN k.contype='n' THEN pg_get_constraintdef(k.oid) ELSE k.conname::text END,'value',jsonb_build_array(pg_get_constraintdef(k.oid),k.convalidated,k.conenforced,k.condeferrable,k.condeferred,k.conislocal,k.coninhcount,k.connoinherit,k.conparentid<>0)) AS line
FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname IN ('platform','football')) lines ORDER BY line::text COLLATE "C";
SELECT format('SELECT jsonb_build_object(''kind'',''record'',''key'',%L,''value'',jsonb_build_array(last_value::text,is_called)) FROM %I.%I;',
 'sequences/'||n.nspname||'.'||c.relname,n.nspname,c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname IN ('platform','football') AND c.relkind='S'
ORDER BY n.nspname COLLATE "C",c.relname COLLATE "C"
\gexec
SELECT jsonb_build_object('kind','end','key','format','value','sportstats-data-v2');
ROLLBACK;
