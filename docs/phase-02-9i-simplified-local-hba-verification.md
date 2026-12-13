# Phase 2.9I: simplified local HBA verification — operator review

Prepared 2026-10-21. **Offline implementation only. Live execution requires separate explicit approval of the final code and command below. Migration remains NO-GO.** Previous discovery authorization does not authorize this tool.

Updated 2026-10-22: the [native process-image fallback and CreationDate normalization revision](phase-02-9i-native-process-image-fallback.md) supersedes the historical missing-executable behavior, UTC-only restriction and presence-only acceptance described below. Only a missing CIM executable path on the uniquely matched listener owner can use that fallback; missing creation time still stops. Explicit UTC timestamps retain their interpretation; explicit Local timestamps require deterministic normalization with DST gap/overlap, precision, roundtrip and timezone-consistency guards. Unspecified timestamps remain unresolved. The revision documents exact UTC comparison, native cleanup, offline tests and independent implementation acceptance (`PH29I-LOCAL-HBA-NORMALIZE-DB-20261022-01` and `PH29I-LOCAL-HBA-NORMALIZE-SEC-20261022-01`). All live-approval gates remain unchanged.

## Scope and results

The latest diagnostic-only refinement adds eleven explicit `ASSOCIATION_NATIVE_*` stages described in the [native fallback report](phase-02-9i-native-process-image-fallback.md), reviewed under `PH29I-LOCAL-HBA-NATIVE-STAGE-DB-20261022-01` and `PH29I-LOCAL-HBA-NATIVE-STAGE-SEC-20261022-01`. These distinguish attempted fallback operations while preserving the eight security statuses, existing checks, output bounds and separate live-approval gates. Successful handle cleanup preserves the earlier stage; failed cleanup overrides it. The historical EXECUTABLE_MISSING marker alone cannot identify the cause of a native failure.

Use only `Verify-LocalHbaSecurity.ps1`. It supervises one hidden local Windows PowerShell worker, retaining private observations only in memory and returning exactly eight fixed `PASS|CHECK_ID`, `FAIL|CHECK_ID` or `UNRESOLVED|CHECK_ID` lines by default. Opt-in `-DiagnosticStages` adds exactly one allowlisted `UNRESOLVED|STAGE_<identifier>` line; this marks attempted control flow, never a successful security check or an inferred root cause. No private arguments, prompts, exception diagnostics, paths, names, hashes, counts or raw exceptions are output. Exit 1 means FAIL; exit 2 means UNRESOLVED. No overall PASS is possible with the available OS-only evidence.

| Identifier | Meaning of a check PASS |
| --- | --- |
| SERVICE_LISTENER | One running candidate service is associated with the observed PostgreSQL process and an IPv4 loopback-capable port-5432 listener, directly or through an observed pg_ctl parent. Wildcard listening alone does not certify HBA isolation. |
| CONFIG_SOURCE | Supported current-file location derivation agrees with PID/options/major-version corroboration; this is not full PostgreSQL syntax validation or proof of loaded settings. |
| HBA_POLICY | Supported current HBA text starts with the exact reviewed seven-rule role-specific policy, before any other rule. It permits only sportstats_test/127.0.0.1/32/SCRAM for the planned role and rejects IPv6, other databases, local and physical replication routes. |
| FILE_PERMISSIONS | Conservative SID-only owner/allow-ACE checks cover all read sources, both executables and ancestors through the volume root. Untrusted modification rights fail; untrusted source-content reads fail. Denies never cancel suspicious allows. |
| SOURCE_DRIFT | Two bounded source-byte, ACL and service/process/listener observations agree during the run. This is not an atomic snapshot, executable hash check or proof that files have not changed since server startup. |
| TARGET_IDENTITY | Always UNRESOLVED: no database/user/cluster/minor-version identity can be proved here. |
| SERVICE_TRUST | Always UNRESOLVED: actual process token, groups/privileges, service-object DACL, executable authenticity and administrator trust are not certified. |
| OVERALL | FAIL if any completed check fails; otherwise UNRESOLVED. Missing, inaccessible, unsupported or ambiguous evidence never becomes PASS. |

