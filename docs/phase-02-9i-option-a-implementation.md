# Phase 2.9I: Option A implementation and offline verification

> **Path note (2026-12-13):** `<repo>` stands for the original local checkout path, which is redacted for privacy. The command digests below were computed over the real absolute path, so they cannot be reproduced from this text alone. This procedure is historical and must not be rerun.

Prepared 2026-10-21. **Local implementation only; NO-GO for live execution.** Approval to retain inherited PUBLIC TEMPORARY authorized these policy/test/document changes. It did not authorize another eligibility audit, diagnostic, role provisioning or any database operation. Each future operation requires separate operator approval against the final artifacts.

## Implemented policy

Database PUBLIC TEMPORARY is accepted; database PUBLIC CREATE remains rejected. The shared role contract accepts effective TEMPORARY only when a non-grantable PUBLIC TEMPORARY ACL entry exists on the target database, expanding NULL ACLs with `acldefault('d', owner)`. Its unchanged CONNECT-only direct-grant allowlist rejects a direct backup-role TEMPORARY grant even when PUBLIC also supplies TEMPORARY. Complete membership and ownership exclusions prevent alternate inheritance. Absence of effective TEMPORARY remains acceptable; the workflow does not require or grant it.

All other role, membership, ownership, inventory, default/parameter ACL, persistent CREATE, schema/relation/column write and grant-option restrictions remain unchanged. No extra role defaults or TEMP grants were added. The diagnostic's two database predicates and output validator now report CREATE as the only database conflict. It remains a bounded PUBLIC-policy diagnostic, not a full role/authentication/backup-readiness certification.

The supplied completed diagnostic remains preserved verbatim in the [historical diagnosis](phase-02-9i-public-privilege-diagnosis.md): database OID 16641, TEMPORARY, no grant option, TOTAL 1 and COMPLETE. It was produced under the **previous policy**. This implementation made no live observation and does not reinterpret that output as a current-policy conflict. Earlier fingerprints remain explicitly historical; they must not approve revised files.

## Changed files

Under `tools/SportStats.BackupRecovery/`:

| File | Change |
| --- | --- |
| `ReadOnly-BackupRoleEligibility.sql` | Database PUBLIC CREATE-only rejection |
| `BackupRole-Contract.sql` | Conditional PUBLIC-only effective TEMP acceptance; direct ACL guard retained |
| `ReadOnly-PublicPrivilegeDiagnostic.sql` | Both database conflict queries and output vocabulary aligned |
| `PublicPrivilegeDiagnostic.ps1` | Reject TEMPORARY as a current conflict token; unchanged process controls |
| `Test-BackupRolePreparation.ps1` | PUBLIC/default/direct TEMP cases; retained contract guard checks |
| `Test-PublicPrivilegeDiagnosticSql.ps1` | Revised parity/default and combined-conflict fixtures |
| `Test-PublicPrivilegeDiagnostic.ps1` | Historical TEMP conflict rejected by current parser; other coverage retained |
| `Invoke-BackupRoleEligibility.ps1` | Dependency pins only |
| `Invoke-PublicPrivilegeDiagnostic.ps1` | Dependency pins only |

Documentation updated: `phase-02-9i-dedicated-backup-role.md`, `phase-02-9i-backup-recovery-preparation.md`, `phase-02-9i-eligibility-audit-failure-review.md`, `phase-02-9i-public-privilege-diagnosis.md`, `phase-02-9i-public-privilege-operator-procedure.md`, plus this new implementation report. The ignored code-only `.local/Phase29I.recovery-reviewed-tools.json` was refreshed for all 24 backup/recovery SQL/PowerShell files, including diagnostic artifacts previously absent from that manifest.

`Propose-BackupRole.sql` and `ReadOnly-BackupRoleState.sql` consume the revised contract without byte changes. `ReadOnly-BackupPrivileges.sql`, `RecoveryProcess.ps1`, application code, migration SQL, importer code and `.gitignore` were not changed by this task. Existing uncommitted work was preserved. The changed include requires new approval for every future entrypoint that consumes it, even when that entrypoint's own bytes are unchanged.

## Current reviewed SHA-256

