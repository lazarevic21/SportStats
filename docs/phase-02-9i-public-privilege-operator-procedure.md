# Phase 2.9I: separately approved PUBLIC diagnostic procedure

> **Path note (2026-12-13):** `<repo>` stands for the original local checkout path, which is redacted for privacy. The command digests below were computed over the real absolute path, so they cannot be reproduced from this text alone. This procedure is historical and must not be rerun.

**Approval gate: do not execute now.** This procedure prepares one possible future diagnostic. The current task authorizes offline preparation, testing and review only. A new explicit operator authorization must identify the exact target, reviewed artifact hashes and fixed command digest below. The acknowledgment string is an execution interlock, not authorization.

Read [diagnostic scope and limitations](phase-02-9i-public-privilege-diagnosis.md) first. This diagnostic reports the exact matching privilege category and catalog OID/attribute number, without publishing object names. It does not provision or repair anything.

**Option A update:** inherited PUBLIC TEMPORARY is accepted. The earlier operator-supplied TEMP-only result is retained in the diagnosis as historical evidence under the former policy. Current hashes and complete offline verification steps are in the [implementation report](phase-02-9i-option-a-implementation.md). Earlier execution approval does not cover these revised artifacts.

## Offline verification

Use this exact checkout: `<repo>`. Independently compare every artifact hash below against the separately retained approved record, including the entrypoint itself. Stop on any mismatch. Do not calculate and substitute new pins or edit arguments to bypass a rejection. Moving the checkout changes the command digest and requires review again.

The executable is the locally trusted `C:\Program Files\PostgreSQL\18\bin\psql.exe`; PostgreSQL executables are not invoked during preparation. Program Files binary integrity and any dependent DLLs remain operator prerequisites. Verify a private interactive console with no transcription, screen sharing or credential capture. Never supply passwords through arguments, environment, files or transcripts.

Offline preview only (no PostgreSQL connection):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-PublicPrivilegeDiagnostic.ps1 -PlanOnly
if ($LASTEXITCODE -ne 0) { throw 'Diagnostic plan rejected; stop' }
```

Process-scoped execution-policy bypass must be permitted locally; persistent policy is not changed. A successful preview verifies pinned artifacts and arguments; it does not prove authentication, SQL compilation or a particular PUBLIC conflict. Do not use a previously dot-sourced helper or paste partial commands into a stale session.

## Future execution after explicit approval

The approved target must be independently inventoried as `127.0.0.1:5432/sportstats_test`, PostgreSQL 18.6 (`180006`), UTF8, cluster `7695811824955025708`, current/session superuser `postgres`. The stricter existing patch-version pin is retained. This is not permission to contact another instance or upgrade/downgrade the pin.

The wrapper rejects all inherited `PG*` variables without printing values; resolve unexpected configuration privately, then seek approval again if the intended configuration changed. The child receives only controlled connection/read-only/timeout options. Enter the password only at the native hidden prompt; the prompt text is suppressed with native stderr, so enter it when the process waits. A 120-second deadline includes authentication. Never redirect or log raw native streams to recover a suppressed error.

The final reviewed invocation and hashes are recorded below after reviews. Execute once only after the separate authorization. Stop on any failure; do not retry, reconnect with verbose errors or switch to direct psql. No backup role creation, PUBLIC grant changes, backup, restore, Docker, migration, importer `--apply`, commit or push is authorized by this procedure.

## Interpreting accepted output

Accepted output contains zero to 1,000 `PUBLIC_PRIVILEGE_DIAGNOSTIC_CONFLICT` lines, followed by a matching `PUBLIC_PRIVILEGE_DIAGNOSTIC_TOTAL` and `PUBLIC_PRIVILEGE_DIAGNOSTIC_COMPLETE`. Each conflict line is `marker|category|object_oid|attnum|privilege|grantable`. `attnum` is zero outside COLUMN; `t` indicates grant option. Multiple entries, including duplicate displayed tuples from different grantors, are possible. Database conflicts now report CREATE only; TEMPORARY is accepted and cannot appear as a current-policy conflict. TABLE/sequence write-like rights share RELATION scope, matching the eligibility audit.

The completion marker follows rollback. Any wrapper failure means no accepted report: discard partial evidence and record the fixed failure code only. Native stderr is never published, so a target rejection, SQL compilation failure or permission failure may all surface as the same fixed nonzero-exit code. Further diagnosis requires separate review and approval. TOTAL zero records no current matching entry in that snapshot; it does not certify role eligibility or explain historical state changes.

## Reviewed artifacts and offline acceptance

Current Option A SHA256 of execution artifacts (including the revised eligibility baseline):

| Artifact in `tools/SportStats.BackupRecovery` | SHA256 |
| --- | --- |
| `Invoke-PublicPrivilegeDiagnostic.ps1` | `37D8B762B92AF3A7453664BD8E1D71D2BBDCFA36DE3FD060D66123298780B45A` |
| `PublicPrivilegeDiagnostic.ps1` | `D50ED95BE2ECBAD01CFFAD1131A63FB79D358C2F4D3C872B9F1A8846353A2486` |
| `ReadOnly-PublicPrivilegeDiagnostic.sql` | `05877B3844721EBDA78E527C7EB41A9A6A0FD4704C3B9F68DE777882926713E7` |
| `ReadOnly-BackupRoleEligibility.sql` | `F76A05DABB958B9F30EA7B0BD928D6FF4FD3F1E9DB9B33DE07AA0C2F7ECCFE51` |

Fixed command digest: `7f1920eb65f70aa8b5eda3ffa3f5cc55af3215ff6129658521a3504de3e33436`. It hashes the executable path, NUL, and ordered arguments separated by NUL as UTF8. The fixed arguments are `-X -qAt -W -h 127.0.0.1 -p 5432 -U postgres -d sportstats_test -v ON_ERROR_STOP=1 -f <repo>\tools\SportStats.BackupRecovery\ReadOnly-PublicPrivilegeDiagnostic.sql`. File contents are pinned separately.

**Only after new explicit approval**, the one-shot operator invocation is:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\SportStats.BackupRecovery\Invoke-PublicPrivilegeDiagnostic.ps1 -ApprovalAcknowledgment 'APPROVED:PublicPrivilegeDiagnostic:7f1920eb65f70aa8b5eda3ffa3f5cc55af3215ff6129658521a3504de3e33436'
if ($LASTEXITCODE -ne 0) { throw 'PUBLIC diagnostic failed; stop without retry or repair' }
```

