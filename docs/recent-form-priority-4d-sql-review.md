# Priority 4D: offline SQL review of CanonicalRecentFormPersistence

Date: 2026-12-10. Worktree: `.local/complete-standings`, branch
`phase/complete-standings`, base HEAD `1af69be`, which was clean before the review
apart from the ignored `.local/` folder.

**Decision: GO to *request* application approval.** The first review returned
NO-GO because the migration's DDL order did not follow 4A/4B (F1). The user chose
option (b): reorder the unapplied migration's `Up()`. That was done, independently
verified, and pinned by a test. The PG17 catalog contract was reviewed independently
and corrected. Application itself is **not** approved by this document. The exact
approval question is in §8.

Not done in this review: no database was contacted, no migration was applied,
nothing was committed or pushed, and no provider request was made. No new
migration was created. The snapshot, Designer, roles, grants, configuration and
gates are unchanged.

## 1. Artifacts and integrity

| Item | Value |
| --- | --- |
| **Reviewed forward script (r2)** | `.local/sql-review/priority-4d/baseline-to-20261028125731-r2.sql`, 31,656 bytes, ignored folder |
| r2 SHA-256, as generated with UTF-8 BOM | `0dd97a0b5688b79e2487c7ca3fdce5cf550559042df74e551eab9ddfe423f064` |
| r2 SHA-256 with only the BOM bytes `EF BB BF` removed (the executable form) | `ad92ab40cb7041287475c2827ff0618e1dbb11a2bb56992e3a37899f920f2051` |
| Range | `0` → `20261028125731_CanonicalRecentFormPersistence`. Non-idempotent. EF's default per-migration transactions. ASCII, LF |
| Migration source after reorder | `20261028125731_CanonicalRecentFormPersistence.cs`, SHA-256 `d96e5cdadfd8bc474f1ef1b7b3cf37bc01b9e626112e92fea9a76ee4066dca34`, only `Up()` changed |
| Superseded first artifact (kept for audit, unchanged) | `baseline-to-20261028125731.sql`, `1351f931e83a8e1d502b9b202219b89c60426b5a30938491bd6d8274d2c77e87` (BOM removed: `4ef4dee7…20a4`) |

**Integrity and drift checks:**

1. **First artifact:** I regenerated it offline with the design-time factory, which
   opens no connection. The output was byte-identical to the retained file.
2. **r2:** the database engineer generated it, and the Tech Lead regenerated it
   separately. Both outputs are byte-identical to the r2 file.
3. **Migrations 1–3** (r2 lines 1–268) are byte-identical in both scripts.
4. **Object sets:** I extracted every column, PK/AK, FK, check and index from both
   scripts mechanically. The two sorted sets are **identical, 322 objects**. The
   reorder changed only positions, plus five FKs switching between inline and
   `ALTER TABLE` form.
5. **Model:** `has-pending-model-changes` reports no changes. The Designer target
   model is textually identical to `SportStatsDbContextModelSnapshot.cs`.
6. **Other files:** none of the `.local` files captured before today's commit
   (`status-before.txt`, `source-before.json`, `offline-review.trx`) were used as
   evidence.

## 2. SQL review (r2)

### Dependency order: now matches 4A/4B

| r2 line | Operation |
| --- | --- |
| 269–271 | `START TRANSACTION`; `SET LOCAL lock_timeout '5s'`, `statement_timeout '60s'` |
| 273–283 | Add nullable `GroupKey`/`StageKey` (no default) → backfill `'N'` / `'V'`+value → `SET NOT NULL` |
| 285 | `CK_standing_snapshots_scope_keys` (encoding check before the key) |
| 287–291 | Wide snapshot AK, `AK_seasons_Id_CompetitionId`, `AK_matches_Id_SeasonId_HomeTeamId_AwayTeamId` |
| 293 | `season_ingestion_state` **without** checkpoint-pointer FKs (seasons FK inline), then its indexes |
| 320 / 365 | `ingestion_batches`, `match_versions`, each followed by its indexes |
| 436 | `coverage_checkpoints`, batch FK now inline (472) |
| 486 | `checkpoint_matches`, checkpoint and version FKs inline (502–503) |
| **512, 514** | `season_ingestion_state` → `coverage_checkpoints` current/baseline FKs, **last**. These are the only `ALTER TABLE … FOREIGN KEY` statements in the script |
| 516–519 | History row for 20261028125731, `COMMIT` |

