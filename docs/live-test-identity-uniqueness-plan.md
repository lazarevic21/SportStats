# Plan: align 10 live PostgreSQL tests with external identity uniqueness

Date: 2026-12-11. Worktree `.local/complete-standings`, branch `phase/complete-standings`.
Status: **approved 2026-12-11 with D-T2 (a); implemented; offline and live verified (84/84).** Evidence:
`docs/postgres-test-app-role-plan.md`, "R5 run 3 record".

## Problem

Live run 3 (`sportstats_app`, football sport seeded) had 74 of 84 tests passing and no
privilege errors. All 10 failures are `23505` raised **while the test seeds its own setup
data**, before the code under test runs:

| # | Test | File (setup, assertion) | Index that rejects the setup |
| --- | --- | --- | --- |
| 1 | `TeamPersistencePostgreSqlTests.RejectsDuplicateMappingsWithoutWrites` | `TeamPostgreSqlScenarios.cs:54-68`, `:105-110` | `UX_team_external_ids_identity` |
| 2 | `TeamPersistencePostgreSqlTests.RejectsAmbiguousMappingsWithoutWrites` | same | same |
| 3 | `MatchPersistencePostgreSqlTests.RejectsDuplicateMappingsWithoutWrites` | `MatchPostgreSqlScenarios.cs:69-77`, `:112-117` | `UX_match_external_ids_identity` |
| 4 | `MatchPersistencePostgreSqlTests.RejectsAmbiguousMappingsWithoutWrites` | same | same |
| 5 | `MatchMetadataEvaluationPostgreSqlTests.DuplicateMappingsAreRejected` | `MatchMetadataEvaluationPostgreSqlScenarios.cs:71-75`; `MatchMetadataEvaluationPostgreSqlTests.cs:40-43` | `UX_match_external_ids_identity` |
| 6 | `MatchMetadataEvaluationPostgreSqlTests.AmbiguousMappingsAreRejected` | same | same |
| 7 | `InitialImportPostgreSqlTests.DuplicateMappingsFailClosed` | `InitialImportPostgreSqlScenarios.cs:113-129` | `UX_match_external_ids_identity` |
| 8 | `InitialImportPostgreSqlTests.AmbiguousMappingsFailClosed` | same | same |
| 9 | `ExternalIdentityAuditPostgreSqlTests.EfMigrationSafeguardRefusesLegacyDuplicatesWithoutRepair` | `ExternalIdentityAuditPostgreSqlTests.cs:97, 109-124` | the unique index copied onto the temp table |
| 10 | `ExternalIdentityAuditPostgreSqlTests.StagedSafeguardRefusesLegacyDuplicatesWithoutRepair` | same | same |

**Root cause.**
- **Tests 1-8** save two `*_external_ids` rows with the same `(ProviderKey, IdentityScope,
  ExternalId)`. A "duplicate" points both rows at the same target; an "ambiguous" points
  them at two different targets. The tests then check that the resolver reports
  `DuplicateMappings` or `AmbiguousMappings`.
  - They were written before migration `20261019102703_ExternalIdentityUniqueness`
    (`92c681c`, 2026-10-19). That migration added a unique index on exactly those three
    columns of all four mapping tables.
  - The database now refuses that state, so the setup itself cannot be created any more.
- **Tests 9-10** simulate a database from before that migration that holds legacy
  duplicates. They build temp copies with `LIKE <table> INCLUDING ALL`. On the current
  schema, that also copies the new unique index, so the simulated "legacy" table rejects
  the duplicates before the audit script can run.

**What is not the cause:** the role, the grants or the seed (no `42501`; 74 tests pass).
The schema and production code are correct. Only the tests are out of date.

## Goal and constraints

- Keep each test's intent ("duplicate or ambiguous mappings never get written") and check
  it where it is now enforced: the database.
- **Only** test code in `tests/SportStats.IntegrationTests` changes. No production code,
  migration, schema, grant, seed or fixture guard changes.
- The fixture guards stay untouched: never commit, `sportstats_app` only, the
  `VerifyOwnedSessionAsync` checks and the scenario interceptors.
- Test method names and the scenario enum members stay the same.
  `TeamFixtureGuardTests.cs:52-53` uses the enum members offline. The names still
  describe the behaviour.