Every wrapper failure returns process exit 1 with the fixed `PUBLIC_DIAGNOSTIC_REJECTED` code. No native error details are propagated. Internal failure codes are deliberately collapsed at this public boundary. Exit zero and a complete validated protocol are required for acceptance.

Option A offline verification completed 2026-10-21:

| Suite | Result |
| --- | --- |
| `Test-PublicPrivilegeDiagnostic.ps1` | 44 checks passed; fake processes, PlanOnly and denied PowerShell entrypoint calls only |
| `Test-PublicPrivilegeDiagnosticSql.ps1` | Passed static baseline/count/output predicate parity and scope fixtures; no SQL executed |
| Backup-role preparation / eligibility integrity | 119 / 79 checks passed |
| Existing recovery plan / process / validation | 73 / 214 / 82 checks passed |
| Existing deployment guards | 42 checks passed |

The seven counted suites total 653 checks; SQL fixture checks are a separate passed suite, not live PostgreSQL evaluation. Coverage includes PUBLIC/default TEMP acceptance, direct TEMP rejection, TEMP combined with prohibited rights, unchanged guards, category protocol results, USAGE and grant-option conflicts, malformed/incomplete output, numeric bounds, count mismatch, bounded stdout/stderr, nonzero exit, mock timeout/kill and kill failure, ambient PG rejection, wrong/missing acknowledgment, tampered artifact rejection and offline planning. SQL tests compare both diagnostic predicate copies and their correspondence with the revised eligibility baseline. Current full evidence is recorded in the implementation report.

Test artifact SHA256:

| Artifact | SHA256 |
| --- | --- |
| `Test-PublicPrivilegeDiagnostic.ps1` | `7FA946B3809A5DD343A31C261DB90D2B2C013BEFF7FA1486DD9B62BF7473E85F` |
| `Test-PublicPrivilegeDiagnosticSql.ps1` | `F50BF21CC13B0AEFAF2C6892948F3EC959F7D2610E1AC13EB2474F5579B2EDE4` |

The earlier diagnostic preparation received independent Database and Security review. Current Option A final review dispositions are recorded in the implementation report. Revised SQL compilation, password-prompt behavior and real process termination remain unverified under the explicit no-execution constraint.

The implementation report lists the current Option A changes. Pre-existing uncommitted work remains in place. No PostgreSQL connection, role/PUBLIC privilege change, backup, restore, Docker, migration, importer apply, commit or push was performed during implementation.
