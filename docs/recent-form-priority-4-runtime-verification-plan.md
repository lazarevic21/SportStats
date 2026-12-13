# Recent Form Priority 4: runtime verification plan

Date: 2026-12-11. Worktree `.local/complete-standings`, branch `phase/complete-standings`.
Status: **approved 2026-12-11 with all recommended options; P4-1 scripts reviewed offline; P4-2 grants applied 2026-12-13 and contract PASS (14/14); P4-3 harness written 2026-12-13, offline green; P4-4 live run PASS 102/102 on 2026-12-13; P4-5 not needed; P4-6 recorded. Priority 4 is complete within D-P4-1 (a) (never commit).** The only database change so far is the P4-2 grants. No production code has changed, and no further change is
authorized by this document.

Inputs:
- `docs/recent-form-delivery-plan.md` (Priority 4 row)
- `docs/recent-form-priority-4a-runtime-readiness.md` ("Disposable verification
  route", orders 1-9, and "Exact approval gates")
- `docs/recent-form-priority-2-writer.md`, `docs/recent-form-priority-3-reader.md`
- `docs/postgres-test-app-role-plan.md` (R1-R6, decision D2(a))

## 1. Goal

Show on real PostgreSQL what offline tests cannot show for the Recent Form canonical
model, the disabled combined writer and the disabled reader:
- the constraints are enforced
- rollback, locking and fencing work
- invalidation is visible
- the reader SQL gives the same answers as the calculator

Everything runs on the existing disposable target, with synthetic data only, in
transactions that never commit.

**Not in scope:**
- enabling the writer or reader, and public Recent Form
- live provider capture (Priority 5)
- production roles and grants
- caching
- any migration

## 2. What is already settled

| 4A order | Status | Evidence |
| --- | --- | --- |
| 1. Identity/access audit | Done for the test target | 4B audit, R1 audit; fixture server-identity checks run on every live test |
| 2. Schema application | Done; head `20261210212551_IndexedTextByteBounds` certified | 4D record §9-§10; F3 contract, 75 checks PASS |
| Test access route | Done: `sportstats_app`, non-pooled, never commits; 84/84 live tests | R3-R6 |

Priority 4 therefore starts at 4A order 3. The target is the disposable container
`sportstats-pg-test`, `sportstats_test` database. Decision D1 of the role plan still
applies; no new target is proposed.

## 3. Facts from the code that shape the design

1. **Entry points.**
   - The writer and reader public methods throw by design:
     `EfCombinedIngestionWriter.ApplyAsync` and `EfRecentFormReader.ReadAsync`
     (`ReadSafetyVerified => false`).
   - 4A names the only allowed test route:
     - writer: `CombinedIngestionOperation.ExecuteAsync` with
       `EfCombinedIngestionSession`
     - reader: `EfRecentFormReader.ReadCoreAsync`
   - These are `internal`, and `SportStats.IntegrationTests` already has
     `InternalsVisibleTo`. No production code needs to change.
2. **Commit clash.**
   - `EfCombinedIngestionSession` begins its own ReadCommitted transaction and calls
     `CommitAsync` at the end.
   - The fixture's `NeverCommitInterceptor` refuses every commit before `COMMIT` is
     sent. `CombinedIngestionOperation` (lines 90-125) treats any failure after a
     commit attempt as `CommitUnknown`.
   - So with the plain fixture, every successful run would end as `CommitUnknown`
     followed by a rollback. Nothing could be checked at the moment just before
     publication.
3. **Session interface.** `ICombinedIngestionSession` is an internal interface. A
   test-only decorator can wrap the real `EfCombinedIngestionSession`, pass every
   call through, and replace only the commit step (see D-P4-1).
4. **SQL the writer issues**, all needing privileges `sportstats_app` lacks under
   D2(a):
   - `SELECT ... FOR UPDATE` on `football.season_ingestion_state`
     (`EfCombinedIngestionSession.cs:47`)
   - inserts into `ingestion_batches`, `match_versions`, `coverage_checkpoints`,
     `checkpoint_matches`; plus `standing_snapshots` and `standing_rows`, which are
     already granted
   - set-based `UPDATE` of `coverage_checkpoints` (`InvalidatedAtUtc`,
     `InvalidationReason`, `SuccessorId`; line 193)
   - `UPDATE` of the generation and pointer columns of `season_ingestion_state`
     (`state.Advance`)
   - the existing advisory lock (allowed for every role)
5. **The reader** is one parameterised statement that reads platform and football
   tables. It needs `SELECT` only.
6. **A second session** is already a pattern: `InitialImportPostgreSqlScenarios.cs:94`
   opens a second fixture to test blocking. `sportstats_app` has CONNECTION LIMIT 4.

## 4. Decisions for the user

**D-P4-1. Never-commit versus publication. Recommended: (a).**
- **(a) Keep never-commit.** A test-only session decorator runs the
  "before publication" checks in its `CommitAsync`:
  - The same transaction sees the complete new state (checkpoint, generation and
    pointer together).
  - A second session sees none of it.

  The decorator then returns without committing, so the operation reports
  `Published`, and the fixture rolls everything back. The fixture guard and the
  `NeverCommitInterceptor` stay as they are. The decorator never commits; the
  interceptor would refuse if it tried.
  - **Cost:** three things cannot be tested: visibility after a real commit,
    stale-baseline rejection after another session's committed publish, and a lost
    response after a real `COMMIT`. They are recorded as **unverified** (4A
    order 6 already allows that).
- **(b) A separate commit-allowed harness** as well: a new fixture and a dedicated
  database or schema, with operator cleanup. It covers everything, but it adds a
  new database or role setup (a DB configuration change) and a weaker guard. Under
  CLAUDE.md that needs its own review. I suggest deciding it later, after (a)'s
  results, as a possible P4-B.

**D-P4-2. Privileges on the 5 canonical tables. Recommended: (a).**
- **(a) Extend `sportstats_app` narrowly** (reverses D2(a) for this purpose only):
  - `SELECT` and `INSERT` on the 5 tables. `INSERT` on `season_ingestion_state` is
    needed so the fixture can seed the generation-zero scope state.
  - Column-level `UPDATE` only on the columns listed in fact 4. The real column
    list is pinned in the grant script from the EF model.
  - No `DELETE`, `TRUNCATE`, DDL, or `UPDATE` of immutable evidence (`match_versions`,
    `ingestion_batches`, `checkpoint_matches`).
  - This is delivered as reviewed provision, contract and rollback scripts, as in
    R2/R3.
- **(b) Separate writer and reader roles**, as 4A recommends for production. The
  fixture accepts only `sportstats_app`, so this needs a fixture-guard change and
  more roles. That belongs to production role design, not to this test target.

Either way, a P4 test checks the absence of privileges: an `UPDATE` of an immutable
evidence column or a `DELETE` must fail with `42501`.

**D-P4-3. Authorize the internal test route.** The 4A route is
`CombinedIngestionOperation.ExecuteAsync` + `EfCombinedIngestionSession` and
`EfRecentFormReader.ReadCoreAsync`.
- Test-only and synthetic data only.
- The public `ApplyAsync`/`ReadAsync` gates and the DI registrations are not touched.
  A test asserts that both public methods still throw.
- No production code changes. If a test needs one, work stops and a new plan is
  made.

**D-P4-4. Scope of performance work. Recommended: defer.** 4A order 8 requires
budgets agreed *before* measurement, and 3,800-38,000 version datasets. With
`MaxBatchSize(1)` and rollback-only transactions this is a separate, slower job. I
propose P4 checks ordering parity and the plan shape (one statement, index use) on
the 380-fixture dataset. The measured matrix becomes P4-C, with budgets you
approve first.

## 5. Phases

Each phase stops for your approval. One writer, the Tech Lead; no subagents
unless you ask.

| Phase | What | Who runs it | Writes to DB |
| --- | --- | --- | --- |
| P4-0 | Approve this plan and D-P4-1..4 | You | No |
| P4-1 | Grant scripts for D-P4-2: provision, contract, rollback; offline review recorded | Tech Lead | No |
| P4-2 | Apply the provision after a hash check, then run the contract read-only | Tech Lead, after your approval | Grants only |
| P4-3 | Write the test harness and scenarios; offline build and tests | Tech Lead | No |
| P4-4 | Live run (`Category=PostgreSQLLive`), operator terminal | You | Rolled back |
| P4-5 | Fix test-side defects; a production defect gets its own plan | Tech Lead | No |
| P4-6 | Record results and the unverified list; update delivery-plan status | Tech Lead | No |

## 6. Test harness (P4-3)

All of this lives in `tests/SportStats.IntegrationTests`:
- **`RecentFormPostgreSqlScenarios.cs`** (fixture partial).
  - It seeds one synthetic scope: sport `football` (already present), a
    competition, a season, 20 teams with memberships and mappings, 380 directed
    fixtures with mappings, and a generation-zero `season_ingestion_state`.
  - Seeding uses the fixture-owned ReadCommitted transaction. The scenario
    interceptor's approved-insert list is extended for the canonical tables, and
    nothing else about it changes.
- **`CommitProbeSession`**: the D-P4-1 decorator. It passes every call to the real
  session. Its `CommitAsync` runs the injected pre-publication checks and returns
  without committing.
- **Fault points** for 4A order 4. The decorator pauses, fails or cancels after the
  staging, the first save, the invalidation update and the pointer save.
- **Second session**: a second fixture, as in the InitialImport pattern. It is used
  for invisibility checks and lock-blocking checks through `pg_blocking_pids`.
- **Reader calls**: `ReadCoreAsync` on a context bound to the same transaction, as
  the metadata-evaluation scenario does.
- **`RecentFormPostgreSqlTests.cs`**: `[GuardedPostgreSqlFact]` tests in the
  existing "Rollback-only PostgreSQL" collection, category `PostgreSQLLive`.

## 7. Scenarios and acceptance (P4-3/P4-4)

Mapped to the 4A orders. Every test also asserts:
- the fixture-owned transaction is unchanged
- no tracked entities are left
- after rollback, a fresh read finds none of its rows

**Order 3, constraints** (savepoint probes, as in the existing `Constraints`
scenarios):
- valid rows succeed
- these must fail:
  - a duplicate batch idempotency key
  - mismatched state, season, provider or scope across batch, version, checkpoint and
    membership
  - wrong-generation membership
  - an orphan reference
  - malformed FINISHED or presence fields
  - deleting a referenced version or checkpoint
- the D-P4-2 absence checks fail with `42501`

**Order 4, atomicity and rollback:**
- A full 380-fixture publication through `ExecuteAsync`. At the commit point, the
  same transaction sees the checkpoint with 380 members, generation +1 and the
  pointer set. The second session sees the generation-zero state only.
- After a fault at each of the four fault points: nothing partial is visible to
  the second session, and after rollback the prior state is intact.

**Order 5, fencing (partial under D-P4-1 (a)):**
- Session A holds the advisory and state locks. Session B blocks in
  `LockStateAsync` (observed through `pg_blocking_pids`) and times out within its
  bounded wait.
- After A rolls back, B continues against the unchanged baseline.
- Two runs in one transaction with the same captured baseline: the second is
  rejected as stale, matching the existing offline test, now with real SQL.
- **Unverified under (a):** stale rejection after A's *committed* publish.

**Order 6, adverse evidence:**
- An invalidation-only run keeps the evidence and the baseline, increments the
  generation, invalidates coverage and clears the pointer, including when
  reconciliation fails.
- **Unverified:** a lost response after a real COMMIT, and `CommitUnknown` recovery.

**Order 7, reader:**
- After a probe publication, `ReadCoreAsync` (inside the commit probe or the same
  transaction) matches the offline calculator for:
  - zero to four, exactly five and more than five eligible matches
  - W/D/L
  - unfinished matches excluded
  - cutoff and expiry boundaries
- These states must be rejected:
  - Complete=true with 379 members (whole checkpoint refused)
  - newest standings without coverage (unavailable, no fallback)
  - retained invalidation-only evidence (blocks reading)
- The reader's statement count is exactly 1.

**Order 8, ordering and plan shape:**
- Adversarial UUIDs and tied kickoffs: PostgreSQL `uuid::text COLLATE "C"` order
  equals the .NET order, and the top-five selection is identical.
- `EXPLAIN` (without ANALYZE) of the reader statement on the 380-fixture dataset
  is recorded as evidence. It is not compared against budgets (D-P4-4).

**Order 9, completion:**
- Fresh sessions see no residue.
- The public `ApplyAsync` and `ReadAsync` still throw.
- The DI registrations are unchanged; an existing offline test covers this, and it
  is rerun.

**Expected outcome:** all new live tests pass, the existing 84 still pass, and the
offline suite stays green with 0 warnings. A failure that points to production code
is recorded and stops progress. Tests are never relaxed to pass.

## 8. Risks

- **The decorator must not hide real behaviour.** It changes only the commit step.
  A review check in P4-3: the diff adds no production-code change, and the decorator
  forwards every other member unchanged.
- **Run time.** 380 fixtures at `MaxBatchSize(1)`, rolled back per test. The
  seeding is shared within one transaction per scenario. Expect seconds per test;
  if the suite exceeds about 2 minutes, report it rather than batch-tune.
- **Connection limit 4.** At most 2 sessions per scenario. The collection already
  runs serially.
- **Synthetic evidence assertions are not authority** (Priority 2 doc). The tests
  prove mechanics, not that any source is trustworthy.
- **A production defect found here** is reported with evidence. It is fixed only
  through a separate plan, because it touches gated code.

## 9. Changes this plan would make (after approvals)

- `docs/sql/postgres-test-app-canonical-grants-{provision,contract,rollback}.sql`
  (P4-1), if D-P4-2 (a)
- New test files in `tests/SportStats.IntegrationTests` (P4-3), plus a small
  extension of the scenario interceptor's approved-insert list
- Records in this document (P4-1, P4-2, P4-4, P4-6)

**Not changed:**
- production code and DI
- the migrations and the schema
- the fixture guards
- the `NeverCommitInterceptor`
- the public gates
- other roles

## 10. Approvals needed now

1. Approve this plan and the four decisions:
   - D-P4-1: (a) never-commit with a commit probe (recommended), or (b) a commit
     harness as well
   - D-P4-2: (a) narrow `sportstats_app` extension (recommended), or (b) separate
     roles
   - D-P4-3: authorize the internal test route
   - D-P4-4: defer the measured performance matrix (recommended), or include it now
2. P4-1, writing the grant scripts, follows. Applying them (P4-2) is a separate
   approval.

## P4-0 record, 2026-12-11: decisions

The user approved this plan with all recommended options:
- D-P4-1 (a): never commit; a commit-probe session decorator; three cases recorded
  as unverified
- D-P4-2 (a): narrow `sportstats_app` extension
- D-P4-3: the internal test route is authorized for test-only synthetic scenarios
- D-P4-4: the measured performance matrix is deferred to P4-C, with budgets approved
  first

## P4-1 record, 2026-12-11: grant scripts and offline review

| Script | SHA-256 | Commits |
| --- | --- | --- |
| `docs/sql/postgres-test-app-canonical-grants-provision.sql` | `70f2bb521148f624076badeb4f6282d2c54f514ddfb070e6cc52b65d1018ae23` | yes |
| `docs/sql/postgres-test-app-canonical-grants-contract.sql` | `293a9363ad1f220ee53159afb98464e7cebf25e4eecfed3a0c7a03ac1e81056b` | no (read-only, `BEGIN READ ONLY ... ROLLBACK`) |
| `docs/sql/postgres-test-app-canonical-grants-rollback.sql` | `7e09691d6852e86d3a4dd8c31ca4a1dfd99f5c975fc5aa4f500a781a4a0c27fa` | yes (separate approval; not part of the normal sequence) |

All three files are ASCII with LF line endings. Recompute the hashes before running,
because `core.autocrlf=true` may rewrite the line endings on checkout.

**Grants (provision):**
- `SELECT, INSERT` on `football.season_ingestion_state`, `ingestion_batches`,
  `match_versions`, `coverage_checkpoints`, `checkpoint_matches`
- column `UPDATE` on `season_ingestion_state("Generation", "CurrentCheckpointId",
  "ManifestBaselineId")`
- column `UPDATE` on `coverage_checkpoints("InvalidatedAtUtc", "InvalidationReason",
  "SuccessorId")`

There are 16 new explicit ACL entries, 56 in total.

**Derivation, checked against the code:**
- The update and lock statements in `src` (`grep ExecuteUpdate|ExecuteDelete|
  EntityState.Modified|Remove|FOR UPDATE|FOR SHARE|LOCK TABLE`, migrations
  excluded) are exactly `EfCombinedIngestionSession.cs:47` (the `FOR UPDATE` row
  lock) and `:193` (`ExecuteUpdate` of the 3 checkpoint columns).
- `FootballSeasonIngestionState.Advance` (`CanonicalPersistence.cs:69-71`) sets
  exactly the 3 state columns.
- PostgreSQL's `FOR UPDATE` needs `UPDATE` on at least one column, which the
  column grant satisfies.
- `Generation` is the state's concurrency token (`CanonicalPersistenceConfiguration.cs:36`).
  EF's `WHERE` on it needs `SELECT`, which the table-level `SELECT` gives.
- No `HasColumnName` remapping exists, so the column names equal the property
  names. The precondition still checks that all 6 columns exist on the named tables.
- FK checks run with the owner's rights, so no `REFERENCES` is needed. No sequences
  exist (all keys are UUIDs).

**Review findings:**
- **G1 (accepted).** A writer path that changes a tracked canonical entity through
  another domain method would need an `UPDATE` not covered here. The grep found
  none. If P4-4 shows a `42501`, it is evidence for review; grants are not widened.
- **G2 (by design).** The R3 contract (`postgres-test-app-role-contract.sql`) fails
  checks 8 and 9 once these grants exist. The new contract supersedes it: R3 checks
  1-12 with check 8 narrowed to the history table, check 9 at 56 entries, and new
  checks 13 (canonical table privileges) and 14 (exact column `UPDATE`). After the
  rollback script, the R3 contract applies again.
- **G3 (accepted).** `has_table_privilege(..., 'UPDATE')` counts only table-level
  grants, so the postcondition and check 13 can require "no table-level `UPDATE`"
  while check 14 requires the exact 6 column grants.
- **G4 (verified statically).** In every DO body, each line has an even number of
  single quotes. Casts to `regclass` run only after the table-existence check,
  because PL/pgSQL evaluates statements in order.
- **G5 (limit).** No SQL was parsed or executed against a server. P4-2 is the first
  execution, and its precondition fails closed before any change.

**Verdict:** ready for P4-2. Applying the provision and running the contract need
your separate approval.

## P4-2 record, 2026-12-13: provision applied, contract PASS

Approved by the user on 2026-12-13 ("go ahead with P4-2").

- **Hash check:** re-computed right before execution, equal to the P4-1 pins:
  provision `70f2bb52…ae23`, contract `293a9363…056b`. Target: container
  `sportstats-pg-test`, image `postgres:17`, running.
- **Provision:** `docker exec -i sportstats-pg-test psql -X -v ON_ERROR_STOP=1 -U
  sportstats_test -d sportstats_test < docs/sql/postgres-test-app-canonical-grants-provision.sql`.
  Output `BEGIN, SET×3, DO, GRANT×3, DO, COMMIT`, exit 0. Both the precondition and the postcondition
  DO blocks passed, so the database was in the expected R3 state before the change.
- **Contract, run 1 (not valid evidence):** run without the documented wrapper.
  Checks 1 and 3-14 were true. Check 2 `read_only_transaction` was false and OVERALL was false, as
  designed. The body is one `SELECT`, so the run changed nothing.
- **Contract, run 2 (the evidence):** run inside the documented wrapper (`psql -X -q -t -A
  -F '|' -v ON_ERROR_STOP=1`; `BEGIN TRANSACTION READ ONLY`; `SET LOCAL search_path,
  standard_conforming_strings, lock_timeout 5s, statement_timeout 60s`; contract;
  `ROLLBACK`). **Checks 1-14 all true; OVERALL (99) true**, exit 0. Observed: server
  170011; 56 explicit ACL entries, none missing or extra; 18 tables owned by `sportstats_test`; history 5
  rows, head `20261210212551_IndexedTextByteBounds`; exact 6 column `UPDATE` grants;
  `match_versions`, `ingestion_batches`, `checkpoint_matches` have no `UPDATE`.
- **Consequence:** the R3 contract (`postgres-test-app-role-contract.sql`) now fails
  checks 8 and 9 by design (G2). Use this contract from now on until the rollback script
  runs.

**Next:** P4-3, the test harness and scenarios, built and tested offline. No database
access is needed for that phase.

## P4-3 record, 2026-12-13: harness and scenarios (offline)

**Files (tests only; `git diff -- src` is empty):**
- `tests/SportStats.IntegrationTests/RecentFormSyntheticScope.cs`: the synthetic PL 2026 scope (20 teams, 380
  fixtures, mappings), built around the existing football Sport row. Identifiers carry a per-run random tag.
  Finished fixtures are chosen so teams have 0, 1, 2, exactly 5 and more than 5 eligible results, with all three
  outcomes. Eight results share one kickoff and have adversarial UUIDs; one result kicks off exactly at the cutoff.
- `tests/SportStats.IntegrationTests/RecentFormPostgreSqlScenarios.cs`: the fixture partial with
  `CommitProbeSession`, the fault points, the second-session checks, the constraint/privilege probes and the
  reader checks.
- `tests/SportStats.IntegrationTests/RecentFormPostgreSqlTests.cs`: 10 live facts plus one live theory with 8 rows,
  so 18 live cases in the "Rollback-only PostgreSQL" collection, `Category=PostgreSQLLive`. Also 19 offline guard
  cases for the new write allow-list.
- `tests/SportStats.IntegrationTests/RecentFormSyntheticScopeTests.cs`: 5 offline tests. They prove the test data,
  without a database: the real `CombinedIngestionOperation` publishes it, the adverse replacement gives
  InvalidationOnly, stale input gives StaleGeneration, and the calculator sees the intended shapes.
- `tests/SportStats.IntegrationTests/CompetitionPostgreSqlScenarios.cs`: the scenario interceptor gains a
  recent-form mode and `IsApprovedRecentFormWrite`. It allows inserts into the 5 canonical tables and the 2 standings
  tables, plus `UPDATE` of `season_ingestion_state` and `coverage_checkpoints` only, on the verified owned
  transaction. The existing modes are unchanged.

**Deviations from sections 6-7, forced by the code (no production change was allowed):**
1. **Seeding runs inside the session's transaction.** `EfCombinedIngestionSession.BeginAsync` refuses a context
   with a current transaction, and a connection holds one transaction. So the fixture cannot own the transaction.
   The decorator calls the real `BeginAsync`, then seeds in that same transaction. The guard, the identity
   re-verification on every write, and `NeverCommitInterceptor` all stay in force.
2. **The decorator changes three things, not only the commit step:** the seed after BEGIN, the fault hooks after
   the named steps (already planned), and the commit step. Every other member forwards unchanged. After a probed
   "commit" the operation skips rollback, so the decorator's disposal rolls back. It never calls the real commit.
3. **The second session cannot see the generation-zero state,** because the seed itself is never committed. It
   therefore checks that it sees *nothing* of the scope, at the commit point, at each fault point, and after
   rollback.
4. **Fencing:** session B blocks on the advisory coordination lock that A holds, which is the first lock
   `LockStateAsync` takes. Blocking is observed through `pg_blocking_pids`. After A rolls back, B continues and
   finds no scope (`ingestion_state_missing`), not "the unchanged baseline", for the reason in item 3.
5. **"Two runs in one transaction" is impossible with the real session:** each `ExecuteAsync` begins its own
   transaction, and a session locks one scope per transaction. Instead, a prior generation-1 publication is built
   by the real operation against an in-memory read set (`StageCaptureSession`). It is persisted in the test
   transaction with the real `StageRows` seam and `state.Advance`. On top of that, real SQL is checked for:
   StaleGeneration (baseline 0 against stored generation 1), AlreadyApplied (same key and fingerprint),
   idempotency_conflict, and invalidation-only (order 6).
6. **Constraint probes** copy a valid row through `jsonb_populate_record` with the named fields changed. Each probe
   runs in its own savepoint and asserts a SQLSTATE. Because PostgreSQL checks CHECK constraints before unique
   indexes, and unique indexes before FKs, each probe changes enough to reach the intended constraint. Deleting a
   referenced row fails with `42501` (no DELETE grant) before any FK check, so it is listed with the absence checks.
7. **Order 7, 379 members:** this state is built from a published checkpoint by copying a successor batch,
   checkpoint and 379 memberships, then moving the state pointer with the granted columns. The same copy with 380
   members is the control and must be accepted.

**Offline verification (Release, both DB variables unset):** build 0 warnings and 0 errors. Unit tests 1819 passed.
Integration tests 355 passed, 95 skipped (84 existing plus 11 new live entries; the theory skips as one entry). The
24 new offline tests pass.

**Not verified until P4-4:** all live behaviour. In particular:
- the SQLSTATE each probe actually reaches
- the exception type of the lock timeout
- the EXPLAIN capture
- run time

**Still unverified under D-P4-1 (a), unchanged:** visibility after a real COMMIT, stale rejection after another
session's committed publish, a lost response after a real COMMIT, and `CommitUnknown` recovery.

**P4-4 (operator):** in your own terminal, with the opt-in and the `sportstats_app` connection string set as for
R5/R6, run `dotnet test SportStats.slnx -c Release --filter "Category=PostgreSQLLive"`. Expected: **102 run**
(84 existing + 18 new), all passing. Share only the counts, the failing test names and their FailedChecks lines.
Those lines contain check names only, no data.

## P4-4 record, 2026-12-13: live run (operator)

The operator ran this in their own terminal, from `.local/complete-standings` at commit `3973584`, with the opt-in
and the `sportstats_app` connection string set:
`dotnet test SportStats.slnx -c Release --filter "Category=PostgreSQLLive"`. Target: `sportstats_test` on the local
container `sportstats-pg-test`, listening only on `127.0.0.1`.

**Result: total 102, failed 0, succeeded 102, skipped 0; integration run 62.0 s.** That is the 84 existing tests plus
the 18 new Priority 4 cases. The only warning was the expected "no test matches the filter" from
`SportStats.UnitTests`.

**Earlier attempts the same day, recorded for completeness:** none of them reached the database. In order:
1. Run from the repo root without the opt-in: 84 tests skipped, and the P4 tests weren't present.
2. Opt-in set but no valid connection string: 102 refused by `ValidateConfiguration`.
3. Wrong port: 102 refused while opening the connection, about 4 s each.
No privilege, guard or test was changed between attempts; only the operator's terminal configuration changed.

**What this run establishes** (rolled back, never committed, `sportstats_app` with the P4-2 grants), with the scenario
order in brackets:
- [2] Constraints and checks reject mismatched rows with the expected SQLSTATEs. Every privilege that wasn't granted
  is absent (`42501`), and the one granted column update works.
- [3] One publication is complete inside its own transaction: generation 1, pointer, a complete checkpoint, 380
  versions and memberships, 22 finished, 20 standing rows. A second session sees none of it.
- [4] A fault or cancellation after each of the four writer steps leaves nothing partial visible elsewhere, and
  everything rolls back. That's 8 cases.
- [5] A second writer blocks on the scope lock. It times out within its bounded wait, or continues after the holder
  rolls back.
- [6] Real SQL checks: StaleGeneration, AlreadyApplied, idempotency_conflict, and invalidation-only (generation 2,
  pointer cleared, evidence retained, reader unavailable).
- [7] The reader refuses a checkpoint with 379 members and newer standings without coverage, and accepts the
  380-member control.
- [8] The reader returns exactly what the offline calculator computes, in one statement: counts, W/D/L, the cutoff
  boundary, tie order with adversarial UUIDs, expiry and policy refusals. EXPLAIN was captured as evidence only
  (D-P4-4).

P4-5 was not needed: no test-side defect was found, and no production defect was found.

## P4-6 record, 2026-12-13: results and what remains unverified

Priority 4 ("verify the reviewed schema on the authorized disposable target; real races, rollback visibility,
retries, invalidation-only; bounded query execution/order/plans") is **verified within D-P4-1 (a)**. That means
inside transactions that are never committed.

**Still unverified, by design of D-P4-1 (a):**
- visibility to other sessions after a real COMMIT;
- stale rejection after another session's committed publication;
- a response lost after a real COMMIT, and recovery from `CommitUnknown`;
- durable checkpoint state across connections or restarts.

**Also not covered:**
- the measured performance matrix and its budgets (deferred to P4-C under D-P4-4);
- cache coherence;
- live provider capture and real data volumes (Priority 5).

**Gates are unchanged:** `ApplyAsync` and the public `ReadAsync` still throw. Ingestion, public Recent Form and live
capture remain closed. Nothing in this record authorizes opening them.

**Next (needs separate approval):** Priority 5, meaning one controlled live capture and manual ingestion. It needs
its own plan, covering a committing route and its target, the provider request, and the access role. The deferred
P4-C performance matrix, and a committed-visibility check on a disposable database, are optional follow-ups that
would close the D-P4-1 (a) gaps.