Paths in this table are relative to `tools/SportStats.BackupRecovery/`. Compare against a separately retained trusted review record; printing or regenerating a hash does not constitute approval.

| Artifact | SHA-256 |
| --- | --- |
| `BackupRole-Contract.sql` | `D25B41B8B3EA366AC9CDBCC9F3A3818D07880CA10F80996DA93AF6A47361E335` |
| `ReadOnly-BackupRoleEligibility.sql` | `F76A05DABB958B9F30EA7B0BD928D6FF4FD3F1E9DB9B33DE07AA0C2F7ECCFE51` |
| `ReadOnly-PublicPrivilegeDiagnostic.sql` | `05877B3844721EBDA78E527C7EB41A9A6A0FD4704C3B9F68DE777882926713E7` |
| `PublicPrivilegeDiagnostic.ps1` | `D50ED95BE2ECBAD01CFFAD1131A63FB79D358C2F4D3C872B9F1A8846353A2486` |
| `Invoke-BackupRoleEligibility.ps1` | `9EDAB07FDA4DC4FBB42F74FC07A17A266C3D4B85B9B00B0386C72838BE6EE3EE` |
| `Invoke-PublicPrivilegeDiagnostic.ps1` | `37D8B762B92AF3A7453664BD8E1D71D2BBDCFA36DE3FD060D66123298780B45A` |
| `Test-BackupRolePreparation.ps1` | `8EBB7176FAEDBEEF8FBCF7524DB97F687B8C08FC20C350719C99EF6BC1EC6F9D` |
| `Test-PublicPrivilegeDiagnosticSql.ps1` | `F50BF21CC13B0AEFAF2C6892948F3EC959F7D2610E1AC13EB2474F5579B2EDE4` |
| `Test-PublicPrivilegeDiagnostic.ps1` | `7FA946B3809A5DD343A31C261DB90D2B2C013BEFF7FA1486DD9B62BF7473E85F` |

Unchanged supervisor `RecoveryProcess.ps1`: `C407A9B6B362F8CB3DD5DA0D060D1B21EF984EE2642056316DA852AEF8AA939D`.

Refreshed 24-entry code-only manifest SHA-256: `5903918DFFA7481F92036DBFB1249CD6467D67DA39A9D6E70C259709A97F5C81`.

Both command digests are unchanged because executable paths and argument vectors are unchanged:

| Vector | SHA-256 command digest |
| --- | --- |
| Eligibility | `2c76c6357fa7b0adae48da3dd5d6c023ed9ceff9828e20268f07f9d407c97dd5` |
| PUBLIC diagnostic | `7f1920eb65f70aa8b5eda3ffa3f5cc55af3215ff6129658521a3504de3e33436` |

The target remains TCP `127.0.0.1:5432/sportstats_test`, administrator `postgres`, PostgreSQL 18.6 (`180006`), UTF8, cluster `7695811824955025708`. Hash changes do not authorize use of these vectors.

## Offline regression evidence

All eight Phase 2.9I backup/recovery and deployment-guard suites passed:

| Suite | Result |
| --- | --- |
| Backup-role preparation | 119 checks |
| Eligibility command integrity | 79 checks |
| Recovery plan | 73 checks |
| Recovery process supervision | 214 checks |
| Recovery validation | 82 checks |
| PUBLIC diagnostic process/protocol | 44 checks |
| Deployment guards | 42 checks |
| PUBLIC diagnostic SQL | Static parity/scope/ACL fixtures passed |

Total: **653 counted checks plus the SQL fixture suite**. Source assertions freeze unrelated contract sections with normalized hashes; SQL fixtures cover PUBLIC TEMP alone, PUBLIC CREATE, direct TEMP with and without PUBLIC, missing PUBLIC source, absent/default ACLs, TEMP combined with every retained schema/relation/column write or delegation predicate, non-PUBLIC and system-schema exclusions. The original role/inventory restrictions remain checked. These fixtures model policy and inspect source; they do not execute or compile SQL and do not replace PostgreSQL testing.

