# F3: byte bounds for indexed text columns — plan

Date: 2026-12-10. Worktree `.local/complete-standings`, branch
`phase/complete-standings`, base `f212f7f`. This fixes finding F3 of
[Priority 4D](recent-form-priority-4d-sql-review.md).

## Problem and decision

No text column used in a key or index has a length bound, in the database or in
the domain. PostgreSQL 17 btree index entries are limited to 2,704 bytes. Phase 1
measured the worst case under the bounds below at **384 bytes**, a 2,320-byte
margin, so the bounds act chiefly as **input validation at the edge**. Without
them, an unreasonable value would fail inside PostgreSQL in the middle of a batch.

**User decisions, 2026-12-10:**

1. Cover all tables: every text column used in a key or index.
2. Use byte-based `CHECK (octet_length(col) BETWEEN 1 AND N)` constraints. Columns
   stay `text`.
3. Enforce the same limits in the domain through shared constants, counted as UTF-8
   bytes.
4. The new migration pre-validates existing rows and never truncates or repairs
   data.
5. All six phase 1 recommendations accepted. They are reflected below.

## Phase 1 evidence (database-engineer, read-only; Tech Lead re-ran both scripts)

**Scope:** 44 indexed text column instances in 14 tables, all `NOT NULL`. The
tables `teams`, `season_teams` and `standing_rows` have none.

**Provider sample:** one Premier League observation set. All values are ASCII.

| Field | Max measured |
| --- | --- |
| Provider key | 17 B |
| Match id | 6 B |
| Team, competition and season ids | 4 B |
| Status | 8 B |
| Stage | 14 B |
| Group | none observed |

**Existing data:**

- `sportstats_test` has 0 rows (4D §12).
- `sportstats_dev` is not documented beyond InitialCreate and is not a target.

**Current mismatches the plan fixes:**

- `CoverageValidator.Token` accepts any token up to 128 characters, including
  ProviderMatchId and the scope fields.
- The domain accepts unbounded text everywhere.

## Bounds (UTF-8 bytes)

| Constant | Bytes | Columns |
| --- | --- | --- |
| `ProviderKey` | 64 | `ProviderKey` on all 4 `*_external_ids` tables, `standing_snapshots` and the 5 canonical tables |
| `IdentityScope` | 128 | `IdentityScope` on the 4 `*_external_ids` tables, `match_versions` and `checkpoint_matches` |
| `ExternalId` | 64 | `ExternalId` on the 4 `*_external_ids` tables |
| `ProviderMatchId` | 64 | `match_versions`, `checkpoint_matches` |
| `ScopeToken` | 32 | `TableType`, `Scope` and `Stage` on `standing_snapshots`, `season_ingestion_state`, `ingestion_batches` and `coverage_checkpoints` |
| `StageKey` | 33 | `standing_snapshots`, `coverage_checkpoints` (Stage bound + `'V'`) |
| `Group` | 128 (0 allowed) | non-indexed `Group` that feeds `GroupKey` on `standing_snapshots` and `coverage_checkpoints` |
| `GroupKey` | 129 | `standing_snapshots`, `season_ingestion_state`, `ingestion_batches`, `coverage_checkpoints` |
| `IdempotencyKey` | 384 | `ingestion_batches`. This equals the existing 128-UTF-16-character app rule, so behaviour is unchanged |
| `SportCode` | 32 | `sports.Code` |
| `CompetitionCode` | 64 | `competitions.Code` (matches the existing 64-character request limit) |
| `SeasonKey` | 32 | `seasons.Key` |
| `MatchStatus` | 32 | `matches.Status` (enum-derived: DB check only) |

**Database checks:**

- Every indexed column gets `octet_length BETWEEN 1 AND N`.
- `StageKey`/`GroupKey` use 1..N. `'N'` and `'V'` are each 1 byte.
- The non-indexed `Stage` and `Group` that feed those keys also get explicit
  checks: `IS NULL OR octet_length <= N`. Group may be empty.
- Other non-indexed text stays out of scope: names, URLs, policy/manifest fields and
  `match_versions.Group`.

**Rules:**

- Bounds apply to the value as stored, i.e. after any domain trim.
- An empty group stays legal: it is distinct from a null group, as 4A requires.
- Lone UTF-16 surrogates are out of scope.

## Design (Tech Lead)

- **Constants:** one public static class, `SportStats.Domain.TextByteBounds`, holding
  the constants above and a `Within(string?, int maxBytes)` helper. The helper counts
  bytes with `Encoding.UTF8.GetByteCount`.
