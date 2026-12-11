-- R2 (docs/postgres-test-app-role-plan.md): rollback counterpart of
-- docs/sql/postgres-test-app-role-provision.sql. Removes the live-test login role
-- sportstats_app from the disposable target (database sportstats_test, PostgreSQL 17).
--
-- STATUS: written and reviewed offline in R2, never run. Running it needs its own user
-- approval, with the SHA-256 of this file pinned.
--
-- WHAT IT DOES (one explicit transaction, which COMMITs):
--   1. Precondition: fails closed with a value-free error, before any change, unless
--      the database is sportstats_test; current_user = session_user = sportstats_test
--      (superuser); the server is PostgreSQL 17; sportstats_app exists and has no open
--      session; it has no role memberships in either direction (no member roles, member
--      of nothing); it owns nothing in this database (pg_class, pg_namespace, pg_proc,
--      pg_type, pg_default_acl, pg_largeobject_metadata, plus the shared pg_database and
--      pg_tablespace); and its only shared dependencies are privilege (ACL) entries in
--      this database or on this database itself.
--   2. REVOKEs exactly the grants of the provision script.
--   3. Checks that no dependency on the role is left anywhere in the cluster.
--   4. DROP ROLE sportstats_app (no IF EXISTS: a missing role is a failure).
--   5. Postcondition: the role is gone.
--
-- ROLES ARE CLUSTER-WIDE. sportstats_app is a cluster object, not a database object, so
-- privileges or objects in ANY database of the cluster (for example postgres) would
-- block DROP ROLE or be left dangling. This script does not assume that only the
-- default databases and sportstats_test exist. Instead it checks pg_shdepend, the shared
-- catalog that records owner, ACL, initial-privilege and policy dependencies on roles
-- for every database of the cluster (dbid = 0 for shared objects such as databases).
-- pg_shdepend deptypes o/a/i/r always reference a role, so refobjid identifies the role.
-- Any dependency outside this database (other than the ACL of database sportstats_test
-- itself) fails the precondition: stop and review; do not repair from here.
--
-- ACL residue: the provision GRANTs turned the NULL (default) ACLs of database
-- sportstats_test and schemas platform and football into explicit ACLs. The REVOKEs
-- below remove sportstats_app's entries; the remaining explicit ACLs (owner, and PUBLIC
-- CONNECT/TEMPORARY on the database) are equivalent to the defaults but not NULL.
-- That is expected and harmless; restoring a literal NULL ACL is out of scope.
--
-- RUN (operator, own terminal; role sportstats_test, database sportstats_test):
--     psql -X -v ON_ERROR_STOP=1 -d sportstats_test -U sportstats_test -f <this file>
-- THIS SCRIPT COMMITS. If any statement fails, ON_ERROR_STOP makes psql exit before
-- COMMIT and the server rolls the open transaction back: nothing is revoked or dropped.
--
-- Style: ASCII, LF, every object schema-qualified, search_path = pg_catalog. The DO
-- bodies are written as adjacent single-quoted literals (SQL continuation across a
-- newline), so no literal contains a raw newline; they contain no comments.

BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
SET LOCAL search_path = pg_catalog;

-- 1. Precondition (no change before it passes).
DO
'DECLARE '
'  app oid; '
'BEGIN '
'  IF pg_catalog.current_database() <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''rollback precondition failed: target database''; '
'  END IF; '
'  IF current_user <> ''sportstats_test'' OR session_user <> ''sportstats_test'' THEN '
'    RAISE EXCEPTION ''rollback precondition failed: operator role''; '
'  END IF; '
'  IF NOT coalesce((SELECT r.rolsuper FROM pg_catalog.pg_roles r WHERE r.rolname = current_user), false) THEN '
'    RAISE EXCEPTION ''rollback precondition failed: operator role is not the superuser owner''; '
'  END IF; '
'  IF pg_catalog.current_setting(''server_version_num'')::integer / 10000 <> 17 THEN '
'    RAISE EXCEPTION ''rollback precondition failed: server major version''; '
'  END IF; '
'  SELECT r.oid INTO app FROM pg_catalog.pg_roles r WHERE r.rolname = ''sportstats_app''; '
'  IF app IS NULL THEN '
'    RAISE EXCEPTION ''rollback precondition failed: application role does not exist''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_stat_activity a WHERE a.usesysid = app) THEN '
'    RAISE EXCEPTION ''rollback precondition failed: application role has open sessions''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m WHERE m.roleid = app OR m.member = app OR m.grantor = app) THEN '
'    RAISE EXCEPTION ''rollback precondition failed: role memberships exist''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_class c WHERE c.relowner = app) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n WHERE n.nspowner = app) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_proc p WHERE p.proowner = app) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_type t WHERE t.typowner = app) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_default_acl d WHERE d.defaclrole = app) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_largeobject_metadata l WHERE l.lomowner = app) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_database d WHERE d.datdba = app) '
'     OR EXISTS (SELECT 1 FROM pg_catalog.pg_tablespace s WHERE s.spcowner = app) THEN '
'    RAISE EXCEPTION ''rollback precondition failed: application role owns objects''; '
'  END IF; '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s '
'              WHERE s.refobjid = app AND s.deptype IN (''o'', ''a'', ''i'', ''r'') '
'                AND NOT (s.deptype = ''a'' AND ( '
'                  s.dbid = (SELECT d.oid FROM pg_catalog.pg_database d WHERE d.datname = pg_catalog.current_database()) '
'                  OR (s.dbid = 0 '
'                      AND s.classid = ''pg_catalog.pg_database''::pg_catalog.regclass '
'                      AND s.objid = (SELECT d.oid FROM pg_catalog.pg_database d WHERE d.datname = pg_catalog.current_database()))))) THEN '
'    RAISE EXCEPTION ''rollback precondition failed: unexpected dependency on the role in the cluster''; '
'  END IF; '
'END';

-- 2. Revoke exactly the grants of the provision script.
REVOKE SELECT, INSERT, UPDATE ON TABLE
  platform.sports, platform.competitions, platform.seasons,
  platform.competition_external_ids, platform.season_external_ids,
  football.teams, football.season_teams, football.team_external_ids,
  football.matches, football.match_external_ids,
  football.standing_snapshots, football.standing_rows
  FROM sportstats_app;
REVOKE USAGE ON SCHEMA platform, football FROM sportstats_app;
REVOKE CONNECT, TEMPORARY ON DATABASE sportstats_test FROM sportstats_app;

-- 3. Nothing may still depend on the role, in any database of the cluster.
DO
'BEGIN '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s '
'               JOIN pg_catalog.pg_roles r ON r.oid = s.refobjid '
'              WHERE r.rolname = ''sportstats_app'' AND s.deptype IN (''o'', ''a'', ''i'', ''r'')) THEN '
'    RAISE EXCEPTION ''rollback failed: dependencies remain after revoke''; '
'  END IF; '
'END';

-- 4. Drop the role.
DROP ROLE sportstats_app;

-- 5. Postcondition.
DO
'BEGIN '
'  IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname = ''sportstats_app'') THEN '
'    RAISE EXCEPTION ''rollback postcondition failed: application role still exists''; '
'  END IF; '
'END';

COMMIT;
