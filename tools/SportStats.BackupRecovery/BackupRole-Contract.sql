-- Shared assertion body; include only inside the pinned provisioning transaction
-- or the pinned read-only verification transaction. No grants or repairs here.
-- backup_role_require_reads is assigned by the reviewed entrypoint, not the caller.
DO $contract$
DECLARE subject oid; item record; actual text[];
BEGIN
 SELECT oid INTO subject FROM pg_roles WHERE rolname='sportstats_backup'
  AND rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
  AND NOT rolreplication AND NOT rolbypassrls AND NOT rolinherit AND rolconnlimit=1
  AND rolvaliduntil IS NULL AND COALESCE(cardinality(rolconfig),0)=0;
 IF subject IS NULL THEN RAISE EXCEPTION 'Backup role attributes rejected'; END IF;
 IF EXISTS (SELECT 1 FROM pg_auth_members WHERE roleid=subject OR member=subject OR grantor=subject)
 OR EXISTS (SELECT 1 FROM pg_db_role_setting WHERE setrole=subject)
 OR EXISTS (SELECT 1 FROM pg_shdepend WHERE refclassid='pg_authid'::regclass AND refobjid=subject
  AND (deptype='o' OR dbid NOT IN (0,(SELECT oid FROM pg_database WHERE datname=current_database()))
   OR (deptype IN ('a','i') AND classid NOT IN ('pg_database'::regclass,'pg_namespace'::regclass,'pg_class'::regclass,'pg_proc'::regclass))))
 THEN RAISE EXCEPTION 'Backup role membership ownership or dependency rejected'; END IF;

 -- The current supported migration has exactly 13 tables and no sequences.
 -- New objects require a revised reviewed inventory, never a blanket future grant.
 SELECT array_agg(n.nspname||'.'||c.relname ORDER BY n.nspname||'.'||c.relname COLLATE "C") INTO actual
 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND c.relkind IN ('r','p','v','m','f','S');
 IF actual IS DISTINCT FROM (SELECT array_agg(name ORDER BY name COLLATE "C") FROM unnest(ARRAY[
  'platform.__EFMigrationsHistory','platform.sports','platform.competitions',
  'platform.competition_external_ids','platform.seasons','platform.season_external_ids',
  'football.teams','football.team_external_ids','football.season_teams',
  'football.standing_snapshots','football.matches','football.standing_rows','football.match_external_ids']) name)
 OR EXISTS (SELECT 1 FROM pg_namespace WHERE left(nspname,3)<>'pg_' AND nspname NOT IN ('information_schema','platform','football','public'))
 OR EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
  WHERE n.nspname IN ('platform','football') AND (c.relkind NOT IN ('r','i') OR c.relrowsecurity OR c.relforcerowsecurity OR c.relispartition))
 OR EXISTS (SELECT 1 FROM pg_inherits)
 OR EXISTS (SELECT 1 FROM pg_largeobject_metadata)
 OR EXISTS (SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema')
 OR EXISTS (SELECT 1 FROM pg_extension WHERE extname<>'plpgsql')
 THEN RAISE EXCEPTION 'Backup role object coverage rejected'; END IF;

 -- PUBLIC privileges are additive. Never pretend role-only REVOKE denies them.
 IF has_database_privilege(subject,current_database(),'CREATE')
 -- TEMPORARY is accepted only through PUBLIC, including PostgreSQL default ACLs.
 OR (has_database_privilege(subject,current_database(),'TEMPORARY')
  AND NOT EXISTS (SELECT 1 FROM pg_database d
   CROSS JOIN LATERAL aclexplode(COALESCE(d.datacl,acldefault('d',d.datdba))) x
   WHERE d.datname=current_database() AND x.grantee=0 AND x.privilege_type='TEMPORARY' AND NOT x.is_grantable))
 OR has_database_privilege(subject,current_database(),'CONNECT WITH GRANT OPTION')
 OR EXISTS (SELECT 1 FROM pg_database d CROSS JOIN LATERAL aclexplode(d.datacl) x
  WHERE x.grantee=subject AND (d.datname<>current_database() OR x.privilege_type<>'CONNECT' OR x.is_grantable))
 THEN RAISE EXCEPTION 'Backup role database rights rejected'; END IF;
 FOR item IN SELECT oid,nspname FROM pg_namespace WHERE left(nspname,3)<>'pg_' AND nspname<>'information_schema'
 LOOP
  IF has_schema_privilege(subject,item.oid,'CREATE') OR has_schema_privilege(subject,item.oid,'USAGE WITH GRANT OPTION')
  THEN RAISE EXCEPTION 'Backup role schema rights rejected'; END IF;
 END LOOP;
 IF EXISTS (SELECT 1 FROM pg_namespace n CROSS JOIN LATERAL aclexplode(n.nspacl) x WHERE x.grantee=subject
  AND (n.nspname NOT IN ('platform','football','public') OR x.privilege_type<>'USAGE' OR x.is_grantable))
 THEN RAISE EXCEPTION 'Backup role explicit schema rights rejected'; END IF;
 FOR item IN SELECT c.oid,c.relkind FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
  WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND c.relkind IN ('r','p','v','m','f','S')
 LOOP
  IF item.relkind='S' THEN
   IF has_sequence_privilege(subject,item.oid,'USAGE') OR has_sequence_privilege(subject,item.oid,'UPDATE')
    OR has_sequence_privilege(subject,item.oid,'SELECT WITH GRANT OPTION')
   THEN RAISE EXCEPTION 'Backup role sequence rights rejected'; END IF;
  ELSE
   IF has_table_privilege(subject,item.oid,'INSERT') OR has_table_privilege(subject,item.oid,'UPDATE')
    OR has_table_privilege(subject,item.oid,'DELETE') OR has_table_privilege(subject,item.oid,'TRUNCATE')
    OR has_table_privilege(subject,item.oid,'REFERENCES') OR has_table_privilege(subject,item.oid,'TRIGGER')
    OR has_table_privilege(subject,item.oid,'MAINTAIN') OR has_table_privilege(subject,item.oid,'SELECT WITH GRANT OPTION')
    OR has_any_column_privilege(subject,item.oid,'SELECT WITH GRANT OPTION')
    OR has_any_column_privilege(subject,item.oid,'INSERT') OR has_any_column_privilege(subject,item.oid,'UPDATE')
    OR has_any_column_privilege(subject,item.oid,'REFERENCES')
   THEN RAISE EXCEPTION 'Backup role table or column rights rejected'; END IF;
  END IF;
 END LOOP;
 IF EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace CROSS JOIN LATERAL aclexplode(c.relacl) x
  WHERE x.grantee=subject AND (n.nspname NOT IN ('platform','football') OR c.relkind<>'r' OR x.privilege_type<>'SELECT' OR x.is_grantable))
 OR EXISTS (SELECT 1 FROM pg_attribute a CROSS JOIN LATERAL aclexplode(a.attacl) x WHERE x.grantee=subject)
 OR EXISTS (SELECT 1 FROM pg_proc p CROSS JOIN LATERAL aclexplode(p.proacl) x WHERE x.grantee=subject
  AND (p.oid<>'pg_catalog.pg_control_system()'::regprocedure OR x.privilege_type<>'EXECUTE' OR x.is_grantable))
 OR has_function_privilege(subject,'pg_catalog.pg_control_system()','EXECUTE WITH GRANT OPTION')
 OR EXISTS (SELECT 1 FROM pg_default_acl d CROSS JOIN LATERAL aclexplode(d.defaclacl) x
  WHERE x.grantee=subject OR (x.grantee=0 AND (x.is_grantable OR
   (d.defaclobjtype='r' AND x.privilege_type<>'SELECT') OR (d.defaclobjtype='S' AND x.privilege_type<>'SELECT')
   OR (d.defaclobjtype='n' AND x.privilege_type<>'USAGE'))))
 OR EXISTS (SELECT 1 FROM pg_parameter_acl p CROSS JOIN LATERAL aclexplode(p.paracl) x WHERE x.grantee IN (0,subject))
 THEN RAISE EXCEPTION 'Backup role extra grants or defaults rejected'; END IF;
END
$contract$;

\if :backup_role_require_reads
DO $reads$
DECLARE subject oid := (SELECT oid FROM pg_roles WHERE rolname='sportstats_backup');
BEGIN
 IF NOT has_database_privilege(subject,current_database(),'CONNECT')
 OR EXISTS (SELECT 1 FROM pg_namespace n WHERE n.nspname IN ('platform','football','public') AND NOT has_schema_privilege(subject,n.oid,'USAGE'))
 OR EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
  WHERE n.nspname IN ('platform','football') AND c.relkind='r' AND NOT has_table_privilege(subject,c.oid,'SELECT'))
 OR NOT has_function_privilege(subject,'pg_catalog.pg_control_system()','EXECUTE')
 THEN RAISE EXCEPTION 'Backup role required reads missing'; END IF;
END
$reads$;
\endif
