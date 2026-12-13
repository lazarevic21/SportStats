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

-- Must be paired with successful prerequisites + data manifest; unsupported
-- object classes fail there. No credential/authentication hashes are queried.
-- Reject role GUCs before emitting any records; custom GUC values can be secrets.
DO $guard$
BEGIN
 IF EXISTS (SELECT 1 FROM pg_roles WHERE cardinality(rolconfig)>0)
 THEN RAISE EXCEPTION 'Recovery unsupported role settings'; END IF;
END
$guard$;
SELECT jsonb_build_object('kind','header','key','format','value','sportstats-security-v1');
SELECT jsonb_build_object('kind','section','key',s,'value',true)
FROM unnest(ARRAY['schemas','acl','default-acl','roles','memberships','columns','constraints','indexes','sequences','triggers']) s ORDER BY s COLLATE "C";
SELECT jsonb_build_object('kind','record','key','schemas/'||nspname,'value',
 jsonb_build_object('owner',pg_get_userbyid(nspowner)))
FROM pg_namespace WHERE nspname IN ('platform','football','public') ORDER BY nspname COLLATE "C";
-- acldefault expands NULL ACLs. Empty ACLs remain empty: never conflate NULL
-- and '{}'. Include grantor, grantee, privilege and grant option per grant.
WITH objects AS (
 SELECT 'database/<database>' AS name, d.datdba AS owner, COALESCE(d.datacl,acldefault('d',d.datdba)) AS acl
 FROM pg_database d WHERE d.datname=current_database()
 UNION ALL SELECT 'schema/'||n.nspname,n.nspowner,COALESCE(n.nspacl,acldefault('n',n.nspowner))
 FROM pg_namespace n WHERE n.nspname IN ('platform','football','public')
 UNION ALL SELECT 'relation/'||n.nspname||'.'||c.relname,c.relowner,COALESCE(c.relacl,acldefault(CASE WHEN c.relkind='S' THEN 'S'::"char" ELSE 'r'::"char" END,c.relowner))
 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname IN ('platform','football') AND c.relkind IN ('r','S')
 UNION ALL SELECT 'column/'||n.nspname||'.'||c.relname||'.'||a.attname,c.relowner,a.attacl
 FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname IN ('platform','football') AND a.attnum>0 AND NOT a.attisdropped AND a.attacl IS NOT NULL
), lines AS (
 SELECT jsonb_build_object('kind','record','key','acl/'||o.name,'value',
 COALESCE((SELECT jsonb_agg(jsonb_build_object('grantor',pg_get_userbyid(x.grantor),'grantee',CASE WHEN x.grantee=0 THEN 'PUBLIC' ELSE pg_get_userbyid(x.grantee) END,'privilege',x.privilege_type,'grantable',x.is_grantable)
 ORDER BY pg_get_userbyid(x.grantor) COLLATE "C",CASE WHEN x.grantee=0 THEN 'PUBLIC' ELSE pg_get_userbyid(x.grantee) END COLLATE "C",x.privilege_type COLLATE "C",x.is_grantable)
 FROM aclexplode(o.acl) x),'[]'::jsonb)) AS line FROM objects o
) SELECT line FROM lines ORDER BY line::text COLLATE "C";
SELECT jsonb_build_object('kind','record','key','default-acl/'||pg_get_userbyid(d.defaclrole)||'/'||COALESCE(n.nspname,'<global>')||'/'||d.defaclobjtype,'value',
 COALESCE((SELECT jsonb_agg(jsonb_build_object('grantor',pg_get_userbyid(x.grantor),'grantee',CASE WHEN x.grantee=0 THEN 'PUBLIC' ELSE pg_get_userbyid(x.grantee) END,'privilege',x.privilege_type,'grantable',x.is_grantable)
 ORDER BY pg_get_userbyid(x.grantor) COLLATE "C",CASE WHEN x.grantee=0 THEN 'PUBLIC' ELSE pg_get_userbyid(x.grantee) END COLLATE "C",x.privilege_type COLLATE "C",x.is_grantable) FROM aclexplode(d.defaclacl) x),'[]'::jsonb))