- The resolver's `DuplicateMappings` and `AmbiguousMappings` failure branches stay
  covered offline: 7 unit-test files assert those codes (`TeamPersistenceTests`,
  `MatchPersistenceTests`, `FootballResolutionPlannerTests`,
  `MatchMetadataEvaluationServiceTests`, `MatchMetadataChangeEvaluatorTests`,
  `SeasonPersistenceTests`, `CompetitionPersistenceTests`). With the unique indexes in
  place, those branches remain defensive code for data written before the migration.

## Design

### T1. Tests 1-8: assert that the database rejects the conflicting mapping

A shared pattern, modelled on the existing `Constraints` scenario
(`InitialImportPostgreSqlScenarios.cs:131-140`):

1. **Seed** everything the scenario seeds today **except** the second, conflicting
   mapping row. For "ambiguous", the second target entity (the other team or match) is
   still seeded, because it is valid data.
2. **Attempt the conflicting mapping** as one raw parameterised `INSERT` into
   `football.team_external_ids` or `football.match_external_ids`, inside a named
   savepoint on the fixture-owned transaction. It reuses the same identity and points
   at the original target for "duplicate" and at the other target for "ambiguous".
3. **Expect** a `PostgresException` with `SqlState == 23505` **and**
   `ConstraintName == "UX_team_external_ids_identity"` or
   `"UX_match_external_ids_identity"`. Any other outcome fails the test, including
   success or a different constraint.
4. Roll back to the savepoint and release it. The fixture transaction stays usable and
   is still rolled back at the end as before.
5. **Assert that nothing was written:** exactly one mapping row exists for the identity,
   and it still points at the original target. Where the scenario already counts writes,
   the existing `scenarioInterceptor.TeamWriteCount` or `MatchWriteCount` still equals 0.
6. **Remove** the resolver call and the `DuplicateMappings`/`AmbiguousMappings`
   expectations from these two scenarios only:
   - `TeamPostgreSqlScenarios.cs:105-110`
   - the duplicate and ambiguous arms of `MatchPostgreSqlScenarios.cs:112-117` (the
     other arms, WrongSeason and so on, stay)
   - `InitialImportPostgreSqlScenarios.cs:125-128`
   - the two arms in `MatchMetadataEvaluationPostgreSqlTests.cs:42-43`

   Each removal is replaced by the outcome of steps 3-5.

A single private helper in the fixture partial class carries out steps 2-4 and returns
the observed `SqlState` and constraint name, so the four files share one implementation.
The raw SQL is a parameterised `INSERT` with compile-time table names, just like the
existing `Constraints` scenario.

**Detail to settle during implementation:** `MatchMetadataEvaluationPostgreSqlTests.Run`
asserts on a returned evaluation result. For these two scenarios the fixture will return
the rejection outcome and skip the evaluation, using the same mechanism the scenario
already uses for early outcomes. The exact shape is decided after reading `Run` in
full. It changes no assertion for any other scenario.

### T2. Tests 9-10: make the simulated legacy table really legacy

In `ExternalIdentityAuditPostgreSqlTests.cs:97`, build the temp copies with
`LIKE <table> INCLUDING ALL EXCLUDING INDEXES`. This drops the copied indexes, including
the unique one from the uniqueness migration. Constraints, defaults and column types are
still copied.

**Decision D-T2 for the user: which runs use the new form.**
- **(a) Recommended: all 5 tests** that share `VerifyStagedIdentitySafeguardAsync`.
  - This is the faithful simulation: the audit script and the EF migration SQL are
    written for tables *without* the unique index.
  - It strengthens the 3 currently passing tests. Today their "conflict raises 23505"
    check could pass because of the *copied* index even if the script created nothing.
    With (a), only the script-created `UX_*_identity` index can make it pass.
- **(b) Only the legacy-duplicates run** (`legacyDuplicates == true`). This is the
  smallest diff, but the weakness of the other 3 tests remains.

The existing assertions then hold as written. Lines 115-123 expect the audit's
`RaiseException`, that the 3 staged rows are kept, and that no `UX_%_identity` index is
in the temp schema.

## Files

