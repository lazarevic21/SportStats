# Phase 2.9I SELF Open/Close validation

Prepared 2026-10-22. Offline implementation and synthetic testing only. **Live execution requires separate explicit authorization. Migration remains NO-GO.** This document does not authorize inspection, elevation, privileges, SQL, authentication, configuration changes, backups, restores, migrations, commits or pushes.

The latest supplied verifier marker, `UNRESOLVED|STAGE_ASSOCIATION_NATIVE_OPEN`, does not establish access denial or even that the native call executed. This separate SELF validation exercises only the real PowerShell-to-C# Open/Reply/handle/Close boundary against the isolated worker itself. It does not run the PostgreSQL verifier or implement TARGET classification.

The worker obtains only its own process identifier in memory. It uses the same native adapter as the existing fallback: one `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid)` attempt, followed by `CloseHandle` for each retained valid handle. No enumeration, alternate lookup, retry, elevation, privilege adjustment, image query, process-times query or configuration read is part of SELF validation. Importing definition files does not perform native observation. Shared declarations for image/times remain available to the existing verifier but are not invoked by SELF.

The production response must be a scalar instance of the exact native Reply type, with Boolean success, integer error metadata and a pointer-sized handle. Valid returned handles are retained before response validation and closed in `finally`. Invalid shape, inconsistent metadata, unexpected output and failed cleanup cannot yield success. Private failure metadata is interpreted only in memory; it is never reflected into output.

## Fixed SELF protocol

Exactly one case-sensitive, allowlisted `SELF|<category>` result is emitted after worker cleanup and parent supervision. No identifiers, paths, usernames, command lines, native error codes or exception messages are protocol fields. The existing verifier's eight security statuses and optional stage protocol are unchanged.

| Category | Meaning |
| --- | --- |
| OPEN_CLOSE_VALIDATED | Open, exact typed reply/handle validation and cleanup completed. |
| INITIALIZATION_FAILED | Native type initialization did not complete. |
| INVOCATION_FAILED | Conversion, binding or invocation failed; no native refusal is inferred. |
| OPEN_ACCESS_REFUSED | A valid completed native failure reply reports access refusal. |
| OPEN_FAILED_UNCLASSIFIED | A valid native failure reply does not support a narrower classification. |
| REPLY_OR_HANDLE_INVALID | Reply shape, types, handle or metadata consistency failed validation. |
| CLEANUP_FAILED | Handle or worker-process cleanup failed; overrides earlier outcomes. |
| VALIDATION_TIMEOUT | Cooperative or parent execution deadline expired. |
| VALIDATION_PROTOCOL_FAILED | Approval/platform guard, stream, output limit, exit or protocol validation failed. |

TARGET-only categories are rejected. Extra lines, wrong casing, private text and malformed output are rejected, including otherwise valid categories accompanied by additional output. Native exceptions are not interpreted as access refusal. A SELF refusal reports only the API outcome for that invocation, not its administrative cause.

The worker retains the existing 25-second cooperative bound and the parent independently enforces a 30-second deadline, with bounded termination handling. Cleanup remains permitted after cooperative expiry. Parent output is capped, stderr is rejected, and launch/exit/protocol failures fail closed. These bounds do not promise that an unkillable Windows operation can always be terminated; failed termination is a cleanup failure and does not authorize retry.

## Future command: NOT executed or authorized

After separate explicit authorization of the final accepted files and this command, run from the repository root:

```powershell
powershell.exe -NoProfile -NonInteractive -NoLogo -File .\tools\SportStats.BackupRecovery\Verify-LocalHbaSelf.ps1 -ApproveSelfValidation
```

The switch acknowledges an operator decision; it does not grant authorization. Do not invoke the worker directly or change execution policy. Do not continue automatically into a PostgreSQL or TARGET attempt. The inherited token and existing policy must already permit execution.

Normal Windows auditing, security tooling and runtime compilation may create OS activity or temporary compiler artifacts. No private observations are intentionally persisted by SELF. Existing institutional controls must not be disabled. Absolute absence of operating-system retention cannot be promised.

## Evidence and limitations

Success proves only that this worker, runtime and token traversed the actual Open/typed Reply/handle/Close path successfully in that invocation. It does not validate Query/Times APIs, PostgreSQL access, prior verifier behavior, image/time identity, HBA policy, SQL target identity or migration readiness. Failure can narrow the attempted operation, but invocation failure alone does not identify a root cause.

Synthetic tests use injected native-free replies, fake workers/streams, controlled deadlines and transformed entrypoint copies. They must not start a real worker or invoke the production native adapter. They cannot establish actual Windows API behavior or script-policy acceptance. Any future TARGET classification or live rerun requires separate authorization and must retain the full verifier's existing identity and security checks.

Lead offline validation passed SELF (303 checks), existing security (819 checks), existing native fallback (967 checks), and PowerShell parsing. SELF fixtures include an emitted handle followed by an exception, multiple/duplicate replies, malformed metadata, all nine categories, cleanup precedence, timeout, output/stderr injection, approval/platform guards, fake startup failures and protocol rejection. A fresh in-process runspace imports the actual SELF definitions with the native operation replaced, covering the clean-worker import scope and rejecting injected import output. No real worker or native adapter was invoked. The typed fixture is a native-free PowerShell class; it does not establish actual C# or Windows API behavior.

Run the offline suites from the repository root without changing execution policy. Existing fixture suites use source evaluation to preserve their script-scope fixture semantics:

```powershell
$toolRoot = Join-Path (Get-Location) 'tools/SportStats.BackupRecovery'
foreach ($suite in @('Test-LocalHbaSelf.ps1', 'Test-LocalHbaSecurity.ps1', 'Test-LocalHbaNativeImage.ps1')) {
    & ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $toolRoot $suite)))) -ToolRoot $toolRoot
}
```

Independent Database review `PH29I-SELF-OPEN-CLOSE-DB-20261022-01` and Security review `PH29I-SELF-OPEN-CLOSE-SEC-20261022-01` cover the final SELF files, shared-adapter extraction, fixture adaptation, documentation and hash manifest. Security review identified an import-scope defect that was corrected before acceptance; the fresh-runspace regression covers it. Review conclusions and exact-byte acceptance are reported with the final delivery.

The [separate SELF accepted-version manifest](phase-02-9i-self-open-close-accepted-versions.json) records the reviewed files and hashes. Earlier association/diagnostic manifests remain historical snapshots; the SELF manifest identifies the reviewed shared-adapter revision. No live authorization is granted by a passing suite, review record or manifest. Migration remains **NO-GO**.
