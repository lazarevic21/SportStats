# Phase 2.9I: dedicated backup role proposal

Prepared 2026-10-20. **Preparation accepted; live provisioning, backup, restore and migration remain NO-GO.** No database connection, SQL execution, role/grant change, backup/restore, Docker action, commit or push occurred. This is a proposal, not authorization.

**Eligibility failure follow-up:** the user subsequently reported a failed authorized audit with `-d sportstats_test` omitted. The old P0001 is ambiguous. The [investigation and corrected fixed-entrypoint procedure](phase-02-9i-eligibility-audit-failure-review.md) supersede the former interactive argument-vector procedure. No live audit was rerun during that investigation; another attempt requires fresh authorization and new artifact hashes.

The known existing roles are `postgres`, `sportstats_app` and `sportstats_migrator`. Do not assume any is an appropriate backup identity. The proposed new cluster-global role is `sportstats_backup`, used only for the supported `sportstats_test` logical backup and read-only recovery checks.

**Latest operator evidence:** the separately approved eligibility audit returned `BACKUP_ROLE_ELIGIBILITY_PASS_ROLE_ABSENT` and `RECOVERY_OK`. This applies to that audit only. The [HBA audit preparation and separate operator procedure](phase-02-9i-hba-audit-preparation.md) is the next read-only preparation gate. It has not been executed; role provisioning and migration remain NO-GO. Current-file HBA observations always require further review and cannot prove future authentication by themselves.

**Later HBA evidence:** the operator subsequently supplied the completed six-rule SQL HBA inventory. The [Windows OS review report](phase-02-9i-hba-os-review-preparation.md) supersedes the previous next-gate status: private OS discovery/source review and a completed, independently reviewed private plan require separate approval before collection. Broad IPv4/IPv6/local classifications may permit unintended paths if their ALL tokens are actual wildcards; no policy PASS is inferred. No role, HBA or privilege change is authorized.

## Exact proposed profile

| Object/property | Proposed state |
| --- | --- |
| Role attributes | LOGIN, NOSUPERUSER, NOCREATEDB, NOCREATEROLE, NOREPLICATION, NOBYPASSRLS, NOINHERIT |
| Connections | CONNECTION LIMIT 1; no role defaults or per-database role settings |
| Membership/ownership | None in either membership direction; no owned objects; no grant options |
| Database | CONNECT on `sportstats_test` only as a direct grant; no CREATE or direct TEMPORARY; effective TEMPORARY accepted only through PUBLIC |
| Schemas | USAGE on `platform`, `football`, `public`; no CREATE |
| Tables | SELECT on the exact 13 tables below, including EF history; no table/column writes, REFERENCES, TRIGGER, TRUNCATE or PostgreSQL 18 MAINTAIN |
| Sequences | No grant: the reviewed migration contains no sequences. If introduced later, an inventory-reviewed SELECT grant and updated verification are necessary; USAGE/UPDATE are not backup requirements |
| Large objects/RLS | No large-object grant or BYPASSRLS; these objects/features remain unsupported and block this workflow |
| Extra identity access | EXECUTE on `pg_catalog.pg_control_system()` for the existing cluster pinning checks, not for pg_dump itself |
| Future objects | No default privileges, broad predefined roles, automatic grants or ownership transfer |

The 13 table grants are:

```sql
GRANT SELECT ON TABLE platform."__EFMigrationsHistory", platform.sports,
 platform.competitions, platform.competition_external_ids, platform.seasons,
 platform.season_external_ids, football.teams, football.team_external_ids,
 football.season_teams, football.standing_snapshots, football.matches,
 football.standing_rows, football.match_external_ids TO sportstats_backup;
```

