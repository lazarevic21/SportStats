# Phase 2.9I TARGET access boundary: unresolved finding

Recorded 2026-10-23. Investigation disposition: **UNRESOLVED**. Migration remains **NO-GO**. The investigation is finalized with an unresolved evidence requirement; security and migration-readiness gates remain open.

## Completed validations

The operator confirmed these results from the separately authorized local validations:

```text
SELF|OPEN_CLOSE_VALIDATED
UNRESOLVED|STAGE_ASSOCIATION_NATIVE_OPEN_ACCESS_REFUSED
```

SELF validated the actual PowerShell-to-C# Open/typed-reply/handle/Close boundary against the worker's own process for that invocation. It did not establish access to PostgreSQL. TARGET classified the existing single limited-rights OpenProcess attempt against the uniquely inventory-matched listener owner as access refusal. A consistent failed reply was accepted; initialization, invocation, malformed-reply, cleanup and timeout categories did not supersede this result. The administrative or security mechanism responsible remains undetermined.

Preceding offline validation passed all four security, native-image, SELF and TARGET Open synthetic suites. SELF reported 303 assertions. Changed scripts parsed successfully; TARGET/native suites also passed direct Windows PowerShell execution. All 11 accepted-version hashes were verified. Coverage included categories, malformed/partial replies, handle cleanup, precedence, deadlines, privacy and protocol containment. These tests establish synthetic behavior, not actual TARGET identity or permissions. See the [implementation record](phase-02-9i-target-open-classification.md) and [historical accepted-version manifest](phase-02-9i-target-open-accepted-versions.json).

Implementation reviews were accepted under `PH29I-TARGET-OPEN-DB-20261023-01` and `PH29I-TARGET-OPEN-SEC-20261023-01`. The subsequent independent Database design review `PH29I-TARGET-ACCESS-DESIGN-DB-20261023-01` and Security design review `PH29I-TARGET-ACCESS-DESIGN-SEC-20261023-01` both recommended retaining UNRESOLVED: existing evidence supplies no safe substitute for the missing runtime observation. The design reviews used repository source and documentation only.

The local results are accepted as operator-confirmed evidence; they were not independently repeated during the offline assessment or this documentation-only finalization. No new tests or live validations were performed for this finalization. No private process identifiers, locations, account details, command text, native error values or exception details are recorded here.

## Access boundary and incomplete checks

Under the observed conditions, the existing non-elevated Windows token cannot currently obtain the required independent process-image evidence through the reviewed fallback. The original executable observation was unavailable, and the native Open attempt was refused. Consequently neither live image retrieval nor native creation-time verification bound to the same handle was reached. Earlier CIM creation metadata does not replace that same-handle verification.

This is **unavailable evidence, not a demonstrated security failure**. It does not prove PostgreSQL compromise, unsafe HBA rules, excessive permissions or misconfiguration. It does not establish permanent refusal or a universal limitation of non-elevated tokens. Missing evidence cannot become PASS; refusal alone does not justify a policy FAIL.

The reported run stopped before completing these observations and checks:

| Check | Incomplete evidence |
| --- | --- |
| SERVICE_LISTENER | Native image retrieval, native creation-time comparison, recovered-path validation, runtime-image/startup agreement and applicable parent association. Unique inventory matching alone is insufficient. |
| CONFIG_SOURCE | Configuration-source resolution and corroboration against PostgreSQL startup/data files. |
| HBA_POLICY | Evaluation of supported current HBA text. Loaded-policy and authentication behavior are not established by this OS-only verifier even when file checks succeed. |
| FILE_PERMISSIONS | Required source-file, executable and ancestor ownership/ACL checks. |
| SOURCE_DRIFT | Final source-byte, ACL and service/process/listener snapshot comparison. |
| TARGET_IDENTITY | Database, role, cluster and exact-version identity remain unverified by this verifier; the OS-only contract always leaves this status UNRESOLVED. |
| SERVICE_TRUST | Service token, privileges, service-object security and executable provenance remain uncertified; the contract always leaves this status UNRESOLVED. |
| OVERALL | Security completion cannot be inferred. |

All eight existing statuses remain UNRESOLVED on this path. Earlier or separate observations cannot be represented as checks completed in this run. Even future successful image retrieval would not close the separate database-identity or service-trust requirements.

## Why existing evidence cannot substitute

Service configuration describes startup intent, not the independently observed executing image of the selected live listener owner. Process command-line metadata and parent relationships corroborate association; substituting them would remove the required independent image comparison. PostgreSQL startup files record process/startup/data relationships but remain filesystem records rather than observations of the executing image. Agreement among those records does not create the missing independent binding.

Similarly, file ACLs, hashes and installation/version markers describe files or an installation; they do not establish which file the selected live process executes. Earlier SQL audit evidence addresses separate database questions and provides no equivalent contemporaneous process-image binding. No existing reviewed evidence was found sufficient to replace the inaccessible observation.

## Remaining migration-readiness prerequisites

The [deployment-readiness gates](phase-02-9i-final-deployment-readiness.md) and existing recovery/security requirements remain in force. Outstanding evidence and approval requirements include:

1. Independently verified runtime process identity and service/listener association, preserving creation-time binding and all existing identity checks; trusted association to the intended database/cluster and exact server version.
2. Verified HBA source resolution and security, agreement with actual loaded configuration, and separately required role, route and authentication evidence under applicable future authorization.
3. Verified source-file/executable/ancestor permissions, service and executable trust, and source/ACL/runtime drift checks. Migration-role privileges and backup/recovery permissions require separate evidence.
4. A verified complete backup with protected integrity, target and recovery metadata, accepted recovery-point objectives, and sufficient protected storage and recovery capacity.
5. A successful isolated restore preserving required data, ownership and permissions, validated against the source baseline, with measured recovery time and accepted recovery objectives.
6. A restored-copy migration rehearsal, preservation baseline, writer shutdown/drain and capacity/maintenance readiness, reviewed immutable deployment artifact and separate exact-artifact execution approval.

These are open gates, not instructions to execute procedures. Previously reported preflight success does not replace security, backup, restore or operational readiness evidence.

## Future reassessment and disposition

Retain UNRESOLVED and the fixed privacy-safe diagnostic. Reassess only if a genuinely new evidence source or separately approved access approach becomes available that supplies the missing independent runtime evidence without weakening identity or security requirements. Review trust, freshness, process binding, privacy and authorization before using any proposed alternative. None is currently established.

Repeated SELF checks, identical TARGET probes or another frontend seeking the same inaccessible observation would not materially improve this decision. Additional refusal diagnostics might explain the cause but would not themselves supply the missing identity evidence. No automatic retry, elevation, privilege change, ACL change or reduced identity requirement is recommended or authorized.

This finalization changes documentation only. Executable code, tests, security policy, verification logic, deadlines, limited rights, cleanup and fail-closed behavior remain unchanged. Historical accepted-version records retain their original bytes and review scope. No live inspection, elevation, SQL, authentication test, configuration change, backup, restore, migration, commit or push was performed. **Migration remains NO-GO.**
