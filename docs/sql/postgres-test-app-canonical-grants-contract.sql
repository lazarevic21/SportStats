-- P4-1 (docs/recent-form-priority-4-runtime-verification-plan.md): read-only role
-- contract for the live-test login role sportstats_app on the disposable target
-- database sportstats_test (PostgreSQL 17), AFTER
-- docs/sql/postgres-test-app-canonical-grants-provision.sql.
-- It is the R3 contract (docs/sql/postgres-test-app-role-contract.sql, 12 checks) with
-- check 8 narrowed to the migration history table, check 9 extended by the 16 new
-- explicit ACL entries (56 in total), and two new checks: 13 (canonical table
-- privileges) and 14 (canonical column UPDATE privileges, exact). It supersedes the R3
-- contract once the P4 grants are applied; the R3 contract then fails checks 8 and 9
-- by design. After the P4 rollback script, the R3 contract applies again.
--
-- STATUS: new, never run. Its first run is in P4-2, right after the provision script,
-- and needs the P4-2 approval.
-- Scope: PostgreSQL 17.x only (MAINTAIN is a PG17 table privilege).
--
-- Body is one SELECT statement: no DDL/DML, no DO blocks, no set_config, no functions
-- with side effects, no row data except the migration history head (as in the 4D/F3
-- contracts). It reads no password catalog. Run it as the operator role
-- sportstats_test (superuser owner), in one psql session started with
-- psql -X -q -t -A -F '|' -v ON_ERROR_STOP=1:
--   BEGIN TRANSACTION READ ONLY;
--   SET LOCAL search_path = pg_catalog;
--   SET LOCAL standard_conforming_strings = on;
--   SET LOCAL lock_timeout = '5s';
--   SET LOCAL statement_timeout = '60s';
--   \i <this file>
--   ROLLBACK;
-- Output rows: check_id|name|status|detail. PASS = the OVERALL row (99) is true; it is
-- true only if all 14 check rows are present and true. Any SQL error (for example a
-- missing history table) is a FAIL: stop, do not repair.
--
-- Effective privileges are asserted with has_*_privilege, because PUBLIC already gives
-- every role CONNECT and TEMPORARY on the database (R1 record: database ACL NULL). The
-- explicit grants are asserted separately (check 9, aclexplode), in both directions.
--
-- "Password is set" (requested check 13) is NOT included, by design. The only catalog
-- column that holds password state is in the superuser-only base catalog, which this
-- contract must not read. pg_roles.rolpassword and pg_user.passwd are views that
-- return the constant '********' for every role, whether a password is set or not, so
-- they carry no signal. No other catalog or function exposes it. Phase R5 (the operator
-- logs in with the password and the live fixtures connect) proves it instead.
--
-- pg_shdepend deptypes o/a/i/r always reference a role, so refobjid identifies the role.

WITH
exp_legacy(nsp, rel) AS (VALUES
  ('platform','sports'),
  ('platform','competitions'),
  ('platform','seasons'),
  ('platform','competition_external_ids'),
  ('platform','season_external_ids'),
  ('football','teams'),
  ('football','season_teams'),
  ('football','team_external_ids'),
  ('football','matches'),
  ('football','match_external_ids'),
  ('football','standing_snapshots'),
  ('football','standing_rows')),
exp_canonical(nsp, rel) AS (VALUES
  ('football','checkpoint_matches'),
  ('football','coverage_checkpoints'),
  ('football','ingestion_batches'),
  ('football','match_versions'),
  ('football','season_ingestion_state')),
exp_update_col(nsp, rel, col) AS (VALUES
  ('football','season_ingestion_state','Generation'),
  ('football','season_ingestion_state','CurrentCheckpointId'),
  ('football','season_ingestion_state','ManifestBaselineId'),
  ('football','coverage_checkpoints','InvalidatedAtUtc'),
  ('football','coverage_checkpoints','InvalidationReason'),
  ('football','coverage_checkpoints','SuccessorId')),
