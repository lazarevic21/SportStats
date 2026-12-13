# Phase 2.9I: eligibility audit failure and command integrity

> **Path note (2026-12-13):** `<repo>` stands for the original local checkout path, which is redacted for privacy. The command digests below were computed over the real absolute path, so they cannot be reproduced from this text alone. This procedure is historical and must not be rerun.

**Historical report:** the procedures, fingerprints and no-TEMP policy below record the earlier investigation. They are superseded for current execution by the [Option A implementation report](phase-02-9i-option-a-implementation.md) and its reviewed hashes. The later operator-supplied diagnostic established PUBLIC TEMPORARY as the sole conflict under that earlier policy; its exact output is preserved in the [PUBLIC diagnosis](phase-02-9i-public-privilege-diagnosis.md). It does not resolve the original P0001/omitted-argument execution history. Option A changes policy artifacts only and authorizes no live execution.

Prepared 2026-10-20. **No live audit was rerun.** No PostgreSQL connection, role/grant/data/configuration change, backup, restore, Docker operation, migration, importer enablement, commit or push was performed during this investigation. The user reports one previously authorized audit that failed; that authorization does not cover another attempt with revised artifacts.

## What the reported SQL failure establishes

The reported original output was `ReadOnly-BackupRoleEligibility.sql:32: ERROR: P0001`, followed by `RECOVERY_EXIT_FAILED`. Original line 32 closes the anonymous DO block. It is not a specific IF assertion. In the original reviewed file (SHA256 `7176D9FF3B312BEC5DFCB5E52A84D2176109B543C5CF3921451C01D2CC7E6753`), both exceptions had default SQLSTATE P0001:

- Line 19: target guard rejected database/current role/session role/version/encoding/address/port/cluster/admin attributes.
- Line 30: PUBLIC eligibility guard rejected database CREATE/TEMPORARY, user-schema CREATE, or specified relation/column write/delegation rights.

**The exact historical branch cannot be established from the supplied output.** No raw metadata/error-detail collection or reconnection is justified by this ambiguity.

With `-U postgres`, no `-d`, `-X`, and the reviewed clearing/rejection of PG overrides, psql normally chooses database **postgres**, because its database default is the resolved database username. That would reject `current_database()<>'sportstats_test'` in the target guard. This is the probable explanation **conditional on the reported argument/environment state matching what actually ran**. PGDATABASE/PGSERVICE or a different invocation could change that inference; no environment values or credentials were inspected. The read-only transaction and startup safeguards are present even on an unintended database; failure is not evidence of a database write.

The revised SQL preserves every guard condition and only assigns fixed SQLSTATEs: **P2901 = target rejected; P2902 = PUBLIC eligibility rejected**. SQLSTATE-only verbosity and suppressed context remain. Each code identifies a guard group, not an individual condition within that group. Existing-role contract failures can still produce P0001 from the separately named contract file. Future diagnostics do not retroactively establish the old failure branch.

## Hashing and the confirmed integrity gap

The digest covers UTF8 bytes of `complete executable path + NUL + ordered arguments joined with NUL`. The invocation validates/rejects embedded control characters. Direct digest calls now reject control characters/null elements and an absent argument vector as well. The native invocation snapshots argv before validation, hashing and quoting. Valid reviewed-vector hashes retain the original algorithm and values.

Offline independent reproduction for this repository path:

| Vector | SHA256 |
| --- | --- |
| Full reviewed executable/argv, including `-d sportstats_test` | `2c76c6357fa7b0adae48da3dd5d6c023ed9ceff9828e20268f07f9d407c97dd5` |
| Same vector, only `-d sportstats_test` removed | `0b9375806b6d1b8a92684263de32c2ce35f4a86f2c27a8ea73886ddcf4e7055c` |

There is no reproduced hash collision or omission of those arguments from hashing. An intact comparison against the fixed first hash **would reject** the second vector. If the exact prior complete script had run unchanged except for that omission, its fixed comparison would throw. The reported execution therefore does not prove that the independent comparison was executed against the same vector with the current reviewed function.

The confirmed implementation weakness was separate: `Invoke-RecoveryProcess` recomputed a digest from the caller's vector and compared it with a caller-supplied `APPROVED:<stage>:<digest>` acknowledgment. Recomputing both from a modified vector satisfies that consistency check. The supervisor previously had no semantic requirement for source database/host/port/user arguments or fixed eligibility SQL selection. Hash consistency is not independent approval or target validation. My earlier operator instructions relied too heavily on an outer interactive comparison to supply that boundary; the corrected procedure enforces it inside the file-based entrypoint and supervisor.

