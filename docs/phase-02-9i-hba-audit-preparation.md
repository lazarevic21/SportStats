# Phase 2.9I: HBA audit preparation and approval-gated procedure

> **Path note (2026-12-13):** `<repo>` stands for the original local checkout path, which is redacted for privacy. The command digests below were computed over the real absolute path, so they cannot be reproduced from this text alone. This procedure is historical and must not be rerun.

Prepared 2026-10-21. **Offline preparation only. No live operation is authorized. Migration remains NO-GO.** The operator reports the latest eligibility result as:

```text
BACKUP_ROLE_ELIGIBILITY_PASS_ROLE_ABSENT
RECOVERY_OK
```

That evidence applies to that eligibility audit and snapshot only. It neither proves HBA isolation nor approves this audit or provisioning. The planned `sportstats_backup` role remains absent according to the supplied evidence. No connection, SQL execution, live HBA inspection/change, reload/restart, role/password/grant change, backup/restore, Docker, migration, importer apply, commit or push occurred during this preparation. Existing uncommitted work is preserved.

**Subsequent operator evidence:** the separately authorized SQL HBA inventory completed with six SCRAM-classified rules and `HBA_REVIEW_REQUIRED` / `HBA_AUDIT_COMPLETE`. The supplied exact output and conditional broad-rule findings are preserved in the [Windows OS review preparation](phase-02-9i-hba-os-review-preparation.md). Its separate private-discovery and plan-bound OS review approvals are the next gates. This observation does not authorize a SQL rerun, OS inspection, HBA change or provisioning. This earlier report's code fingerprints and procedures remain historical preparation evidence and its existing artifacts are unchanged.

## Required authentication boundary

The intended future identity may connect only to `sportstats_test` over TCP from literal IPv4 `127.0.0.1`, authenticated with explicit `scram-sha-256`. A connection from `::1` is a separate IPv6 path and is not allowed by this profile. Other databases, source addresses, local sockets and physical replication paths must not provide an alternate authentication route. Database CONNECT and the complete backup-role contract remain independently mandatory; PUBLIC CONNECT on other databases cannot be ignored.

