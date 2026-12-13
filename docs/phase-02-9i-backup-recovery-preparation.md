# Phase 2.9I: backup and recovery operational readiness

Updated 2026-10-20. **Implementation ready for separately authorized read-only verification; NO-GO for backup, restore or migration execution.** This document supersedes the earlier missing-supervisor and missing-comparator statements. No live database, backup, restore or Docker operation was performed in this review. No roles, permissions, schema or data changed; importer apply remains disabled. No commit or push occurred.

**Dedicated-role preparation:** no suitable dedicated role has been provisioned by this preparation. The [sportstats_backup proposal](phase-02-9i-dedicated-backup-role.md) defines exact provisioning and verification SQL. Approved Option A accepts inherited PUBLIC TEMPORARY, while continuing to reject direct role TEMPORARY, PUBLIC CREATE and all other prohibited rights. No database privileges or roles are changed. The [Option A implementation report](phase-02-9i-option-a-implementation.md) records current hashes and offline verification. Another **read-only administrator eligibility audit** needs separate operator approval; backup/restore/migration remain blocked until the role is separately approved, provisioned, authenticated and verified.

**Subsequent operator evidence and next gate:** the latest separately approved eligibility audit returned `BACKUP_ROLE_ELIGIBILITY_PASS_ROLE_ABSENT` / `RECOVERY_OK`. No eligibility rerun is authorized by this evidence. The [HBA audit report](phase-02-9i-hba-audit-preparation.md) prepares a new bounded administrator read-only file-rule inventory; separate approval is required before execution. It always requires OS/configuration review and later separately approved authentication tests. Existing read-only/provisioning/backup/restore approvals remain distinct, and migration remains NO-GO.

The user-reported failed eligibility attempt is investigated in the [command-integrity review](phase-02-9i-eligibility-audit-failure-review.md). Use only its corrected fixed file-based entrypoint after fresh authorization; the former interactive `$vector` procedure is superseded. The old P0001 output does not prove which guard failed. No audit was rerun during the investigation.

Read with the [final migration readiness review](phase-02-9i-final-deployment-readiness.md) and [controlled migration runbook](phase-02-9i-controlled-migration-deployment.md). Reported successful migration preflight is snapshot evidence, not proof that another role can back up the database, and is not migration authorization.

## Resolved implementation blockers

| Requirement | Implemented evidence/control |
| --- | --- |
| Minimum backup privileges | `ReadOnly-BackupPrivileges.sql`: effective full coverage, pinned identity, read-only transaction, fixed success/failure framing |
| Source/restore prerequisites | `ReadOnly-RecoveryPrerequisites.sql`: private version/locale/collation/owner/extension/relation inventory, row counts and size observations; unsupported features reject |
| Complete comparison for the supported schema | `ReadOnly-RecoverySecurity.sql` plus JSON data manifest and `Compare-RecoveryEvidence.ps1`; exact semantic catalogs, ownership/grants and all rows; unsupported objects never silently disappear |
| Image admission | `Assert-RecoveryImageMetadata` validates approved digest, architecture, entrypoint, PG18 path/version environment and sole declared volume; runtime locale proof remains mandatory |
| Capacity admission | `Get-RecoveryCapacity.ps1` reads free space on the selected Windows fixed drive; pure admission rules cover archive, manifests, restore tmpfs, container RAM and available Docker VM RAM; observed-artifact recheck before copy |
| Bounded execution/cleanup | `RecoveryProcess.ps1`: native vector digests, private prompts, deadlines, cancellation, exact-child termination, owned Docker creation, strict target binding/isolation and bounded ID-scoped cleanup |

Functions are inert when dot-sourced. The plan generator returns review-only JSON, never executes it. Acknowledgment strings record a separate approval; calculating one does not obtain approval. Do not override production `ProcessFactory`, `DockerControl` or cancellation test seams with unreviewed scripts.

The ignored offline artifact `.local/Phase29I.recovery-reviewed-tools.json` records SHA256 for the reviewed SQL/PowerShell files, including the new role-preparation artifacts. Retain a trusted copy outside the checkout and rehash before authorization/use. It contains code fingerprints only, not target data or credentials; the manifest does not authenticate itself and does not authorize execution. Role provisioning is a deliberate administrative-write exception to the read-only collectors; its exact entrypoint/include hashes and separate approval are required.

