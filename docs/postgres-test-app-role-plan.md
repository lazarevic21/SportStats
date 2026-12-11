# Plan: unblock live PostgreSQL tests with a least-privilege `sportstats_app` role

Date: 2026-12-10. Worktree `.local/complete-standings`, branch
`phase/complete-standings`. Status: **plan only**. No role, grant, credential or
configuration change has been made.

## Problem

Every live PostgreSQL test fixture (`Category=PostgreSQLLive`) requires all of
the following. The guards are intentional and **must not be relaxed**.

| Guard | Where |
| --- | --- |
| Opt-in `SPORTSTATS_RUN_POSTGRES_TESTS=1` | `CompetitionPostgreSqlScenarios.cs:28`, `CompetitionPersistencePostgreSqlTests.cs:14` |
| Connection string names database `sportstats_test` **and** user `sportstats_app`; pooling, enlist, error detail and parameter logging forced off | `PostgreSqlTestDatabaseFixture.cs:94-115` |
| Server-side `current_database() = sportstats_test`, `current_user = session_user = sportstats_app` | `PostgreSqlTestDatabaseFixture.cs:117-122`, `CompetitionPostgreSqlScenarios.cs:36-38` |
| Role is not superuser, CREATEDB, CREATEROLE or BYPASSRLS, and is not a member of any role that is | `CompetitionPostgreSqlScenarios.cs:23,30-33` |
| Never commits (`NeverCommitInterceptor`), never reopens the connection | `PostgreSqlTestDatabaseFixture.cs:131-140` |

The only role on the disposable target (`sportstats-pg-test`, PostgreSQL 17.11,
database `sportstats_test`) is `sportstats_test`. It is superuser and owner (4B
audit), so the fixtures fail closed by design.

## What the live tests need (inventory, 22 live test files)

- **Data:** `SELECT`, `INSERT` and `UPDATE` through EF and Npgsql. No test or
  production path uses `DELETE`, `TRUNCATE`, `ExecuteDelete` or `.Remove`. The
  one `ExecuteUpdateAsync` is in the canonical ingestion session.
- **Locks:** `SELECT … FOR UPDATE` and `pg_advisory_xact_lock` (available to every
  role). They read `pg_catalog.pg_locks` and call `pg_blocking_pids` (readable by
  every role).
- **Savepoints:** used inside the fixture-owned transaction, which is always
  rolled back.
- **Temp tables:** `ExternalIdentityAuditPostgreSqlTests` creates
  `CREATE TEMP TABLE … (LIKE <app table> INCLUDING ALL) ON COMMIT DROP`. This
  needs database `TEMPORARY` and `SELECT` on the source tables.
- **Not used:** no test reads `__EFMigrationsHistory`, runs DDL on permanent
  objects, uses `SET ROLE`, or needs sequences (IDs are client-generated UUIDs).
- **FK checks:** they run with the referenced table owner's rights, so the app
  role needs no `REFERENCES`.

## Design

One login role, created by the operator role `sportstats_test` in the existing
disposable container. No new container. No OS, `pg_hba.conf` or server
configuration change.

```sql
-- Reviewed script; no password in it, ever.
CREATE ROLE sportstats_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE
  NOREPLICATION NOBYPASSRLS NOINHERIT CONNECTION LIMIT 4 PASSWORD NULL;
-- (No REVOKE ALL ON DATABASE: the role is new, so it would be a no-op; see R2 record.)
GRANT CONNECT, TEMPORARY ON DATABASE sportstats_test TO sportstats_app;
GRANT USAGE ON SCHEMA platform, football TO sportstats_app;
GRANT SELECT, INSERT, UPDATE ON
  platform.sports, platform.competitions, platform.seasons,
  platform.competition_external_ids, platform.season_external_ids,
  football.teams, football.season_teams, football.team_external_ids,
  football.matches, football.match_external_ids,
  football.standing_snapshots, football.standing_rows
  TO sportstats_app;
-- Recommended: no grants on the 5 canonical Recent Form tables yet (see D2),
-- and none on platform."__EFMigrationsHistory".
```

### Rules

- **Password:** the operator sets it themselves (`\password sportstats_app` in
  their own terminal). It never appears in chat, arguments, scripts, transcripts,
  the repository or reports.