Full ordinary pg_dump needs CONNECT, appropriate schema USAGE and table SELECT. SELECT authorizes its ACCESS SHARE locks; ownership is unnecessary. Sequence state, where present, needs SELECT, not sequence USAGE/UPDATE. Large objects would require SELECT on every included object and additional preservation verification; do not filter them out to make a backup pass. RLS can prevent a complete dump under this role; the supported workflow rejects it rather than granting elevation or using `--enable-row-security`. No grant to `pg_read_all_data`, `pg_monitor`, `pg_read_server_files`, the migration role or an owner role is proposed. Metadata access is not permission to read password hashes or to perform a physical/cluster backup.

`public` USAGE is included because the current full-schema privilege audit checks user schemas including empty public; it grants no object creation. The extra control-system function reveals nonsecret cluster metadata, so approve that access explicitly. A database backup role does not replace the administrator needed for protected global recovery metadata, server configuration or Windows service recovery.

## SQL artifacts and fail-closed idempotency

All files are under `tools/SportStats.BackupRecovery`:

- `ReadOnly-BackupRoleEligibility.sql`: administrator-only pre-provisioning read-only check for PUBLIC CREATE/write/delegation conflicts and, if the role exists, its allowed profile. PUBLIC TEMPORARY is accepted under Option A. A pass does not certify the entire backup schema or authorize creation.
- `Propose-BackupRole.sql`: exact proposed provisioning entrypoint, pinned to administrator/session `postgres`, PostgreSQL 18.6/UTF8, IPv4 loopback port 5432, `sportstats_test` and cluster `7695811824955025708`.
- `BackupRole-Contract.sql`: shared assertion include used before/after grants and by read-only verification. Approve its hash as well as each entrypoint; an entrypoint hash alone does not pin its include.
- `ReadOnly-BackupRoleState.sql`: post-provisioning assertions in a repeatable-read READ ONLY transaction, usable as `postgres` or the newly authenticated backup role. It emits fixed success text and counts of other databases with effective CONNECT/TEMP, never their names or password information.
- `Test-BackupRolePreparation.ps1`: offline SQL inventory/guard/order checks; no native clients or database connections.

Provisioning owns one transaction and uses a nonblocking transaction advisory lock to serialize cooperating invocations. It creates the role only if absent, with no password literal. A newly created role therefore has no password until the separate interactive credential step. Existing roles are never silently altered, demoted, adopted after unsafe drift, or password-reset. Existing attributes, ownership, memberships, cross-database role-specific dependencies, direct grants and effective dangerous privileges must already match the allowed subset; otherwise the entire transaction fails. Repeated safe execution adds only missing intended grants. Positive read coverage is required after grants, immediately before the sole COMMIT.

The contract checks both table and per-column privileges, SELECT delegation, default ACLs, parameter ACLs, ownership and SET ROLE/membership exposure. The supported inventory is exactly the 13 current tables, no sequence, user routine, extra extension, RLS, partitioning or large object. New objects require a revised proposal, not `GRANT ... ON ALL` or `ALTER DEFAULT PRIVILEGES`. Final verification failures roll back newly created role and grants together. Password management is outside this idempotent transaction and must not be repeated automatically.

An advisory lock does not stop another DBA changing roles/ACLs. Agree an administrative/schema-change freeze through provisioning and fresh verification. Stop on any failure or uncertain commit; inspect with a fresh authorized read-only session rather than automatically retrying. Never drop/recreate an existing role or revoke existing users' rights as an implicit repair.

## Important restrictions and remaining blockers

**PUBLIC is additive, not a deny list.** PostgreSQL commonly grants CONNECT/TEMPORARY on databases and EXECUTE on routines to PUBLIC. Role-specific REVOKE and NOINHERIT cannot deny those rights. Approved Option A accepts effective TEMPORARY only through PUBLIC, including a NULL database ACL resolved through PostgreSQL defaults. Direct backup-role TEMPORARY grants remain rejected by the CONNECT-only direct ACL allowlist; memberships, ownership and grant options remain prohibited. PUBLIC database CREATE, schema CREATE and all existing relation/column write/delegation checks remain unchanged. No PUBLIC revoke or new TEMP grant is proposed. The historical TEMP-only diagnostic is preserved in the [diagnosis](phase-02-9i-public-privilege-diagnosis.md); current hashes and offline evidence are in the [implementation report](phase-02-9i-option-a-implementation.md).