The historical reason the outer comparison did not halt execution remains **unresolved** without the nonsecret statements actually executed (`$vector`, digest calculation, fixed comparison, invocation) and whether they ran as one file or separately in an interactive session. Omitted comparisons, continuing with separately submitted statements after a terminating error, reassigned/stale variables, or previously loaded function definitions are possible explanations, not established facts. Do not inspect/send shell history, passwords, connection strings or full transcripts to investigate this. A request for only the relevant nonsecret statements was made; none was supplied during this review.

## Corrections

1. `Get-BackupRoleEligibilityCommand` builds the canonical executable and full ordered argv independently of caller input, including explicit `-h 127.0.0.1 -p 5432 -U postgres -d sportstats_test`, `-X`, `-W`, `ON_ERROR_STOP=1`, and the exact eligibility script path.
2. `Invoke-RecoveryProcess` checks exact eligibility stage/executable/argv **before process creation**, across every allowed executable. Renaming the stage for that source eligibility file is rejected. Recomputed acknowledgments cannot approve missing, changed, reordered, duplicate or extra arguments. Independent Security review found and resolved an initial alternate-executable bypass before final acceptance.
3. All supervised source psql/pg_dump/pg_dumpall calls now require explicit, unique host/port/user/database selections. The parser rejects positional database overrides, conninfo/URI targets, duplicates, unknown override switches and omitted fields. Supported pg_dumpall uses `-l sportstats_test`. This is a bounded operator-command grammar, not a general libpq command parser. Local archive inspection via pg_restore and already isolated Docker commands retain their separate policies.
4. New `Invoke-BackupRoleEligibility.ps1` exposes only `-PlanOnly` and `-ApprovalAcknowledgment`, not connection/vector/SQL override parameters. It pins the reviewed digest and dependency file hashes, rejects reparse paths and unapproved PG environment configuration, loads verified function definitions in a fresh `-NoProfile -File` process, and runs only the fixed audit with a 120-second native deadline. It does not obtain authorization from its acknowledgment string.
5. The wrapper defaults to no execution without the exact acknowledgment. `-PlanOnly` verifies code/digest and returns review-only nonsecret metadata. Live mode sets only the controlled process/session timeout/read-only options. Unknown PG variables are rejected rather than silently used; no credentials are placed in argv/environment/files. Native stdin/stderr remain private for the hidden PostgreSQL prompt.

The command digest pins path/arguments, **not executable or SQL file contents**. The wrapper separately pins the SQL/include/supervisor bytes. Its own SHA256 must be approved independently. Trusted Program Files binaries, repository ACLs and a private terminal remain prerequisites. These controls do not claim protection from a hostile administrator modifying code/DLLs between checking and use, or from power/host failure.

## Corrected procedure — fresh approval required, do not run now

The old hand-edited `$vector`/dynamic `$digest` paste procedure is superseded. The following commands are for this repository path and the reviewed files. Moving the checkout changes the command digest and requires a new review; never calculate a replacement hash just to make a mismatch pass.

Current fingerprints:

| Artifact | SHA256 |
| --- | --- |
| `Invoke-BackupRoleEligibility.ps1` | `B91F01EC4DEB5F6EF183FC5BECD761314C0479FBE63EC31F6A40D38FF12A09D7` |
| `RecoveryProcess.ps1` | `C407A9B6B362F8CB3DD5DA0D060D1B21EF984EE2642056316DA852AEF8AA939D` |
| `ReadOnly-BackupRoleEligibility.sql` | `DA61B0E4413509D9B8E52C7135B513AC711E06B9095700996A951B6C962209FE` |
| `BackupRole-Contract.sql` | `1B62D45D91BF8C7EF5BAEC6C39F7B273A68E0144681E2D3855D72F922B5428B9` |

First, independently review/retain the wrapper hash above and the dependency hashes. From repository root, an optional **offline-only** preview is:

```powershell
Get-FileHash -LiteralPath .\tools\SportStats.BackupRecovery\Invoke-BackupRoleEligibility.ps1 -Algorithm SHA256
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-BackupRoleEligibility.ps1 -PlanOnly
```

This preview makes no PostgreSQL connection. Process-only execution-policy bypass must be permitted locally; it does not change persistent policy. Hash equality must be checked against the separately retained approved record, not merely printed and assumed reviewed.