### Other verified properties (unchanged by the reorder)

- **Matches the snapshot:**
  - All 28 check names and expressions match the snapshot exactly.
  - The script has 50 indexes and the snapshot has 50 `HasIndex` entries.
  - The script has 32 FKs and the snapshot has 32 `OnDelete` entries.
  - There are 29 PK/AK keys.
- **Delete behaviour:** 31 FKs are `ON DELETE RESTRICT`. The one `CASCADE` is the
  pre-existing `FK_standing_rows_standing_snapshots_SnapshotId_SeasonId` (L140).
  `AK_standing_snapshots_Id_SeasonId` (L108) is preserved.
- **Backfill:**
  - Empty strings stay distinct from null.
  - There is no `COALESCE`/`NULLIF`/`TRIM` and no blanket default.
  - The original `Stage`/`Group` columns are never rewritten.
- **PostgreSQL 18:** the script uses no construct that only exists in PostgreSQL 18;
  checked by token scan and by manual reading.
- **`Down()`:** it is unchanged and still valid. The database engineer showed its
  drop order step by step: the two deferred FKs go first, then the tables from leaf
  to root.

### Findings

| # | Severity | Status | Location | Finding / impact | Fix / owner |
| --- | --- | --- | --- | --- | --- |
| F1 | High | **Resolved** | migration `.cs` `Up()`; r2 L285–514 | DDL order did not match 4A/4B. | Option (b), approved by the user. Database engineer reordered it; Tech Lead verified the regenerated script and the 322-object equality. |
| F2 | Medium | Open (not blocking an empty baseline) | r2 L277–287 | No explicit validation step before NOT NULL, the check and the AK; enforcement itself is the validation. The encoding check now runs before the AK. For legacy rows the only realistic failure is index tuple size (F3), and that failure rolls back migration 4. | Explicit pre-validation, only if populated fixtures are ever targeted. Needs a separate migration-edit approval. Owner: database-engineer. |
| F3 | Medium | Open, unverified | wide AKs/indexes (e.g. r2 L287, `match_versions` AKs, `checkpoint_matches` indexes) | **Tuple size of wide text keys is unverified.**<br>• The PG17 btree item limit is about 2,704 bytes at the default 8 kB block size.<br>• The widest keys have 104 B of uuid/bigint plus 3–5 text columns with no DB bound: `ProviderKey`, `IdentityScope`, `ProviderMatchId`, `GroupKey`, `Stage`, and snapshot `TableType`/`Scope`.<br>• App-level bounds are partial: `IdempotencyKey` ≤ 128, competition code ≤ 64.<br>• An oversized value fails the insert; it does not corrupt data. | A later migration adds `octet_length` checks, plus a worst-case tuple test on a disposable target. Needs its own approval. Owner: database-engineer. |
| F4 | Medium | Procedure, in §8 | byte 0 | The UTF-8 BOM broke psql once before (`docs/initial-migration-application.md:13`). | Check the BOM hash → strip only 3 bytes → check the BOM-free hash → execute. |
| F5 | Medium | Procedure, in §8 | L1–11 and four `START TRANSACTION`/`COMMIT` pairs | `psql -1` would break atomicity, because the inner `COMMIT`s end the wrapper. A failure in migration *k* leaves migrations < *k* committed. | `-X -v ON_ERROR_STOP=1`, no `-1`, run once, and stop on failure. |
| F6 | Low | Procedure, in §8 | L13–267 | Migrations 1–3 set no wait limits of their own. | Session-only `lock_timeout`/`statement_timeout` before the file. |
| F7 | Low | Record | migration `.cs` `Down()` | **`Down()` is destructive.**<br>• It drops the 5 canonical tables with all retained evidence: raw observations up to 4 MiB each, versions, checkpoints, membership and state.<br>• It drops the 2 deferred FKs, the wide snapshot AK, `CK_standing_snapshots_scope_keys`, the seasons and matches AKs, and `StageKey`/`GroupKey`.<br>• It keeps `AK_standing_snapshots_Id_SeasonId`.<br>• It sets no wait limits. | Never run without separate approval. |
| F8 | Medium | **Resolved** | `CanonicalRecentFormMigrationTests.cs` | The earlier test would accept any valid order. | QA added `UpFollowsRuntimeReadinessDependencyOrderAndDefersOnlyCheckpointPointerForeignKeys`. Tech Lead reran it: passes. |