TEMPORARY allows session-local objects and resource consumption; it does not itself grant permanent table writes or protected-data access. Use fresh dedicated backup sessions. Read-only transactions block CREATE TEMP but allow DML against existing temporary tables; session defaults are reversible by a credential holder. Temporary-table disk consumption is not capped by `temp_file_limit`. Preserve capacity monitoring, trusted fixed tooling, bounded process execution and the existing routine/extension exclusions. Future SECURITY DEFINER routines require explicit safe name-resolution review; `search_path=pg_catalog` alone does not place an existing temporary schema last. PostgreSQL 18 pg_dump resets several server timeouts, so the external process deadline remains mandatory.

Direct grants are limited to the intended database, and existing role-specific dependencies elsewhere reject. However roles are cluster-global, and PUBLIC CONNECT/TEMP on other databases remain effective. The verification counts are awareness, **not** proof of database isolation. Target-only authentication must be enforced by independently reviewed `pg_hba.conf` ordering before enabling a new LOGIN identity. The proposed TCP policy, requiring separate administrator approval if not already present, is:

```text
host sportstats_test sportstats_backup 127.0.0.1/32 scram-sha-256
host all            sportstats_backup 0.0.0.0/0    reject
host all            sportstats_backup ::/0         reject
host replication    sportstats_backup 0.0.0.0/0    reject
host replication    sportstats_backup ::/0         reject
local all           sportstats_backup              reject
local replication   sportstats_backup              reject
```

These role-specific lines must precede any broader allow/trust/SSPI/certificate rule that could match this role. Review any local-socket or other authentication path separately and reject it for this identity where applicable. This document neither edits/reloads HBA nor certifies existing rules. HBA controls connections, not SQL object privileges; both controls are necessary. Other users' authentication must remain unaffected by any later approved change.

This is a conceptual unquoted-token example, not a configuration patch. Database `all` excludes physical replication; the separate replication rejects and the unchanged NOREPLICATION contract address that path. `host` covers SSL/non-SSL and GSS-encrypted TCP; only IPv4 loopback is allowed here. Includes, quoted keywords, optional files, earlier broad rules and Windows new-connection behavior require the separate HBA review. No config change, reload, OS inspection or connection test is authorized by preparing that audit.

LOGIN without a password is **not** guaranteed inaccessible if trust, SSPI, peer or certificate authentication can admit it. Therefore prove the intended authentication boundary before creating the LOGIN role. Then provision the role and set its secret privately without a gap in authentication policy. On rerun, preserve an existing role's credential rather than resetting it.

The allowed ACL profile is not an immutable read-only SQL sandbox. Standard PUBLIC built-in routine access, such as large-object creation functions, can have side effects even when application table/schema writes are forbidden. This proposal assumes standard trusted pg_catalog definitions/ACLs and an authorized backup operator; it does not revoke builtin privileges for all users. NOINHERIT does not remove PUBLIC rights or, by itself, prevent SET ROLE. Re-run unsupported-object/security checks before every backup. Session read-only settings and timeouts are operational controls, not a role privilege boundary; no misleading `ALTER ROLE ... default_transaction_read_only` setting is added (existing prerequisite checks reject role defaults).

Further external gates: independently confirmed source identity/nonproduction classification; actual PUBLIC/schema/table/column/default ACLs and absence of unsupported objects; reviewed HBA/authentication; administrator authorization for exact file hashes; trusted binaries/private console/server logging policy; actual SQL compilation/execution and backup-role authentication. No live assertion has been made. Existing capacity, Linux locale/image parity, private restore SQL and verified recovery blockers remain unchanged.

