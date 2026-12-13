# Priority 4A — PostgreSQL runtime readiness

Assessment: 2026-10-28, `phase/complete-standings`, `.local/complete-standings`.
**PostgreSQL remains NO-GO.** This report authorizes no execution. Priority 4B
has not started; the writer, reader and public Recent Form gates remain closed.

## Model and migration compatibility

Source review covers the delivery plan, Priority 1–3 reports, the current-status
boundary in `phase-02-9i-controlled-migration-deployment.md`, EF mappings,
migration sources and snapshot. There are three migration classes:

1. `20261012165516_InitialCreate` — baseline tables and relationships.
2. `20261019102703_ExternalIdentityUniqueness` — four provider/scope/external-ID
   unique indexes, with duplicate audit and table locking.
3. `20261025172836_CompleteStandingsStatistics` — five nullable snapshot metadata
   columns, eight nullable row statistics and the standings pagination index.

The third migration and current snapshot omit all five canonical persistence
tables and snapshot `StageKey`/`GroupKey`. Applying the existing chain alone cannot
support the writer or reader. Actual target history, schema and privileges remain
unknown; historical reports of application do not establish this target's state.
The old runbook's two-migration description is historical.

The existing snapshot `(Id, SeasonId)` alternate key is represented implicitly by
`HasPrincipalKey` in the snapshot relationship. Preserve it and the composite
standings-row FK/cascade; do not add a duplicate key based on text searches alone.

## Missing schema operations and migration checklist

Authoritative specification: [CanonicalPersistenceConfiguration.cs](../src/SportStats.Infrastructure/Persistence/CanonicalPersistenceConfiguration.cs).
All new relationships use restrictive deletion. Include convention-generated FK
indexes as well as explicitly configured indexes when reviewing a future diff.

| Component | Missing operations |
| --- | --- |
| `season_ingestion_state` | PK; scoped alternate key; unique season/provider/table/scope/stage/group index; generation/scope checks; season/competition FK; exact current-checkpoint generation and retained-baseline FKs |
| `ingestion_batches` | PK; generation and scope alternate keys; unique `(StateId, IdempotencyKey)`; state/scope FK; capture interval and UTF-8 size, generation, outcome and optional SHA-256 fingerprint checks |
| `match_versions` | PK; composite version-identity/generation and predecessor principal keys; unique batch/fixture, batch/match and batch/observation indexes; `(StateId, MatchId, Generation)` lookup; exact batch-generation, canonical match/participants, season-participant and predecessor FKs; distinct teams, disposition, status, goals, duration, stage, FINISHED completeness and seven source-presence checks |
| `coverage_checkpoints` | PK; scope/generation principal keys; unique `(StateId, Generation)`; exact batch/scope/generation and snapshot/scope FKs; retained baseline and successor FKs; generation, lifecycle and scope-key checks |
| `checkpoint_matches` | `(CheckpointId, MatchId)` PK; unique checkpoint/provider/scope/fixture index; exact checkpoint-generation and complete version-identity/generation FKs; distinct teams and `0 <= VersionGeneration <= CheckpointGeneration` checks |
| Existing tables | `seasons(Id, CompetitionId)` and `matches(Id, SeasonId, HomeTeamId, AwayTeamId)` alternate keys; populated required snapshot scope-key columns, encoding check and wide snapshot/scope alternate key |

Future migration review must check these items in order:

- [ ] Establish actual history/catalog before selecting the exact migration range.
      Keep existing history intact; never mark unapplied operations as applied.
- [ ] Separately authorize generation of an additive canonical migration and its
      snapshot update. Compare operations with mappings and historical sources;
      generation alone is not SQL review or application approval.
- [ ] Add snapshot keys with a safe backfill:
      `CASE WHEN Stage IS NULL THEN 'N' ELSE 'V' || Stage END`, and likewise for
      Group. Preserve null versus empty string; validate before enforcing NOT NULL,
      encoding checks and the wide key. Do not rewrite original Stage/Group.
- [ ] Ensure existing principal keys precede dependent FKs. Create state without
      checkpoint-pointer FKs, then batches, versions, checkpoints and membership;
      add state-to-checkpoint current/baseline FKs last. This resolves the
      state → checkpoint → batch → state DDL dependency cycle.
- [ ] Review exact column order/types/nullability in composite keys/FKs, all
      restrictive delete actions, self-reference dependencies, identifier names,
      SQL NULL behavior and index validity. Preserve existing standings behavior.
- [ ] Review the whole forward SQL, transaction boundaries, lock/time limits,
      exact history changes and final hash. Verify model/snapshot agreement after
      the future migration; no unexplained operations may remain.