exp_excluded(nsp, rel) AS (VALUES
  ('platform','__EFMigrationsHistory')),
exp_acl(kind, obj, priv) AS (
  SELECT 'relation'::text, e.nsp || '.' || e.rel, p.priv
    FROM exp_legacy e CROSS JOIN (VALUES ('SELECT'), ('INSERT'), ('UPDATE')) p(priv)
  UNION ALL
  SELECT 'relation'::text, e.nsp || '.' || e.rel, p.priv
    FROM exp_canonical e CROSS JOIN (VALUES ('SELECT'), ('INSERT')) p(priv)
  UNION ALL
  SELECT 'column'::text, u.nsp || '.' || u.rel || '.' || u.col, 'UPDATE' FROM exp_update_col u
  UNION ALL
  VALUES ('schema', 'platform', 'USAGE'), ('schema', 'football', 'USAGE'),
         ('database', 'sportstats_test', 'CONNECT'), ('database', 'sportstats_test', 'TEMPORARY')),
app AS (
  SELECT r.oid, r.rolcanlogin, r.rolsuper, r.rolcreatedb, r.rolcreaterole, r.rolreplication,
         r.rolbypassrls, r.rolinherit, r.rolconnlimit, r.rolvaliduntil, r.rolconfig
  FROM pg_catalog.pg_roles r WHERE r.rolname = 'sportstats_app'),
op AS (
  SELECT r.oid FROM pg_catalog.pg_roles r WHERE r.rolname = 'sportstats_test'),
this_db AS (
  SELECT d.oid, d.datdba FROM pg_catalog.pg_database d WHERE d.datname = pg_catalog.current_database()),
app_ns AS (
  SELECT n.oid, n.nspname::text AS nsp, n.nspowner, n.nspacl
  FROM pg_catalog.pg_namespace n WHERE n.nspname IN ('platform','football')),
app_rel AS (
  SELECT n.nsp, c.relname::text AS rel, c.oid, c.relkind, c.relowner, c.relrowsecurity,
         c.relforcerowsecurity, c.relacl
  FROM pg_catalog.pg_class c JOIN app_ns n ON n.oid = c.relnamespace),
legacy AS (
  SELECT r.* FROM app_rel r JOIN exp_legacy e ON e.nsp = r.nsp AND e.rel = r.rel WHERE r.relkind = 'r'),
excluded AS (
  SELECT r.* FROM app_rel r JOIN exp_excluded e ON e.nsp = r.nsp AND e.rel = r.rel WHERE r.relkind = 'r'),
legacy_priv AS (
  SELECT l.nsp, l.rel,
         pg_catalog.has_table_privilege(a.oid, l.oid, 'SELECT') AS can_select,
         pg_catalog.has_table_privilege(a.oid, l.oid, 'INSERT') AS can_insert,
         pg_catalog.has_table_privilege(a.oid, l.oid, 'UPDATE') AS can_update,
         pg_catalog.has_table_privilege(a.oid, l.oid, 'DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN') AS any_forbidden
  FROM legacy l CROSS JOIN app a),
excluded_priv AS (
  SELECT x.nsp, x.rel,
         pg_catalog.has_table_privilege(a.oid, x.oid,
           'SELECT, INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN')
         OR pg_catalog.has_any_column_privilege(a.oid, x.oid, 'SELECT, INSERT, UPDATE, REFERENCES') AS any_priv
  FROM excluded x CROSS JOIN app a),
canonical AS (
  SELECT r.* FROM app_rel r JOIN exp_canonical e ON e.nsp = r.nsp AND e.rel = r.rel WHERE r.relkind = 'r'),
canonical_priv AS (
  SELECT k.nsp, k.rel,
         pg_catalog.has_table_privilege(a.oid, k.oid, 'SELECT') AS can_select,
         pg_catalog.has_table_privilege(a.oid, k.oid, 'INSERT') AS can_insert,
         pg_catalog.has_table_privilege(a.oid, k.oid, 'UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN')
           OR pg_catalog.has_any_column_privilege(a.oid, k.oid, 'REFERENCES') AS any_forbidden
  FROM canonical k CROSS JOIN app a),