- **Connection string:** stays private to the operator (user secrets or their own
  shell). The Tech Lead never reads it.
- **No default privileges.** Each future migration that adds a table gets an
  explicit, reviewed grant step. This keeps every privilege visible and auditable.
- **Ownership stays with `sportstats_test`.** The app role owns nothing, so all of
  its access comes from the grants above.
- **Separate role for canonical work later.** The Recent Form canonical tables
  need the separate ingestion and reader privileges described in 4A (inserts plus
  specific lifecycle updates, no UPDATE or DELETE on immutable evidence). They are
  granted only when that harness is designed and approved.

## Phases

| Phase | Work | Owner | Touches the DB? | Approval |
| --- | --- | --- | --- | --- |
| R1 | Read-only pre-audit, as in 4D: `sportstats_app` absent; `PUBLIC` holds no USAGE or table rights on `platform`/`football` (so the grants above are the only route); 17 app tables owned by `sportstats_test`; current DB-level `PUBLIC` rights recorded | Tech Lead | Read-only | **Needed** |
| R2 | Write the provisioning SQL and a read-only **role contract** (`docs/sql/postgres-test-app-role-contract.sql`) that asserts the exact attributes, memberships, database, schema and table privileges, and the absence of history access and ownership. Security review of both. | database-engineer, security-engineer | No | **Needed** (offline) |
| R3 | Apply the reviewed provisioning SQL (hash pinned) as `sportstats_test` in one transaction, then run the role contract read-only | Tech Lead | **Yes: creates a role and grants** | **Needed**, separately |
| R4 | The operator sets the password and the private connection string in their own terminal | User | Yes (password only) | User action |
| R5 | The operator runs `dotnet test … --filter "Category=PostgreSQLLive"` with the opt-in set in their own terminal and shares only the pass/fail counts and failing test names. Failures are triaged offline. Privileges are never widened to make a test pass without a new review. | User, then Tech Lead | Yes (rolled-back tests) | User action |
| R6 | Record results and update the 4B/4D role contradiction as resolved | Tech Lead | No | Commit when asked |

**Rollback of R3:** `REVOKE` the grants, then `DROP ROLE sportstats_app`. This is
safe because the role owns nothing. It is a separate, reviewed script that runs
only with approval.

## Decisions for the user

- **D1. Where.** Use the existing container (recommended) or provision a new
  disposable one. A new one repeats the 4D/F3 application and certification.
- **D2. Canonical tables.**
  - (a) Recommended: no grants now. The current live tests do not use the
    canonical tables, and Priority 5 designs its own least-privilege roles.
  - (b) Grant SELECT, INSERT and UPDATE on all 17 tables now. Simpler, but wider
    than 4A allows.
- **D3. Who runs the live tests.** The user, in their own terminal (recommended),
  so credentials never enter the Tech Lead's shell.

## Risks

- **Authentication** for host connections on `127.0.0.1:55432` depends on the
  container's `pg_hba.conf`, which is not inspected (privacy rules). If password
  login fails, stop. Any authentication change needs a separate operator plan.
- **Unexpected privileges.** If some live tests fail for a missing privilege,
  that is new evidence: review it, do not widen grants blindly.
- **Pre-existing failures.** Live tests were last run against an earlier schema
  and may fail for reasons unrelated to the role. Triage them separately.
- **Unknown history.** The provenance of the first 4 migrations on the target
  stays unknown; this plan does not resolve it.

## R1 record, 2026-12-10 (read-only, approved)

The user accepted D1 (existing container), D2(a) (no canonical-table grants) and
D3 (the user runs the live tests), and approved R1 and R2.

Results on `sportstats-pg-test` / `sportstats_test` (PG 17.11, not in recovery),
from a read-only transaction ending in ROLLBACK:

| Check | Result |
| --- | --- |
| `sportstats_app` exists | **No** |
| Non-system roles | Only `sportstats_test` (login, superuser) |
| Database owner / ACL | `sportstats_test` / NULL (the default: `PUBLIC` has CONNECT and TEMPORARY, not CREATE) |
| `platform`, `football` schemas | Owned by `sportstats_test`, ACL NULL (no `PUBLIC` USAGE) |
| `public` schema | `PUBLIC` USAGE, no CREATE (PG15+ default) |
| Relations in `platform`/`football` | 18 (17 app tables + history), all owned by `sportstats_test`, none with an ACL |
| Default privileges / RLS tables | 0 / 0 |
| History | 5 rows, head `20261210212551_IndexedTextByteBounds` |