- **Who uses the constants:**
  - domain guards
  - `IdentityGuard` (Infrastructure)
  - `CoverageValidator` (Application)
  - later, the EF check-constraint SQL
- **Domain guards:**
  - `DomainGuard.Text` and `CanonicalPersistenceGuard.Text` gain a `maxBytes`
    overload. Callers listed in the table pass their bound.
  - `FootballIngestionScope.Group` is checked for 0..128 bytes where the state is
    constructed.
  - Error messages name the field and the bound but **never echo the value**.
- **Coverage validation:** `CoverageValidator.Token` takes a per-field maximum.
  ProviderKey, ProviderMatchId and scope fields use the constants. Other tokens keep
  128.
- **Out of the app-rule changes:** the `CombinedIngestionCapture` 128-character
  IdempotencyKey rule is unchanged. `matches.Status` gets no domain guard, because it
  comes from an enum.
- **EF configuration:** one `HasCheckConstraint` per bounded column, named
  `CK_<table>_<column>_bytes`, with SQL built from the constants.
- **Migration:** one **new** additive migration.
  - First, `SET LOCAL` wait limits.
  - Then a pre-validation `DO` block that raises a clear error if any existing row
    exceeds a bound, then the checks.
  - No other operations.
  - `20261028125731` is not touched.

## Phases, owners, approvals

| # | Phase | Owner | Status / approval |
| --- | --- | --- | --- |
| 1 | Measurement and analysis | database-engineer (read-only) | **Done**, verified by the Tech Lead |
| 2a | `TextByteBounds`, domain/app/infrastructure guards, Token alignment | backend-engineer | **Done**, reviewed and re-verified by the Tech Lead |
| 2b | Boundary tests for 2a: multi-byte at limit and limit+1, empty group, error messages without values, unchanged behaviour for current values | qa-engineer | **Done**: `TextByteBoundsTests` (23 methods, 48 cases), re-verified by the Tech Lead |
| 3 | EF check constraints **and generation of one new migration** (they must land together, otherwise the model/snapshot test fails), plus migration-operation tests | database-engineer, then qa-engineer | **Done** (generation approved by the user 2026-12-10), verified by the Tech Lead |
| 4 | Offline SQL review of the new forward script; new PG17 contract version (5 history rows, new checks); security review of input validation | Tech Lead, security-engineer | After 3 |
| 5 | Apply the new migration to `sportstats-pg-test` (baseline = certified head), then run the contract | Tech Lead | **Needs separate application approval** |
| 6 | Optional maximum-length synthetic insert probe in a rolled-back transaction | qa-engineer | **Needs separate synthetic-write approval** |

## Acceptance criteria

- Every in-scope column is bounded identically in the domain/app and, after phase 3,
  in the database.
- The worst-case index tuple is below 2,704 bytes for every index. A test computes
  this from the constants.
- No existing valid value is rejected. All current tests stay green.
- The migration is additive only and pre-validates.
- The Release build has 0 warnings. The offline suite is green.
- After phase 5, the contract passes on the target.

## Risks