The tool performs no SQL, connection/authentication test, PostgreSQL executable invocation, network request, account translation, configuration/service change, role/grant creation, backup/restore or migration. It creates no private report, repository evidence, transcript or log. Imported existing Windows helpers are used only for bounded file/handle and SID ACL reads; their account-translation/service reader is never called. No private viewer or evidence system is introduced.

## Supported subset and bounds

Only ordinary ASCII startup tokens are supported: direct `postgres.exe -D <absolute-local-directory>`, or `pg_ctl.exe runservice -N <service-name> -D <absolute-local-directory>` with optional trailing `-w`, plus an observed matching PostgreSQL child. Quoted paths with spaces are supported; escapes, wrappers, `-o`, `-c`, long-option overrides, implicit PGDATA and unknown arguments are UNRESOLVED.

The main configuration is `-D/postgresql.conf`. Last supported assignment wins. Main `data_directory` may relocate storage; auto.conf is read from that resolved storage directory. Default HBA stays in the `-D` configuration directory, not the relocated storage directory. Absolute main `hba_file` is overridden by absolute auto.conf `hba_file`. Location changes in auto.conf other than hba_file are not resolved. Relative data_directory/hba_file settings, configuration includes, escaped/ambiguous syntax and missing auto.conf are UNRESOLVED. The shell directory/environment is never substituted. These choices preserve PostgreSQL's [file-location](https://www.postgresql.org/docs/18/runtime-config-file-locations.html) and [configuration precedence](https://www.postgresql.org/docs/18/config-setting.html) semantics by rejecting unsupported cases.