## Minimum privileges and diagnostic limits

For this full ordinary logical backup, an existing backup role needs:

- LOGIN/authentication as approved, CONNECT to `sportstats_test`, and USAGE on every included user schema.
- Effective table-level SELECT on every included table (column-only grants are insufficient for this workflow), including history and all mapping tables. SELECT permits the ACCESS SHARE locks used by pg_dump; table ownership is not required.
- SELECT on each included sequence to capture its state. Sequence USAGE alone is insufficient.
- SELECT on each large object if present in a general PostgreSQL backup. This workflow rejects large objects until the data collector is explicitly extended; it never filters them out of the archive.
- General RLS-aware backups need a role capable of obtaining all rows (superuser/BYPASSRLS, or ownership without FORCE RLS where applicable). This workflow rejects both enabled and forced RLS and does not request such elevated privileges or use `--enable-row-security`.

No CREATE, TEMP, INSERT, UPDATE, DELETE, schema ownership, CREATEDB, CREATEROLE, REPLICATION, superuser or migration privilege is needed for the ordinary dump. Separately, this workflow requires EXECUTE on `pg_catalog.pg_control_system()` for cluster pinning and normal catalog visibility. CONNECT suffices for the database-size query. Authentication alone proves none of the required coverage. The audit does not assume `sportstats_migrator` is suitable and never grants missing rights. No suitable dedicated role is currently available; follow the separate `sportstats_backup` preparation before this backup audit stage.

Cluster-global metadata capture has a separate access/approval decision; the database privilege audit does not certify `pg_dumpall`, server configuration recovery, Windows service access or a recovery administrator. No password hashes are queried. Role/database settings that could contain credentials are rejected without emitting their values. Relevant role attributes and memberships are captured without authentication secrets.

The backup/recovery audit SQL entrypoints use `ON_ERROR_STOP`, `VERBOSITY sqlstate`, `SHOW_CONTEXT never`, repeatable-read READ ONLY transactions, `search_path=pg_catalog`, statement/lock timeouts and rollback. Required psql variables are **nonsecret** `expected_role` and `expected_system_identifier`, quoted as SQL literals. Source identity is exactly loopback IPv4 port 5432, `sportstats_test`, PostgreSQL 18.6/UTF8; restore identity is the separately approved disposable cluster identifier on a Unix socket and `restore_verify`. Failed queries/identity checks cannot produce a complete accepted manifest. Dedicated-role entrypoints instead contain their exact compiled target pins; only the separately approved provisioning entrypoint performs administrative writes.

The supervisor's result codes are sanitized. PostgreSQL/native startup and prompt diagnostics inherit the private console and are **not** claimed to be fully sanitized. Use no transcript, CI logging, screen sharing, tracing, redirected credential input, password environment variable, service/password file or secret connection string. Source password entry occurs only at PostgreSQL's private `-W` prompt; it never enters PowerShell variables, argv or repository files. Collectors write only to approved private output paths, not to the console. Catalog definitions, role names and even row digests are protected evidence, not public logs.

## Remaining external/operator gates

