# Priority 4B: disposable PostgreSQL read-only audit

Date: 2026-10-28. Worktree: `.local/complete-standings`, branch
`phase/complete-standings`.

**Result: the authorized disposable target and empty current baseline are
confirmed. Migration generation/application and operational activation remain
unauthorized. The previous target's NO-GO is unchanged.**

## Confirmed target and audit scope

Docker reports `/sportstats-pg-test`, running and healthy. Its only reported
published mapping is `127.0.0.1:55432` to container `5432/tcp`. In-container psql
confirmed database `sportstats_test`, PostgreSQL **17.11**, and boolean agreement
of current/session role with the approved test role `sportstats_test`.
Nonproduction purpose/isolation is the operator's supplied classification;
metadata alone cannot independently establish infrastructure isolation.

All SQL used the explicitly named container/database, `psql -X -t -A` with
stop-on-error. Queries returned bounded aggregate/boolean catalog results; no
application configuration, environment discovery or other database was used.
The published mapping was inspected; host TCP reachability, authentication and
the application's Npgsql connection path were not tested.

## Sanitized findings

| Check | Observed result |
| --- | --- |
| Identity/version predicates | Matched approved database, role and PostgreSQL major 17 |
| `public` schema | Present |
| `platform` / `football` schemas | Absent |
| `platform.__EFMigrationsHistory` | Absent |
| User tables in all non-system schemas, including foreign/partitioned tables | 0 |
| Tables / all relations in application schemas | 0 / 0 |
| Database allows connections / in recovery | True / False |
| Database UTF-8 encoding | True |
| Catalog availability of UUID type, row_number and C collation | All True |
| `pg_constraint.conenforced` column | Absent |

This is evidence of the current empty baseline, consistent with no applied
SportStats migrations. It is not historical proof that migrations never ran.
Source review found no required custom extension; no unrelated extension
inventory or extension creation was performed. Built-in availability does not
prove application query execution or UUID ordering parity.

Permission results concern only the approved test role:

| Boolean capability | Result |
| --- | --- |
| Database CONNECT / CREATE / TEMPORARY | All True |
| Public schema USAGE / CREATE | Both True |
| Database owner / superuser | Both True |
| Create database / create role / bypass RLS | All True |
| Application schema and table permissions | Not applicable: objects absent |

The role is broadly privileged. These checks do **not** certify separate
least-privilege migration, ingestion and reader roles, or demonstrate DDL/DML
execution. No role, grant, ownership or configuration change was made.

## Migration and PostgreSQL 17 readiness

The source chain remains:
`InitialCreate -> ExternalIdentityUniqueness -> CompleteStandingsStatistics`.
All are absent from this current catalog. Existing migration sources and the
snapshot omit `season_ingestion_state`, `ingestion_batches`, `match_versions`,
`coverage_checkpoints`, `checkpoint_matches`, and snapshot `StageKey`/`GroupKey`.
The missing additive migration must include their PKs, alternate keys, composite
FKs, checks and explicit/convention indexes, plus existing-table principal keys.
The full inventory remains in the [Priority 4A report](recent-form-priority-4a-runtime-readiness.md).

Required dependency order: retain the existing chain; add snapshot scope columns
and principal keys; create state without checkpoint-pointer FKs, then batches,
versions, checkpoints and membership; add state-to-checkpoint current/baseline
FKs last. This resolves the state/checkpoint/batch cycle. Preserve the existing
snapshot `(Id, SeasonId)` key and standings-row composite FK/cascade.

Scope-key backfill must use `N` for null and `V` plus the original value otherwise,
then validate before NOT NULL/check/key enforcement. Never use blanket empty
defaults or collapse empty strings into null. This database has no legacy rows,
but the migration still needs a correct upgrade path for populated fixtures.

No PostgreSQL 18-only construct was found in the application migration, canonical
check, writer or reader SQL reviewed. This is static compatibility assessment,
not execution proof. **The historical catalog/preflight/deployment guards are
different:** they reference `conenforced` and PostgreSQL 18 NOT NULL catalog
semantics. The observed PostgreSQL 17 catalog cannot satisfy those guards
unchanged. Do not run, weaken or silently retarget the old wrapper; a separately
reviewed PostgreSQL 17 catalog contract is needed for future certification.

Remaining risks include wide composite text index tuple sizes and incomplete
input-size bounds, key/backfill validation and locking costs, destructive
downgrades, retained-history scans and restrictive evidence retention. The reader
uses page-bound UNION ALL/window ranking and explicit UUID text/C-collation
ordering; actual ordering parity, top-five results, plans, cancellation and
performance are unverified. No EXPLAIN or application SQL was executed.
Transaction atomicity, concurrent fencing, invalidation-only visibility and
uncertain-commit recovery also remain unverified.

## Exact next step and separate approvals

The next step is to obtain approval for **offline generation of one additive
canonical migration and snapshot update only**, preserving the existing chain.
No generation follows automatically from this report.

Subsequent decisions remain separate:

1. Authorize generation of that migration and the forward SQL artifact.
2. Review the complete PostgreSQL 17 SQL, model/snapshot agreement, dependency
   order, null semantics, transaction/timeout boundaries and exact artifact hash.
   Review the PG17 catalog verifier/test harness separately; no guard bypass.
3. Explicitly approve application of the exact reviewed range/hash to this named
   disposable container/database, with baseline revalidation and execution window.
4. Later, separately authorize synthetic writes, constraints/transaction/race/fault
   tests, actual reader execution/plans and disposable cleanup. Revisit
   least-privilege role setup only under its own authorization.

Live provider capture, operational ingestion/persistence and public Recent Form
activation remain outside these approvals. Existing public gates stay closed.

## Review and execution record

Database, Backend, Security, Performance and QA completed source assessments.
Security and QA also approved this report without blocking findings. Only this
report was added; earlier uncommitted work was preserved. No full test suite was
rerun for this documentation/catalog audit.

Sandbox Docker access initially required an approved tool execution outside the
sandbox; no OS permission was changed. A port-template attempt and a SELECT
command-quoting attempt failed and were corrected against the same target. The
latter reached PostgreSQL as invalid SELECT syntax. Successful catalog/capability
calls completed in roughly 0.12-0.13 seconds each; no server timeout policy was
changed or certified. Only SELECT statements were submitted to PostgreSQL, with
no DDL/DML or read-only transaction enforcement claim for this superuser session.

No migration generation/application, database writes, role/configuration changes,
provider requests, activation, frontend changes, deployment, commits or pushes
occurred. No other PostgreSQL target was discovered or contacted.