**Design consequence:** CONNECT and TEMPORARY already reach every role through
`PUBLIC`. The explicit grants are kept, for documentation and to survive a future
`REVOKE … FROM PUBLIC`. The role contract must therefore assert *effective*
privileges, and must not claim that the role-specific REVOKE removes them.
Tightening `PUBLIC` is out of scope; it would be a separate decision.

## R2 record, 2026-12-11 (offline review, approved)

Reviewer: the Tech Lead, offline. The database was not contacted and no SQL was
run. I checked the scripts against the plan, the R1 record and the live test code
on `phase/complete-standings` (`4e2a366`). No subagents were used.

Reviewed files (ASCII, LF, no tabs; SHA-256 of the bytes on disk):

| File | SHA-256 |
| --- | --- |
| `docs/sql/postgres-test-app-role-provision.sql` | `43ab836432267db3edc7720848e2ee7e1fb240ab094235173e3cb5f9a2399384` |
| `docs/sql/postgres-test-app-role-contract.sql` | `0880c612125f1a087516fb8f96f03e5ee5d756ef68ea3199d7be3be4e3113895` |
| `docs/sql/postgres-test-app-role-rollback.sql` | `5f5bd3f3d136a2fd374c109bd41ae8c26fedaf5e008cc8ab1d3fcc2b3ab774c5` |

`core.autocrlf` is `true` and there is no `.gitattributes`, so a fresh checkout on
another machine could rewrite the line endings and change the hash. Before R3,
recompute the hash on the exact file that will be run and compare it with this table.

### Provision script

- The precondition fails closed before any change if any of these is wrong:
  database, operator identity and superuser status, PG17, role absent, 5 history
  rows with head `20261210212551_IndexedTextByteBounds`, and the 12 target tables
  owned by `sportstats_test`. Error messages carry no values.
- `CREATE ROLE` matches the plan's Design section exactly. There is no password, no
  `VALID UNTIL`, no role setting and no membership.
- The grants are exactly CONNECT and TEMPORARY on the database, USAGE on
  `platform` and `football`, and SELECT, INSERT and UPDATE on the 12 legacy tables.
  Per D2(a), there are no grants on the 5 canonical tables or on
  `__EFMigrationsHistory`. There are no default privileges and no changes to
  ownership, RLS or `PUBLIC`. Leaving out the no-op REVOKE is correct, because the
  role is created in the same transaction.
- The postcondition re-checks attributes, memberships and owner, initial-privilege
  and policy dependencies inside the same transaction. If it fails, the whole
  transaction rolls back.
- CONNECTION LIMIT 4 is confirmed against the code:
  - All 11 live classes are in `tests/SportStats.IntegrationTests`, the only test
    project that reads the opt-in variables. They all share the collection
    `Rollback-only PostgreSQL` (`DisableParallelization = true`).
  - There is no `xunit.runner.json` or `.runsettings`.
  - A test opens at most 2 connections: the owner plus 1 contender. Contenders are
    opened at `MatchPostgreSqlContentionScenarios.cs:36`,
    `TeamPostgreSqlContentionScenarios.cs:34`,
    `PostgreSqlLockContentionScenario.cs:23` and
    `InitialImportPostgreSqlScenarios.cs:94`.
  - Because the live tests are in one assembly, running assemblies in parallel
    cannot add sessions.

### Privileges compared with what the live tests need

- **Data:** EF reads, inserts and updates on the 12 legacy tables. These are covered
  by the grants.
- **Temp tables:** `ExternalIdentityAuditPostgreSqlTests` creates temp tables with
  `CREATE TEMP TABLE ... (LIKE <table> INCLUDING ALL)`, which needs SELECT on the
  source table and TEMPORARY on the database. Both are covered. The embedded script
  `docs/sql/phase-02-9g-external-identity-uniqueness.sql` and the EF migration SQL
  name only the 4 audit tables, and the test rewrites every one of those names to
  its `pg_temp` copy. So `LOCK TABLE` and `CREATE UNIQUE INDEX` run only on tables
  that `sportstats_app` owns, and no ownership of a permanent table is needed.