## 3. PostgreSQL 17 catalog contract

Artifact: [`docs/sql/recent-form-priority-4d-pg17-catalog-contract.sql`](sql/recent-form-priority-4d-pg17-catalog-contract.sql),
SHA-256 `586f05bd403114eacdb2862db4d483584bb2945964943553a3ff8c1d706afd9e`.
**Not executed.**

**Form.** It is one `SELECT` with no side effects. The operator wraps it in one psql
session (`-X -v ON_ERROR_STOP=1`):

```sql
BEGIN TRANSACTION READ ONLY;
SET LOCAL search_path = pg_catalog;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
\i <contract>
ROLLBACK;
```

The contract fails itself unless the transaction is read-only.

**What it asserts:**

- **Target and version:** database `sportstats_test` and PostgreSQL 17.x, not in
  recovery. It prints the observed database name and version.
- **PG17 catalog shape:** no `conenforced`; only p/u/f/c constraint types.
- **History:** exactly the 4 history rows.
- **Tables:** exactly 18 permanent ordinary tables. No views, sequences, partitions,
  RLS, forced RLS or UNLOGGED tables.
- **Columns:** the exact 183 columns, with type and `attnotnull`. No defaults,
  identity or generated columns, and default collation only. Scope keys are
  required; `Stage`/`Group` stay nullable.
- **Keys and FKs:**
  - The exact 29 PK/AK and 32 FKs, with ordered columns, targets and delete codes.
  - Everything is validated and immediate, with `MATCH SIMPLE` and `ON UPDATE NO ACTION`.
  - Deletes are 31 RESTRICT plus 1 pre-existing CASCADE.
- **Checks and indexes:**
  - The exact 28 check names, all validated.
  - The exact 50 named indexes plus 29 constraint-backed ones, 79 in total. All are
    btree, valid, ready and live, with default options, no predicates, expressions,
    INCLUDE or NULLS NOT DISTINCT.
- **Nothing extra:** no user triggers, rules, policies, inheritance, routines, or
  types beyond table row types.

The expected lists were generated mechanically from the first artifact, and §1 proves
the r2 object set is identical.

**How to read the result:**

- The contract passes only when the OVERALL row and every other row are true, except
  `check_definition_capture`, which is NULL by design.
- Any SQL error is a FAIL.
- CHECK expression *text* is captured, not asserted, because PG17 rewrites it. So
  **OVERALL = true alone is not GO.** The Tech Lead must also diff the captured
  definitions against the source expressions and sign that diff. After that, pin the
  text in the contract.

**Independent security review (security-engineer, read-only): APPROVE WITH
CHANGES.** All changes have been applied by the Tech Lead.

| # | Finding | Resolution |
| --- | --- | --- |
| S-F1 (High) | `notnull` is a reserved PostgreSQL keyword, so the script could never parse | Renamed to `not_null` everywhere |
| S-F2 | Hash in this doc was stale | Updated above |
| S-F3 | CHECK bodies are not asserted | Stated explicitly in the contract and here |
| S-F4 | Some object kinds were not covered | Added: rules, policies, inheritance, routines/types, persistence, forced RLS, collation, index options, NULLS NOT DISTINCT |
| S-F5 | Wrapper hardening; observed values not printed | Wrapper now sets `search_path` and timeouts; observed values printed |
| S-F6 | PASS wording was ambiguous | Reworded |

