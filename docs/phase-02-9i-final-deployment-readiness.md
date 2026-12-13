# Phase 2.9I final deployment readiness review

2026-10-23 access-boundary update: the [finalized TARGET finding](phase-02-9i-target-access-boundary-finding.md) records operator-confirmed SELF success and TARGET access refusal, plus independent Database and Security design conclusions. Required independent runtime process-image evidence is unavailable under the observed token and target conditions. All eight verifier statuses remain UNRESOLVED on that path; no policy failure is inferred. Security and recovery gates below remain open. Reassessment requires a genuinely new evidence source or separately approved access approach. Migration remains **NO-GO**.

Review date: 2026-10-20. Decision: **NO-GO for migration execution.** The implementation is acceptable for controlled preparation; operational evidence and separate execution authorization remain outstanding. Do not execute the existing runbook's migration command while these gates remain open.

This review made no PostgreSQL connection, backup, restore, migration, role/permission/schema/data change, importer enablement, commit or push. Only offline artifacts and this report were created. No new dependency was introduced.

## Evidence and scope

Target under review: nonproduction `127.0.0.1:5432`, database `sportstats_test`, role `sportstats_migrator`, cluster system identifier `7695811824955025708`. These are the existing wrapper's selected identifiers, not newly verified inventory. The operator must reconfirm the endpoint and nonproduction classification; a system identifier alone does not establish environment classification.

The user reports a successful controlled baseline preflight covering identity, history, all four identity audits, selected catalogs and PostgreSQL 18 compatibility. This is accepted as reported snapshot evidence. No timestamped success transcript or numeric preservation manifest was supplied or found in the runbook, whose last historical section still describes an audit awaiting authorization. That historical pending status is superseded by the user's report for this assessment, without claiming independent live verification. Preserve a sanitized timestamp, exact source revision/artifact identities, selected target and exit status in the operator record. No credentials or identity values belong in that record.

Reviewed: the target migration; `tools/SportStats.MigrationDeployment/{New-DeploymentBundle.ps1,ExpectedMigration.sql,BaselineCatalog.sql,Test-DeploymentBundle.ps1}`; preflight implementation and credential wrapper; relevant offline test coverage; and the controlled-deployment runbook.

Offline candidate artifacts are ignored local files, not backups or approved deployment artifacts:

| Artifact | SHA256 |
| --- | --- |
| `.local/Phase29I.forward.sql` | `752C2FAEEB993DE174AD8430DF03BEA2BDA6D337ED4F24818570B895AE4EAB49` |
| `.local/readiness-20261020/deployment-a.sql` | `5030AAA42028A19AF9DCC3836F8966A2A3979DF23D16E582B7D64EAE8CFD2C98` |
| Independently generated `deployment-b.sql` | Same deployment hash |

The complete generated SQL was reviewed. Identical output from two runs establishes repeatability for these exact inputs and helper files on this checkout. It does not establish byte-for-byte portability across changed helper line endings or future revisions. The input byte hash is checked before normalized exact comparison with the bounded SQL contract; output incorporates helper SQL, so the **final bundle hash** is the authorization boundary. Hashes alone do not replace SQL review. Generator preparation acknowledgment does not authorize execution.

## Migration and deployment assessment

Exactly one forward migration is allowed: `20261012165516_InitialCreate` to `20261019102703_ExternalIdentityUniqueness`. Tool manifest pins dotnet-ef `10.0.12` with tool roll-forward disabled. The design-time factory supplies no live connection. No unbounded script, direct database update, initial migration, historical 2.9G SQL or importer apply is appropriate.

The only application-schema changes are these four unique btree indexes:

| Schema/table | Index |
| --- | --- |
| `platform.competition_external_ids` | `UX_competition_external_ids_identity` |
| `platform.season_external_ids` | `UX_season_external_ids_identity` |
| `football.team_external_ids` | `UX_team_external_ids_identity` |
| `football.match_external_ids` | `UX_match_external_ids_identity` |

Every index covers exactly `("ProviderKey", "IdentityScope", "ExternalId")`, in that order, without expressions, predicates or included columns. All three columns must remain NOT NULL. Existing lookup indexes, PKs, FKs and rows remain. The only intended data write is one history row with ProductVersion `10.0.12`.