- Bounds without provider evidence (Group, other providers' ids) could reject
  legitimate future data. The rejection fails closed with a clear message, and
  raising a bound is a small additive migration.
- `sportstats_dev` is unknown. If it ever becomes a target, a separately approved
  read-only check comes first.

## Phase 2 record, 2026-12-10

**Changed files (uncommitted):**

- **New:** `src/SportStats.Domain/TextByteBounds.cs`,
  `tests/SportStats.UnitTests/TextByteBoundsTests.cs`
- **Modified:** `DomainGuard.cs`, `Sport.cs`, `Competition.cs`, `Season.cs`,
  `FootballStandingSnapshot.cs`, `CanonicalPersistence.cs`,
  `ExternalIdentities.cs` (`IdentityGuard`), `CoverageValidator.cs` (`Token`)
- **Not touched:** migrations, snapshot and EF configuration.

**Verification (Tech Lead, offline, DB env vars unset):**

- The Release build has 0 warnings.
- The full suite was run twice. Both runs passed: IntegrationTests 331/331 and
  UnitTests 1,811/1,811, which includes 48 new cases.

**QA observations and Tech Lead decisions:**

| Observation | Decision |
| --- | --- |
| `FootballStandingSnapshot` still rejects `group = ""`, because `DomainGuard.Text` rejects blank values. This is unchanged behaviour. | The domain is stricter than the planned DB check (`Group IS NULL OR octet_length <= 128`). Kept as is: existing behaviour is preserved, and the canonical state, where 4A requires an empty group, still accepts it. |
| `CoverageValidator.Token` compares characters, not bytes. | Correct while the token stays ASCII-only, where characters equal bytes. If the allowed set is ever widened, switch to `TextByteBounds.Within`. |
| In QA's first full run, `ApiStartupTests.InvalidServiceNamePreventsStartup(name: "")` failed once. It passed when run alone and in 4 later full runs. | It is unrelated to F3: it looks like an intermittent failure under parallel test execution. Not investigated here; noted for a separate follow-up. |

**Next:** phase 3 (EF check constraints plus generation of one new migration). It
needs the user's separate generation approval.

## Phase 3 record, 2026-12-10

**Approval:** the user approved adding the EF checks and generating one new
migration, offline.

### Migration

- **New migration:** `20261210212551_IndexedTextByteBounds`, generated by the
  database-engineer.
- **`Up()`, in order:**
  1. `SET LOCAL` wait limits (5 s lock, 60 s statement)
  2. one `DO $f3$` pre-validation block: 47 value-free guards that raise a clear
     error and never repair or truncate data
  3. 47 `AddCheckConstraint` operations named `CK_<table>_<Column>_bytes`
- **`Down()`:** the 47 drops, nothing else.
- **Bounds:** the migration holds literal numbers, while the EF configuration builds
  the same SQL from `TextByteBounds`.
- **Files changed:**
  - `EntityConfigurations.cs` (with a `TextBytes` helper)
  - `CanonicalPersistenceConfiguration.cs`
  - the model snapshot: 47 checks added, nothing else
- **Not touched:** existing migrations and Designers.

### Scripts (`.local/sql-review/f3/`, ignored)

| Script | SHA-256 as generated (with BOM) | SHA-256 without BOM |
| --- | --- | --- |
| `20261028125731-to-20261210212551.sql` | `ac0c41384b16030e8b09e1937550a69103c7c71f72660629b293530de26fa791` | `49b3d8576ec98ad20c7e23c1c9e66ddca27951715991f614f28d6ec3f929d973` |
| `baseline-to-20261210212551.sql` | `c61d71d9edea712c9bb5e19464e37ac56f1327ca7beaa4d11ab7c376d58469c5` | — |

### Tech Lead verification

1. I regenerated both scripts and they are byte-identical to the artifacts.
2. The 4D r2 script is an exact byte prefix of the new baseline script.
3. I wrote the expected 47 entries out by hand. They equal the generated checks by
   table, column, form and bound, and the 47 pre-validation conditions match them
   one to one.
4. All 47 messages are value-free. The script has no DROP, CREATE, UPDATE, DELETE,
   GRANT or column changes.
5. The Release build has 0 warnings, and `has-pending-model-changes` reports no
   changes.
6. The full suite passes: IntegrationTests 331/331, UnitTests 1,819/1,819.

### Tests

- **QA added:** `IndexedTextByteBoundsMigrationTests`, 8 tests. They cover:
  - the exact operation list
  - a literal 47-entry table tied to the constants
  - one-to-one pre-validation
  - model and snapshot agreement
  - the offline script shape
  - earlier migrations being untouched
- **Defects found:** none.

### Risk accepted for the disposable target

Each `ADD CONSTRAINT … CHECK` takes an ACCESS EXCLUSIVE lock and scans its table,
without `NOT VALID`. The pre-validation SELECTs take only ACCESS SHARE. All locks
are held until `COMMIT`. `statement_timeout` applies per statement, so a failure
rolls back the whole migration. This is trivial on the
empty `sportstats_test` and is bounded by the wait limits.

**Next:** phase 4, offline. It updates the PG17 contract to the new head and gets a
security review of the input validation and of the contract diff.

## Phase 4 record, 2026-12-10 (offline)

### SQL review (Tech Lead)

The script `20261028125731-to-20261210212551.sql` (`ac0c4138…a791`) is one
transaction:

1. `SET LOCAL` wait limits
2. a static `DO $f3$` block: `IF EXISTS`/`RAISE` with constant, value-free
   messages and no dynamic SQL
3. 47 `ADD CONSTRAINT … CHECK`
4. the history insert
5. `COMMIT`

Quoted column names keep their case. NOT NULL columns cannot bypass pre-validation
through NULL. One gap found: `octet_length` counts bytes in the server encoding,
so the contract now asserts a UTF8 database (check 21).

### Contract

**File:** `docs/sql/recent-form-f3-pg17-catalog-contract.sql`, written by the
database-engineer. The 4D contract (`017194d6…48a1`) is unchanged.

**What it certifies:**

- 5 history rows
- 75 checks, each with a pinned definition (28 captured in 4D + 47 predicted)
- the 4D objects otherwise unchanged
- check 20 `byte_bounds_exact`: the 47 checks are on the right table and the one
  right column, validated, and no other `CK_%_bytes` exists
- check 21 `database_encoding_utf8`

**Tech Lead fixes after the security review:**

- OVERALL also requires `count(*) = 22` (L1).
- The wrapper adds `SET LOCAL standard_conforming_strings = on` (I8).

**Final SHA-256:** `1c61b045a10cfd4ee32b46fe4b106dd18d12aca6072a72a29f84fa2a9bdc6445`

### Security review: GO on all three parts

| Part | Verdict |
| --- | --- |
| Input validation (`9c8297b`) | GO |
| Migration and script (`b14cdc7`, hash verified) | GO |
| Contract | GO for its first run in phase 5 |

There were no Critical, High or Medium findings.

**Low findings:**

| Finding | Resolution |
| --- | --- |
| L1: OVERALL row count | Fixed |
| L2: a captured definition could carry a wrong bound | Sign-off rule below |
| L3: lock profile | Accepted for the empty target. Use `NOT VALID` + `VALIDATE` if the target is ever populated. The plan wording is corrected. |

**Info findings:**

- Lone surrogates are safe: Npgsql and PostgreSQL either reject them or store
  U+FFFD, which is counted equally.
- Every write path to the 47 columns is guarded.
- Unqualified `octet_length` is search_path-safe.
- Checks 20 and 21 have no false-PASS path.

### Phase 5 sign-off rules

1. **Capture and compare (L2).** Row 90 is captured on the first run, preferably
   with a separate query or `\x` (I10). A captured `_bytes` definition may differ
   from the prediction **only in deparse form** (parentheses, whitespace,
   qualification). Every bound N must equal the value in the reviewed script and
   in `TextByteBounds`. Any other difference is a NO-GO to investigate, never
   pasted in.
2. **Contract changes.** Any contract change after the capture gets a new SHA-256,
   a security re-review and a read-only rerun, as in 4D §11.

**Next:** phase 5. Apply the reviewed script to `sportstats-pg-test` /
`sportstats_test`, then run the contract read-only. **Needs separate user
approval.**

## Phase 5 record, 2026-12-10 (target apply and certification)

**Approval:** the user approved pushing the branch and starting phase 5. The branch
`phase/complete-standings` is pushed to `origin`, up to `b14cdc7`.

**Target:** container `sportstats-pg-test` (postgres:17, 17.11), database
`sportstats_test`.

### Steps

1. **Read-only pre-check:** PASS.
   - Encoding is UTF8 and the server is not in recovery.
   - History has exactly the 4 reviewed migrations (head `20261028125731`).
   - There are 0 `CK_%_bytes` constraints.
   - All 14 affected tables have 0 rows.
2. **Apply.**
   - The script's hash was verified: `ac0c4138…a791`, and `49b3d857…d973` after
     stripping the 3-byte BOM.
   - Run with `psql -X -q -v ON_ERROR_STOP=1`, without `-1`. The script holds its
     own single transaction.
   - Exit code 0.
3. **Contract run.**
   - Contract `1c61b045a10cfd4ee32b46fe4b106dd18d12aca6072a72a29f84fa2a9bdc6445`
     ran read-only, using the documented wrapper (including
     `standard_conforming_strings = on`) and ROLLBACK.
   - Checks 1–21 are all true, and OVERALL is **PASS** (22 rows).
   - History is exactly 5 rows (head `20261210212551_IndexedTextByteBounds`). There
     are 75 validated checks and 47 byte checks, each on its one column. The
     database is UTF8.
4. **Capture-and-compare (L2 rule).**
   - Check 19 passed, so all 47 predicted `pg_get_constraintdef` texts equal the
     captured PG17 output exactly. No contract change is needed.
   - Separately, the 47 captured `_bytes` definitions were parsed: 0 unparseable.
     Their (table, column, form, bound) equal the reviewed 47-entry list.

### Evidence (scratch, not committed)

| File | SHA-256 |
| --- | --- |
| Contract output | `e4347d779b26e62a4f5569482967e6668e409f55c13aabb605aff3b36a7520ec` |
| Captured `_bytes` definitions | `07ff40b7b4f25a380ccb85e5b851515d216c603887c488265840945e806131d8` |

### Result

The target is certified at the F3 head. F3 (index text bounds) is complete through
phase 5.

**Optional phase 6:** a synthetic probe that inserts over-bound values in a
rolled-back transaction. It needs separate approval, and it would need fixture
data in the FK-dependent tables.