Runtime tests use fake processes, bounded string readers, synthetic evidence and PowerShell-only PlanOnly/denied/tampered-entrypoint calls. No psql, pg_dump, pg_restore or Docker executable was launched. Tests cover malformed/partial output, exit failure, stream bounds, mock timeout/termination failure, environment/approval rejection and pin tampering. The legacy TEMP conflict is explicitly rejected as current diagnostic output.

## Independent final review

**Database: accepted.** An independent Database Engineer compared final SQL with the captured baseline, confirmed PUBLIC-only/default TEMP handling and the unchanged direct-grant guard, and independently passed the 119 preparation checks and SQL fixture suite. The reviewer also verified all 24 manifest entries, the nine artifact hashes above and both offline previews with unchanged digests. Review caught a Windows PowerShell 5 array-wrapping issue in the documented manifest verification command; it was corrected and the exact corrected procedure passed.

**Security: accepted, no unresolved findings.** An independent Security Engineer compared the final changes with a captured baseline, confirmed unrelated restrictions and wrapper argument/digest controls are unchanged, verified current operator hash tables and historical evidence labeling, and independently passed the complete eight-suite run: 653 counted checks plus SQL fixtures. Neither final reviewer implemented the SQL or modified files. No reviewer connected to PostgreSQL.

Lead final verification passed both `-PlanOnly` previews, independently checked the 24-entry manifest, and passed `git diff --check` plus explicit whitespace/conflict checks on all 16 changed files (including ignored/untracked artifacts). No live command was run. Reviewer acceptance covers preparation only and does not grant operator execution approval.

## Exact offline verification steps

From `<repo>`, first compare the manifest SHA-256 to the separately retained value above, then verify each entry. This checks artifacts only and never connects:

```powershell
$ErrorActionPreference = 'Stop'
$manifest = '.\.local\Phase29I.recovery-reviewed-tools.json'
if ((Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash -cne '5903918DFFA7481F92036DBFB1249CD6467D67DA39A9D6E70C259709A97F5C81') {
    throw 'Reviewed manifest mismatch'
}
$entries = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
if ($entries.Count -ne 24) { throw 'Manifest inventory mismatch' }
foreach ($entry in $entries) {
    if ((Get-FileHash -LiteralPath $entry.File -Algorithm SHA256).Hash -cne $entry.Sha256) {
        throw 'Reviewed artifact mismatch'
    }
}
```

Run only these two offline previews; **retain `-PlanOnly`**:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-BackupRoleEligibility.ps1 -PlanOnly
if ($LASTEXITCODE -ne 0) { throw 'Eligibility plan rejected' }
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-PublicPrivilegeDiagnostic.ps1 -PlanOnly
if ($LASTEXITCODE -ne 0) { throw 'Diagnostic plan rejected' }
```

Then reproduce the complete eight-suite offline regression run. It requires a clean inherited `PG*` environment; the tests reject unexpected PG configuration without printing values. Process-scoped execution-policy bypass leaves persistent policy unchanged.

```powershell
$ErrorActionPreference = 'Stop'
$suites = @(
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

Because the recovery artifacts are currently untracked, final verification also explicitly checks the changed files for trailing whitespace and conflict markers; `git diff --check` alone cannot cover untracked files.

## Remaining risks and approval boundary

TEMP allows temporary-object storage and catalog activity in an arbitrary read-write session. `temp_file_limit` does not cap explicit temporary-table storage. Fresh dedicated sessions, read-only transactions, protected credentials, target-only HBA enforcement, capacity monitoring and external process deadlines remain mandatory. Session defaults are reversible by a credential holder; no immutable read-only SQL sandbox is claimed. Preserve all routine/extension, RLS, large-object, ownership, membership and grant-option exclusions. New SECURITY DEFINER routines require secure name resolution and separate review. PostgreSQL 18 pg_dump resets several server timeouts, so startup options alone are insufficient for execution bounds.

Revised SQL has not been compiled or executed on PostgreSQL. Current HBA, full role/object state, password prompting, actual process termination, and backup recoverability remain unverified by this implementation. Trusted OS/binaries/DLLs, repository ACLs and protection from local hash/use races remain prerequisites. No database privilege/role change, backup account creation, backup, restore, Docker, migration, importer apply, commit or push was performed. **No live execution is authorized by this report.**
