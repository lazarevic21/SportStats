# Phase 2.9I: P2902 PUBLIC privilege diagnosis

Prepared 2026-10-21. Preparation and tests are offline only. No PostgreSQL connection or diagnostic execution is authorized by this document. Existing uncommitted recovery work is preserved.

The corrected eligibility audit reached P2902 under the previous policy. The operator subsequently supplied this validated result from the separately approved read-only diagnostic. No diagnostic was repeated during Option A implementation:

```text
PUBLIC_PRIVILEGE_DIAGNOSTIC_CONFLICT|DATABASE|16641|0|TEMPORARY|f
PUBLIC_PRIVILEGE_DIAGNOSTIC_TOTAL|1
PUBLIC_PRIVILEGE_DIAGNOSTIC_COMPLETE
```

This is historical evidence under the **previous policy**, which rejected database PUBLIC TEMPORARY. It identified exactly one matching ACL entry, without grant option, in that snapshot. `RECOVERY_EXIT_FAILED` was the supervisor's nonzero-exit classification. Approved Option A now accepts inherited PUBLIC TEMPORARY; the same privilege is no longer a policy conflict. No current live result is claimed. The original ambiguous P0001 investigation remains separate.

Historical diagnostic SQL SHA256: `ECCD91B531C46DC8C142C516FF88C23C32FB18E0B9D250417D3A5EEFAFE21FAD`; historical eligibility SQL: `DA61B0E4413509D9B8E52C7135B513AC711E06B9095700996A951B6C962209FE`. These are evidence fingerprints, not current execution pins.

## Exact diagnostic scope

The current SQL follows the revised Option A P2902 predicates, including their deliberately broad catalog scope:

| Category | Source and conflict |
| --- | --- |
| DATABASE | Current database ACL, using `acldefault('d', owner)` when NULL; PUBLIC CREATE only; inherited PUBLIC TEMPORARY accepted |
| SCHEMA | Schemas whose names do not start `pg_` and are not `information_schema`; default schema ACL when NULL; PUBLIC CREATE |
| RELATION | Every `pg_class` entry in those schemas, without a relkind restriction; explicit PUBLIC ACL with any grant option or INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN, USAGE |
| COLUMN | Every joined `pg_attribute` ACL in those schemas, without new dropped/system-column exclusions; explicit PUBLIC grant option or INSERT, UPDATE, REFERENCES |

This is a diagnosis of that guard, not a complete effective-privilege, default-privilege, function, membership, HBA, backup-readiness or provisioning audit. Relation USAGE can include sequences; relation grant-option checks can include SELECT. Database/schema grant options alone are not added to the existing predicates. Matching ACL entries are reported independently; multiple conflicts can coexist.

Output contains fixed categories and privilege names, numeric catalog OIDs, numeric attribute numbers and a grant-option flag. No object/role names, raw ACLs, row data, credentials or server error text are published. Numeric IDs identify exact catalog entries within the inspected cluster snapshot; resolving them to names requires a separately reviewed scope. The count and completion marker distinguish zero conflicts from an incomplete result. Zero today does not disprove a historical rejection after catalog changes.

Target: TCP `127.0.0.1:5432/sportstats_test`, current and session administrator `postgres`, superuser verified, UTF8, PostgreSQL **18.6** (`180006`, preserving the existing stricter version pin), system identifier `7695811824955025708`. Any mismatch rejects before ACL reporting. Read-only startup options, a repeatable-read read-only transaction, catalog-only search path, statement/lock/idle/transaction deadlines and explicit rollback bound server work. The process deadline also includes the private password prompt. Read-only permits connection/audit logging and normal PostgreSQL operational effects; it does not mean physically zero server activity.

More than 1,000 matching ACL entries rejects rather than truncating evidence. A rejected, malformed, incomplete, timed-out or nonzero-exit run publishes no accepted conflict report. No automatic retries or corrective privilege operations are included.

## Evidence and review

Current test results, independent Database/Security review disposition and SHA256 values are recorded in the [Option A implementation report](phase-02-9i-option-a-implementation.md). Revised SQL has static review only; offline tests cannot certify its live compilation or current catalog state. Trusted local binaries, private console, repository ACLs and an administrator who does not change reviewed files between verification and launch remain prerequisites. Hashes detect changes but do not authenticate the operator's approval or protect against a hostile local administrator.

PostgreSQL references: [ACL expansion and defaults](https://www.postgresql.org/docs/18/functions-info.html), [session read-only and timeout settings](https://www.postgresql.org/docs/18/runtime-config-client.html). No application, migration, importer, role or privilege change is part of this preparation.