## Explicit operator stages — none authorized now

### A. Next decision: read-only eligibility only

Authorize exactly one read-only administrator eligibility audit of the pinned target and the reviewed eligibility/include hashes. This is the recommended next action. No role/grant/HBA/password modification or backup is covered.

Use the fixed file-based wrapper in a fresh private, nontranscribed PowerShell process. It supplies and validates the complete database/host/port/user/script vector and dependency hashes internally. Do not reconstruct `$vector` interactively or approve a freshly recomputed digest for changed arguments. After independently reviewing the wrapper SHA256 and dependency pins listed in the investigation report, optional offline preview is:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-BackupRoleEligibility.ps1 -PlanOnly
```

After a new separate read-only decision and comparison of approved wrapper/dependency hashes, run this one command from repository root. The acknowledgment is fixed, not derived from editable arguments:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-BackupRoleEligibility.ps1 -ApprovalAcknowledgment 'APPROVED:BackupRoleEligibility:2c76c6357fa7b0adae48da3dd5d6c023ed9ceff9828e20268f07f9d407c97dd5'
if ($LASTEXITCODE -ne 0) { throw 'Eligibility audit failed; stop without retry or repair' }
```

Use PostgreSQL's private administrator password prompt, never PowerShell password variables, secret argv, transcripts or chat. The wrapper rejects unexpected PG environment overrides and sets bounded read-only options. P2901 means target rejection; P2902 means PUBLIC rejection; the old P0001 did not distinguish these. Success adds `RECOVERY_OK` after the SQL token. Native authentication/startup diagnostics still require a private console. A PUBLIC conflict or unsafe existing role stops here. Any follow-up catalog inspection requires its own read-only scope; no automatic rights repair.

### B. Separate role-provisioning decision — BLOCKED

Only after eligibility, full supported-schema review and authentication policy are evidenced, obtain explicit approval to create/grant **only** `sportstats_backup`, naming source identifiers and the provisioning/include SHA256 values. Exclude changing existing roles/PUBLIC/default privileges, backups, restores, Docker and migrations. Reconfirm no intervening administrator changes.

Use a new private administrator shell without PG overrides. The backup supervisor's read-only PGOPTIONS are inappropriate for this deliberate administrative write stage. The exact later command is:

```powershell
$proposal = (Resolve-Path ./tools/SportStats.BackupRecovery/Propose-BackupRole.sql).Path
Get-FileHash -LiteralPath $proposal,./tools/SportStats.BackupRecovery/BackupRole-Contract.sql -Algorithm SHA256
# AFTER explicit exact-hash provisioning approval and hash comparison only:
& 'C:\Program Files\PostgreSQL\18\bin\psql.exe' -X -W -h 127.0.0.1 -p 5432 -U postgres -d sportstats_test -v ON_ERROR_STOP=1 -v 'approve_backup_role_provisioning=PROVISION sportstats_backup sportstats_test 127.0.0.1:5432 7695811824955025708' -f $proposal
if ($LASTEXITCODE -ne 0) { throw 'Provisioning failed or uncertain; stop and inspect read-only' }
```

Do not add `-1`, extract statements, suppress errors or remove the advisory/contract checks. The approval flag records a decision; it cannot grant one. No password is in this file. SQL statement/lock limits are bounded; do not automatically raise them. Keep the private terminal supervised and cancel/stop for an unresponsive connection rather than blindly replaying.

### C. Separate private credential step

After confirmed provisioning and with the reviewed HBA boundary in force, separately authorize initial credential setting. Open a private interactive `psql -X -W -h 127.0.0.1 -p 5432 -U postgres -d sportstats_test`. Reconfirm the target before changing the new role's credential. In that interactive session only:

```text
SET password_encryption = 'scram-sha-256';
\password sportstats_backup
\quit
```