HBA support deliberately requires the unchanged seven-rule prefix from the [existing policy proposal](phase-02-9i-hba-os-review-preparation.md). Comments, whitespace and simple trailing rules are supported. The prefix covers every planned-role route before trailing rules, so supported trailing allows cannot reopen those routes: PostgreSQL uses the first matching rule with no authentication-failure fallback. Raw line continuations are rejected before removing comments, including continuations within comments; otherwise a continued line could swallow a prefix reject. Includes, name lists, quoted names, groups, regexes, hostnames, authentication options and other unsupported constructs yield UNRESOLVED, even after the prefix. Some obvious first-rule policy violations yield FAIL; equivalent noncanonical policies may remain UNRESOLVED. The tool never inserts or edits rules. No ident/map dependency is needed for the supported role-specific SCRAM/reject prefix; unsupported dependencies are not traversed. See [PostgreSQL HBA parsing and matching](https://www.postgresql.org/docs/18/auth-pg-hba-conf.html).

Boundaries: 30-second parent deadline plus up to 5 seconds to verify termination; 25-second cooperative worker deadline; 5-second CIM operation timeout; two snapshots; at most 32 candidate services, 64 processes and 32 listeners per snapshot; 16 file reads of at most 256 KiB each and 2 MiB aggregate across both passes; 256 ACL reads; 256 active HBA rules. Limits reject rather than truncate. No recursion/search, directory traversal of includes, registry/environment sweep, elevation or remote CIM. Fixed-local-drive, ancestor reparse, file final-handle path and single-link checks reuse the reviewed readers. Binary contents are not read or fingerprinted. Parent output is capped at 1024 characters; any stderr or malformed protocol is discarded and yields fixed UNRESOLVED results.

Only SYSTEM and built-in Administrators are trusted for ownership/write and sensitive-source read checks. A different owner gives UNRESOLVED; an untrusted allow for dangerous rights gives FAIL. An ordinary dedicated PostgreSQL account can therefore require further review. Such a conservative FAIL is not proof that the account is compromised or improperly configured. Do not widen trust, repair ACLs, elevate or switch PostgreSQL to SYSTEM merely to pass. This is conservative exposure detection, not Windows effective-access computation.

## Offline commands and expected output

From the repository root in a fresh private `powershell.exe -NoProfile -NoLogo` session, run this tested offline-only command. It reads repository code and invokes only synthetic fixtures; it does not invoke the live entrypoint or Windows adapters and does not change execution policy:

```powershell
$toolRoot = Join-Path (Get-Location) 'tools/SportStats.BackupRecovery'
& ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $toolRoot 'Test-LocalHbaSecurity.ps1')))) -ToolRoot $toolRoot
git diff --check
```

Expected test output: `PASS|OFFLINE_SYNTHETIC`. Git whitespace validation is silent on success (line-ending warnings may occur). Tests cover successful supported fixtures; dangerous HBA first rules; unsupported and incomplete evidence; default/auto.conf/relocated-data precedence; ACL exposure; source/runtime drift; private exceptions; output allowlists; rule bounds; and fake-worker timeout, output overflow, stderr and termination failure. No live adapter, service, target file, SQL or PostgreSQL process is invoked. New PowerShell files are AST-parsed. The `-File` test form is also available where local execution policy permits scripts; this host blocks that form, so the source-evaluation command above was used without changing policy.

An ideal supported synthetic observation produces:

```text
PASS|SERVICE_LISTENER
PASS|CONFIG_SOURCE
PASS|HBA_POLICY
PASS|FILE_PERMISSIONS
PASS|SOURCE_DRIFT
UNRESOLVED|TARGET_IDENTITY
UNRESOLVED|SERVICE_TRUST
UNRESOLVED|OVERALL
```

This is an example, not a result observed on the real installation. Existing supplied six-rule inventory is not assumed compliant. Missing approval, failed startup, timeout, unsupported platform or invalid worker output yields all eight UNRESOLVED lines (plus the fixed stage line only in diagnostic mode).

## Offline investigation of all-eight-UNRESOLVED output

This source-only investigation cannot establish which path occurred on the real installation. All eight unresolved security checks are compatible with these paths:

| Fixed diagnostic stage | Source path represented |
| --- | --- |
| ENTRY_GUARD | Approval switch absent or unsupported platform. If the parent script itself cannot load, it cannot emit its eight-line result. |
| DEPENDENCY_IMPORT | Parent helper or worker dependencies could not be imported, including script-policy, missing/corrupt source, syntax or loading errors. No exception is inspected to select a subtype. |
| WORKER_START | Process construction/start failed; includes failure before any worker result is available. |
| WORKER_STREAM | Input closure, bounded stream setup/read or task handling failed. |
| WORKER_TIMEOUT | Parent deadline reached. Successful cleanup preserves this stage. |
| WORKER_OUTPUT_LIMIT | Worker stdout exceeded the fixed cap. |
| WORKER_STDERR | Any worker stderr was observed and discarded. A worker launch-time script-policy refusal is one possible explanation, not a conclusion. |
| WORKER_EXIT | Worker exited outside the accepted exit-code set. |
| WORKER_PROTOCOL | Missing/extra lines, wrong identifiers/statuses, invalid diagnostic stage, inconsistent overall status or unexpected success-stream objects were rejected. |
| WORKER_CLEANUP | Kill, termination verification or disposal failed. Overrides an earlier parent stage; no completion is inferred. |
| CIM_INVENTORY | Initial local inventory threw, timed out or exceeded bounds before returning a snapshot. This includes unavailable providers or access denial without exposing their details. |
| SERVICE_ASSOCIATION | Historical coarse stage: initial snapshot returned, but an association guard/helper stopped before SERVICE_LISTENER passed. Retained in the allowlist for compatibility; the current revision refines these guards below. |
| ASSOCIATION_CANDIDATES | Exactly one service candidate is required; process/listener arrays must remain within their caps. Zero/multiple services stop even if just one candidate is running. |
| ASSOCIATION_SERVICE_STATE | The selected service must be Running with nonzero PID and nonempty configured identity. No identity translation or trust assertion is made. |
| ASSOCIATION_SERVICE_STARTUP | Service command must parse under the exact startup subset, including bounded ASCII tokens and absolute local paths. |
| ASSOCIATION_SERVICE_NAME | Parsed pg_ctl -N value must exactly match the candidate service name. |
| ASSOCIATION_LISTENER | Exactly one inventory row must have local address 127.0.0.1 or 0.0.0.0. Inventory is already restricted to listening TCP port 5432. IPv6-only or ambiguous IPv4 rows stop. |
| ASSOCIATION_PROCESS | Historical coarse process stage, retained in the allowlist. Current code distinguishes owner matching from required metadata below. |
| ASSOCIATION_PROCESS_MATCH | Listener owner must select exactly one inventory process. Zero or multiple matches remain unresolved; no count or owner identity is emitted. |
| ASSOCIATION_PROCESS_METADATA | Exactly one process matched; presence evaluation is being attempted. Generic fallback for unexpected exceptions before a missing-field subtype is selected. |
| ASSOCIATION_PROCESS_CREATION_MISSING | Captured creation time is missing, while captured executable path is present. No metadata value is emitted. |
| ASSOCIATION_PROCESS_EXECUTABLE_MISSING | Captured executable path is missing, while captured creation time is present. No metadata value is emitted. |
| ASSOCIATION_PROCESS_BOTH_MISSING | Both required captured fields are missing. No metadata value is emitted. |
| ASSOCIATION_PROCESS_STARTUP | Selected process command must parse as the supported postgres startup form. |
| ASSOCIATION_RUNTIME_MATCH | Parsed runtime executable must match observed executable, bootstrap directories must match, and service PID equality or pg_ctl-parent PID relationship must hold. |
| ASSOCIATION_PARENT | For pg_ctl services, exactly one actual parent process must have creation time, the configured executable path and the exact raw configured command string. |
| SOURCE_CHECKS | Association passed, then source/configuration/ACL/drift work was attempted. Ordinary source/decode/handle/Add-Type/ACL errors preserve the association PASS, so normally cannot explain all eight UNRESOLVED unless the parent rejected the worker output. |
| CHECKS_FINISHED | The bounded check pipeline reached its end; individual checks and overall identity/trust can still be UNRESOLVED or FAIL. |
| INTERNAL | Entry fallback for an invalid internal stage; no unrecognized value is reflected. |

Stages are source-defined enum literals. They describe the last entered operation, except explicit timeout/output/stderr/exit/protocol guards and failed cleanup, which mark those containment branches. They do not prove that the named stage completed, identify a provider, or disclose raw file/account/property values. Presence-only stages identify only the specified missing-field class, not the cause. The parent accepts only the explicit worker-stage allowlist, including the association substages; parent-only markers are not accepted from child output. Default mode rejects a ninth line. Diagnostic mode rejects a missing, malformed or unrecognized ninth line. Existing deadlines, output caps, fail-closed results and failure preservation are unchanged; no retries, extra reads or policy probes were added. Termination state is queried only after Start succeeds, so an unstarted process cannot mask a launch failure with an invalid cleanup query; disposal is still attempted.

The child command deliberately has no `-ExecutionPolicy` override and does not replace or clear the inherited process environment. Do not assume that a process-scoped policy setting was necessarily lost: the source leaves process-scope environment inheritance intact, while machine/user policy, script loading and institutional controls can still prevent execution. Neither effective policy nor inheritance was queried or tested on the live host. Synthetic stderr/import refusals demonstrate containment only; the source-evaluation test harness does not validate real `-File` loading, dependency dot-sourcing policy or CIM availability. Do not add a policy bypass, elevation, relaxed startup parser or live probe based solely on the eight statuses.

Expanded synthetic tests use fake stream/process objects and a transformed copy of the entrypoint in which imports, platform checks, process construction and the observation adapter are replaced with fixtures. They exercise guard/import failures, inventory versus association failure, default-eight/diagnostic-nine mode separation, bad stages/protocols, stderr, exit, timeout and cleanup failure precedence, plus the existing policy/source/ACL regressions. No real worker or Windows adapter is invoked.

### Focused SERVICE_ASSOCIATION investigation

The supplied historical coarse marker establishes only that the initial inventory callback returned and no SERVICE_LISTENER PASS was published. It cannot identify which guard failed. A normal provider/access/bound failure inside inventory would instead remain CIM_INVENTORY. The Windows adapter queries only service candidates whose name/display name mentions postgres or whose executable command mentions postgres/pg_ctl; only postgres.exe/pg_ctl.exe processes; and listening TCP port 5432 rows. Every service candidate counts, including stopped/unrelated installations. The tool deliberately does not guess which of several installations is the SQL target.

Accepted service forms are absolute `postgres.exe -D <absolute directory>` and absolute `pg_ctl.exe runservice -N <simple service name> -D <absolute directory>` with optional trailing `-w`. Runtime postgres must have only `-D <absolute directory>`. Ordinary quoted tokens and repeated separating spaces parse, but unquoted spaces, non-ASCII tokens, escaping, relative paths, unknown wrappers, extra/reordered switches, implicit PGDATA and config_file/-c/-o overrides are unsupported. The parsed -N name is compared case-sensitively; executable/bootstrap matches are case-insensitive. Actual pg_ctl parent argv is compared as an exact raw string, not normalized tokens. Missing required properties, inaccessible argv or association ambiguity is never PASS.

This subset is intentionally more restrictive than potential legitimate Windows PostgreSQL arrangements. Synthetic fixtures prove equivalent quoting/spacing can produce identical parsed pg_ctl fields but still fail exact parent argv equality. Multiple service installations, additional startup options described in the earlier OS procedure, alternative flag order and other unmodeled arrangements can likewise remain UNRESOLVED. These are possible compatibility limits, not findings about the real installation. IPv6-only access is deliberately outside the required IPv4 policy, not a compatibility reason to broaden that policy. The same is true of selecting an unproven target among ambiguous services/listeners.

The smallest safe change is diagnostic-only: mark each existing association guard/helper before it is attempted. No candidate filtering, listener selection, parser, raw-command equality, PID/parent check, HBA rule or trust setting has been relaxed. Added fixtures isolate every association substage, including missing/stopped/multiple candidates, required properties, unsupported commands, name mismatch, IPv6-only/ambiguous listeners, owner/process ambiguity, runtime mismatch and missing/mismatched parents. Canonical direct and pg_ctl fixtures still pass association. The same diagnostic command below would now distinguish the substage; it remains a live read requiring fresh approval. Do not request private argv/service output or relax a failing guard merely to advance.

The process-only refinement splits the existing combined guard without changing its predicates or discovery. Failed owner-match fixtures produce `UNRESOLVED|STAGE_ASSOCIATION_PROCESS_MATCH`. Once the match is unique, the presence-only refinement evaluates the same truthiness predicates on the already captured CreationDate and ExecutablePath properties. It selects exactly one of `UNRESOLVED|STAGE_ASSOCIATION_PROCESS_CREATION_MISSING`, `UNRESOLVED|STAGE_ASSOCIATION_PROCESS_EXECUTABLE_MISSING` or `UNRESOLVED|STAGE_ASSOCIATION_PROCESS_BOTH_MISSING` when required data is missing. All eight security results remain unresolved in these cases; subtype output is opt-in only. Unexpected exceptions retain the last attempted stage rather than exposing details. Presence classes do not diagnose permissions or the actual live cause. No fallback to service PID, additional process lookup, elevation, privilege change or assumption about cluster identity is introduced. Missing CommandLine still belongs to the separate PROCESS_STARTUP stage. Tests cover absent/duplicate matches, all three missing-field outcomes, strict stage allowlists, unchanged default output and synthetic entrypoint emission. Failed association performs no PostgreSQL source-file or ACL reads. No private observation is persisted. This revision is offline only and does not authorize another local verification; the existing proposed live commands remain unexecuted and separately gated.

## Proposed live command — NOT executed or authorized

After explicit approval, run only from the repository root using an already authorized token and a private, unrecorded local console:

```powershell
powershell.exe -NoProfile -NonInteractive -NoLogo -File .\tools\SportStats.BackupRecovery\Verify-LocalHbaSecurity.ps1 -ApproveLocalInspection
```

The switch acknowledges a separately recorded operator decision; it does not grant authority. Do not invoke `-Worker` directly: that loses the parent deadline and containment. Local script execution policy must already permit the reviewed scripts; do not weaken policy to proceed. If policy blocks launch, runtime inspection has not completed. A launch-time PowerShell error can name the repository script; no private target observations have been collected then.

Proposed diagnostic command, requiring separate explicit approval of this revised code and command; **not executed**:

```powershell
powershell.exe -NoProfile -NonInteractive -NoLogo -File .\tools\SportStats.BackupRecovery\Verify-LocalHbaSecurity.ps1 -ApproveLocalInspection -DiagnosticStages
```

This command would perform the same bounded live reads as normal mode, so it is not an offline test. Previous approval and the reported eight-line result do not authorize another run. Only the existing fixed check lines and optional fixed stage line may be shared; no private observations are requested.

Before any future run, establish a configuration/administrative freeze and approved restricted OS logging/EDR, paging and dump retention. Do not disable mandated controls. Ordinary auditing, provider activity, access metadata and runtime/Add-Type temporary compilation can cause OS writes; no private observations are intentionally written by this tool. Absolute zero OS retention/network side effects of institutional Windows controls cannot be promised. If the privacy boundary cannot be met, STOP. An unkillable/hung provider may outlive a failed termination attempt; stop and inspect locally rather than retry, and infer no completion from UNRESOLVED.

Remaining private human observations are prior SQL-to-machine/cluster association, actual loaded configuration, service token/SCM/administrator trust and executable provenance. Actual role attributes, grants, memberships, CONNECT rights, role existence, authentication success and server minor version remain unverified. No SQL rerun or authentication test is authorized. File/path races, SUBST/aliases, malicious administrators and changes between reads are outside the snapshot guarantee. Any failure or unresolved result leaves later provisioning and migration blocked.

The SQL audit, older OS preparation/discovery, pinned collector/template artifacts and backup-role contract are preserved. This report offers a new automatic assessment path; it does not relax their earlier security gates or authorize their commands. No live inspection, commit or push occurred.

## Independent review and validation

Database Engineer independently accepted lead-authored source resolution/integration and the final report, and passed the expanded synthetic suite. Security Engineer independently accepted the policy core, Windows integration, privacy output, bounded supervisor and final report, and passed the expanded synthetic suite. Earlier review findings (parent-process evidence, sensitive-source read permissions, bounded stream capture, termination verification and rule cap) are resolved. Lead verification passed synthetic tests, AST parsing, all eight existing artifact hash comparisons and whitespace checks including the new untracked files. No live command was executed. Migration remains NO-GO.

Final focused offline review found and fixed two further issues: HBA comment continuations could hide a prefix reject, and an exception during a later refresh could erase already detected byte drift or an unsafe ACL result. Continuations now yield UNRESOLVED; detected drift/ACL failures survive later exceptions and keep OVERALL at FAIL. Source drift also invalidates CONFIG_SOURCE/HBA_POLICY. Synthetic regressions cover LF/CRLF comment continuations, broad trailing allows, dedicated-account/deny/inherit-only ACLs, late exceptions, and throwing process lifecycle methods. No additional syntax, identity trust or live scope was introduced. Database Engineer independently reproduced the continuation vulnerability, reviewed its fix and restored acceptance after the expanded synthetic suite passed. Security Engineer independently reproduced the lost drift/ACL failures, reviewed both failure-preservation fixes and passed the expanded synthetic suite. No remaining demonstrated implementation blocker was found. Operational identity/trust limitations and separate live-approval gates remain unchanged; migration remains NO-GO.

The previous diagnostic revision's exact-byte reviews were `PH29I-LOCAL-HBA-DIAG-DB-20261021-01` and `PH29I-LOCAL-HBA-DIAG-SEC-20261021-01`, recorded in [its historical manifest](phase-02-9i-local-hba-diagnostics-accepted-versions.json). Association-substage revision reviews were `PH29I-LOCAL-HBA-ASSOC-DB-20261021-01` and `PH29I-LOCAL-HBA-ASSOC-SEC-20261021-01`; process-match/metadata revision reviews were `PH29I-LOCAL-HBA-PROCESS-DB-20261021-01` and `PH29I-LOCAL-HBA-PROCESS-SEC-20261021-01`. The presence-only refinement uses `PH29I-LOCAL-HBA-PRESENCE-DB-20261021-01` and `PH29I-LOCAL-HBA-PRESENCE-SEC-20261021-01`; [the current association manifest](phase-02-9i-local-hba-association-accepted-versions.json) is refreshed with exact accepted hashes only after both independent reviews. It contains only repository-relative source names, hashes and review identifiers. The older original and diagnostic baseline files remain historical. Migration remains NO-GO.