- **Monitoring:** `pg_locks` and `pg_blocking_pids` are used by the 4 contention
  scenarios and are available to every role. Advisory transaction locks need no
  grant.
- **Correction to "What the live tests need":** no live test issues
  `SELECT ... FOR UPDATE`. The only `FOR UPDATE` is in
  `EfCombinedIngestionSession.cs:47`, the canonical ingestion session, which the
  live tests never reach. This changes no grant.
- **Fixture guard:** `CompetitionPostgreSqlScenarios.ServerIdentitySql` checks
  superuser, CREATEDB, CREATEROLE, BYPASSRLS and `MEMBER` reachability of an elevated
  role. Contract check 4 runs the same membership test. `NOINHERIT` does not affect
  these checks.

### Contract

- It contains one `SELECT` with no side effects and reads no password catalog. It
  must run in a `READ ONLY` transaction (check 2). OVERALL passes only if exactly 12
  checks are present and all are true; a NULL result counts as a failure.
- Effective privileges are checked with `has_*_privilege`, which accounts for the
  rights `PUBLIC` already gives. Explicit ACL entries are compared in both
  directions across all ACL catalogs: there must be exactly 40 (36 table + 2 schema
  + 2 database), all granted by `sportstats_test` and none grantable. The count 40
  is correct: when the owner, who is also a superuser, grants, the owner is recorded
  as grantor.
- There is no check that the password is set, and that is correct: the only signal
  is in a catalog that this contract must not read. R5 proves it instead.

### Rollback

- The preconditions cover open sessions, memberships, ownership in every catalog,
  and dependencies anywhere in the cluster through `pg_shdepend`.
- It revokes exactly what the provision script granted, checks that no dependency
  remains, drops the role, and confirms the role is gone. Anything unexpected stops
  the script without changing anything.
- The ACL residue it describes (explicit ACLs equivalent to the defaults) is correct
  and harmless.

### Findings

| # | Severity | Finding | Disposition |
| --- | --- | --- | --- |
| F1 | Nit | Rollback: a new `sportstats_app` login between the open-session check and `DROP ROLE` is not blocked, because PostgreSQL does not refuse to drop a role that has sessions. | Accepted. This is a disposable target, the limit is 4, and the operator runs the rollback only when no tests are running. |
| F2 | Doc | The plan claims the live tests use `SELECT ... FOR UPDATE`; they do not (see above). | Corrected in this record; the grants are unchanged. |
| F3 | Prediction for R5 (likely) | `EfMigrationSafeguardRefusesLegacyDuplicatesWithoutRepair` and `StagedSafeguardRefusesLegacyDuplicatesWithoutRepair` will probably fail on this target for a reason unrelated to the role. The `ExternalIdentityUniqueness` migration is already applied, so `LIKE ... INCLUDING ALL` copies its unique indexes into the temp tables. The second duplicate insert would then raise `23505` before the audit's `RaiseException` is reached. | Not a privilege problem, and not fixed here. If it happens in R5, triage it separately. Do not widen grants for it. |

No defect blocks R3. **R2 verdict: the scripts are approved for R3 as reviewed.**
Running R3 still needs the user's separate approval, with the provision script's
SHA-256 pinned.

Not verified: none of the scripts has been parsed or executed by PostgreSQL. Their
first run is R3, then the contract.

## R3 record, 2026-12-11 (applied, approved)

The user approved R3 after a briefing on both roles. A first attempt stopped before
contacting the database because the Docker engine was not running. Nothing was
changed then.

**Target:** container `sportstats-pg-test` (image `postgres:17`, state running,
health healthy), database `sportstats_test`, server_version_num 170011.

**Provision:**
- Script `docs/sql/postgres-test-app-role-provision.sql`, from commit `f8f5cd5`.
- SHA-256 `43ab8364…9384` was checked twice: before the run and in the run command
  itself. The file has LF line endings and no BOM.
- It ran in one psql session inside the container as `sportstats_test`, with
  `psql -X -v ON_ERROR_STOP=1`, the script on stdin and no `-1`.
- Output: `BEGIN`, 3 × `SET`, `DO` (precondition), `CREATE ROLE`, 3 × `GRANT`,
  `DO` (postcondition), `COMMIT`. Exit code 0.