The bundle has one START TRANSACTION and one COMMIT. Identity checks run before application reads/DDL, with `search_path=pg_catalog`. History is locked and must contain exactly InitialCreate with the expected product version. Mapping locks precede strict baseline catalog validation and duplicate auditing. Any unexpected columns/types/defaults/collations, indexes, constraints, new-name collisions, ownership, RLS, user triggers/rules or inheritance reject. Exact final history and four index definitions/validity are asserted before commit. There is no repair, deduplication, grant, `IF NOT EXISTS` bypass or suppressed migration exception.

`SHARE ROW EXCLUSIVE` mapping locks prevent INSERT/UPDATE/DELETE and competing maintenance from racing the duplicate audit. The history lock serializes cooperating and noncooperating history writers. Ordinary SELECT remains possible. Locks do not reserve the database between preflight and deployment, or after commit. Stop application services, importers, job schedulers, automatic migrations and manual schema maintenance through fresh postflight. Document the stop/resume owners and verify existing transactions have drained; do not kill blockers automatically.

`lock_timeout=5s` and `statement_timeout=60s` are transaction-local and per statement. They do not bound total outage time. Large-table index builds, WAL/checkpoint pressure and long readers/transactions can cause failure or unacceptable duration. Do not increase timeouts or substitute CONCURRENTLY without a separate reviewed design. PostgreSQL documents the relevant [locking behavior](https://www.postgresql.org/docs/18/explicit-locking.html) and [index-build restrictions](https://www.postgresql.org/docs/18/sql-createindex.html).

Ordinary failure before commit rolls back all four indexes and the history insert. Stop-on-error is mandatory. Cancellation, connectivity loss or missing commit acknowledgment is an uncertain outcome: retain maintenance, inspect fresh history/catalog state, and never automatically replay. Baseline-only state permits diagnosis and a separately approved retry; exact migrated state requires verification; mixed state is a blocker. `Down` only removes uniqueness protection and is not data recovery. No downgrade through InitialCreate is acceptable.

PostgreSQL 18 constraint guards retain and validate the complete NOT NULL multiset, including enforcement, column identity and inheritance flags; PK/FK checks remain strict. Older servers lacking the expected catalogs fail closed. Offline structural tests and synthetic catalog tests do not prove execution of every wrapper SQL branch on PostgreSQL 18.6. A successful read-only preflight does not execute the writable wrapper. An isolated restored-copy rehearsal is required below to reduce that residual risk.

## Privileges

Conditional on the reported successful preflight and no drift, privileges are sufficient: direct ownership of all four mappings and history, database CONNECT, schema USAGE/CREATE, mapping SELECT, history SELECT/INSERT/DELETE, and required catalog/`pg_control_system()` access. Ownership supplies the authority needed for ordinary index creation and table locking. DELETE is a stricter existing guard, not a forward migration requirement. The role must remain non-superuser without CREATEDB/CREATEROLE/REPLICATION.

No new grant or role change is needed or authorized. This is still a powerful table-owning role; restrict its credential to the maintenance operator. Backup coverage across the entire database and restore/global-metadata privileges are separate questions, not proven by migration privileges.

## Open gates and assumptions

1. **Recovery:** no verified full backup, protected recovery metadata, successful isolated restore, measured recovery time or accepted recovery point is evidenced.
2. **Preservation:** no recorded before/after content baseline exists. Preflight computes counts/sizes but deliberately suppresses their values; success is not a preservation manifest.
3. **Operations:** writer shutdown, drained transactions, lock blockers, free data/temp/WAL/backup space, available restore space and a realistic maintenance duration are unconfirmed.
4. **Rehearsal:** wrapper SQL has offline/static coverage, not a documented full restored-copy deployment rehearsal.
5. **Approval:** the candidate bundle now exists and has been reviewed, but no separate exact-hash execution approval or maintenance window exists.

The existing database's exact 18.6 binary version, Windows service/data directory, collation/locale, extensions, tablespaces and recovery prerequisites require trusted local inventory. This session intentionally did not inspect credentials or access the server. No implementation defect was identified that warrants relaxing any guard.

## Operator procedure and gates

All steps involving a database connection, backup, restore or migration require their own applicable future authorization. The following is a staged procedure, **not a proposal to execute the migration now**. Stop at any failed gate.

### 1. Backup preparation

Record the exact local Windows PostgreSQL service and cluster inventory. Locate and check the versions of `psql.exe`, `pg_dump.exe` and `pg_restore.exe` under the actual installation (the documented candidate is `C:\Program Files\PostgreSQL\18\bin`). Use PostgreSQL 18 clients compatible with the verified server. Choose an ACL-restricted backup location outside the repository, preferably on independent storage, with enough space for dump, restore, indexes and WAL. Name the backup owner, recovery operator, outage budget, retention and recovery-point acceptance.

Prepare a full-database **custom-format pg_dump** plan with explicit host/port/database/user and a private password prompt. Preserve ownership and ACL metadata; do not limit the dump to the four mappings. Separately plan protected role/tablespace metadata (`pg_dumpall --globals-only --no-role-passwords` where authorized), extension versions, server configuration and Windows service/access prerequisites. A database dump does not contain cluster-global roles/tablespaces. Do not copy a running data directory as an ad hoc physical backup. See [pg_dump](https://www.postgresql.org/docs/18/app-pgdump.html) and [pg_dumpall](https://www.postgresql.org/docs/18/app-pg-dumpall.html).

After backup-specific authorization, stop/drain writers and keep them stopped so the final backup and preservation manifest describe the deployment starting point. Use an independently approved backup role with full coverage; migration preflight does not establish that coverage. Require zero exit status, retained protected diagnostics and no omitted objects. Preserve the backup's SHA256, size, timestamp and target identity separately. Never publish dump contents or passwords in chat or Git.

### 2. Backup verification

Inspect the archive with `pg_restore --list`; compare its inventory with all expected schemas/tables/data/constraints/indexes. A readable TOC and hash establish neither complete data nor recoverability.

Under separate restore authorization, restore the full archive into a new, explicitly isolated disposable PostgreSQL 18 environment using an empty database, required roles/extensions/locales and preserved ownership/ACL semantics. Use explicit destination arguments, stop-on-error and a single transaction where compatible. Do not use `--create` with an original-name archive or `--clean` against the existing target. Do not silently use `--no-owner`/`--no-acl` to hide failed recovery of security metadata. See [pg_restore](https://www.postgresql.org/docs/18/app-pgrestore.html).

Compare restored full-table counts and protected canonical content hashes, schema/catalog inventory, sequence values, history, ownership and ACLs with the source snapshot. Measure recovery time and confirm the accepted recovery objective. Canonical hashes must stream all rows in stable primary-key order with explicit columns and unambiguous serialization (for the mappings: Id, target ID, ProviderKey, IdentityScope, ExternalId); do not use count-only or sample-only proof. Retain only digests/counts in the operator manifest, with exports protected separately.

Rehearse the same deployment logic against this restored baseline under separate disposable-test authorization. The production-target bundle must reject the different identity; prepare and review an isolated-target harness rather than weakening or editing the approved deployment artifact. Confirm success, all postchecks and precommit-failure rollback on disposable copies. Cleanup requires its own authorized scope. No such rehearsal was performed here.

### 3. Deployment bundle verification

Freeze the source revision and helper files. Regenerate bounded forward SQL offline and compare it with the reviewed contract. Generate a new candidate if any input changes; review its entire contents and record its final SHA256. The candidate recorded above is target-specific, not an EF executable bundle. Keep the approved copy immutable to the extent supported by operator controls and recheck its bytes immediately before use.

Record writer-stop/drain evidence, no competing migration process, relation sizes, blocker status, disk/temp/WAL headroom and estimated duration from rehearsal. Capture a protected full application-schema catalog manifest and table content/count manifest while writers remain stopped. Re-run the pinned baseline preflight immediately before deployment, only after read-only authorization. Require exact history ProductVersion as well as IDs; preflight history itself checks IDs while deployment checks ProductVersion. Any drift or inability to establish capacity stops the process.

### 4. Explicit migration authorization — BLOCKED

Only after gates 1–3 are closed, request a separate decision identifying nonproduction endpoint, cluster identifier, database, role, migration, exact final bundle SHA256, backup/recovery evidence, maintenance window and stop/resume owner. Preparation acknowledgment and passing audits are not authorization. This review does not request or grant that decision.

### 5. Migration execution — BLOCKED

No runnable migration command is provided in this report while blockers remain. After gates close and explicit authorization is recorded, the operator must use the reviewed runbook's exact-hash procedure: clean private shell, controlled PG environment, private password prompt, `psql -X` and ON_ERROR_STOP, explicit endpoint/database/role and the complete approved file. The bundle owns its transaction; no extra transaction wrapper, statement extraction, importer apply or automatic retry. Record exit status and confirmed commit without publishing sensitive diagnostics. An unsuccessful or ambiguous result enters the recovery classification above and keeps writers stopped.

### 6. Post-deployment verification — mandatory before resume

From a fresh dedicated read-only session, run the preflight executable with the same pinned target flags and `--expect migrated`. Do not reuse `Invoke-ReadOnlyDiagnostic.ps1` unchanged: that wrapper pins **baseline** mode. Securely inject and then clear its process-local credential as documented in the runbook.

Require all of the following, retaining sanitized pass/fail evidence:

- Exactly InitialCreate and ExternalIdentityUniqueness history rows, both ProductVersion `10.0.12`, with no extra history rows.
- Each of the four exact definitions: `CREATE UNIQUE INDEX "<index from table above>" ON <schema>.<table> USING btree ("ProviderKey", "IdentityScope", "ExternalId")`. Verify expected namespace/table, btree, unique, immediate, valid, ready and live; no predicates, expressions or additional keys/includes.
- Zero duplicate identity groups on every mapping; no write probes on the existing database.
- Exact original columns/types/nullability/defaults/collations, all PG18 NOT NULL metadata, PKs/FKs, legacy indexes, ownership and relation-safety contracts. Compare the broader protected schema manifest: only four added indexes and the expected history row are allowed; ignore only reviewed nonlogical changes such as physical size/statistics.
- Identical protected before/after full-table counts and canonical content hashes for application data, plus unchanged sequence values. History is compared separately for its single expected addition. Index growth is expected and is not row corruption.
- No failed/invalid unexpected indexes, unresolved maintenance transaction or unexplained catalog change. No importer enablement follows from migration success.

Release writers only after all verification passes and the named operator records acceptance. If postflight fails after commit, the transaction cannot be undone by that failure. Keep maintenance, investigate and obtain separate recovery/downgrade authorization; preserve the backup. Prefer retaining the schema during a compatible application rollback. Restoring over the target is a separate potentially destructive recovery decision with a fresh data-loss assessment.

## Independent review findings and local validation

Independent Database and Security specialists performed read-only source review with no blocking code findings. Both confirmed transaction/lock ordering, strict baseline/catalog/identity checks and conditionally sufficient migration privileges. Database highlighted suppressed numeric preservation evidence and unexecuted wrapper SQL. Security highlighted credential isolation, artifact approval and nonproduction-classification limits, and passed 60 focused offline unit tests. Their initial artifact-absent finding was closed by the lead's repeatable offline generation and complete SQL review; explicit hash approval remains open. Neither connected to PostgreSQL or changed files.

Independent QA passed the offline readiness checks and reviewed fixture safeguards: live tests carry `PostgreSQLLive`; the selected offline guard tests reject invalid configuration before connecting or use synthetic/intercepted connections. No live tests or database connections were performed.

| Fresh check | Result |
| --- | --- |
| `dotnet test tests/SportStats.UnitTests --no-restore` | 954 passed; zero failed/skipped |
| `dotnet test tests/SportStats.IntegrationTests --no-restore --filter 'Category!=PostgreSQLLive'` | 179 passed; zero failed/skipped |
| `powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/SportStats.MigrationDeployment/Test-DeploymentBundle.ps1` | 42 guard checks passed |
| `dotnet build SportStats.slnx --no-restore` | Zero warnings/errors |
| `dotnet build tools/SportStats.InitialImport.Verification --no-restore` | Zero warnings/errors |
| Fresh bounded EF SQL generation | `.local/readiness-20261020/forward-regenerated.sql` matches the forward SHA256 above |
| Two independent offline bundle generations | Identical final SHA256 above |
| `git diff --check` | Passed |

An initial unit build encountered a transient output-file lock and passed on retry after concurrent focused validation finished. PowerShell scripts required process-scoped execution-policy bypass; no system policy was changed. These are resolved local validation issues. QA explicitly notes that structural guards do not prove live SQL execution, effective privileges, contention, rollback or recovery. A separate final whitespace check covers this newly added report because ordinary git diff omits untracked files.

Recommended next action: obtain authorization for the backup/recovery evidence stage, execute and verify it within that scope, and close preservation/capacity/maintenance/rehearsal gaps. Retain **NO-GO** until all gates are evidenced; do not proceed to migration execution.