Enter/confirm the new secret only in psql's hidden prompt; do not write `ALTER ROLE ... PASSWORD '<secret>'`, connection strings, password files or environment secrets. `\password` avoids a plaintext SQL/history entry, but server/client logging and handling of authentication verifiers still require review. The server must of course retain its normal authentication verifier; no credential/verifier belongs in project artifacts or the report. Store any operator secret only through the approved credential-management process. Cancellation/failure leaves credential state unconfirmed; no automatic reset or retry.

### D. Separate read-only final verification

Authorize `ReadOnly-BackupRoleState.sql` plus the shared contract hash first as administrator, then as `sportstats_backup` using its private `-W` prompt and a fresh connection. Both must finish with `BACKUP_ROLE_STATE_PASS`. Use the same bounded invocation pattern as A with the relevant user and script; do not execute GRANT probes or write tests. Record only fixed status, timestamp, code hashes and the counts of other-database access privately. Membership/ownership/effective privilege failures stop the stage.

Next separately authorize the existing full `ReadOnly-BackupPrivileges.sql`, prerequisite/security/data collectors with `expected_role=sportstats_backup` and the pinned system identifier, as described in the main recovery runbook. Role-state success alone is neither a complete backup audit nor permission to run pg_dump. The new backup grantee is included automatically by existing security/restore role inventory; preserve the compared attributes, including LOGIN/NOINHERIT/connection limit, in any future isolated role reconstruction. No source password is copied to a restore container. `pg_control_system()` access in an isolated cluster is separate from the source grant; collectors there currently run as postgres.

## Verification evidence and independent reviews

The SQL is proposed and statically reviewed, not executed/compiled against PostgreSQL. Offline checks verify exact table grants, role attributes, transaction/include order, no prohibited role/ACL repairs, target pins, read-only entrypoints and the important effective-rights guards. They cannot prove live catalog semantics, PUBLIC state or authentication policy.

Independent Database review accepted the inventory, transaction/idempotency and privilege design. Security identified an omitted per-column SELECT delegation assertion; it was added. Database recommended the shared UTF8 target pin, also added. Both completed final read-only review of all four SQL artifacts and this procedure with no remaining code-blocking findings. Both confirmed PUBLIC/HBA and builtin-function limitations must remain explicit. Neither connected to PostgreSQL or changed files. Their attempted direct test invocation was stopped by the host execution policy; the lead ran the integrated suites using process-scoped execution-policy bypass, without changing persistent policy.

| Fresh offline check | Result |
| --- | --- |
| `Test-BackupRolePreparation.ps1` | 99 SQL structural/inventory checks passed |
| `Test-RecoveryPlan.ps1` | 73 checks passed |
| `Test-RecoveryProcess.ps1` | 214 fake-process checks passed |
| `Test-RecoveryValidation.ps1` | 82 synthetic checks passed |
| `Test-DeploymentBundle.ps1` | 42 offline guards passed |
| `git diff --check` and explicit new-file whitespace/conflict checks | Passed; normal Git line-ending advisory only |

Changed files: added the four SQL artifacts and role-preparation test above plus this document; updated the main backup/recovery runbook. Refreshed the ignored code-only SHA256 manifest for all current SQL/PowerShell preparation files. Existing uncommitted work is preserved; no application, EF migration, dependency or server configuration changed.

The outcome remains **NO-GO for live execution**. Option A implementation changes local policy artifacts only. Separate approval against the current reviewed hashes is required for another read-only eligibility audit; role creation and subsequent stages require their own approvals. The historical review/test counts above describe the earlier policy; the current implementation report supersedes them for Option A.

References: [PostgreSQL 18 GRANT and additive PUBLIC rights](https://www.postgresql.org/docs/18/sql-grant.html), [CREATE ROLE](https://www.postgresql.org/docs/18/sql-createrole.html), [pg_dump](https://www.postgresql.org/docs/18/app-pgdump.html), [psql password command](https://www.postgresql.org/docs/18/app-psql.html). These establish semantics, not live evidence for this instance.