- This was the script's first parse by PostgreSQL.

**Contract:**
- Script `docs/sql/postgres-test-app-role-contract.sql`, SHA-256 `0880c612…3895`,
  checked immediately before the run.
- It ran inside the documented wrapper (`BEGIN TRANSACTION READ ONLY`,
  `SET LOCAL` of search_path, standard_conforming_strings, lock_timeout and
  statement_timeout, then `ROLLBACK`), with `psql -X -q -t -A -F '|' -v ON_ERROR_STOP=1`.
  Exit code 0.
- This was the contract's first parse by PostgreSQL.

**Result: PASS.** Checks 1–12 and OVERALL (99) are all `t`:

| Check | Observed |
| --- | --- |
| 1 target identity | database `sportstats_test`, 170011, not in recovery |
| 3 role attributes | role exists, connection limit 4, all attributes exact |
| 7 legacy tables | 12/12; failing and missing lists empty |
| 8 excluded tables | 6/6 with no privilege; failing and missing lists empty |
| 9 explicit ACL | exactly 40 entries; missing and extra lists empty |
| 11 ownership and RLS | 18 tables, all owned by `sportstats_test`, no RLS |
| 12 history | 5 rows, head `20261210212551_IndexedTextByteBounds` |

**State after R3:**
- `sportstats_app` exists with `PASSWORD NULL`, so it cannot log in yet.
- No other role, object, ownership, RLS, `PUBLIC` or server setting was changed.

**Next:**
- R4: the user sets the password with `\password sportstats_app` and keeps the
  connection string private.
- R5: the user runs the live tests and shares only the pass/fail counts and the
  names of failing tests.
- Rollback, if ever needed: `docs/sql/postgres-test-app-role-rollback.sql`
  (`5f5bd3f3…74c5`). It needs separate approval.

## R4/R5 record, 2026-12-11 (operator runs)

**R4:** the operator set the password in their own terminal with
`\password sportstats_app`, with no echo. Neither the password nor the
connection string entered the Tech Lead's shell or this record.

**R5 run 1:** 84 run, 84 failed. Every test failed at
`PostgreSqlTestDatabaseFixture.OpenAsync` (line 90).
- The container log showed 168 lines of `password authentication failed for user
  "sportstats_app"`, two per test, and no "no password assigned", "not permitted to
  log in" or "too many connections" entries.
- Cause: the password in the connection string did not match the one set in R4.
  This was an operator input issue (placeholder or PowerShell quoting). The role
  was not at fault.
- The port mapping was confirmed: `5432/tcp -> 127.0.0.1:55432`.

**R5 run 2:** 84 run, **4 passed, 80 failed**, 0 skipped. Every test passed the
fixture's connection and server identity guard. **No `42501` permission error
occurred.**

| Count | Failure | Cause |
| --- | --- | --- |
| 51 | `requires an existing football Sport` or `Existing football sport required` (Competition, Season, Team, Match, and their contention scenarios) | The target holds no `platform.sports` row with `Code = 'football'`. The tests refuse, by design, to insert one. |
| 27 | `Sequence contains no elements` at the `Sports ... Code == "football"` lookup (MatchMetadataEvaluation, InitialImport, InitialImportOwner) | Same cause. |
| 2 | `23505` on `competition_external_ids_..._idx1` (`EfMigrationSafeguardRefusesLegacyDuplicatesWithoutRepair`, `StagedSafeguardRefusesLegacyDuplicatesWithoutRepair`) | Exactly the R2 F3 prediction: `LIKE ... INCLUDING ALL` copies the unique index that is already applied. This is test design versus target state, not a privilege problem. |

**The 4 that passed:** the 3 other `ExternalIdentityAuditPostgreSqlTests` and
`PostgreSqlLockContentionTests`. These runs exercised, under `sportstats_app`:
the fixture guard, temp tables built with `LIKE ... INCLUDING ALL`, `LOCK TABLE`
and `CREATE UNIQUE INDEX` on `pg_temp` copies, advisory transaction locks with a
second session, `pg_locks`/`pg_blocking_pids`, and the never-commit rollback.