1. Independently reconfirm nonproduction inventory: Windows service, actual PostgreSQL 18.6 installation, source `127.0.0.1:5432/sportstats_test`, cluster `7695811824955025708`, chosen existing backup role, and trusted executable/source-script hashes. No such verification was repeated here.
2. Authorize and pass the source read-only privilege/prerequisite/security/data audits. SQL has static review and offline structural checks; this task deliberately did not compile it against PostgreSQL. Any permission, unsupported catalog feature or SQL failure stops the stage without bypass.
3. Choose existing encrypted private directories outside the repository/synchronized folders. Verify restrictive NTFS ACLs, independent artifact provenance, retention/custodian, actual free storage, Docker VM **available** RAM (not merely configured total), and sufficient parsing RAM. Capacity inputs require fresh measured facts, not estimates copied from examples.
4. Approve a trusted preloaded local Linux image `postgres:18.6@sha256:<reviewed digest>` and the local Windows named-pipe Docker engine. No image pull is implicit or authorized here. Confirm the image's actual utilities, architecture, PG18 entrypoint/paths and available locales. Metadata admission alone cannot certify runtime behavior.
5. Resolve provider/locale/collation-version parity. Windows libc locale names/libraries may be unavailable or semantically different on Linux; matching names alone is insufficient. The inventories compare provider, encoding, locale/ctype/collate, ICU rules, recorded and actual collation versions. Recorded-versus-actual drift rejects. No substitution of C, provider change or ignored version difference is allowed. If Linux cannot reproduce the source semantics, require separately approved matching Windows recovery verification.
6. Derive protected `restore-prerequisites.sql` from the captured inventory, with independent review and exact hash approval. This necessarily awaits actual owners/grantees/memberships/database locale. It may create passwordless roles and an empty `restore_verify` from template0 **only in the isolated cluster**, preserving source owner, database ACL/connection properties and relevant role attributes/memberships. No guessed role/grant SQL is generated. Never apply globals unchanged or execute this file against the source. No prerequisite DDL was created or executed here.
7. Record writer-stop/drain owners, forbid concurrent data/schema/role administration, agree outage/recovery objectives, and retain that quiescence through the final backup and source manifests. If writers resume, the artifact is only a rehearsal backup; recapture the final backup/baseline before deployment. A consistent pg_dump snapshot alone does not synchronize later manifests.

These are evidence and authorization gates, not permission to weaken guards. There is no remaining unspecified process-supervisor or generic SQL-parser implementation requirement for the **guarded current SportStats schema**. Unexpected features require separate design rather than a partial pass.

## Comparison contract and capacity

The prerequisite collector rejects unsupported schemas, views/foreign tables/partitioning/inheritance, RLS/policies/user triggers/routines/rules, extra extensions/custom collations/types, nondefault tablespaces, publications/subscriptions, large objects, event triggers, security labels and role/database settings. The data collector restricts application column types to those currently used: uuid, text, varchar, int4, date and timestamptz. Rejection is deliberate: broader source features require reviewed coverage, not a selective backup.

Accepted private manifests use one JSON object per line, exact versioned header/end frames and required section sentinels. Missing, extra, duplicate or malformed records reject; repeated row digests and internal-trigger semantic records retain multiplicity. All rows/columns across `platform` and `football` are represented using fixed-output settings and SHA256 of canonical JSONB rows. Exact per-table counts must equal row-record multiplicity. Required history/mappings must exist, history must be exactly InitialCreate/ProductVersion `10.0.12`, duplicate identity groups must be zero and the four future uniqueness indexes must be absent.

Security/prerequisite records cover tables/columns/defaults/collations/generated/identity/statistics/storage/options, PK/FK/NOT NULL and other constraint definitions/enforcement, indexes/validity, sequence options/dependencies/state, schema/relation/database ownership, expanded grants including grantor/grantee/grant option, default privileges, relevant role attributes/recursive memberships, relation safety and semantic internal FK triggers. RLS/policy/user-trigger absence is enforced before certification. OID-bearing generated NOT NULL/trigger names are replaced by their reviewed semantic identity; definitions, flags and multiplicity remain checked. Database name is normalized to `<database>` only; physical sizes in the `capacity/` section are excluded from equality and assessed separately. No SQL statements or privilege differences are discarded by text filtering. Retain full schema-only exports for an independent human cross-check; there is no unsafe generic dump-text normalizer.

`Compare-RecoveryEvidence.ps1` requires three files in each private source/restore directory: `prerequisites.jsonl`, `security.jsonl`, `data.jsonl`. It uses strict UTF8, duplicate-property rejection, canonical JSON values and exact sorted comparisons. Transport CRLF/LF is accepted as line framing; embedded newlines inside values remain significant. Input is capped at 256 MiB/file and 1 MiB/line; parsing/sorting can consume substantially more RAM. Larger evidence requires a reviewed streaming extension. Distinct paths do not prove independent collection or exclude hardlinks; protect provenance and approved hashes separately.

