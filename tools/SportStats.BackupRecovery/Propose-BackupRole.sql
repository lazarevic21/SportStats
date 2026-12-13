\set ON_ERROR_STOP on
\set VERBOSITY sqlstate
\set SHOW_CONTEXT never
-- PROPOSAL ONLY. Do not execute without separate exact-hash provisioning approval.
-- This flag acknowledges prior approval; it does not obtain it.
\if :{?approve_backup_role_provisioning}
SELECT :'approve_backup_role_provisioning' = 'PROVISION sportstats_backup sportstats_test 127.0.0.1:5432 7695811824955025708' AS approved \gset
\if :approved
\else
\quit 3
\endif
\else
\quit 3
\endif
BEGIN;
SET LOCAL search_path = pg_catalog;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
DO $target$
BEGIN
 IF current_database()<>'sportstats_test' OR current_user<>'postgres' OR session_user<>'postgres'
 OR current_setting('server_version_num')::int<>180006
 OR current_setting('server_encoding')<>'UTF8'
 OR inet_server_addr() IS DISTINCT FROM '127.0.0.1'::inet OR inet_server_port() IS DISTINCT FROM 5432
 OR (SELECT system_identifier::text FROM pg_control_system())<>'7695811824955025708'
 OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname=current_user AND rolsuper)
 THEN RAISE EXCEPTION 'Backup role provisioning target rejected'; END IF;
 IF NOT pg_try_advisory_xact_lock(72910102918) THEN RAISE EXCEPTION 'Backup role provisioning already active'; END IF;
 IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname='sportstats_backup') THEN
  -- No password is supplied, stored in this artifact, or reset on rerun.
  CREATE ROLE sportstats_backup LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE
   NOREPLICATION NOBYPASSRLS NOINHERIT CONNECTION LIMIT 1;
 END IF;
END
$target$;
\set backup_role_require_reads false
\ir BackupRole-Contract.sql

GRANT CONNECT ON DATABASE sportstats_test TO sportstats_backup;
GRANT USAGE ON SCHEMA platform, football, public TO sportstats_backup;
GRANT SELECT ON TABLE platform."__EFMigrationsHistory", platform.sports,
 platform.competitions, platform.competition_external_ids, platform.seasons,
 platform.season_external_ids, football.teams, football.team_external_ids,
 football.season_teams, football.standing_snapshots, football.matches,
 football.standing_rows, football.match_external_ids TO sportstats_backup;
-- Extra workflow privilege for exact cluster identity, not a pg_dump requirement.
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO sportstats_backup;

\set backup_role_require_reads true
\ir BackupRole-Contract.sql
COMMIT;
\echo BACKUP_ROLE_PROVISIONING_COMMITTED_PASSWORD_AND_VERIFICATION_SEPARATE