**Not yet exercised:** EF writes to the 12 legacy tables. Every one of those tests
stopped at the missing-sport precondition before writing. The grants for EF
writes therefore stay unverified at runtime.

**Next:** the target needs one reference row in `platform.sports` with code
`football`. This is a permanent data change on the target, so it needs its own
reviewed script and user approval.

## S1: football sport reference row (plan and offline review, 2026-12-11)

**Need:** 78 of the 80 R5 failures stop at the lookup of `platform.sports` with
`Code = 'football'`. The tests refuse to insert that row themselves (for example
`CompetitionPostgreSqlScenarios.cs:63-64`). No migration seeds it: there is no
`HasData` and no `InsertData`.

**Scripts:** ASCII, LF, no BOM, no tabs. Neither has been run.

| File | SHA-256 |
| --- | --- |
| `docs/sql/postgres-test-football-sport-seed.sql` | `90ff854a243272e902ff82075b33863e8973f4357dcbfca91a13f0d74bd02d18` |
| `docs/sql/postgres-test-football-sport-rollback.sql` | `be4247b183925e977f8fdd9733ca3d2dbd37156a39fe605dcc1ac60dcf17a463` |

**What the seed does:** it runs as `sportstats_test` in one transaction that
commits.
- Precondition: the database, the operator identity and superuser status, PG17,
  history of 5 rows with head `20261210212551_IndexedTextByteBounds`,
  `platform.sports` empty, and `platform.competitions` empty.
- It inserts exactly one row:
  `('015ba232-2a08-448f-a70d-02f3277d1b4e', 'football', 'Football')`.
- Postcondition: the table holds exactly that row.
- It changes nothing else.

**What the rollback does:** it runs only if the table holds exactly the seeded row
and `platform.competitions` is empty. It deletes that row by Id and checks that
the table is empty again.

### Review, offline (Tech Lead)

- **Schema fit.**
  - The columns `"Id"` uuid, `"Code"` text and `"Name"` text are all
    NOT NULL (InitialCreate).
  - `'football'` is 8 bytes, inside `CK_sports_Code_bytes` (1..32).
  - `IX_sports_Code` is unique, and the empty-table precondition rules out a
    conflict.
  - `"Id"` has `ValueGeneratedNever`, so a fixed client-side UUID matches how
    EF writes this table.
- **What the tests need.**
  - Every live lookup uses only `Code == "football"` with `Single` or
    `SingleOrDefault`, so exactly one row is required, and the seed guarantees
    it.
  - The name is never asserted by the live tests. `Football` matches the API
    contract example in `CompetitionApiTests.cs:46`.
  - The Competition scenario also requires an unoccupied football/PL scope
    (`CompetitionPostgreSqlScenarios.cs:65-66`). The precondition that
    `platform.competitions` is empty guarantees it.
- **References.** The only foreign key to `platform.sports` is
  `FK_competitions_sports_SportId` (ON DELETE RESTRICT). The rollback requires
  `platform.competitions` to be empty, so its DELETE cannot be blocked and
  cannot cascade. Live tests never commit, so test runs leave no competitions
  behind.
- **Privileges.** The seed runs as the owner and superuser, so it needs no grant.
  `sportstats_app` keeps no DELETE right, so only the operator can remove the row.
- **Contracts.** No R3 or F3 contract check asserts table contents, so the seed
  does not affect them. The 4D "all app tables empty" observation becomes
  "`platform.sports`: 1 row".
- **Findings:** none blocking. **Verdict: approved for execution as reviewed.**
  Running the seed still needs the user's separate approval, with the seed's hash
  pinned.

**Not verified:** neither script has been parsed or executed by PostgreSQL yet.

### S1 execution record, 2026-12-11 (approved)

- **Before the run:** the container was running and healthy. The seed's SHA-256
  `90ff854a…2d18` was checked in the run command itself.
- **The run:** one psql session in the container as `sportstats_test`, with
  `psql -X -v ON_ERROR_STOP=1` and the script on stdin. Output: `BEGIN`,
  3 × `SET`, `DO` (precondition), `INSERT 0 1`, `DO` (postcondition), `COMMIT`.
  Exit code 0. This was the script's first parse by PostgreSQL.
- **Read-only check:** `platform.sports` holds exactly
  `015ba232-2a08-448f-a70d-02f3277d1b4e | football | Football`, and
  `platform.competitions` has 0 rows.