The reviewer confirmed:

- No write, side-effecting or leaking function.
- Fail-closed `bool_and`/NULL handling.
- Output limited to catalog metadata.
- PG17 catalog columns valid.
- 15 new-table FKs, the CASCADE and the history rows match r2.
- PG18 guards unmodified.

**PG18 guards:** `docs/initial-migration-verify.sql`,
`tools/SportStats.MigrationPreflight/CatalogContract.cs` and
`tools/SportStats.MigrationDeployment/BaselineCatalog.sql` have no diff.

**Remaining risk:** the contract has never been parsed by PostgreSQL. §8 includes a
read-only parse check before application. In that check, PostgreSQL reports a syntax
error before it resolves relations. So "relation `platform.__EFMigrationsHistory`
does not exist" proves the grammar parses. Any syntax error means stop.

## 4. Role contradiction (reported, not resolved)

| Source | Location | What it says |
| --- | --- | --- |
| CLAUDE.md | `CLAUDE.md:35-36` | PostgreSQL fixtures need database `sportstats_test` and role `sportstats_app` |
| Fixture code | `tests/SportStats.IntegrationTests/PostgreSqlTestDatabaseFixture.cs:101,121` | Enforces role `sportstats_app` |
| Scenario code | `tests/SportStats.IntegrationTests/CompetitionPostgreSqlScenarios.cs:38` | Enforces role `sportstats_app` |
| 4B audit | `docs/recent-form-priority-4b-read-only-audit.md:14-15` | The approved role on this target is **`sportstats_test`** |
| 4B audit | `docs/recent-form-priority-4b-read-only-audit.md:46-55` | That role is owner and superuser |

**Consequence:** the existing fixtures will correctly refuse this target. So
post-application verification uses the catalog contract, not the fixtures.

**Not changed:** no guard, role or document. Choosing between a least-privilege
`sportstats_app` role and a changed fixture contract is a separate decision.

## 5. QA coverage

| Rule | Test (`CanonicalRecentFormMigrationTests` unless noted) |
| --- | --- |
| Additive; exactly five new tables | `ForwardOperationsAreAdditiveAndCreateOnlyTheFiveCanonicalTables` |
| Backfill `'N'`/`'V'` before NOT NULL/check/AK; no defaults | `ScopeKeysAreBackfilledBeforeRequiredAndScopeConstraints` |
| Wait limits first; empty strings kept; `Stage`/`Group` not rewritten; backfill before wide AK | `WaitLimitsPrecedeDdlAndBackfillKeepsEmptyStringsWithoutRewritingSourceScope` (Tech Lead) |
| **Exact 4A order:**<br>• encoding check before wide AK<br>• AKs before tables<br>• table sequence<br>• no checkpoint FKs on state<br>• principals before dependents<br>• only the two deferred FKs, as the last two operations | `UpFollowsRuntimeReadinessDependencyOrderAndDefersOnlyCheckpointPointerForeignKeys` (QA) |
| Restrictive FKs; key composite column lists | `AllForeignKeysReferenceAvailableTablesAndKeepRestrictiveEvidenceRetention` |
| Model equals snapshot with no connection | `MigrationPreparationTests.DesignTimeModelNeedsNoConnectionAndMatchesCanonicalMigrationSnapshot` |
| Script offline; history row after DDL | `GeneratedScriptIsOfflineTransactionalAndRecordsHistoryAfterAllForwardOperations` |
| `Down()` limited; `AK_standing_snapshots_Id_SeasonId` kept | `DowngradeIsExplicitlyLimitedToNewEvidenceTablesScopeKeysAndSupportingConstraints` |

**Gaps** (proposed, not added):

1. `Down()` drop *order* is not pinned.
2. Tuple-bound tests can't exist until F3 adds bounds.
3. No unit test yet pins the PG17 contract's expected lists against the migration
   operations.

## 6. Verification (offline)

Both DB env vars were unset for every command.