canonical_col AS (
  SELECT k.nsp, k.rel, at.attname::text AS col,
         pg_catalog.has_column_privilege(a.oid, k.oid, at.attnum, 'UPDATE') AS can_update,
         EXISTS (SELECT 1 FROM exp_update_col u WHERE u.nsp = k.nsp AND u.rel = k.rel AND u.col = at.attname::text) AS expected
  FROM canonical k
  JOIN pg_catalog.pg_attribute at ON at.attrelid = k.oid AND at.attnum > 0 AND NOT at.attisdropped
  CROSS JOIN app a),
act_acl(kind, obj, priv, grantor, is_grantable) AS (
  SELECT 'relation'::text, n.nspname::text || '.' || c.relname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
    CROSS JOIN LATERAL pg_catalog.aclexplode(c.relacl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'column', c.oid::pg_catalog.regclass::text || '.' || a.attname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_attribute a JOIN pg_catalog.pg_class c ON c.oid = a.attrelid
    CROSS JOIN LATERAL pg_catalog.aclexplode(a.attacl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'schema', n.nspname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_namespace n CROSS JOIN LATERAL pg_catalog.aclexplode(n.nspacl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'database', d.datname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_database d CROSS JOIN LATERAL pg_catalog.aclexplode(d.datacl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'routine', p.oid::pg_catalog.regprocedure::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_proc p CROSS JOIN LATERAL pg_catalog.aclexplode(p.proacl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'type', t.oid::pg_catalog.regtype::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_type t CROSS JOIN LATERAL pg_catalog.aclexplode(t.typacl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'language', l.lanname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_language l CROSS JOIN LATERAL pg_catalog.aclexplode(l.lanacl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'tablespace', s.spcname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_tablespace s CROSS JOIN LATERAL pg_catalog.aclexplode(s.spcacl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'fdw', w.fdwname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_foreign_data_wrapper w CROSS JOIN LATERAL pg_catalog.aclexplode(w.fdwacl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'server', v.srvname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_foreign_server v CROSS JOIN LATERAL pg_catalog.aclexplode(v.srvacl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'large_object', lo.oid::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_largeobject_metadata lo CROSS JOIN LATERAL pg_catalog.aclexplode(lo.lomacl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'parameter', pa.parname::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_parameter_acl pa CROSS JOIN LATERAL pg_catalog.aclexplode(pa.paracl) x
   WHERE x.grantee IN (SELECT oid FROM app)
  UNION ALL
  SELECT 'default_acl', da.oid::text, x.privilege_type, x.grantor, x.is_grantable
    FROM pg_catalog.pg_default_acl da CROSS JOIN LATERAL pg_catalog.aclexplode(da.defaclacl) x
   WHERE x.grantee IN (SELECT oid FROM app)),
checks(ord, check_name, ok, detail) AS (
  SELECT 1, 'target_identity',
         pg_catalog.current_database() = 'sportstats_test'
           AND current_user = 'sportstats_test' AND session_user = 'sportstats_test'
           AND pg_catalog.current_setting('server_version_num')::int BETWEEN 170000 AND 179999
           AND NOT pg_catalog.pg_is_in_recovery(),
         'database sportstats_test, run as sportstats_test, PG17 only, not in recovery; observed database='
           || pg_catalog.current_database() || ' server_version_num=' || pg_catalog.current_setting('server_version_num')
  UNION ALL SELECT 2, 'read_only_transaction',
         pg_catalog.current_setting('transaction_read_only') = 'on',
         'operator must wrap in BEGIN TRANSACTION READ ONLY ... ROLLBACK'
  UNION ALL SELECT 3, 'role_attributes_exact',
         EXISTS (SELECT 1 FROM app a
                  WHERE a.rolcanlogin AND NOT a.rolsuper AND NOT a.rolcreatedb AND NOT a.rolcreaterole
                    AND NOT a.rolreplication AND NOT a.rolbypassrls AND NOT a.rolinherit
                    AND a.rolconnlimit = 4 AND a.rolvaliduntil IS NULL AND a.rolconfig IS NULL)
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_db_role_setting s WHERE s.setrole IN (SELECT oid FROM app)),
         'sportstats_app exists: LOGIN; not SUPERUSER/CREATEDB/CREATEROLE/REPLICATION/BYPASSRLS; NOINHERIT; '
           || 'CONNECTION LIMIT 4; VALID UNTIL null; no per-role settings; observed exists='
           || (SELECT count(*) FROM app)::text
           || ' connlimit=' || coalesce((SELECT a.rolconnlimit::text FROM app a), 'none')
  UNION ALL SELECT 4, 'no_role_memberships',
         EXISTS (SELECT 1 FROM app)
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m
                            WHERE m.roleid IN (SELECT oid FROM app) OR m.member IN (SELECT oid FROM app)
                               OR m.grantor IN (SELECT oid FROM app))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles elevated CROSS JOIN app a
                            WHERE (elevated.rolsuper OR elevated.rolcreatedb OR elevated.rolcreaterole OR elevated.rolbypassrls)
                              AND pg_catalog.pg_has_role(a.oid, elevated.oid, 'MEMBER')),
         'no pg_auth_members row in either direction (member of nothing, no member roles); '
           || 'fixture query (CompetitionPostgreSqlScenarios.ServerIdentitySql): no elevated role reachable via MEMBER'
  UNION ALL SELECT 5, 'database_privileges_effective',
         EXISTS (SELECT 1 FROM app a
                  WHERE pg_catalog.has_database_privilege(a.oid, 'sportstats_test', 'CONNECT')
                    AND pg_catalog.has_database_privilege(a.oid, 'sportstats_test', 'TEMPORARY')
                    AND NOT pg_catalog.has_database_privilege(a.oid, 'sportstats_test', 'CREATE')),
         'effective on sportstats_test: CONNECT true, TEMPORARY true, CREATE false (CONNECT/TEMPORARY also reach every role via PUBLIC)'
  UNION ALL SELECT 6, 'schema_privileges_effective',
         EXISTS (SELECT 1 FROM app a
                  WHERE pg_catalog.has_schema_privilege(a.oid, 'platform', 'USAGE')
                    AND pg_catalog.has_schema_privilege(a.oid, 'football', 'USAGE')
                    AND NOT pg_catalog.has_schema_privilege(a.oid, 'platform', 'CREATE')
                    AND NOT pg_catalog.has_schema_privilege(a.oid, 'football', 'CREATE')
                    AND NOT pg_catalog.has_schema_privilege(a.oid, 'public', 'CREATE')),
         'USAGE true on platform and football; CREATE false on platform, football and public'
  UNION ALL SELECT 7, 'legacy_table_privileges_effective',
         (SELECT count(*) FROM legacy) = 12
           AND (SELECT count(*) FROM legacy_priv
                 WHERE can_select AND can_insert AND can_update AND NOT any_forbidden) = 12,
         '12 legacy tables: SELECT, INSERT, UPDATE true; DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN false; failing='
           || coalesce((SELECT string_agg(nsp || '.' || rel, ' ' ORDER BY nsp, rel) FROM legacy_priv
                         WHERE NOT (can_select AND can_insert AND can_update AND NOT any_forbidden)), '')
           || ' missing=' || coalesce((SELECT string_agg(e.nsp || '.' || e.rel, ' ' ORDER BY e.nsp, e.rel) FROM exp_legacy e
                         WHERE NOT EXISTS (SELECT 1 FROM legacy l WHERE l.nsp = e.nsp AND l.rel = e.rel)), '')
  UNION ALL SELECT 8, 'excluded_table_privileges_none',
         (SELECT count(*) FROM excluded) = 1
           AND (SELECT count(*) FROM excluded_priv WHERE NOT any_priv) = 1,
         'platform.__EFMigrationsHistory: every table and column privilege false; failing='
           || coalesce((SELECT string_agg(nsp || '.' || rel, ' ' ORDER BY nsp, rel) FROM excluded_priv WHERE any_priv), '')
           || ' missing=' || coalesce((SELECT string_agg(e.nsp || '.' || e.rel, ' ' ORDER BY e.nsp, e.rel) FROM exp_excluded e
                         WHERE NOT EXISTS (SELECT 1 FROM excluded x WHERE x.nsp = e.nsp AND x.rel = e.rel)), '')
  UNION ALL SELECT 9, 'explicit_acl_entries_exact',
         EXISTS (SELECT 1 FROM app)
           AND NOT EXISTS (SELECT kind, obj, priv FROM exp_acl EXCEPT SELECT kind, obj, priv FROM act_acl)
           AND NOT EXISTS (SELECT kind, obj, priv FROM act_acl EXCEPT SELECT kind, obj, priv FROM exp_acl)
           AND (SELECT count(*) FROM act_acl) = 56
           AND NOT EXISTS (SELECT 1 FROM act_acl WHERE is_grantable OR grantor NOT IN (SELECT oid FROM op))
           AND NOT EXISTS (SELECT 1 FROM app_ns n CROSS JOIN LATERAL pg_catalog.aclexplode(n.nspacl) x WHERE x.grantee = 0)
           AND NOT EXISTS (SELECT 1 FROM app_rel r CROSS JOIN LATERAL pg_catalog.aclexplode(r.relacl) x WHERE x.grantee = 0),
         'explicit grants to sportstats_app, cluster-wide over every ACL catalog, equal exactly 56 entries: '
           || '36 (12 legacy tables x SELECT/INSERT/UPDATE) + 10 (5 canonical tables x SELECT/INSERT) '
           || '+ 6 column UPDATE + 2 schema USAGE + 2 database CONNECT/TEMPORARY; '
           || 'grantor sportstats_test, not grantable; PUBLIC has no entry on platform/football or their relations; missing='
           || coalesce((SELECT string_agg(kind || ':' || obj || ':' || priv, ' ' ORDER BY kind, obj, priv) FROM (
                SELECT kind, obj, priv FROM exp_acl EXCEPT SELECT kind, obj, priv FROM act_acl) d), '')
           || ' extra=' || coalesce((SELECT string_agg(kind || ':' || obj || ':' || priv, ' ' ORDER BY kind, obj, priv) FROM (
                SELECT kind, obj, priv FROM act_acl EXCEPT SELECT kind, obj, priv FROM exp_acl) d), '')
  UNION ALL SELECT 10, 'role_owns_nothing',
         EXISTS (SELECT 1 FROM app)
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_class c WHERE c.relowner IN (SELECT oid FROM app))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace n WHERE n.nspowner IN (SELECT oid FROM app))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_proc p WHERE p.proowner IN (SELECT oid FROM app))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_type t WHERE t.typowner IN (SELECT oid FROM app))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_default_acl d WHERE d.defaclrole IN (SELECT oid FROM app))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_largeobject_metadata l WHERE l.lomowner IN (SELECT oid FROM app))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_database d WHERE d.datdba IN (SELECT oid FROM app))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_tablespace s WHERE s.spcowner IN (SELECT oid FROM app))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s
                            WHERE s.refobjid IN (SELECT oid FROM app) AND s.deptype IN ('o', 'i', 'r'))
           AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_shdepend s
                            WHERE s.refobjid IN (SELECT oid FROM app) AND s.deptype = 'a'
                              AND s.dbid NOT IN (0, (SELECT oid FROM this_db))),
         'zero objects owned by sportstats_app in pg_class, pg_namespace, pg_proc, pg_type, pg_default_acl, '
           || 'pg_largeobject_metadata, pg_database, pg_tablespace; cluster-wide pg_shdepend: no owner/initacl/policy '
           || 'dependency in any database and no ACL dependency in another database'
  UNION ALL SELECT 11, 'ownership_and_rls_unchanged',
         (SELECT count(*) FROM app_ns) = 2
           AND (SELECT count(*) FROM app_rel WHERE relkind = 'r') = 18
           AND NOT EXISTS (SELECT 1 FROM app_ns WHERE nspowner NOT IN (SELECT oid FROM op))
           AND NOT EXISTS (SELECT 1 FROM app_rel WHERE relowner NOT IN (SELECT oid FROM op)
                              OR relrowsecurity OR relforcerowsecurity)
           AND EXISTS (SELECT 1 FROM this_db WHERE datdba IN (SELECT oid FROM op)),
         'database, schemas platform/football and all their relations (18 tables: 17 app + history, and their '
           || 'indexes) owned by sportstats_test; no RLS enabled or forced; observed tables='
           || (SELECT count(*) FROM app_rel WHERE relkind = 'r')::text
  UNION ALL SELECT 12, 'history_head_unchanged',
         (SELECT count(*) FROM platform."__EFMigrationsHistory") = 5
           AND (SELECT max(h."MigrationId")::text FROM platform."__EFMigrationsHistory" h)
               = '20261210212551_IndexedTextByteBounds',
         'platform.__EFMigrationsHistory: 5 rows, head 20261210212551_IndexedTextByteBounds; observed rows='
           || (SELECT count(*) FROM platform."__EFMigrationsHistory")::text
  UNION ALL SELECT 13, 'canonical_table_privileges_effective',
         (SELECT count(*) FROM canonical) = 5
           AND (SELECT count(*) FROM canonical_priv WHERE can_select AND can_insert AND NOT any_forbidden) = 5,
         '5 canonical tables: SELECT, INSERT true; table-level UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, '
           || 'MAINTAIN false; no column REFERENCES; failing='
           || coalesce((SELECT string_agg(nsp || '.' || rel, ' ' ORDER BY nsp, rel) FROM canonical_priv
                         WHERE NOT (can_select AND can_insert AND NOT any_forbidden)), '')
           || ' missing=' || coalesce((SELECT string_agg(e.nsp || '.' || e.rel, ' ' ORDER BY e.nsp, e.rel) FROM exp_canonical e
                         WHERE NOT EXISTS (SELECT 1 FROM canonical k WHERE k.nsp = e.nsp AND k.rel = e.rel)), '')
  UNION ALL SELECT 14, 'canonical_column_update_exact',
         (SELECT count(*) FROM canonical_col WHERE expected) = 6
           AND NOT EXISTS (SELECT 1 FROM canonical_col WHERE can_update IS DISTINCT FROM expected),
         'column UPDATE true exactly on season_ingestion_state(Generation, CurrentCheckpointId, ManifestBaselineId) '
           || 'and coverage_checkpoints(InvalidatedAtUtc, InvalidationReason, SuccessorId); false on every other '
           || 'column of the 5 tables (match_versions, ingestion_batches, checkpoint_matches stay immutable); failing='
           || coalesce((SELECT string_agg(nsp || '.' || rel || '.' || col, ' ' ORDER BY nsp, rel, col) FROM canonical_col
                         WHERE can_update IS DISTINCT FROM expected), '')
           || ' expected_found=' || (SELECT count(*) FROM canonical_col WHERE expected)::text)
SELECT ord AS check_id, check_name AS name, ok AS status, detail FROM checks
UNION ALL
SELECT 99, 'OVERALL', count(*) FILTER (WHERE ok IS TRUE) = 14 AND count(*) = 14,
       'PASS only if exactly 14 check rows exist and all 14 are true (15 rows with this one)'
FROM checks
ORDER BY 1;