FROM pg_default_acl d LEFT JOIN pg_namespace n ON n.oid=d.defaclnamespace
ORDER BY pg_get_userbyid(d.defaclrole) COLLATE "C",COALESCE(n.nspname,'<global>') COLLATE "C",d.defaclobjtype;
-- Relevant roles, recursively including the complete connected membership graph.
-- Role names and attributes are sensitive metadata, kept only in private files.
WITH RECURSIVE seed(oid) AS (
 SELECT datdba FROM pg_database WHERE datname=current_database()
 UNION SELECT nspowner FROM pg_namespace WHERE nspname IN ('platform','football','public')
 UNION SELECT c.relowner FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname IN ('platform','football')
 UNION SELECT defaclrole FROM pg_default_acl
 UNION SELECT x.grantee FROM pg_database d CROSS JOIN LATERAL aclexplode(d.datacl) x WHERE d.datname=current_database()
 UNION SELECT x.grantor FROM pg_database d CROSS JOIN LATERAL aclexplode(d.datacl) x WHERE d.datname=current_database()
 UNION SELECT x.grantee FROM pg_namespace n CROSS JOIN LATERAL aclexplode(n.nspacl) x WHERE n.nspname IN ('platform','football','public')
 UNION SELECT x.grantor FROM pg_namespace n CROSS JOIN LATERAL aclexplode(n.nspacl) x WHERE n.nspname IN ('platform','football','public')
 UNION SELECT x.grantee FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace CROSS JOIN LATERAL aclexplode(c.relacl) x WHERE n.nspname IN ('platform','football')
 UNION SELECT x.grantor FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace CROSS JOIN LATERAL aclexplode(c.relacl) x WHERE n.nspname IN ('platform','football')
 UNION SELECT x.grantee FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace CROSS JOIN LATERAL aclexplode(a.attacl) x WHERE n.nspname IN ('platform','football')
 UNION SELECT x.grantor FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace CROSS JOIN LATERAL aclexplode(a.attacl) x WHERE n.nspname IN ('platform','football')
 UNION SELECT x.grantee FROM pg_default_acl d CROSS JOIN LATERAL aclexplode(d.defaclacl) x
 UNION SELECT x.grantor FROM pg_default_acl d CROSS JOIN LATERAL aclexplode(d.defaclacl) x
), relevant(oid) AS (
 SELECT oid FROM seed WHERE oid<>0
 UNION SELECT unnest(ARRAY[m.roleid,m.member,m.grantor]) FROM relevant r JOIN pg_auth_members m ON m.roleid=r.oid OR m.member=r.oid OR m.grantor=r.oid
), lines AS (
 SELECT jsonb_build_object('kind','record','key','roles/'||r.rolname,'value',
 jsonb_build_object('superuser',r.rolsuper,'inherit',r.rolinherit,'create_role',r.rolcreaterole,'create_db',r.rolcreatedb,'login',r.rolcanlogin,'replication',r.rolreplication,'bypass_rls',r.rolbypassrls,'connection_limit',r.rolconnlimit,'valid_until',r.rolvaliduntil,
 'settings','[]'::jsonb)) line
 FROM pg_roles r WHERE r.oid IN (SELECT oid FROM relevant)
 UNION ALL
 SELECT jsonb_build_object('kind','record','key','memberships/'||pg_get_userbyid(m.roleid)||'/'||pg_get_userbyid(m.member)||'/'||pg_get_userbyid(m.grantor),'value',
 jsonb_build_object('admin',m.admin_option,'inherit',m.inherit_option,'set',m.set_option))
 FROM pg_auth_members m WHERE m.roleid IN(SELECT oid FROM relevant) OR m.member IN(SELECT oid FROM relevant)
) SELECT line FROM lines ORDER BY line::text COLLATE "C";
SELECT jsonb_build_object('kind','record','key','columns/'||n.nspname||'.'||c.relname||'/'||a.attnum,'value',
 jsonb_build_object('name',a.attname,'type',format_type(a.atttypid,a.atttypmod),'not_null',a.attnotnull,'identity',a.attidentity,'generated',a.attgenerated,'default',pg_get_expr(d.adbin,d.adrelid),'collation',cn.nspname||'.'||co.collname,'local',a.attislocal,'inherit_count',a.attinhcount,'storage',a.attstorage,'compression',a.attcompression,'options',a.attoptions,'statistics_target',a.attstattarget))
FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
LEFT JOIN pg_collation co ON co.oid=a.attcollation LEFT JOIN pg_namespace cn ON cn.oid=co.collnamespace
WHERE n.nspname IN ('platform','football') AND c.relkind='r' AND a.attnum>0 AND NOT a.attisdropped
ORDER BY n.nspname COLLATE "C",c.relname COLLATE "C",a.attnum;
SELECT jsonb_build_object('kind','record','key','constraints/'||n.nspname||'.'||c.relname||'/'||CASE WHEN k.contype='n' THEN pg_get_constraintdef(k.oid) ELSE k.conname END,'value',
 jsonb_build_object('definition',pg_get_constraintdef(k.oid),'type',k.contype,'validated',k.convalidated,'enforced',k.conenforced,'deferrable',k.condeferrable,'deferred',k.condeferred,'local',k.conislocal,'inherit_count',k.coninhcount,'no_inherit',k.connoinherit,'parent',k.conparentid<>0))
FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname IN ('platform','football') ORDER BY n.nspname COLLATE "C",c.relname COLLATE "C",k.conname COLLATE "C";
SELECT jsonb_build_object('kind','record','key','indexes/'||n.nspname||'.'||c.relname,'value',
 jsonb_build_object('definition',pg_get_indexdef(i.indexrelid),'unique',i.indisunique,'primary',i.indisprimary,'valid',i.indisvalid,'ready',i.indisready,'live',i.indislive,'immediate',i.indimmediate,'replica_identity',i.indisreplident,'clustered',i.indisclustered,'nulls_not_distinct',i.indnullsnotdistinct))
FROM pg_index i JOIN pg_class c ON c.oid=i.indexrelid JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname IN ('platform','football') ORDER BY n.nspname COLLATE "C",c.relname COLLATE "C";
SELECT jsonb_build_object('kind','record','key','sequences/'||n.nspname||'.'||c.relname,'value',
 jsonb_build_object('type',format_type(s.seqtypid,NULL),'start',s.seqstart,'increment',s.seqincrement,'max',s.seqmax,'min',s.seqmin,'cache',s.seqcache,'cycle',s.seqcycle,
 'dependencies',COALESCE((SELECT jsonb_agg(jsonb_build_object('table',rn.nspname||'.'||rc.relname,'column',a.attname,'kind',d.deptype) ORDER BY rn.nspname COLLATE "C",rc.relname COLLATE "C",a.attname COLLATE "C")
 FROM pg_depend d JOIN pg_class rc ON rc.oid=d.refobjid JOIN pg_namespace rn ON rn.oid=rc.relnamespace JOIN pg_attribute a ON a.attrelid=rc.oid AND a.attnum=d.refobjsubid
 WHERE d.classid='pg_class'::regclass AND d.objid=c.oid AND d.refclassid='pg_class'::regclass AND d.deptype IN ('a','i')),'[]'::jsonb)))
FROM pg_sequence s JOIN pg_class c ON c.oid=s.seqrelid JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname IN ('platform','football') ORDER BY n.nspname COLLATE "C",c.relname COLLATE "C";
-- Internal FK trigger names contain OIDs and are regenerated on restore.
-- Compare semantic definitions and activation state, preserving multiplicity.
SELECT line FROM (
 SELECT jsonb_build_object('kind','record','key','triggers/'||n.nspname||'.'||c.relname,'value',
 jsonb_build_object('definition',regexp_replace(pg_get_triggerdef(t.oid),'TRIGGER [^ ]+ ','TRIGGER <internal> '),
 'enabled',t.tgenabled,'internal',t.tgisinternal,'deferrable',t.tgdeferrable,'deferred',t.tginitdeferred)) AS line
 FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname IN ('platform','football')
) q ORDER BY line::text COLLATE "C";
SELECT jsonb_build_object('kind','end','key','format','value','sportstats-security-v1');
ROLLBACK;