| File | Change |
| --- | --- |
| `tests/SportStats.IntegrationTests/TeamPostgreSqlScenarios.cs` | T1 |
| `tests/SportStats.IntegrationTests/MatchPostgreSqlScenarios.cs` | T1 |
| `tests/SportStats.IntegrationTests/MatchMetadataEvaluationPostgreSqlScenarios.cs` | T1 |
| `tests/SportStats.IntegrationTests/MatchMetadataEvaluationPostgreSqlTests.cs` | T1 (expectation arms) |
| `tests/SportStats.IntegrationTests/InitialImportPostgreSqlScenarios.cs` | T1 |
| `tests/SportStats.IntegrationTests/ExternalIdentityAuditPostgreSqlTests.cs` | T2, plus the shared T1 helper if it lives in the fixture partial |

There is one writer for all of these (the Tech Lead), with no subagents: the change is
small and tightly coupled. No production file, migration, SQL script or other test
project changes.

## Verification

1. **Offline**, with `SPORTSTATS_RUN_POSTGRES_TESTS` and
   `SPORTSTATS_TEST_CONNECTION_STRING` unset:
   - `dotnet build SportStats.slnx -c Release` (warnings are errors)
   - `dotnet test SportStats.slnx -c Release`: all unit tests and offline guard tests
     pass, including `TeamFixtureGuardTests`. The live tests skip.
2. **Live**, run by the operator in their own terminal as before:
   `--filter "Category=PostgreSQLLive"`. Expected: **84/84 passing**.
   - If any test fails for a privilege (`42501`), it is reviewed. Grants are not
     widened.
3. Record the results in `docs/postgres-test-app-role-plan.md` (R6) and close the R2 F3
   prediction.

## Risks

- **Savepoint interplay with the scenario interceptors.** The interceptors observe
  commands in the fixture transaction. The `Constraints` scenario already runs a raw
  insert that fails inside a savepoint without tripping them, so the same pattern is
  expected to be safe. If an interceptor counts the failed insert as a write, the
  assertion is adjusted to the interceptor's documented semantics rather than relaxed.
- **Lost live coverage** of the resolver's duplicate and ambiguous branches. This is
  accepted: the database makes that state unreachable for new data, and unit tests
  cover the branches (see "Goal and constraints").
- **Index names** are asserted literally (`UX_*_identity`, from `EntityConfigurations.cs:162-163`).
  If an index is renamed, these tests fail loudly, which is intended.

## Approvals needed

1. Approve this plan, including **D-T2 (a) or (b)**.
2. The implementation and offline verification then follow. Committing happens only when
   asked.
3. The operator runs the live tests.

## Implementation record, 2026-12-11

- **Helper:** `DatabaseRejectsConflictingMappingAsync` in the fixture partial of
  `ExternalIdentityAuditPostgreSqlTests.cs`. It runs a parameterised raw `INSERT` in the
  savepoint `identity_uniqueness_probe`. It returns true only for `23505` on the exact
  `UX_*_identity` index, with exactly one mapping left that points at the original
  target.
- **T1:**
  - Team and Match: the second mapping is no longer seeded. The duplicate and ambiguous
    branch calls the helper and still requires `TeamWriteCount`/`MatchWriteCount == 0`.
  - The Match branch for the other conflict scenarios (WrongSeason and so on) is
    unchanged.
  - InitialImport: the helper replaces the `ApplyWithinTransactionAsync` rejection check.
  - MatchMetadataEvaluation: these two scenarios now run only the probe. Like the FK
    constraint scenarios, they produce no evaluations, so `Run` lists them with those
    scenarios and their failure-code arms are removed.
- **T2:** the temp copies use `LIKE ... INCLUDING ALL EXCLUDING INDEXES` for all 5
  audit runs (D-T2 (a)).
- **Offline verification** (database variables unset):
  - `dotnet build SportStats.slnx -c Release`: 0 warnings, 0 errors.
  - `dotnet test`: IntegrationTests 331 passed, 84 skipped (live), 0 failed; UnitTests
    1819 passed, 0 failed.
- **Live verification (operator, 2026-12-11):** `Category=PostgreSQLLive` 84/84 passed, 0 failed. Recorded as R6 in `docs/postgres-test-app-role-plan.md`.