| Command | Result |
| --- | --- |
| `dotnet build SportStats.slnx -c Release` | Build succeeded, 0 warnings, 0 errors |
| `dotnet test SportStats.slnx -c Release --filter "Category!=PostgreSQLLive"` | **Passed:** IntegrationTests 331/331, UnitTests 1,763/1,763. **Failed:** 0. **Skipped:** 0 |
| `dotnet-ef migrations has-pending-model-changes` | No changes |
| r2 regenerated by the Tech Lead vs the r2 file | Byte-identical |
| First vs r2 object sets | Identical (322) |
| PG17 contract | Lint only: one statement, no write or side-effect functions. **Not parsed or executed** |

## 7. Team, files, status

**Who did what:**

| Role | Work | Verified by |
| --- | --- | --- |
| Database engineer | Reordered `Up()` and generated r2 | Tech Lead: regenerated, diffed sets, reran checks |
| QA engineer | Added the order-pinning test | Tech Lead: reran it |
| Security engineer | Read-only contract review | Tech Lead applied its fixes |
| Tech Lead | Planning, integration, the contract, the 4D test and this document | — |

The specialists ran as general-purpose agents carrying the `.claude/agents/*`
definitions, because those definitions aren't registered as agent types in this
session.

**Changed files (uncommitted):**

- `src/SportStats.Infrastructure/Persistence/Migrations/20261028125731_CanonicalRecentFormPersistence.cs` (`Up()` order only)
- `tests/SportStats.UnitTests/CanonicalRecentFormMigrationTests.cs` (+2 offline tests)
- `docs/recent-form-priority-4d-sql-review.md` (new)
- `docs/sql/recent-form-priority-4d-pg17-catalog-contract.sql` (new)

**Status:**

| Item | Status |
| --- | --- |
| Migration reorder, r2 script, tests | Implemented and verified offline |
| PG17 contract | Implemented and reviewed; execution and parse **not verified** |
| F2 / F3 / role contradiction | Open; recorded |
| Application | Not approved, not done |

## 8. GO: approval to request

The request is for one bounded execution window with these steps. Steps 2 and 3 are
offline, on the operator machine.

1. **Baseline revalidation (read-only):**
   - same container `sportstats-pg-test`, database `sportstats_test`,
     `127.0.0.1:55432`
   - PostgreSQL 17.x
   - `platform`/`football` schemas and the history table absent
   - zero user tables
2. **Hash check:** the r2 file hashes to `0dd97a0b…f064`. Strip only the 3 BOM
   bytes, and the result must hash to `ad92ab40…2051`. Any mismatch means stop.
3. **Contract parse check:** run the contract in its read-only wrapper. It must stop
   with "relation `platform.__EFMigrationsHistory` does not exist" and no syntax
   error.
4. **Apply:**
   - exactly the `ad92ab40…2051` bytes, once
   - psql `-X -v ON_ERROR_STOP=1`, **without** `-1`
   - session-only `lock_timeout`/`statement_timeout` set first
   - on any error: stop and report; no retry, repair or cleanup
5. **Verify afterwards** with the PG17 contract (hash `586f05bd…fd9e`) in its
   read-only wrapper:
   - every row true, and OVERALL true
   - history exactly the 4 rows, head `20261028125731`
   - Tech Lead diff of the captured CHECK definitions against source
   - then pin that text in the contract

**Not included:** synthetic writes, constraint probes, reader execution, role or
grant changes, fixture runs (blocked by §4), ingestion, and public Recent Form.
Each needs its own approval.

**Approval question:** Do you approve applying exactly the r2 forward script (SHA-256
`0dd97a0b5688b79e2487c7ca3fdce5cf550559042df74e551eab9ddfe423f064`, executed in its
BOM-stripped form `ad92ab40cb7041287475c2827ff0618e1dbb11a2bb56992e3a37899f920f2051`),
from an empty baseline, to container `sportstats-pg-test`, database `sportstats_test`
at `127.0.0.1:55432`, using steps 1–5 above? Afterwards it is verified with the PG17
catalog contract `586f05bd403114eacdb2862db4d483584bb2945964943553a3ff8c1d706afd9e`.