- **Role contract rerun:** read-only, hash `0880c612…3895` checked. Checks 1–12
  and OVERALL are all `t`, so the role, its grants, ownership and history are
  unchanged.
- **Next:** the operator reruns R5.

## R5 run 3 record, 2026-12-11 (after S1)

**Result:** 84 run, **74 passed, 10 failed**, 0 skipped. **No `42501` permission
error occurred.** The grants are confirmed at runtime for EF reads, inserts and
updates on the legacy tables, the contention scenarios, savepoints, and the
never-commit rollback.

All 10 failures are `23505` on the unique identity indexes:

| Tests | Index |
| --- | --- |
| `TeamPersistencePostgreSqlTests.RejectsDuplicateMappingsWithoutWrites`, `...RejectsAmbiguousMappingsWithoutWrites` | `UX_team_external_ids_identity` |
| `MatchPersistencePostgreSqlTests.RejectsDuplicateMappingsWithoutWrites`, `...RejectsAmbiguousMappingsWithoutWrites` | `UX_match_external_ids_identity` |
| `MatchMetadataEvaluationPostgreSqlTests.DuplicateMappingsAreRejected`, `...AmbiguousMappingsAreRejected` | `UX_match_external_ids_identity` |
| `InitialImportPostgreSqlTests.DuplicateMappingsFailClosed`, `...AmbiguousMappingsFailClosed` | `UX_match_external_ids_identity` |
| `ExternalIdentityAuditPostgreSqlTests.EfMigrationSafeguardRefusesLegacyDuplicatesWithoutRepair`, `StagedSafeguardRefusesLegacyDuplicatesWithoutRepair` | copied `..._idx1` on the temp copy (R2 F3) |

**Cause: the tests are out of date with the schema.**
- These scenarios seed two mapping rows with the same
  (ProviderKey, IdentityScope, ExternalId) into the permanent tables, to check that
  the resolver rejects duplicate or ambiguous mappings (for example
  `TeamPostgreSqlScenarios.cs:58-68`).
- They were written on 2026-10-15 (`4c1e824`), before
  `20261019102703_ExternalIdentityUniqueness` (`92c681c`, 2026-10-19) added the
  unique indexes.
- The database now rejects that setup data itself, which is the guarantee the
  migration was meant to add.

Neither the role nor the seed caused these failures. Fixing them means changing
the tests, which needs a separate, user-approved plan. No grant or schema change
is indicated.

**Operator note:** the password was pasted into the session transcript. It was not
copied into any record. The operator should rotate it with
`\password sportstats_app`.

## R6 record, 2026-12-11: live suite green, role contradiction resolved

**Result:** the operator's live run after `b4d2778` (live-test identity-uniqueness
alignment): `Category=PostgreSQLLive`, **84 run, 84 passed, 0 failed, 0 skipped**
(13.1 s). The run used login role `sportstats_app` on `sportstats_test`, through the
unchanged fixture guards (opt-in, database and role names, non-pooled, server identity
checks, never commit).

**What this confirms**
- The least-privilege grants (decision D2(a)) cover the whole live suite: no `42501`
  in runs 2, 3 or 4. No grant was widened at any point.
- R2 F3 (the 2 `*RefusesLegacyDuplicatesWithoutRepair` tests) is closed by T2 in
  `docs/live-test-identity-uniqueness-plan.md`.
- The 8 stale duplicate and ambiguous mapping tests are closed by T1 of the same plan.

**4B/4D role contradiction: resolved.**
- The fixtures require login role `sportstats_app`, but the 4B audit and the 4D
  review found only the superuser owner `sportstats_test` on the disposable target,
  so every live test failed closed.
- After R3 (provision plus contract PASS), R4 (password set by the operator), S1
  (football sport seed) and this run, the target has the role the fixtures require,
  and the full live suite runs under it.
- The 4B and 4D documents are kept unchanged as historical records; this entry
  supersedes their "fixtures cannot run" finding.

**Target state, unchanged since S1:**
- role `sportstats_app` (contract per R3)
- one `platform.sports` row (`football`)
- migration head `20261210212551_IndexedTextByteBounds`

Every live test rolls back, so no test data persists.

**Phase status:** R1-R6 are complete.
