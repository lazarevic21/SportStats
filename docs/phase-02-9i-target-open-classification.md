# Phase 2.9I TARGET OpenProcess failure classification

Prepared 2026-10-23. Offline implementation and synthetic testing only. Migration remains **NO-GO**. The operator reports `SELF|OPEN_CLOSE_VALIDATED`; that establishes only the SELF Open/Reply/Close boundary for that invocation. No TARGET inspection was performed for this revision.

Classification wraps the existing single native Open attempt, only in the missing-executable fallback after unique PostgreSQL listener-owner matching. No lookup, enumeration, alternate target, retry, privilege change or additional native open was added. The existing access mask remains `0x1000` with inheritance disabled. Open success proceeds to the existing image, exact creation-time, command-line/runtime, parent, configuration, ACL and snapshot checks. It proves neither PostgreSQL identity nor HBA security.

Default output remains the same eight security statuses. `TARGET_IDENTITY` and `SERVICE_TRUST` remain UNRESOLVED and OVERALL cannot become PASS. With `-DiagnosticStages`, the sole ninth line can contain one of these fixed identifiers after `UNRESOLVED|STAGE_ASSOCIATION_NATIVE_OPEN_`:

| Category | Meaning |
| --- | --- |
| INITIALIZATION_FAILED | Lazy native adapter initialization failed before native invocation. |
| INVOCATION_FAILED | Open invocation threw; no administrative cause is inferred. |
| ACCESS_REFUSED | A consistent failed native reply reported access refusal. |
| TARGET_UNAVAILABLE_OR_INVALID | Required creation/PID metadata is invalid, or a consistent failed reply reports an invalid target parameter. This does not prove process exit or PID reuse. |
| FAILED_UNCLASSIFIED | A consistent failed native reply has another positive native error. |
| REPLY_OR_HANDLE_INVALID | Missing, multiple, malformed or inconsistent output, including invalid handles. |
| CLEANUP_FAILED | A retained handle could not be closed or cleanup returned malformed output. |
| TIMEOUT | The existing cooperative budget was exhausted immediately before or after Open. |

Only source-defined categories cross the boundary. Native codes, PIDs, paths, account names, command lines and exception text stay private. Exact native-error mapping exists only inside the worker; exceptions are never classified as access refusal. Typed Boolean/integer/pointer fields and exactly one reply are required. Every distinct valid emitted handle is retained immediately, including from inconsistent, multiple or partial output, and closed once in finally. Cleanup failure overrides earlier categories; otherwise timeout overrides invocation failure, invocation failure overrides any partial reply, and reply validation precedes native-failure classification. Cleanup does not run the cooperative guard so an expired budget cannot bypass closing a retained handle.

The existing parent deadline remains 30 seconds, the worker guard 25 seconds and teardown wait 5 seconds. A blocked compilation or native call is contained by the parent and reports existing `WORKER_TIMEOUT`, rather than an inferred child category. Parent stream, protocol and cleanup failures likewise retain their fixed existing markers. No TARGET success marker was introduced. Successful Open advances to the independent Query/Times checks; successful cleanup preserves the preceding stage. Missing creation metadata already rejected before helper entry retains its existing association marker; helper metadata invalidity uses the new category. Prior stage documentation is superseded only for these classified failures.

Offline suites (no execution-policy override):

```powershell
$toolRoot = Join-Path (Get-Location) 'tools/SportStats.BackupRecovery'
foreach ($test in @('Test-LocalHbaSecurity.ps1','Test-LocalHbaNativeImage.ps1','Test-LocalHbaSelf.ps1','Test-LocalHbaTargetOpen.ps1')) {
    & ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $toolRoot $test)))) -ToolRoot $toolRoot
}
```

Synthetic adapters, source-transformed native operations, fake workers and private sentinel values cover category selection, precedence, cleanup, privacy and protocol containment. They cannot establish actual TARGET native behavior, OS token permissions or policy acceptance. The production adapter was not invoked.

Proposed future TARGET command, **not executed and requiring separate authorization**, from the repository root under the existing token and execution policy:

```powershell
& .\tools\SportStats.BackupRecovery\Verify-LocalHbaSecurity.ps1 -ApproveLocalInspection -DiagnosticStages
```

This is the existing full read-only verifier, not a separate Open probe. It may inspect local process and configuration metadata and must not be run as part of this offline revision. No elevation, SQL, authentication, configuration changes, backup, restore or migration is implied.

Independent implementation reviews: Database `PH29I-TARGET-OPEN-DB-20261023-01` and Security `PH29I-TARGET-OPEN-SEC-20261023-01`. Exact reviewed artifacts are recorded in [the TARGET accepted-version manifest](phase-02-9i-target-open-accepted-versions.json); historical manifests retain their historical hashes.

Both reviewers approved implementation, tests and documentation without a blocking finding and independently passed all four documented synthetic suites. Lead validation passed those same four suites, direct Windows PowerShell execution of the TARGET/native suites and PowerShell parsing of the changed scripts. The SELF suite reported 303 assertions. Direct-file fixture variable collisions found during review were corrected in the synthetic tests. Actual TARGET behavior remains unvalidated; migration remains NO-GO.
