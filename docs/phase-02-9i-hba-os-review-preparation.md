# Phase 2.9I: Windows HBA OS review preparation

Prepared 2026-10-21. **Offline preparation only. No OS observation, PostgreSQL connection, SQL execution or configuration change is authorized. Migration remains NO-GO.** Existing uncommitted work and all previous reviewed SQL/runtime artifacts are preserved.

## Supplied evidence and findings

The operator reports a successful eligibility audit (`BACKUP_ROLE_ELIGIBILITY_PASS_ROLE_ABSENT`, `RECOVERY_OK`) and this separately approved SQL inventory:

```text
HBA_SETTINGS|f|f|t
HBA_RULE|1|1|113|local|ALL|ALL|LOCAL|SCRAM|NONE
HBA_RULE|2|1|115|host|ALL|ALL|IPV4_LOOPBACK_EXACT|SCRAM|NONE
HBA_RULE|3|1|117|host|ALL|ALL|IPV6_LOOPBACK_EXACT|SCRAM|NONE
HBA_RULE|4|1|120|local|COMPLEX|ALL|LOCAL|SCRAM|NONE
HBA_RULE|5|1|121|host|COMPLEX|ALL|IPV4_LOOPBACK_EXACT|SCRAM|NONE
HBA_RULE|6|1|122|host|COMPLEX|ALL|IPV6_LOOPBACK_EXACT|SCRAM|NONE
HBA_TOTAL|6
HBA_REVIEW_REQUIRED
HBA_AUDIT_COMPLETE
```

| Confidence | Finding |
| --- | --- |
| Confirmed supplied snapshot | Six parsed records, SCRAM classifications and no reported options; server SSL off, socket-directory setting empty, password-encryption default SCRAM. The role was absent at the supplied eligibility audit. These were not independently repeated. |
| Conditional security implication | If database/user ALL tokens are unquoted wildcards, rules 1-3 could admit the future backup role through normal database paths, including other databases and IPv6, once a credential and CONNECT permit access. SCRAM authenticates identity; it does not restrict that identity to one database or source address. |
| Likely, unconfirmed | The layout resembles a common default HBA. COMPLEX database fields might be replication keywords, but the SQL classes cannot establish that. |
| Unknown | Exact files, quoting, include/name-list dependencies, actual service/process identity, effective configuration location, permissions, current listeners, other-database CONNECT, and future authentication. One source ID does not prove there is only one source/dependency file. Empty socket directories are not proof that every local path is impossible for every future configuration. |

The SQL view loses quoting/provenance information. No current isolation PASS is justified by these observations. The OS review must retain source quoting and manually examine first-match behavior across the complete expanded source set. Protected application-data access remains independently controlled by the backup-role contract.

## Proposed policy adjustment: proposal only

Retain all existing application/admin rules. Add a role-specific block before any existing expanded rule that could admit `sportstats_backup`. The readable seven-rule proposal remains:

```text
host  sportstats_test sportstats_backup 127.0.0.1/32 scram-sha-256
host  all            sportstats_backup 0.0.0.0/0    reject
host  all            sportstats_backup ::/0         reject
host  replication    sportstats_backup 0.0.0.0/0    reject
host  replication    sportstats_backup ::/0         reject
local all            sportstats_backup             reject
local replication    sportstats_backup             reject
```

These are proposed records with **unquoted** keyword tokens, not the contents of an observed file or an executable patch. Only the new identity is matched; existing users retain their current rules. Exact placement, source file, line endings and collateral behavior require private source review first. Combining database fields could reduce line count, but the explicit records are easier to review and preserve the already reviewed policy.