Default fixed container budget: 2 GiB data tmpfs, 1 GiB recovery tmpfs, 64 MiB /tmp, 16 MiB socket tmpfs, 6 GiB RAM, 2 CPUs, 256 PIDs. Capacity admission requires: archive budget max(2 x database bytes,64 MiB); manifest budget 256 x total rows +16 MiB; data max(3 x database bytes,512 MiB); recovery archive +2 x manifest +64 MiB; backup volume 2 x archive +4 x manifest +1 GiB reserve. Container memory must cover both major tmpfs limits +80 MiB +1 GiB reserve, and observed available Docker RAM must exceed container limit +1 GiB. These conservative heuristics are not compression/WAL guarantees. Recheck actual archive, manifest and schema file sizes with `Assert-RecoveryObservedArtifacts` before copy; runtime tmpfs/cgroup caps enforce the approved limits. A size failure requires a new reviewed plan, not automatic growth. Read-only roots/tmpfs and `--log-driver none` prevent persistent archive/data/log volumes in this plan; Docker daemon/host overhead and encrypted-storage availability still need operator review.

## Backup audit approval after dedicated-role preparation: read-only evidence only

After the dedicated role has been separately provisioned, authenticated and verified, this decision must name that role and approve **only** one controlled read-only source inventory of the pinned target, protected output paths, exact SQL/tool hashes and the native vector digests. It must explicitly exclude backup/restore/container creation/migration. Local image metadata and capacity inspection can be named separately. Do not execute the following before that decision. The immediate next step is currently the dedicated-role document's read-only administrator eligibility audit, not this later audit.

Offline review setup (no native execution):

```powershell
. ./tools/SportStats.BackupRecovery/RecoveryProcess.ps1
. ./tools/SportStats.BackupRecovery/RecoveryValidation.ps1
$pgBin = 'C:\Program Files\PostgreSQL\18\bin'
$backupRole = Read-Host 'Approved existing backup role (nonsecret; no default)'
if ($backupRole -cnotmatch '^[a-z][a-z0-9_]{0,62}$') { throw 'Role rejected' }
$backupDir = Read-Host 'Approved existing protected external directory'
$sourceDir = Join-Path $backupDir 'source'
# Operator must have independently verified this existing directory and its ACLs.
$cluster = '7695811824955025708'
$modules = @(
    @('Privileges','ReadOnly-BackupPrivileges.sql','privileges.jsonl'),
    @('Prerequisites','ReadOnly-RecoveryPrerequisites.sql','prerequisites.jsonl'),
    @('Security','ReadOnly-RecoverySecurity.sql','security.jsonl'),
    @('Data','ReadOnly-RecoveryManifest.sql','data.jsonl')
)
Get-FileHash -LiteralPath ./tools/SportStats.BackupRecovery/RecoveryProcess.ps1 -Algorithm SHA256
```

For each module, prepare and review its exact SQL hash and command digest offline; then execute individually only after approval of that vector and hash:

```powershell
# $module is one reviewed item from $modules. No loop or automatic retry is authorized.
$sql = (Resolve-Path -LiteralPath (Join-Path ./tools/SportStats.BackupRecovery $module[1])).Path
$output = Join-Path $sourceDir $module[2]
if (Test-Path -LiteralPath $output) { throw 'Refuse evidence overwrite' }
Get-FileHash -LiteralPath $sql -Algorithm SHA256
$vector = @('-X','-qAt','-W','-h','127.0.0.1','-p','5432','-U',$backupRole,'-d','sportstats_test',
    '-v','ON_ERROR_STOP=1','-v',('expected_role='+$backupRole),
    '-v',('expected_system_identifier='+$cluster),'-f',$sql,'-o',$output)
$digest = Get-RecoveryCommandDigest "$pgBin\psql.exe" $vector
# Compare both digest and file hash with the separately approved record first.
```

Only in the later approved private shell, clear PG variables **without displaying their values**, set controlled nonsecret options, recheck hashes and run the single approved vector:

```powershell
Get-ChildItem Env:PG* | ForEach-Object { Remove-Item -LiteralPath ('Env:'+$_.Name) }
$env:PGCONNECT_TIMEOUT = '10'
$env:PGOPTIONS = '-c statement_timeout=600000 -c lock_timeout=5000 -c default_transaction_read_only=on'
$result = Invoke-RecoveryProcess -Executable "$pgBin\psql.exe" -NativeArguments $vector -Stage $module[0] -TimeoutSeconds 180 -ApprovalAcknowledgment ('APPROVED:'+$module[0]+':'+$digest)
if (!$result.Success) { throw $result.Code }
# Inspect only the fixed result/framing privately; never print catalog/row evidence.
```

The password is entered at psql's prompt. The wrapper never captures it. A failure, incomplete output or drift stops this stage. Do not automatically continue to another module. For a coherent final preservation baseline, run these collectors under the agreed writer freeze; these checks alone are not a backup.

After separately approved read-only collection, parse the private prerequisite size/count observations and measure available Docker VM RAM. The following reads only local disk space; it neither calls Docker nor PostgreSQL:

```powershell
# Nonsecret measured values from fresh inventory, not guessed examples.
./tools/SportStats.BackupRecovery/Get-RecoveryCapacity.ps1 -BackupDirectory $backupDir -DatabaseBytes $databaseBytes -RowCount $totalRows -DockerAvailableMemoryBytes $dockerAvailableBytes
```

For separately approved local image inspection, use the bounded internal helper only with this fixed metadata vector; do not display its raw output:

```powershell
$image = Read-Host 'Approved postgres:18.6@sha256:<digest> (nonsecret)'
$metadata = Invoke-RecoveryDockerControl -ControlArguments @('image','inspect',$image) -TimeoutSeconds 20
if (!$metadata.Success) { throw 'IMAGE_INSPECTION_FAILED' }
Assert-RecoveryImageMetadata -Inspection ($metadata.Output | ConvertFrom-Json) -ReviewedImage $image -Architecture amd64
```

Verify the local named pipe and daemon trust/architecture independently; no ambient Docker context is used. Do not turn this metadata helper into a general executor. A metadata pass explicitly says runtime is not verified.

## Later backup approval, not included in the next stage

Only after read-only evidence passes, explicitly approve backup/global metadata/source manifests and writer shutdown. Use private, previously nonexistent paths outside the checkout. Review executable/SQL hashes separately from command digest (a path digest does not pin file bytes). Example exact custom archive vector, run through the same supervisor with a 900-second maximum including password entry:

```powershell
$runId = [guid]::NewGuid().ToString('N')
$archive = Join-Path $backupDir ('sportstats-'+$runId+'.dump')
if (Test-Path -LiteralPath $archive) { throw 'Refuse archive overwrite' }
$vector = @('-W','-h','127.0.0.1','-p','5432','-U',$backupRole,'-d','sportstats_test','-Fc','--lock-wait-timeout=5s','-f',$archive)
$digest = Get-RecoveryCommandDigest "$pgBin\pg_dump.exe" $vector
# AFTER separate exact-vector/hash approval, recheck identity and the digest:
$result = Invoke-RecoveryProcess -Executable "$pgBin\pg_dump.exe" -NativeArguments $vector -Stage Backup -TimeoutSeconds 900 -ApprovalAcknowledgment ('APPROVED:Backup:'+$digest)
if (!$result.Success) { throw $result.Code }
```

No table/schema filters, `--no-owner`, `--no-acl`, `--enable-row-security` or ignored warnings are allowed. Any source operation uses read-only options and the approved source role. Full archive includes all supported user data and ownership/ACL metadata. Do not substitute an initial-migration script or importer. Retain source identity, UTC time, bytes, tool/SQL/vector hashes and sanitized status privately. A partial failed dump is never an accepted backup.

The independently reviewed schema-only cross-check uses this additional source vector, with its own later approval and 180-second deadline:

```powershell
$sourceSchema = Join-Path $sourceDir 'source.schema.sql'
if (Test-Path -LiteralPath $sourceSchema) { throw 'Refuse schema evidence overwrite' }
$schemaVector = @('-W','-h','127.0.0.1','-p','5432','-U',$backupRole,'-d','sportstats_test','--schema-only','--lock-wait-timeout=5s','-f',$sourceSchema)
$schemaDigest = Get-RecoveryCommandDigest "$pgBin\pg_dump.exe" $schemaVector
# Only AFTER its separate approval and rechecking the approved vector/tool hashes:
$result = Invoke-RecoveryProcess -Executable "$pgBin\pg_dump.exe" -NativeArguments $schemaVector -Stage SourceSchema -TimeoutSeconds 180 -ApprovalAcknowledgment ('APPROVED:SourceSchema:'+$schemaDigest)
if (!$result.Success) { throw $result.Code }
```

Separately approved global vector is `pg_dumpall.exe -W -h 127.0.0.1 -p 5432 -U <approved-global-role> -l sportstats_test --globals-only --no-role-passwords -f <private-path>`, supervised with its own digest and deadline. Review access first and never assume the database audit certifies it. Preserve database creation metadata separately; passwords are reconstructed through a later approved recovery policy, never copied into Docker. Never execute global SQL unchanged: it can contain unrelated roles and Windows tablespace paths.

## Later archive-inspection approval

Approve local archive reads separately. Require nonzero archive length; record SHA256 independently of the archive and verify every copy against that separately approved hash. Run `pg_restore.exe --list --file <private-toc-path> <archive>` through the supervisor with a 60-second limit and its own vector digest. No database argument is supplied. TOC and private schema exports never go to the console or Git.

Match complete archive inventory with the source, including all table data, sequences, constraints, indexes, ownership and ACLs. Recheck the archive hash after inspection, after copy and after restore. A readable TOC and matching checksum prove neither payload completeness nor recoverability. Inspect trusted source SQL privately: restore executes archived code. Do not run an archive from an untrusted source.

## Later isolated restore and cleanup approval

This separate decision must approve the exact image digest, local engine, fixed resource limits, unique run ID, source archive hash, inventory-derived prerequisite DDL hash, collectors, isolated exec/copy and cleanup of only the owned container. No source credential enters Docker. All copies are exact private files with reviewed hashes. Ports, host networking, host data/directory/socket mounts, named volumes and Docker prune are forbidden.

```powershell
# Offline: returns the complete vector/digest without invoking Docker.
$createPlan = New-OwnedRecoveryContainer -RunId $runId -Image $image -PlanOnly
# AFTER separate image/vector/resource/cleanup approval:
$created = New-OwnedRecoveryContainer -RunId $runId -Image $image -ApprovalAcknowledgment ('APPROVED:CreateIsolatedContainer:'+$createPlan.CommandDigest)
if (!$created.Success) { throw $created.Code }
$containerId = $created.ContainerId
```

Use only the returned 64-hex ID. Creation rejects existing names, uses `--pull=never`, `--network none`, socket-only PostgreSQL, read-only root, bounded tmpfs at PostgreSQL 18's `/var/lib/postgresql` parent and `/recovery`, no persistent logs, and unique name plus both ownership labels. Pre-exec checks revalidate ID/name/labels, isolation, environment, socket command and limits. Docker administrator/daemon/image trust remains a prerequisite; container isolation is not protection from a hostile host administrator.

Every later vector is passed to `Invoke-RecoveryProcess` with the standard absolute Docker executable, explicit `--host npipe:////./pipe/dockerDesktopLinuxEngine`, stage acknowledgment, exact returned ID and run ID. Commands are positional: `start <ID>`; `exec <ID> <program> ...`; `cp <private-Windows-file> <ID>:/recovery/<flat-name>` or the reverse. Another target ID cannot be hidden later in argv. Copy endpoints cannot be host mounts, another container, a repository path or traversal. Copy reviewed SQL from the repository to the approved external staging directory first; the live copy boundary excludes repository paths.

Approved vector tails, each separately hashed/rechecked before execution:

| Stage | Tail after explicit engine arguments | Limit |
| --- | --- | --- |
| Start | `start <ID>` | 60s |
| Readiness | `exec <ID> pg_isready -h /var/run/postgresql -U postgres -d sportstats_restore -t 5` | 10s/probe; 120s total approved window |
| Isolated identity | `exec <ID> pg_controldata /var/lib/postgresql/18/docker` | 20s; record only nonsecret system identifier privately |
| Copy | `cp <approved-private-file> <ID>:/recovery/<flat-name>` | 60s |
| Integrity | `exec <ID> sha256sum /recovery/archive.dump` | 60s; compare approved host digest |
| Prerequisites | `exec <ID> psql -X -qAt -w -h /var/run/postgresql -U postgres -d sportstats_restore -v ON_ERROR_STOP=1 -f /recovery/restore-prerequisites.sql` | 180s |
| Restore | `exec <ID> timeout --signal=TERM --kill-after=10s 1800s pg_restore -w -h /var/run/postgresql -U postgres -d restore_verify --exit-on-error --single-transaction /recovery/archive.dump` | 1800s outer maximum |
| Restored schema | `exec <ID> timeout --signal=TERM --kill-after=10s 1800s pg_dump -w -h /var/run/postgresql -U postgres -d restore_verify --schema-only --lock-wait-timeout=5s -f /recovery/restored.schema.sql` | 1800s |
| Collect | `exec <ID> timeout --signal=TERM --kill-after=10s 1800s psql -X -qAt -w -h /var/run/postgresql -U postgres -d restore_verify -v ON_ERROR_STOP=1 -v expected_role=postgres -v expected_system_identifier=<approved-isolated-identifier> -f /recovery/<collector>.sql -o /recovery/<output>.jsonl` | 1800s |

Runtime locale availability must be established before executing inventory-derived CREATE DATABASE, then the restored database prerequisites must equal the source prerequisites. The data/security collectors run only after restore, on a fresh read-only socket connection. Keep the source identifier out of restore expectations: a newly created isolated cluster has its own identifier. Never weaken the deployment bundle's identity to make it run in this container. No migration is part of this recovery rehearsal.

Before copying, apply `Assert-RecoveryObservedArtifacts` to actual archive/data-manifest/schema bytes, available recovery tmpfs and remaining host bytes. Keep the independent full schema exports and protected globals as evidence. Do not add `--create`, `--clean`, parallel restore, `--no-owner`, `--no-acl` or TOC filtering to obtain a pass. Missing roles/ACLs/extensions/tablespaces or locale differences are failures.

Supervision computes fixed command digests, executes without a shell, inherits private stdin/stderr for prompts, and bounds each stage. Source native failures/timeout/cancellation kill only the exact child and report fixed status. Docker exec timeout can leave server-side work alive: the failure path automatically stops/removes only the owned container. Normal success also requires cleanup in an operator `finally` using `Stop-OwnedRecoveryContainer -ContainerId $containerId -RunId $runId`, which rechecks ownership before stop and remove and confirms absence using a successful daemon inventory. No names/prefixes/prune are used for deletion. Do not claim success on cleanup failure.

Allow requested native deadline plus at most 5s child-termination grace, ownership checks up to 21s each, and bounded cleanup up to 105s. Creation has a separate bounded metadata/create/recovery sequence; if it times out without a returned ID, only exact name plus both labels may recover a full ID for cleanup, never a create retry. An ambiguous daemon state is an incident requiring inspection. These bounds do not guarantee cleanup after host/power/daemon failure or abrupt termination of the supervisor itself. Record incomplete cleanup for the operator, keep writer/maintenance decisions separate and never delete source resources to compensate.

## Acceptance and recovery boundaries

After independently retrieving the three protected outputs, run the offline comparison:

```powershell
./tools/SportStats.BackupRecovery/Compare-RecoveryEvidence.ps1 -SourceDirectory $sourceDir -RestoredDirectory $restoredDir
if ($LASTEXITCODE -ne 0) { throw 'Recovery comparison rejected' }
```

Require successful restore exit, exact baseline/history/mappings, complete prerequisite/security/data comparison, matching approved archive/SQL hashes, reviewed schema-export cross-check, measured recovery time within the objective, and confirmed owned-container cleanup. No insert/delete probes on the existing database. A matching archive hash alone is insufficient. Any failure stops certification; never retry automatically, conceal differences or modify source grants/data to make a test pass.