## 9. Execution record, 2026-12-10: stopped at step 1

The user approved steps 1–5. Execution **stopped at step 1** because the baseline
was not empty. Nothing was applied. Only read-only SQL was sent: in-container psql,
role `sportstats_test`, `BEGIN TRANSACTION READ ONLY` … `ROLLBACK`, 30 s statement
timeout.

| Check | Expected (4B) | Observed |
| --- | --- | --- |
| Container | `sportstats-pg-test`, healthy, `127.0.0.1:55432` | Same: running, healthy, `postgres:17`, created 2026-10-28T12:34Z, `5432/tcp -> 127.0.0.1:55432` |
| Database / role / version / recovery | `sportstats_test` / `sportstats_test` / 17.x / false | Same; `server_version_num` 170011 |
| `platform` / `football` schemas | Absent | **Present (2)** |
| `platform.__EFMigrationsHistory` | Absent | **Present**: InitialCreate, ExternalIdentityUniqueness, CompleteStandingsStatistics, **CanonicalRecentFormPersistence**, all `10.0.12` |
| Relations in app schemas | 0 | **18 tables + 79 indexes**, including all 5 canonical tables |

**Interpretation:**

- The full chain up to the reviewed head was applied to this target at some point
  after the 4B audit. No record of who did it, when, or with which bytes exists in
  this repository. If it happened before today's reorder, it was the original EF
  order. §1 proves that order and r2 create the same 322 objects, but the applied
  bytes are unknown.
- The 4B "empty baseline" no longer holds. The approval was for an empty baseline,
  so it does not cover this state.

**Steps:**

| Step | Status |
| --- | --- |
| 2 (hashes, BOM strip) | Completed offline and still valid |
| 3–5 | Not run |
| Running r2 here | Would fail closed on the first non-`IF NOT EXISTS` `CREATE` after the preamble. It must not be run |

**Operator note:** a first status check reported the container as missing. That was
wrong. The Docker engine was still starting, and the
`--filter name=^/sportstats-pg-test$` pattern does not match on this Docker
version. `docker inspect sportstats-pg-test` is the reliable check.

## 10. Option 1: read-only certification of the existing schema, 2026-12-10

**Approval:** the user approved running the PG17 contract, read-only, against
`sportstats_test` in `sportstats-pg-test`. This replaces steps 3–5 for the state
found in §9. Nothing was applied.

**How it ran:** contract SHA-256 `586f05bd…fd9e`, checked immediately before the
run. One psql session in the container, role `sportstats_test`, with
`-X -v ON_ERROR_STOP=1`, inside this wrapper:

```sql
BEGIN TRANSACTION READ ONLY;
SET LOCAL search_path = pg_catalog;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
-- contract
ROLLBACK;
```

Exit code 0, with nothing on stderr. This was also the contract's **first parse by
PostgreSQL**, and it succeeded.

**Result: PASS.**

- **Checks 1–18 are all `true`**, and so is OVERALL:
  - identity: `sportstats_test`, 170011, not in recovery
  - read-only transaction confirmed
  - PG17 catalog shape
  - exactly the 4 history rows, head `20261028125731`
  - 18 permanent tables, nothing missing or extra
  - 183 columns with no diffs
  - no defaults, identity or generated columns
  - scope keys required
  - 29 PK/AK, 32 FKs (31 RESTRICT + 1 pre-existing CASCADE) and 28 validated checks
  - 50 + 29 = 79 indexes, all valid, ready and live
  - no triggers, rules, policies, inheritance, routines or extra types
- **CHECK definitions:** the Tech Lead's signed review compared all 28 captured
  definitions with the r2 source.
  - **26** are identical after normalization, which strips parentheses, whitespace
    and `::text` and rewrites `= ANY (ARRAY[…])` to `IN (…)`.
  - **2** are standard PostgreSQL rewrites with the same meaning:
    `CK_ingestion_batches_capture` (`BETWEEN` → `>= … AND <=`) and
    `CK_season_ingestion_state_scope` (single-value `IN` → `=`, `left(` → `"left"(`).
  - The AND/OR grouping of every check containing OR was read by hand, and all of
    them match.
  - Evidence: `docs/sql/recent-form-priority-4d-pg17-check-definitions.txt`.