Physical replication needs separate coverage because database `all` excludes it; NOREPLICATION remains mandatory. `host` covers TLS/non-TLS and GSS-encrypted TCP. This policy permits those transports only at the specified endpoint with SCRAM; it does not promise traffic encryption. A TLS-only decision would require a separate client/server policy review. IPv6 `::1` is not IPv4 `127.0.0.1`. Earlier matching rules win without authentication fallback. Windows applies HBA changes to subsequent connections, so any future edit needs an administrative freeze and immediate verification, not an assumption that a later reload is the activation gate. [PostgreSQL HBA semantics](https://www.postgresql.org/docs/18/auth-pg-hba-conf.html).

No patch was generated or applied. A future change must separately approve exact before/after bytes, all affected files, a protected rollback copy, administrative access preservation and verification. Rollback after the backup role exists could reintroduce broad access; it must be coordinated and separately approved. Do not automatically revoke privileges, disable the role, repair ACLs or alter other users as a fallback.

## Review workflow and target binding

The workflow has two separately authorized OS stages. **The actual private plan cannot be completed from current evidence. Do not substitute guessed service names or installation paths.**

1. **Private discovery and source review.** Authorize bounded, read-only local Windows discovery in a private attended administrative console. Independently associate the machine/service/process with the prior SQL target. Discover configured service identity, executable and exact startup arguments; running PostgreSQL executable/arguments, parent relationship and PID; actual data/configuration/HBA locations; all configuration overrides and dependencies; permissions and fingerprints. No SQL, PostgreSQL executable, reload, restart or write is part of this stage. Its private dossier must be reviewed before constructing a plan. This document does not execute or automatically perform discovery.
2. **Plan-bound collection.** Construct a private plan using the non-executable template, independently review its exact bytes/SHA-256 and scope, then separately authorize one supervised collection against that plan. The collector verifies only the approved source set and metadata. It cannot turn operator-supplied target strings into independent proof of the cluster/database identity.

The target labels are fixed to Windows PostgreSQL 18.6, `127.0.0.1:5432/sportstats_test`, administrator `postgres`, cluster `7695811824955025708`, planned `sportstats_backup`. Automated observations compare exact reviewed service/runtime command hashes and executable paths/hashes, service SID, running state, service-to-main-process relationship, `postmaster.pid` first-line PID and IPv4 port-5432 listener ownership. `PG_VERSION` must be 18; protected control/PID/options/configuration files must match plan hashes. The control file is **not decoded**, binary version 18.6 is not inferred from PG_VERSION, and database/user/role absence are not newly observed by OS code. Manual target association remains mandatory.

Service configured state and the running process are separate observations. `pg_ctl runservice` versus direct `postgres` parenting must match the supported direct/parent relationship; other wrappers stop unresolved. Exact hashes bind arguments without printing them. Domain account SID translation may involve Windows identity lookup and must be within the private discovery/collection authorization; unsupported or inaccessible identity lookup rejects. The collector uses local CIM, not remote computer parameters. [Windows service properties](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-service).

`-D`/PGDATA are insufficient to establish the effective data/HBA location. Private review must resolve `config_file`, `data_directory`, `hba_file`, startup `-c`/`-o`, `postgresql.auto.conf`, main configuration and configuration includes with actual precedence. The provided collector does **not** implement PostgreSQL's configuration resolver. CONFIG include directives are unsupported and reject; do not flatten, edit or bypass source checks to make them pass. If the installation uses unsupported syntax, stop and seek a reviewed extension or separately scoped manual-only review. The supplied HBA path is a reviewed assertion, never automatically certified as the effective `hba_file`. [PostgreSQL file locations](https://www.postgresql.org/docs/18/runtime-config-file-locations.html), [configuration precedence](https://www.postgresql.org/docs/18/config-setting.html).

## Source, permission and drift coverage

| Area | Automated checks and required manual follow-up |
| --- | --- |
| Main HBA/includes | Supports a narrow source grammar, nested `include`, `include_if_exists`, `include_dir`, whole-token double quotes and direct `@` name files. Approved paths only; expansion at the reference point, include-directory ASCII/C-compatible ordering, dotfile and lowercase `.conf` selection, cycle/depth/rule limits. All dependencies need exact plan fingerprints. |
| Unsupported syntax | Rejects backslashes/continuations (even in comments), escaped/doubled/embedded quote forms, non-ASCII/BOM/invalid UTF8, nested name-list references, quote-bearing name-file contents, CONFIG includes and unlisted sources. Quoted `@` tokens are not semantically distinguished from references by this counter; private source review must resolve their meaning. This is a dependency counter and structural subset checker, **not a PostgreSQL parser or first-match evaluator**. Arbitrary address/method tokens can be counted; a completed count is not syntax validity or policy correctness. |
| Optional sources | Absence must be explicitly listed as OPTIONAL_MISSING, with a pinned parent-directory inventory. Missing optional files and include-directory membership are checked again. Later creation, insertion or renaming remains a drift surface; any change invalidates prior approval. |
| Paths | Local fixed-drive absolute paths within reviewed roots only; reject UNC/device/drive-relative/ADS/traversal/reserved/ambiguous forms. Reject reparse ancestors, multi-link files, and normalized final-handle paths that differ from approved lexical paths. Alias/substitution/network paths are unsupported. Root/ancestor ACL identity is not atomically locked with every handle; no hostile-administrator guarantee is claimed. |
| Ownership/DACL | Owner must be a separately reviewed trusted SID. Null DACLs and unsupported/generic ACE forms reject. Any untrusted allow for write/append/create/delete-child/DELETE/WRITE_DAC/WRITE_OWNER/write-attributes or extended attributes rejects, even when a deny might counteract it. Actual source/plan file public-read rights also reject to protect possible authentication options. Ancestor/binary ordinary reads are permitted. |
| Ancestors | Every source/binary ancestor is checked, including directory insertion/deletion and replacement exposure. A standard volume-root ACL may fail these conservative checks. Never add broad Users/Everyone/Authenticated Users to trusted principals or automatically change permissions to force acceptance. |
| Trust-model limits | The SID allowlist is reviewed input. The tool does not expand every domain/local group or calculate Windows effective access, SCM/service-object change permissions, privileges or backup/restore token bypass. These remain manual gates; trusted service/admin principals can still change configuration. |
| Drift | Recheck source hashes, missing files, directory membership, security descriptors, binary/service/runtime identity and private-plan bytes/security before publishing. Agreement is two observations, not proof that no transient change occurred or that files were read atomically. Require an administrative/configuration freeze. |

ACL checks use SID access rules and raw descriptor types, not localized `icacls` text. File handles are read-only, deny concurrent write/delete sharing for the read, check link count/attributes and normalized final paths before byte/hash extraction. Directory enumeration is bounded. The same-handle checks do not eliminate all ancestor/ACL races. [Windows file access rights](https://learn.microsoft.com/en-us/windows/win32/fileio/file-security-and-access-rights), [final handle paths](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getfinalpathnamebyhandlew).

## Execution limits, privacy and output

Limits: 64 source files, 64 directory inventories, 16 pinned roots, 256 entries per directory, 256 KiB per source, 2 MiB aggregate source bytes, HBA include depth 8, 256 expanded rules. Private plan: 2 MiB. Executable hashing: 128 MiB per approved binary. CIM operation timeout: 5 seconds; cooperative engine deadline: 30 seconds. The parent supervises the owned PowerShell child for 120 seconds plus up to 5 seconds termination wait, with 131072-character stdout/stderr caps, no shell execution, closed stdin and hidden window. It buffers and validates all output before publication; stderr is discarded. Child failure/timeout/cleanup failure publishes only `HBA_OS_REVIEW_REJECTED` and exit 1.

Private plan, raw HBA/configuration/name files, options, paths, command lines, SIDs and security descriptors never enter the public report/protocol. They exist in private process memory; do not transcribe, screen-share, log raw exceptions or enable verbose tracing. Plan paths are necessarily visible to privileged local process observers. Protect the dossier/plan outside the checkout with reviewed ACLs and retention; no credentials belong in the plan. HBA authentication options can contain secrets. The collector loads a small pinned Win32 interop definition through built-in Add-Type; compiler/temp files, process/module activity and ordinary Windows logging can occur. Read-only means no target configuration/database mutation, not physically zero OS writes. No PostgreSQL or service-control executable is launched.

Success is six sanitized lines, not a security PASS:

```text
HBA_OS_COUNTS|<files>|<directories>|<expanded_rules>|<missing_optional>
HBA_OS_CONFIG_RESOLUTION_REQUIRED
HBA_OS_TARGET_ASSOCIATION_REQUIRED
HBA_OS_AUTHENTICATION_TEST_REQUIRED
HBA_OS_REVIEW_REQUIRED
HBA_OS_REVIEW_COMPLETE
```

The engine's pure adapters are test seams, not public execution parameters. Use only `Invoke-HbaOsReview.ps1`; the internal collector is not an independently supported entrypoint. Both require the exact plan-hash acknowledgment and pinned core artifacts. The parent additionally pins the collector and enforces the external deadline. An acknowledgment records a separate decision; it is not authorization or protection against a malicious privileged local user. Direct unsupported collector invocation loses the parent hard deadline; do not use it.

## Files and SHA-256

New files under `tools/SportStats.BackupRecovery/`:

| Artifact | SHA-256 |
| --- | --- |
| `HbaOsReview.ps1` | `C9D2B6F828738747F65C770ADC1451589FB25EA80099A3C40EB99421163E4B84` |
| `HbaOsWindows.ps1` | `00962EE29DA54155E4077007CD13268417EEFCF553F0B630357CB8D7ED7331D5` |
| `HbaOsProcess.ps1` | `256168EB1B08DE24B6766E3743E1932716E5416FEA555959CD2C029791A412E6` |
| `Collect-HbaOsReview.ps1` | `2F491AEA08CB0EDB8735A8AD7346FDCABA8232325B8E151AA7CB6D2E912087A5` |
| `Invoke-HbaOsReview.ps1` | `F91120E7DAD4C17ED52B7A7C9E4F00D79160802AE7329E9A2FACE184814786AE` |
| `HbaOsReview.Plan.template.json` | `731F8B6F9C415E3199C76210903C7B9013B71841A6B2989E8CD6E2B357649A1C` |
| `Test-HbaOsReview.ps1` | `5242D641683FB58593B36860A80B080FC9857D55CBB10AF7B07A4DF91D7F8E23` |
| `Test-HbaOsWorkflow.ps1` | `D4FD8350364166DE0E641F018B67A8385020D651B7BEC7A041C97A3E3FFD5580` |

New ignored eight-entry code/template manifest: `.local/Phase29I.hba-os-reviewed-tools.json`, SHA-256 `B5F00E277AD2ED3ED5F822023E797CE99B22913B62FFFDA9174DC3284EF621E3`. It contains no OS evidence. Previous 24-entry recovery and five-entry SQL-HBA manifests and their referenced code remain unchanged. The private operational plan must never be added to this manifest or Git.

Fixed tool ReviewId: `58a8138d80802de8d1ff2c7ebf9e5cb80461e3629e12acca55b0fb3f129af636`. It is SHA-256 of UTF8 lines `filename=UPPERCASE_SHA256` for HbaOsProcess.ps1, HbaOsReview.ps1 and HbaOsWindows.ps1 in ordinal filename order, joined by LF without a trailing LF. Both entrypoints pin those bytes; the parent also pins collector bytes. Its own hash must be checked independently. Existing eligibility and SQL-HBA command digests are unchanged. There is no fixed live OS argv digest before a private plan path/hash is reviewed; the supported child grammar is fixed to Windows PowerShell `-NoProfile -NonInteractive -ExecutionPolicy Bypass -File` the internal collector with only private plan path, reviewed hash and acknowledgment. No caller-supplied executable, OS target, script, timeout or adapter is accepted.

Other changes: this new report and references in `phase-02-9i-hba-audit-preparation.md` and `phase-02-9i-dedicated-backup-role.md`. No previous SQL, PUBLIC policy, supervisor, role/grant, application, migration or importer file was changed by this task.

## Offline tests and exact reproduction

Twelve offline suites passed: **915 counted checks plus the existing PUBLIC SQL fixture suite**. New engine: 75; new workflow: 51. Existing results: backup preparation 119, eligibility integrity 79, recovery plan 73, process supervision 214, recovery validation 82, PUBLIC runtime 44, HBA SQL 77, HBA runtime 59, deployment guards 42. New fixtures cover malformed source structure/encoding, include cycles/depth/directory expansion, optional absence, direct and unsupported nested name files, quotes, byte bounds, independent labeled precedence examples, path redirection, weak/null/unsupported ACLs, broad trusted SIDs, target/identity drift, output validation, process bounds, wrong/missing approval, template rejection and artifact tampering.

Tests use in-memory adapters and generated synthetic tamper files only. Real subprocess calls are PowerShell PlanOnly/denied paths; no live adapter, CIM, live Get-Acl, Win32 file-handle interop, PostgreSQL or network observation is executed. Read-only service/ACL/PInvoke integration and real termination are unverified, deliberately. Source assertions cannot replace future integration evidence. The precedence fixture is a finite independent policy model, not an interpreter for arbitrary PostgreSQL rules.

From the existing repository root, exact offline-only verification is:

```powershell
$ErrorActionPreference = 'Stop'
$manifest = '.\.local\Phase29I.hba-os-reviewed-tools.json'
if ((Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash -cne 'B5F00E277AD2ED3ED5F822023E797CE99B22913B62FFFDA9174DC3284EF621E3') {
    throw 'Reviewed OS tools manifest mismatch'
}
$entries = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
if ($entries.Count -ne 8) { throw 'OS tools inventory mismatch' }
foreach ($entry in $entries) {
    if ((Get-FileHash -LiteralPath $entry.File -Algorithm SHA256).Hash -cne $entry.Sha256) { throw 'Reviewed OS artifact mismatch' }
}
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-HbaOsReview.ps1 -PlanOnly
if ($LASTEXITCODE -ne 0) { throw 'Offline OS review plan rejected' }
$suites = @(
    'SportStats.BackupRecovery/Test-HbaOsReview.ps1',
    'SportStats.BackupRecovery/Test-HbaOsWorkflow.ps1',
    'SportStats.BackupRecovery/Test-BackupRolePreparation.ps1',
    'SportStats.BackupRecovery/Test-PublicPrivilegeDiagnosticSql.ps1',
    'SportStats.BackupRecovery/Test-PublicPrivilegeDiagnostic.ps1',
    'SportStats.BackupRecovery/Test-EligibilityCommandIntegrity.ps1',
    'SportStats.BackupRecovery/Test-RecoveryPlan.ps1',
    'SportStats.BackupRecovery/Test-RecoveryProcess.ps1',
    'SportStats.BackupRecovery/Test-RecoveryValidation.ps1',
    'SportStats.BackupRecovery/Test-HbaAuditSql.ps1',
    'SportStats.BackupRecovery/Test-HbaAudit.ps1',
    'SportStats.MigrationDeployment/Test-DeploymentBundle.ps1'
)
foreach ($suite in $suites) {
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path '.\tools' $suite)
    if ($LASTEXITCODE -ne 0) { throw ('Offline suite failed: ' + $suite) }
}
git diff --check
if ($LASTEXITCODE -ne 0) { throw 'Whitespace check failed' }
```

Use a clean inherited PG environment without printing values. Process-scoped execution-policy bypass does not change persistent policy. Explicit new/untracked-file whitespace/conflict checks supplement Git's tracked-file check. The PlanOnly command verifies tool artifacts only; it does not read a private plan or invoke OS adapters.

## Private plan and separately approved operator procedure

**Do not execute now.** The template is deliberately non-executable and contains no real OS paths/SIDs. After a separate private-discovery authorization, retain a protected dossier outside the checkout and manually review:

- Local machine/service/process association with the prior SQL cluster evidence; service-object/SCM change permissions; actual account and trusted group membership, privilege bypass and binary/DLL integrity.
- Configured and running command lines, environment/startup overrides and effective config/data/HBA source resolution. Include all relevant CONFIG paths, including postgresql.auto.conf where present; unresolved redirects block association.
- Raw quoting, authentication methods/options, include insertion order, missing optional files, include-directory C order and `@` name-list provenance. Follow unsupported nested dependencies manually without treating collector rejection as permission to bypass it.
- Exact source hashes, owner/DACL/ancestor exposure and directory membership fingerprints; freeze the source set and document applicability/activation timing.

The private plan's fields follow the template. File kinds HBA/NAMES/CONFIG/CONTROL/VERSION/PID/OPTS carry lower-case SHA-256; OPTIONAL_MISSING carries null and requires a parent directory record. Mandatory data anchors are PG_VERSION, global/pg_control, postmaster.pid and postmaster.opts under the asserted data directory. ConfigPaths must refer to listed CONFIG files. All paths must be inside specific PinnedRoots (a whole drive root is forbidden). Directory hashes are SHA-256 of UTF8 ASCII entry names sorted ordinal and joined by LF without a trailing LF, covering all names, not just `.conf`. Command hashes are UTF8 SHA-256 of exact CIM strings without normalization. Binary hashes are exact bytes. TrustedSids must be independently justified; never include broad principals to pass a check.

Do not use the supplied SQL output as a substitute for those private anchors. The completed plan's exact bytes and hash must receive independent Database/Security review and a **new explicit operator approval** for one bounded collection. The approval must name this tool ReviewId, all artifact hashes, private plan hash, read-only scope, limits, confidentiality conditions and all exclusions. It must not authorize SQL, role creation, configuration changes, reload/restart, backup, migration or authentication tests.

Only after that approval, the operator may privately set these variables without logging their values. The proposed invocation is intentionally not populated with a real plan path or plan hash:

```powershell
# FUTURE APPROVED PRIVATE CONSOLE ONLY. Values come from a separately reviewed record.
$privatePlan = Read-Host 'Approved private plan path (do not log)'
$reviewedPlanHash = Read-Host 'Separately approved private plan SHA256'
$approval = 'APPROVED:HbaOsReview:58a8138d80802de8d1ff2c7ebf9e5cb80461e3629e12acca55b0fb3f129af636:' + $reviewedPlanHash
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-HbaOsReview.ps1 -PrivatePlanPath $privatePlan -ReviewedPlanSha256 $reviewedPlanHash -ApprovalAcknowledgment $approval
if ($LASTEXITCODE -ne 0) { throw 'OS review rejected; stop without retry or repair' }
```

No automatic escalation, path discovery, repairs, retries, alternative collectors or increased bounds are allowed. On failure retain only the fixed public code and review the cause in a separately approved private scope. A complete report still requires manual target/configuration/access review and later fresh role authentication/negative-path tests after separately approved provisioning/credentials. A failed connection alone would not prove HBA denial. No controlled connection test is authorized here.

## Independent reviews and readiness

**Independent Database review: accepted, no unresolved implementation blockers.** A Database Engineer separate from the engine implementer reviewed the final engine, Windows adapter, supervisor, gated entrypoints, template, tests and report. The reviewer independently passed 75 engine and 51 workflow checks, verified all eight manifest entries and the manifest hash, and independently recomputed the ReviewId. The reviewer confirmed conditional broad-rule implications, the role-first proposal and mandatory manual configuration/target association gates.

**Independent Security review: accepted, no unresolved implementation blockers.** A Security Engineer independently reviewed the same final artifacts and report, passed 75 engine and 51 workflow checks, and verified all eight manifest entries and the manifest hash. Review confirmed file/ACL/path safeguards, bounds, private-plan approval and confidentiality controls. Both reviewers made no edits and performed no live OS, SQL or PostgreSQL observation.

Lead final verification passed the twelve-suite run, eight-entry manifest verification, old 24-entry recovery/five-entry SQL-HBA artifact verification, offline PlanOnly, `git diff --check`, and explicit whitespace/conflict checks covering all twelve new/updated artifacts, including ignored/untracked files. Previous command digests and code fingerprints remain intact.

**Preparation is ready for separately authorized private discovery, followed by independently reviewed plan-bound collection. It is not ready to execute from the template now.** A real collection still requires the discovered private anchors, completed plan and new explicit approval against its hash and the reviewed tools. Effective HBA isolation and live OS integration are unverified. No raw configuration or live OS evidence was collected in preparation. **Stop after preparation; migration remains NO-GO.**