HBA uses the first matching record, with no fallback after authentication failure. Rule placement matters across main files, included files and broad earlier entries. IPv4 rules do not cover IPv6. `host` covers SSL and non-SSL, including GSS-encrypted transport; `hostssl`, `hostnossl`, `hostgssenc` and `hostnogssenc` cover different transport subsets. `hostnossl` alone does not mean GSS encryption is disabled. `localhost`, hostnames, `samehost`, `samenet`, regexes, lists, role groups and database membership keywords need source-level analysis. A broad SCRAM rule may authenticate securely while still permitting the wrong database or endpoint. `trust`, SSPI, certificates, GSS, OAuth or other broad methods can also bypass the intended password-only boundary. `md5` is not accepted as an explicit SCRAM policy even when a SCRAM verifier causes negotiation of SCRAM. [HBA matching](https://www.postgresql.org/docs/18/auth-pg-hba-conf.html), [password authentication](https://www.postgresql.org/docs/18/auth-password.html).

The following is a **conceptual policy example only**, using unquoted keyword tokens. It is not a patch, authorization, or statement that these rules are present. Its role-specific block would need to precede every existing rule that could admit this role, while preserving other users' behavior:

```text
host  sportstats_test sportstats_backup 127.0.0.1/32 scram-sha-256
host  all            sportstats_backup 0.0.0.0/0    reject
host  all            sportstats_backup ::/0         reject
host  replication    sportstats_backup 0.0.0.0/0    reject
host  replication    sportstats_backup ::/0         reject
local all            sportstats_backup             reject
local replication    sportstats_backup             reject
```

Database `all` does not cover physical replication. The role's existing NOREPLICATION restriction remains mandatory as a separate control. Local rules matter wherever local sockets are supported/configured; do not assume the TCP rules cover them. An equivalent reviewed policy is possible, but the collector does not emulate or approve it.

The conceptual `host` allow requires SCRAM for either TLS or non-TLS on the permitted endpoint. SCRAM does not encrypt application/backup traffic. For this local nonproduction **administrator inventory only**, the new runner explicitly sets `PGSSLMODE=disable` and `PGGSSENCMODE=disable`, removing client transport fallback. This does not approve the future backup client's transport. A TLS-required profile needs separately reviewed HBA/client configuration, server certificate validation (`verify-full` with a valid identity/CA), and applicable certificate/channel-binding tests. Do not silently change this audit's transport if it fails.

## Exact SQL collection and limitations

`ReadOnly-HbaAudit.sql` verifies database/current and session `postgres` superuser, IPv4 server address/port, PostgreSQL 18.6 (`180006`), UTF8 and cluster `7695811824955025708`. It rejects if `sportstats_backup` exists, because this is specifically a pre-provisioning audit. The SQL uses a repeatable-read READ ONLY transaction, catalog search path, 60-second statement/5-second lock/15-second idle deadlines and explicit rollback. Child startup also enforces read-only, a 90-second transaction deadline and a 10-second connection timeout; native execution is bounded at 120 seconds including password entry.

The supported `pg_hba_file_rules` view is read **once** into a MATERIALIZED CTE. Every parsed rule is retained in order; no apparently irrelevant rule is filtered out. Empty, parse-error, malformed, incomplete-order or more-than-256-rule inventories reject. Invalid inventory emits only `HBA_INPUT_REJECTED`, which the wrapper rejects; a later SQL completion token cannot make it acceptable. The view may parse more input internally than the 257-row capture bound: SQL does not impose a hard byte/memory quota on configuration parsing. OS review must bound source sizes and include fan-out separately.

The output is a coarse inventory, not a general HBA parser or effective-policy verdict. SQL can report current parsed rules, expanded rule order, parser-error absence, selected runtime settings and whether the role is absent. It cannot establish all actual matching semantics, include provenance or future authentication. The view describes **current file contents**, not a universal snapshot of active authentication rules. On Windows, HBA changes apply to subsequent new connections; on other platforms reload state matters. No reload is performed by this audit. A repeatable-read transaction does not freeze filesystem contents or make a multi-file read atomic. [HBA inspection view](https://www.postgresql.org/docs/18/view-pg-hba-file-rules.html), [HBA file behavior](https://www.postgresql.org/docs/18/auth-pg-hba-conf.html).

PostgreSQL's view loses keyword quoting information. For example, displayed `all` could originate from a wildcard or a quoted literal. `ALL` below therefore means a **possible** wildcard, never proof of a wildcard deny. `OTHER` and `COMPLEX` do not prove a rule cannot match. Parsed `@` lists do not retain full provenance. Include directives and missing optional includes are not a complete inventory in the view. Expanded order helps review but does not replace it. [PostgreSQL HBA inspection implementation](https://raw.githubusercontent.com/postgres/postgres/REL_18_6/src/backend/utils/adt/hbafuncs.c).

## Output contract

Accepted collection output has these frames, followed by process exit zero:

```text
HBA_SETTINGS|<server_ssl_on:t/f>|<unix_socket_directories_nonempty:t/f>|<password_encryption_is_scram:t/f>
HBA_RULE|<rule_number>|<source_id>|<line_number>|<type>|<db_class>|<user_class>|<address_class>|<auth_class>|<options_class>
HBA_TOTAL|<1..256>
HBA_REVIEW_REQUIRED
HBA_AUDIT_COMPLETE
```

There is one RULE line per parsed rule. `rule_number` is consecutive expanded order. `source_id` is a collection-local numeric rank of source filenames in database C collation order, not a content hash or stable identity. It reveals no path; private OS review must inventory the actual source files and map those ranks/line numbers. DB/user classes are TARGET, ALL, OTHER or COMPLEX. Address classes are LOCAL, IPV4_LOOPBACK_EXACT, IPV6_LOOPBACK_EXACT, IPV4_ANY, IPV6_ANY, OTHER or COMPLEX. Authentication classes are SCRAM, REJECT or OTHER. Options are NONE/PRESENT only. All six supported HBA record types remain visible.

No raw filenames, database/user tokens, authentication options, parser errors or server errors are emitted. Options may contain LDAP/RADIUS secrets, so never collect the raw view or enable verbose native error output as a workaround. `password_encryption` is a runtime default, not evidence of any role's verifier; the role does not yet exist. The SSL setting is server configuration, not proof that a connection used TLS. Socket-directory nonemptiness is not proof of an accessible socket.

The supervisor buffers at most 131072 characters per stream, discards bounded stderr, and publishes stdout only after zero exit, complete protocol validation and cleanup. Invalid streams, timeout, termination failure, artifact/digest mismatch, ambient PG configuration or missing approval fail closed with fixed `HBA_AUDIT_REJECTED` and exit 1. A valid inventory **always** says HBA_REVIEW_REQUIRED; completion is not an authentication/provisioning PASS. The hidden password prompt is suppressed with stderr; a private attended console is required.

## What still needs separate review or testing

| Boundary | Required evidence; none obtained during this preparation |
| --- | --- |
| Running instance and paths | Privately confirm service executable/start arguments, effective `hba_file` location and configuration overrides against trusted inventory. Do not guess the installation default. Any extra SQL/OS inspection needs its own approved scope. |
| Source files and permissions | Review main HBA, nested `include`, `include_if_exists`, `include_dir`, and `@` name-list dependencies; actual quoting, canonical paths, ownership/ACLs, symlink/reparse redirection, directory insertion permissions and file-size/include limits. Protect raw options and paths. |
| Ordering and drift | Preserve include insertion order and `include_dir` C-locale filename order. Account for absent optional files that could appear later. Agree a configuration freeze and retain private content fingerprints; SQL alone cannot freeze or authenticate files. |
| Effective activation | Establish platform-specific current/loaded behavior and last successful configuration handling without reloading/restarting. A clean current file view is not proof of all connection outcomes. |
| Actual backup authentication | Only after separate HBA assessment, role-provisioning and private credential approvals, test a fresh backup-role connection to the intended endpoint and rejection of wrong database, IPv6, other source/transport and local paths where applicable. A TCP failure alone does not prove HBA rejection. Physical replication remains denied by role and HBA controls. |

No backup-role connection test is possible before the role exists. Tests involving alternate hosts, network paths or extra SQL require separately specified scope. Role provisioning must not occur merely because the administrator inventory succeeded. Preserve the existing rule contract, PUBLIC TEMP decision, target-only authentication, protected secrets, supported inventory and all backup/recovery validation gates.

## Reviewed artifacts and command

Five new files are under `tools/SportStats.BackupRecovery/`. No existing SQL/supervisor/digest was changed:

| Artifact | SHA-256 |
| --- | --- |
| `ReadOnly-HbaAudit.sql` | `04128D827C37EFCFB73CBAD128C0BAACAE58A79B37DA5FCEDA6FB6201F7C548E` |
| `HbaAudit.ps1` | `2A3C0E5A4926939B674E406089F8E73FE415BAF6B8FF5BD39991CED99888F369` |
| `Invoke-HbaAudit.ps1` | `C44E25D6D76640BC43B9854A74BCFCA9EBBBA36E188A27CD2670645FC7552472` |
| `Test-HbaAuditSql.ps1` | `927CB29CBD27FA86016FAB4F7FF6183D51C2EE50132AF91E1556600AFC463241` |
| `Test-HbaAudit.ps1` | `A30D4E2B74F8011FA97C20AF5B7D9DE24E55AEECCA70B6BDF0D98E6F878439F8` |

New ignored code-only manifest: `.local/Phase29I.hba-reviewed-tools.json`, SHA-256 `D5DE4DD14FDF35B9B41B3560470960A16BD9598A2BA890A53ED2AC5BF49FA14A`. It contains five fingerprints and no target evidence. The existing 24-entry recovery manifest and previous reviewed artifacts remain unchanged. Retain a trusted copy outside the checkout; the manifest does not authenticate itself.

New fixed command digest: `540072850e29aaad27636380c3fa9965b2d9157c332e8a27e902e4adc9799a46`. Algorithm remains UTF8 SHA-256 of executable path + NUL + ordered arguments joined by NUL. Executable is `C:\Program Files\PostgreSQL\18\bin\psql.exe`; arguments are `-X -qAt -W -h 127.0.0.1 -p 5432 -U postgres -d sportstats_test -v ON_ERROR_STOP=1 -f <repo>\tools\SportStats.BackupRecovery\ReadOnly-HbaAudit.sql`. All inherited PG variables are rejected; only the child receives fixed read-only/timeouts and disabled SSL/GSS encryption. The wrapper exposes no target, SQL, timeout, transport or process-factory overrides. Dependency hashes and reparse ancestors are checked before loading the helper. The entrypoint's own hash must be independently verified before invoking it. Trusted binary/DLL/OS integrity and protection against local hash/use races remain prerequisites.

Documentation changes are this new report and references in `phase-02-9i-dedicated-backup-role.md` and `phase-02-9i-backup-recovery-preparation.md`. Existing role, PUBLIC and migration policy artifacts were preserved.

## Offline verification and results

All ten Phase 2.9I offline suites passed: **789 counted checks plus the existing PUBLIC SQL fixture suite**. New SQL checks: 77; new HBA runtime/protocol checks: 59. Existing results remain preparation 119, eligibility integrity 79, recovery plan 73, supervision 214, validation 82, PUBLIC diagnostic runtime 44 and deployment guards 42. Tests use source/semantic fixtures, fake processes, synthetic streams and PowerShell PlanOnly/denied/tampered-entrypoint calls; no PostgreSQL/native backup/Docker client is launched. SQL is not compiled or evaluated by these offline checks.

New coverage includes exact target/role-absence guards, one MATERIALIZED inspection, bounds and parser-error handling, complex/quoted-token observation classes, full record order, protocol completeness and counts, malformed/secret-like output rejection, 256/257 boundaries, nonzero exit, stream overflow, mock timeout/kill failure, environment rejection, missing/wrong approval, tampered dependency and fixed transport/command settings.

From `<repo>`, these are **offline-only** reproduction steps:

```powershell
$ErrorActionPreference = 'Stop'
$manifest = '.\.local\Phase29I.hba-reviewed-tools.json'
if ((Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash -cne 'D5DE4DD14FDF35B9B41B3560470960A16BD9598A2BA890A53ED2AC5BF49FA14A') {
    throw 'Reviewed HBA manifest mismatch'
}
$entries = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
if ($entries.Count -ne 5) { throw 'HBA manifest inventory mismatch' }
foreach ($entry in $entries) {
    if ((Get-FileHash -LiteralPath $entry.File -Algorithm SHA256).Hash -cne $entry.Sha256) {
        throw 'Reviewed HBA artifact mismatch'
    }
}
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-HbaAudit.ps1 -PlanOnly
if ($LASTEXITCODE -ne 0) { throw 'Offline HBA plan rejected' }
$suites = @(
    'SportStats.BackupRecovery/Test-HbaAuditSql.ps1',
    'SportStats.BackupRecovery/Test-HbaAudit.ps1',
    'SportStats.BackupRecovery/Test-BackupRolePreparation.ps1',
    'SportStats.BackupRecovery/Test-PublicPrivilegeDiagnosticSql.ps1',
    'SportStats.BackupRecovery/Test-PublicPrivilegeDiagnostic.ps1',
    'SportStats.BackupRecovery/Test-EligibilityCommandIntegrity.ps1',
    'SportStats.BackupRecovery/Test-RecoveryPlan.ps1',
    'SportStats.BackupRecovery/Test-RecoveryProcess.ps1',
    'SportStats.BackupRecovery/Test-RecoveryValidation.ps1',
    'SportStats.MigrationDeployment/Test-DeploymentBundle.ps1'
)
foreach ($suite in $suites) {
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path '.\tools' $suite)
    if ($LASTEXITCODE -ne 0) { throw ('Offline suite failed: ' + $suite) }
}
git diff --check
if ($LASTEXITCODE -ne 0) { throw 'Whitespace check failed' }
```

Use a clean inherited PG environment without printing values. Process-scoped execution-policy bypass must be locally permitted and does not change persistent policy. Explicit whitespace/conflict checks also cover new/untracked files because `git diff --check` alone does not inspect them.

## Proposed live procedure: separate approval required

**Do not run now.** After reviewing this report, an operator must separately authorize one administrator read-only HBA inventory, naming the exact target, hashes, command digest, chosen non-SSL/non-GSS loopback profile and private attended console. This approval must exclude configuration reads outside the stated SQL scope, OS changes, reload/restart, provisioning and connection tests. Prior eligibility approval does not cover this operation.

Independently compare the entrypoint and all dependency hashes with the trusted record. Use a fresh `-NoProfile -File` process in the exact checkout. Do not supply credentials through arguments, environment, files or transcripts; enter the postgres password only at the native hidden prompt (its text is suppressed). The following is a future procedure, not execution permission:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-HbaAudit.ps1 -ApprovalAcknowledgment 'APPROVED:HbaAudit:540072850e29aaad27636380c3fa9965b2d9157c332e8a27e902e4adc9799a46'
if ($LASTEXITCODE -ne 0) { throw 'HBA inventory rejected; stop without retry or repair' }
```

On any failure stop; do not retry with different transport, raw SQL, verbose diagnostics, changed pins or higher limits. Accepted output must end with REVIEW_REQUIRED and COMPLETE. Retain only the sanitized report in protected operator evidence. Then obtain separate authorization for the OS/configuration review and, later, controlled authentication tests. Do not create the backup role or proceed with backup/migration from this result alone.

## Independent review and remaining limits

**Independent Database review: accepted, no unresolved findings.** A Database Engineer separate from the SQL implementer reviewed SQL, helper, wrapper, tests and this operator report; independently passed 77 SQL and 59 runtime checks; verified all five artifact hashes and the manifest; and ran only the offline PlanOnly preview with the recorded digest. The reviewer confirmed current-file/quote-loss/include/IPv6/replication/Windows caveats and separate OS/test approvals.

**Independent Security review: accepted, no unresolved findings.** A Security Engineer independently reviewed the same final artifacts and report; passed 77 SQL and 59 runtime checks; and verified all five artifact hashes and the manifest. The reviewer confirmed sanitized bounded output, transport and approval controls, required manual review, OS source/permissions review and gated future authentication tests. Neither final reviewer implemented the SQL, edited files or connected to PostgreSQL.

Lead final checks passed the ten-suite regression run, five-entry manifest verification, unchanged prior 24-entry manifest verification, offline PlanOnly preview, `git diff --check` and explicit whitespace/conflict checks covering all nine new/updated files, including ignored/untracked artifacts. Existing review fingerprints and command digests remain intact.

**Ready for a separately authorized read-only observation-only execution.** SQL compilation, actual files/current active authentication, administrator password prompting, real process termination and future backup authentication remain unverified. Read-only collection can cause normal server logging and filesystem reads; it does not imply zero physical server activity. **Preparation readiness never authorizes live execution. Migration remains NO-GO.**