**Conclusion:** the existing schema on this target is, object for object,
**identical to the reviewed head**, including the definitions. That holds
regardless of which bytes were originally applied.

**Still unknown:** who applied the chain, when, and with which bytes.

**Not checked:** table contents. Whether any rows exist, synthetic or otherwise, was
outside this approval.

**Open items:**

1. Pin the 28 captured definitions as exact-text assertions in the contract. That
   produces a new contract hash, which needs a security re-review and a separately
   approved read-only rerun.
2. F2/F3 and the §4 role contradiction are unchanged.
3. Any data-content audit, synthetic writes or constraint probes need their own
   approvals.

## 11. Pinned CHECK definitions, 2026-12-10

**Approval:** the user approved pinning the check definitions, with a security
re-review and one read-only rerun.

**Change:**

- The contract now contains `exp_checkdefs`: the exact PG17 `pg_get_constraintdef`
  text of all 28 checks, generated mechanically from the raw capture. The raw
  capture's SHA-256 is `7cd2846be136ea8a4310c48fac3ce14c30ff91d71d1bf7cd7c41c6506cc89284`
  (scratch copy). The joined-line evidence file is in `docs/sql/`.
- A new check, `19 check_definitions_exact`, compares that text with the live
  definitions in both directions and requires 28 distinct keys.
- The two multi-line `CASE` definitions are written as `E'…\n…'` escape strings.
  That keeps the file free of line breaks inside literals, so check 19 survives a
  CRLF checkout (`core.autocrlf=true`, no `.gitattributes`).

**Security re-review (independent, read-only): APPROVE.**

| Finding | Severity | Resolution |
| --- | --- | --- |
| CRLF sensitivity | Low | Fixed with the `E''` strings |
| STATUS wording | Info | Fixed |
| Count only on rows, not distinct keys | Info | Fixed: `count(DISTINCT …)` |
| Raw capture provenance | Info | Hash recorded above |

The reviewer verified mechanically that the 28 pinned literals match the capture,
with 0 mismatches, and that the body is still one read-only SELECT.

**Rerun:** same wrapper and target as §10, contract SHA-256
`017194d6a2b7b599698b0328080c32c34fcbb0c4abe3363ae4f7b74e528f48a1`. Exit code 0,
nothing on stderr.

**Result: PASS.**

- Checks 1–19 are all `true`, and so is OVERALL.
- Check 19 reports `mismatched=` (none).
- The definitions captured by row 90 are byte-identical to the first run.

**Current certified state:** the existing schema on `sportstats_test` matches the
reviewed head exactly, including check-constraint text. This contract version
(`017194d6…48a1`) is the reference for future verification on PostgreSQL 17.x,
using the wrapper in its header.

## 12. Read-only data check, 2026-12-10

**Approval:** the user approved a read-only data check on `sportstats_test` in
`sportstats-pg-test`.

**How it ran:** exact `count(*)` per table for the 18 tables in the reviewed
schema. No row contents were selected. Same wrapper as before:

```sql
BEGIN TRANSACTION READ ONLY;
SET LOCAL search_path = pg_catalog;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '60s';
-- per-table counts
ROLLBACK;
```

Exit code 0. One earlier attempt failed: the operator script generated an empty
table list, so only a bare `ORDER BY` reached the server, which rejected it with a
syntax error. Nothing ran in that attempt.

**Result:**

- **All 17 application tables hold 0 rows.** This includes the 5 canonical evidence
  tables and every platform and football reference table.
- `platform.__EFMigrationsHistory` holds 4 rows (§9).

**Conclusion:** the target holds the certified head schema (§10–§11) and no data.
Whoever applied the chain left no synthetic or other rows behind.

**Still not established:** who applied the chain, when, and with which bytes. The
target remains usable as an empty, schema-certified disposable database for later
separately approved work, such as synthetic writes and constraint probes.