Only after a **new explicit authorization for one read-only eligibility audit**, naming the target, new artifact hashes, fixed digest and private-console conditions, may an operator run this single file-based command from `<repo>`:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-BackupRoleEligibility.ps1 -ApprovalAcknowledgment 'APPROVED:BackupRoleEligibility:2c76c6357fa7b0adae48da3dd5d6c023ed9ceff9828e20268f07f9d407c97dd5'
if ($LASTEXITCODE -ne 0) { throw 'Eligibility audit failed; stop without retry or repair' }
```

The child script binds `127.0.0.1:5432/sportstats_test` as `postgres`; the SQL independently pins PostgreSQL 18.6/UTF8 and cluster `7695811824955025708`. Confirm this is the intended independently inventoried nonproduction instance. Unexpected inherited PG variables must be resolved in the private operator shell without printing their values. Do not replace these with connection strings, hidden services or an environment-selected database. Enter the password only at psql's hidden prompt. Do not transcribe, screen-share or log native diagnostics; wrapper result codes are sanitized, but startup/native errors are not guaranteed to be value-free.

Success prints one SQL token, followed by the wrapper result:

```text
BACKUP_ROLE_ELIGIBILITY_PASS_ROLE_ABSENT
RECOVERY_OK
```

If a safe existing role is found, the first token is instead `BACKUP_ROLE_ELIGIBILITY_PASS_EXISTING_PROFILE`. Neither token authorizes provisioning or proves complete backup readiness/HBA restrictions.

Failure emits no success certification. SQL guard rejection shows location-prefixed `ERROR: P2901` or `ERROR: P2902`, then the fixed wrapper failure code `RECOVERY_EXIT_FAILED` and process exit 1. Timeout normally reports `RECOVERY_TIMEOUT`; artifact, vector, approval, environment and startup failures have fixed rejection codes. Exact native prefixes depend on path/line/client conditions. Do not request verbose/raw server error output as a workaround. A wrapper/environment failure before launch makes no connection; SQL rejection means a read-only connection did occur and was rolled back/closed. Keep that distinction in the operator record.

Stop on any failure. Do not create roles, repair PUBLIC grants/HBA, back up, restore, migrate, enable importer apply or automatically repeat. PUBLIC TEMP remains a likely independent provisioning blocker on a default database, **not a proven cause of this original error**. Authentication policy is not evaluated by this audit and remains separately reviewable.

## Offline evidence and independent reviews

Fresh regression coverage includes missing database/host/port/user pairs; altered/reordered/duplicate connection arguments; conninfo/positionals/hostaddr/service overrides; SQL-path or error-policy changes; original versus recomputed acknowledgment; relabeled eligibility stages; alternate executables; changed executable hashing; NUL rejection; unexpected PG environment defaults; exact positive fake process startup and quoted argv; distinct SQLSTATE assertions; and wrapper PlanOnly hash/digest verification. No psql, pg_dump, pg_restore, Docker or live audit was invoked by these tests.

Final offline results: **589 checks passed**: eligibility command integrity 79; backup-role preparation 99; recovery plan 73; process supervision 214; recovery validation 82; deployment guards 42. Tests required process-scoped `-ExecutionPolicy Bypass` under the local script policy; persistent policy was unchanged. PostgreSQL SQL received static review only; no live compilation/certification is claimed. Database review accepted unchanged PG18-compatible PUBLIC guards and the distinct fixed SQLSTATEs. Security independently reproduced both digest values, ran the integrity suite, and accepted the final stage/vector/artifact changes after the alternate-executable correction. Neither reviewer connected to PostgreSQL or changed files. The historical operator-side execution path remains an evidence limitation, not a reason to weaken the fixes. No application code changed, so .NET builds were not repeated.

Changed files: `RecoveryProcess.ps1`, its existing `Test-RecoveryProcess.ps1`, `ReadOnly-BackupRoleEligibility.sql`; new `Invoke-BackupRoleEligibility.ps1` and `Test-EligibilityCommandIntegrity.ps1`; dedicated-role/main recovery runbooks and this investigation report. The ignored code-only reviewed-hash manifest is refreshed. `git diff --check` passed; explicit whitespace/conflict checks also covered the untracked recovery files and updated runbooks. Existing uncommitted work is preserved; no dependency/application/migration code changed.

**Assessment:** corrected preparation accepted; NO-GO for any live rerun until separately authorized against these new artifacts. Role provisioning, backup/restore and migration remain NO-GO. The exact original failed guard and operator comparison bypass cannot be conclusively reconstructed from the two supplied error lines and omitted-argument report alone.

Sources: [PostgreSQL 18 psql defaults and errors](https://www.postgresql.org/docs/18/app-psql.html), [libpq environment defaults](https://www.postgresql.org/docs/18/libpq-envars.html), [PUBLIC privilege semantics](https://www.postgresql.org/docs/18/sql-grant.html), [SQLSTATE classifications](https://www.postgresql.org/docs/18/errcodes-appendix.html).