Retain the accepted encrypted archive, independently verified copy, protected role/database metadata, provenance, manifests, approved hashes and sanitized timings/status until the approved retention expires. New private `source`/`restored` directory names do not provide confidentiality by themselves. Existing ignores cover dumps and specific older evidence basenames; the four new JSONL evidence basenames and `recovery-evidence/` directories are also excluded as an accident barrier. Never put real artifacts in the checkout, use `git add -f`, or trust `.gitignore` as access control. Before any later authorized commit inspect `git status --short` and `git diff --cached --name-only`. Include Docker VM backing storage, Windows pagefiles/hibernation/crash dumps and any swap in the encrypted-host/retention assessment: tmpfs is not a secure-erasure guarantee against host-level snapshots or paging.

Host artifact deletion requires a separate retention/cleanup decision naming exact resolved external paths; no recursive broad deletion or secure-erasure claim on SSDs. Container cleanup preserves the host archive. Restoring over the existing Windows database, changing roles, deployment rehearsal, migration approval and importer enablement remain separate decisions. No overwrite/drop-target command is provided.

## Offline evidence and independent reviews

Changed files in this stage: added `ReadOnly-BackupPrivileges.sql`, `ReadOnly-RecoveryPrerequisites.sql`, `ReadOnly-RecoverySecurity.sql`, `RecoveryProcess.ps1`, `Test-RecoveryProcess.ps1`, `RecoveryValidation.ps1`, `Test-RecoveryValidation.ps1`, `Get-RecoveryCapacity.ps1` and `Compare-RecoveryEvidence.ps1` under `tools/SportStats.BackupRecovery`; updated its existing `ReadOnly-RecoveryManifest.sql`, `New-RecoveryPlan.ps1`, `Test-RecoveryPlan.ps1`, this runbook and `.gitignore`. Earlier uncommitted readiness artifacts were preserved. No application/migration code or dependency changed.

| Fresh check | Result |
| --- | --- |
| `Test-RecoveryPlan.ps1` | 73 checks passed, including exact plan/supervisor vector parity |
| `Test-RecoveryProcess.ps1` | 214 fake-process/control checks passed; no native tools invoked |
| `Test-RecoveryValidation.ps1` | 82 synthetic evidence/capacity/image checks passed |
| `Test-DeploymentBundle.ps1` | 42 offline deployment guards passed |
| Solution, InitialImport.Verification and MigrationPreflight builds, `--no-restore` | Zero warnings/errors |
| `git diff --check` plus explicit new-file whitespace/conflict checks | Passed; normal Git line-ending advisory only |

Database review confirmed the minimum/extra workflow privilege distinction, strict identity/read-only SQL, exact guarded catalog coverage and no credential queries. Security independently reviewed SQL and validation/comparison code and ran synthetic tests. QA independently reviewed the supervisor, audited all fake seams and ran the suites/builds. QA found and confirmed corrections for Docker target binding, capacity-budget consistency and role-setting disclosure. Lead integrated/verified the changes. No unresolved implementation finding remains within the supported scope; no reviewer connected to PostgreSQL or used real Docker/database utilities. SQL execution, real interactive prompt behavior and runtime recovery remain unverified until their authorized stages.

**Recommended next action:** approve only the pinned, read-only administrator eligibility audit in the [dedicated backup role procedure](phase-02-9i-dedicated-backup-role.md). It does not create `sportstats_backup` or change any grant. If PUBLIC rights or authentication policy prevent the strict profile, stop for a separate decision. Provisioning, credential setting, backup-role audits, backup/restore and migration are all later, separately authorized stages. Stop after preparation in this session.

References: [PostgreSQL 18 pg_dump](https://www.postgresql.org/docs/18/app-pgdump.html), [pg_restore](https://www.postgresql.org/docs/18/app-pgrestore.html), [row security](https://www.postgresql.org/docs/18/ddl-rowsecurity.html), [database locale metadata](https://www.postgresql.org/docs/18/catalog-pg-database.html), [official image/PG18 storage layout](https://hub.docker.com/_/postgres). These define semantics, not live evidence for this target.