Risks: blanket empty-string defaults for scope keys are incorrect. Key/index/check
creation and backfill can lock or scan populated tables. Wide composite text
indexes require accepted string-size bounds and worst-case tuple-size testing;
those bounds are not yet complete for authority assertions. `Down` for standings
statistics deletes columns; a canonical downgrade would delete retained evidence.
No downgrade, automatic repair/deduplication, cascade expansion or broad speculative
team/kickoff index is recommended. EF immutability guards are not database
permissions, triggers, aggregate completeness or reconciliation guarantees.

## Disposable verification route — future authorization required

Use a newly operator-provisioned disposable nonproduction instance/database with
synthetic data and a documented lifetime and cleanup boundary. Operator inventory
must independently attest endpoint/cluster identity and nonproduction ownership;
loopback or a cluster identifier alone is insufficient. A new target does not
change the old target's NO-GO status.

> **Note 2026-12-13 (superseded for Priority 4):** this recommendation was not
> followed for Priority 4. The user chose the existing `sportstats-pg-test`
> container and its `sportstats_test` database (decision D1,
> `postgres-test-app-role-plan.md:99-100,123`). Priority 4 ran there with synthetic
> data that was never committed (`recent-form-priority-4-runtime-verification-plan.md`
> §2 and the P4-6 record). For committed data, Priority 5 provisions new databases in
> that container (`recent-form-priority-5-controlled-capture-plan.md`, D-P5-1 and
> D-P5-5). The text above is kept as written.

No current harness certifies this schema. The old diagnostic wrapper is
intentionally disabled. The historical disposable verifier is pinned to the older
two-migration range and includes down/up execution; neither should be invoked,
silently retargeted or bypassed. Prepare only narrowly scoped, separately reviewed
opt-in integration scenarios using existing internal visibility:
`CombinedIngestionOperation.ExecuteAsync` with `EfCombinedIngestionSession`, and
`EfRecentFormReader.ReadCoreAsync`. This is future test-only work, not a production
entry point or permission to remove gates. Never substitute `EnsureCreated` for
testing the reviewed migration chain.

| Order | Future procedure and acceptance evidence |
| --- | --- |
| 1. Identity/access audit | First connection only after explicit approval. Use fresh explicit target binding, private credential injection, sanitized fixed outcomes, client/server deadlines and a bounded read-only transaction ending in rollback. Verify identity, server/provider versions, history-table presence/content, catalog and effective privileges. An empty database can be a valid declared baseline. Missing permissions, drift or uncertainty means stop, with no grants, retries or fallback target. |
| 2. Schema application | After separate generation/review/application approvals, apply only the exact reviewed range/hash on that target. Require declared baseline (empty or exact known prefix), then fresh-session history/catalog agreement with the reviewed head. Verify real PK/AK/FK/check/index definitions and validated/ready states, including version-specific NOT NULL catalog representation. No history edits or collision-hiding SQL. |
| 3. Constraint probes | Under a separate synthetic-write approval, use isolated transactions/savepoints: valid rows succeed; duplicate identities/idempotency keys, mismatched season/provider/scope/participants/generations, orphan references, malformed FINISHED/presence/lifecycle fields fail. Retained referenced versions/checkpoints cannot be deleted. Never disable constraints to create invalid cases. Test SQL immutability/role restrictions separately from EF update guards. |
| 4. Atomicity/rollback | Seed synthetic canonical identities/mappings, 20 participants, 380 directed fixtures and a generation-zero scope state. Run the real session; pause/fail/cancel after staging, first save, invalidation update and pointer save. Independent sessions must see no partial publication; rollback preserves the prior usable state. Successful commit publishes the complete checkpoint and generation/pointer together. |
| 5. Fencing/concurrency | Two actual sessions use the same captured baseline; coordinate real advisory/state locks with test barriers. One publishes; the other rejects the stale baseline. Verify lock order, bounded cancellation/deadlock behavior and cooperating identity/correction writers. Do not infer fencing from the existing sequential synthetic test. |
| 6. Adverse evidence/recovery | Invalidation-only commit retains evidence/baseline, advances generation, invalidates coverage and clears the pointer even when replacement reconciliation fails. In a separate scenario, inject a lost response after real COMMIT without stopping the server: expect CommitUnknown, then fresh authoritative lookup by the same batch/key/fingerprint. Require exactly one outcome; never allocate replacement IDs or retry blindly. If a safe fault seam is unavailable, record this case unverified. |
| 7. Reader consistency/freshness | Execute the actual parameterized SQL and compare to the calculator. Cover exact snapshot/checkpoint/scope/policy/membership, retained pinned versions, invalidation, cutoff equality, expiry equality, zero through four and more than five eligible matches, W/D/L and unfinished exclusion. Test schema-legal inconsistent evidence, such as Complete=true with 379 members, through the real reader; require whole-checkpoint rejection. Newest uncovered standings must remain unavailable without fallback. Race reads with publication/invalidation; each statement must see a coherent committed state. No timestamp/generation implies correction closure: any retained invalidation-only evidence currently blocks reading. |
| 8. Ordering/performance | Compare PostgreSQL native UUID order and explicit `uuid::text COLLATE "C"` order with .NET Guid.CompareTo using adversarial component/sign-boundary values and tied kickoffs. Require exact top-five selection/order parity. Capture actual query count, output counts and EXPLAIN (ANALYZE, BUFFERS) for the actual reader statement on finite retained-history datasets; verify index use, loops, sorts/spills, memory and cancellation. Acceptance budgets must be agreed before measurement, not invented afterward. |
| 9. Completion | Verify rollback/cleanup from fresh sessions and session disposal after cancellation. Recheck public HTTP JSON remains unavailable and gates/DI unchanged. Record sanitized pass/fail evidence, reviewed artifact hashes and unresolved cases. Retain failure evidence for review; perform only separately approved disposable cleanup, after revalidating its identity/scope. A failed or ambiguous check stops progression. |

For a finite performance matrix, propose 1, 10 and 100 retained 380-fixture
publication batches (380, 3,800 and 38,000 versions/memberships). Measure page
sizes 1/5/20/100, later and empty pages, and same-kickoff ties crossing the fifth
result. Separate setup from measured reads and repeat warm workloads without
changing OS caches or server configuration. Require one reader SQL command,
at most `5 × visibleTeams` match results (100 for this 20-team profile) and at most
760 ranking perspectives; count nullable metadata placeholders separately.
Bounded output does not bound physical scans of retained history. Compare plans
and allocations on equivalent data before proposing any new index.

Keep migration ownership, fixture setup, synthetic ingestion writes and reader
SELECT privileges separate. The reader needs its referenced platform/football
relations; the ingestion role needs mapped reads, new evidence inserts and the
specific state/checkpoint lifecycle updates, without DDL or immutable-evidence
UPDATE/DELETE privileges. Verify effective CONNECT/schema/object/catalog
permissions and permitted lock operations under each intended role; no superuser
application path or privilege elevation to pass tests.
Credentials stay outside arguments, transcripts, repository files and reports.
No OS or database configuration changes are part of this route. If access requires
them, stop and request a separately reviewed operator plan.

## Exact approval gates and remaining blockers

Before any execution, obtain separate decisions for:

1. Disposable provisioning/identity attestation, ownership, permitted lifetime and
   cleanup scope; review of the target-bound harness/access route and approval of
   the bounded read-only audit. Do not ask for secrets in chat.
2. Offline canonical migration generation and snapshot update; subsequent exact
   SQL/bundle/hash review; then application to the identified disposable target
   during the approved execution window. Generation approval cannot authorize DDL.
3. The finite synthetic fixture writes, internal writer/reader scenarios,
   concurrent sessions, commit-response fault injection, plan execution and cleanup.
   A read-only audit approval cannot authorize these actions.

**Recommended first authorized runtime test:** order 1 only, a bounded read-only
identity/history/catalog/effective-permission audit of the independently attested
disposable target. It does not apply schema, seed rows or activate anything.

Even a passing disposable suite cannot enable ingestion or public form. Remaining
blockers include approved source authority and verified-negative/full-time
semantics; capture compatibility, cutoff/freshness/expiry and outage rules;
bootstrap/manifest approval and operational state/identity creation; correction
authority/closure; common generation fencing across all writers; bounded approval
assertions, authoritative uncertain-commit recovery; retention/cadence and future
cache invalidation. Live capture/manual ingestion and public activation each need
their later explicit approvals. No cache is introduced; its future coherence
cannot be certified by this uncached reader test.

## Evidence and review record

Performed now: repository source comparison and 21 focused offline unit tests
(`MigrationPreparationTests`, `CanonicalPersistenceModelTests`,
`ExternalIdentityUniquenessMigrationTests`), all passed. The intentional model
drift and no-connection design-time factory are covered. The previous 1,753 unit /
331 offline integration totals are Priority 3 evidence, not new full-suite runs.
No runtime enforcement, isolation, UUID parity or performance claim follows.

Database, Backend, Security, Performance and QA completed source assessments;
Database, Security and QA also reviewed this report. No blocking readiness-report
findings remain; runtime readiness itself remains unverified and NO-GO. Only this
report is changed by Priority 4A. Existing uncommitted work is preserved. No connectivity test, database
connection, migration generation/application, provider request, configuration or
permission change, production activation, commit or push was performed.
