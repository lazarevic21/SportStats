# Recent Form Priority 5: controlled live capture and manual ingestion plan

Date: 2026-12-13. Worktree `.local/complete-standings`, branch `phase/complete-standings`, HEAD `a764976`.
Status 2026-12-17: **P5-0 to P5-9 are done.** The P5-8 and P5-9 records are at the end of this document; the P5-9 steps are in
`docs/recent-form-priority-5-p5-9-runbook.md`. The status below is the original one, kept as written.

Original status: **P5-0 decisions recorded 2026-12-13 (see "P5-0 record" at the end): D-P5-1..8 all (a), D-P5-4 trial values
accepted, provisional flag (a). P5-1 is defined but not started; it needs the user's separate go-ahead.** This document
authorizes nothing by itself. Every phase below
stops for the user's approval. No code, script, role, grant, database or gate has changed while writing it.

Inputs:
- `docs/recent-form-delivery-plan.md` (Priority 0 policy table; Priority 5 and 6 rows; "Transaction, corrections and
  source ordering"; "Query and public gate")
- `docs/recent-form-priority-4-runtime-verification-plan.md` (D-P4-1..4, P4-6 record)
- `docs/recent-form-priority-4a-runtime-readiness.md`
- `docs/postgres-test-app-role-plan.md` (R1-R6)
- `docs/provider-validation.md`, `docs/football-data-client.md`, `docs/api-validation.md`, `docs/phase-01-summary.md`
- `docs/recent-form-priority-2-writer.md`, `docs/recent-form-priority-3-reader.md`
- `docs/phase-02-9g-initial-import.md` (the create-only bootstrap tool)

## Credential rule (binding for every phase)

- Every credential is set **only by the user, in the user's own terminal session**. That includes database passwords
  (owner, ingestion role, reader role) and `FootballData__ApiToken`.
- Passwords are set with psql's `\password <role>`, never with `ALTER ROLE ... PASSWORD '...'`. That form can reach
  shell history and server logs.
- The Tech Lead and subagents never ask for, generate, print, store or commit a credential or a connection string.
  No connection string appears in a command, a file, a script, a commit or a report.
- A command that needs a credential is run by the user. Only counts, outcome codes, check names and hashes are shared
  back.
- `sportstats_app` had its password changed by the user before this plan was written (confirmed 2026-12-13).

## 1. Goal

Do **one** controlled live capture of Premier League 2026/27 (provider competition 2021, season 2502, query year
2026) and **one** manual ingestion that really commits. The target is a non-production PostgreSQL database that is
not `sportstats_test`. Then show, read-only and from a fresh session, that:
- the commit is durable and complete: one batch, generation 1, a current checkpoint, 20 participants and 380 fixtures
- standings reconcile
- provenance is recorded
- the reader returns what the calculator computes

Public Recent Form stays `unavailable` / `match_coverage_unverified`.

**Not in scope:**
- opening any public gate: `EfCombinedIngestionWriter.ApplyAsync`, `EfRecentFormReader.ReadAsync`,
  `EfInitialImportStore.ApplyAsync`, DI registrations, API endpoints
- public Recent Form activation, polling, scheduling or any second capture (Priority 6)
- corrections, freshness expiry handling, outage handling, cache (Priority 6)
- production targets, production roles, deployment
- the P4-C performance matrix (still deferred under D-P4-4)
- any change to `sportstats_test`, `sportstats_app`, the live-test fixtures or the `NeverCommitInterceptor`
- untrusted artifact admission (stays disabled)

## 2. What is already settled

| Item | Status | Evidence |
| --- | --- | --- |
| Priorities 1-3 (model, disabled writer, disabled reader) | Done, offline | Priority 1-3 docs |
| Priority 4 runtime verification | Done within D-P4-1 (a), never committed: 102/102 live | P4 plan, P4-4 and P4-6 records |
| Migration head | `20261210212551_IndexedTextByteBounds`, 5 history rows on `sportstats_test` | P4-2 record; F3 plan |
| Full baseline script to head | `baseline-to-20261210212551.sql`, SHA-256 `c61d71d9edea712c9bb5e19464e37ac56f1327ca7beaa4d11ab7c376d58469c5` (generated with BOM) | `recent-form-f3-index-text-bounds-plan.md:201-204` |
| Test access | `sportstats_app` with P4-2 grants; password changed by the user on 2026-12-13 | P4-2 record; this plan |
| Offline baseline today | Release build 0 warnings / 0 errors; unit 1819 passed; integration (`Category!=PostgreSQLLive`) 355 passed; 0 failed | Run 2026-12-13 for this plan, both DB variables unset |

**Still unverified (P4-6):**
- visibility after a real COMMIT
- stale rejection after another session's committed publication
- `CommitUnknown` recovery after a lost COMMIT response
- durable state across connections and restarts

There is no cache.

## 3. Facts from the code that shape the design

All paths are relative to the worktree. Every line was checked by the Tech Lead.

### F1. Entry points that can commit

- **The public combined writer always throws.** `EfCombinedIngestionWriter.ApplySafetyVerified => false`
  (`src/SportStats.Infrastructure/Persistence/CombinedIngestion/EfCombinedIngestionWriter.cs:8`). `ApplyAsync` throws
  (`:14`).
- **The only real commit path is internal:**
  - `CombinedIngestionOperation` is `internal static` (`CombinedIngestionOperation.cs:13`). Its signature is
    `ExecuteAsync(ICombinedIngestionSession, CombinedIngestionRequest, CombinedIngestionApprovedEvidence?, ...)`
    (`:18-20`).
  - It runs with `EfCombinedIngestionSession`, which is `internal sealed` (`EfCombinedIngestionSession.cs:15`). That
    session begins a ReadCommitted transaction (`:27`), takes the football advisory lock and then the state row
    `FOR UPDATE` (`:37-47`), and commits in `CommitAsync` (`:205-208`). It has **no target or role guard of its own**.
- **Approved evidence is required.** If it is null, the operation returns `Rejected` with
  `source_authority_unavailable` (`CombinedIngestionOperation.cs:29`). `CombinedIngestionApprovedEvidence` is internal
  and has **no production producer** (`CombinedIngestionSession.cs:16-20`).
- **The request carries raw JSON.** `CombinedIngestionRequest(StateId, BatchId, IdempotencyKey, BaselineGeneration,
  MatchesJson, MatchCapture, StandingsJson, StandingsCapture)` is public
  (`src/SportStats.Application/Football/Ingestion/CombinedIngestionContracts.cs:4-6`). It takes **raw** provider JSON,
  bounded and sanitized inside the operation.
- **`InternalsVisibleTo` exists for three assemblies, not one:** `SportStats.UnitTests`, `SportStats.IntegrationTests`
  and `SportStats.InitialImport.Verification` (`src/SportStats.Infrastructure/Properties/AssemblyInfo.cs:3-5`). There
  is no csproj alternative.
- **What an operator tool would need.** A new tool (for example `tools/SportStats.ControlledIngestion`) reaches these
  types only with a new line `[assembly: InternalsVisibleTo("SportStats.ControlledIngestion")]` in that
  `AssemblyInfo.cs`. That file compiles into the production Infrastructure assembly, so **this is a production-code
  change**. It is small and grants visibility only. It changes no behaviour and opens no gate.
- **The P4 tests never called the real commit.** `CommitProbeSession.CommitAsync` never calls the inner commit, and
  `DisposeAsync` rolls back (`tests/SportStats.IntegrationTests/RecentFormPostgreSqlScenarios.cs:706-726`). So the real
  `CommitAsync` has **never** run on PostgreSQL.

### F2. What the capture path produces today

| Component | Assembly / visibility | Input -> output |
| --- | --- | --- |
| `FootballDataClient` | Infrastructure, public | competition code (+ season) -> `FootballDataResponse` (raw JSON + metadata) |
| `FootballDataStandingsNormalizer` | Infrastructure, public | JSON, query year, retrieval time -> `NormalizedStandings` |
| `SourcePreservingMatchProjection` | Application, public static | JSON, `SourceCaptureMetadata` -> `SourcePreservingMatches` |
| `CoverageValidator` | Application, public static | `CoverageRequest` -> `CoverageValidation` |
| `ObservationArtifactV2Codec` | ProviderValidation tool | untrusted, no canonical IDs; used only by tests |
| `ProviderValidation --standings` / `--matches` | tool | one request each; mutually exclusive in one run |
| `--artifact-output` | tool | writes the **v1** `ReconciliationArtifactCodec`, not V2 (`tools/SportStats.ProviderValidation/MatchValidationRunner.cs:58-59`). No raw payload. |

**There is no in-process path today from capture to a committed ingestion.** Gaps:
- **G1. Raw JSON is not kept.** The combined request needs raw JSON, but the tool's artifacts discard it by design. So
  an artifact can never feed the writer. Capture and ingestion must happen in one process, with the JSON held in
  memory only.
- **G2. No `CoverageRequest` builder.** Nothing builds the coverage request from the capture plus the database
  mappings: manifest, snapshot, 380 observations with canonical IDs, provenance with every `*Verified` flag, and
  freshness.
- **G3. No `CombinedIngestionApprovedEvidence` producer.** It needs a policy version, manifest version, cutoff meaning
  `observation-as-of` (`EfRecentFormReader.cs:11`), an expiry, and the exact canonical version
  `state:{id:N}:generation:{n+1}` (`CombinedIngestionOperation.cs:15,160`).
- **G4. No production code creates the `season_ingestion_state` row.** Only tests construct one
  (`tests/SportStats.IntegrationTests/RecentFormSyntheticScopeTests.cs:40`). Without it the operation rejects with
  `ingestion_state_missing` (`CombinedIngestionOperation.cs:60`).
- **G5. No read-only recovery lookup.** `FindBatchAsync` requires the write locks (`EfCombinedIngestionSession.cs:50-54`).
  So recovery after `CommitUnknown` needs a separate plain `SELECT` by `(StateId, IdempotencyKey)`.
- **G6. Untrusted admission stays disabled.** `AdmissionEnabled => false`
  (`tools/SportStats.ProviderValidation/EvidenceAdmission.cs:63`); `AuthorizesPublicRecentForm => false`
  (`src/SportStats.Application/Football/CanonicalCoverage/CoverageContracts.cs:64`). The delivery plan keeps it
  disabled (`recent-form-delivery-plan.md:25-26,36-38`).

### F3. Canonical identities on an empty target

- **The combined writer cannot create identities.** It needs exactly 20 participants, 380 match mappings and the season
  mapping. Otherwise it rejects with `canonical_mappings_incomplete_or_conflicting` (`CombinedIngestionOperation.cs:207-213`).
- **The create-only bootstrap is InitialImport** (`docs/phase-02-9g-initial-import.md`).
  - `EfInitialImportStore` creates competition, season, teams, memberships, matches and their external mappings, in
    that order, insert-only.
  - It needs exactly one existing `football` sport row (`src/SportStats.Infrastructure/Persistence/InitialImport/EfInitialImportStore.cs:24-25`).
  - It plans with the existing identity resolution. The rule "never guess from names" is in
    `IdentityResolutionContracts.cs:102-103`, and "no ID is synthesized" in `CoverageContracts.cs:25`.
- **InitialImport has its own closed gate**, a third one: `ApplySafetyVerified => false` (`EfInitialImportStore.cs:19`).
  `ApplyAsync` throws (`:54`), and the CLI hard-codes apply off (`tools/SportStats.InitialImport/Program.cs:12,18`). An
  internal seam `ApplyForSafetyVerificationAsync` exists (`:59`).
- **Its target is pinned to the test database, in production code.** `VerifyTargetAsync` requires database
  `sportstats_test`, user `sportstats_app`, no pooling and no enlist (`EfInitialImportStore.cs:195`), and checks the
  same on the server (`:207-212`). The CLI has the same pin
  (`tools/SportStats.InitialImport/ImportDatabaseConfiguration.cs:13`). **On any other database the bootstrap cannot
  run without a production-code change.**
- **Its status allowlist is stricter than the combined writer's.** It accepts only `TIMED` with both scores null, or
  `FINISHED` with both scores, and `score.duration` must be `REGULAR` for every match
  (`src/SportStats.Application/Football/InitialImport/InitialImportValidator.cs:40-49`). Any SCHEDULED, POSTPONED,
  SUSPENDED, CANCELLED, IN_PLAY or PAUSED fixture fails the whole bootstrap.
- **It fetches without a season parameter.** InitialImport makes 3 requests (competition, teams, matches), spaced 7 s
  apart (`InitialImportFetcher.cs:15-24`). That is the provider's current season.
- **Route.** InitialImport bootstrap first (identities and mappings), then the state row (G4), then the combined
  writer. The delivery plan keeps InitialImport create-only and forbids turning it into a synchronization writer
  (`recent-form-delivery-plan.md:146-148`).

### F4. Provider requests

- **Endpoints.** `GET /v4/competitions/PL/standings?season=2026` and `GET /v4/competitions/PL/matches?season=2026`
  (`src/SportStats.Infrastructure/FootballData/FootballDataClient.cs:47,56`). InitialImport adds `GET /v4/competitions/PL`,
  `/teams` and `/matches` with no season.
- **Header and URL.** `X-Auth-Token`, set per request. The origin is fixed. Factory logging is removed and headers are
  redacted (`football-data-client.md:28-31`).
- **Failures.** There is one attempt per call. `429` maps to `RateLimited` and keeps `Retry-After`. Nothing sleeps or
  retries (`football-data-client.md:33-41`). The timeout defaults to 30 s.
- **Spacing.** 7 s is the tools' local default and minimum (`tools/SportStats.ProviderValidation/ValidationOptions.cs:4,49`;
  `InitialImportFetcher.cs:24`). **It is not a provider limit.**
- **The free-plan rate limit is UNVERIFIED in this repository.** "Exact request quotas, rate-limit headers, throttling
  behavior, and error response contracts were also not validated" (`api-validation.md:77`; also `phase-01-summary.md:21`).
- **Request count.** One full run needs **5 requests**: 3 for InitialImport, plus 2 for the combined capture (standings
  and matches with `season=2026`). A dry run plus the committed run is 10 requests in two separate windows.
- *Update 2026-12-15: the provider documents 10 requests per minute for the free plan. See "P5-5 decisions and tool fix".*

### F5. Mid-season reality on capture day

The last recorded observation was 380 fixtures: 80 FINISHED and 300 TIMED (`api-validation.md:21-23`). It is from
October. The mix in December is unknown. How each case is treated today:

| Case | InitialImport bootstrap | Projection / `ValidateSource` | CoverageValidator |
| --- | --- | --- | --- |
| FINISHED with scores, REGULAR | accepted | accepted | counted, if kickoff <= cutoff |
| TIMED, null scores | accepted | accepted | excluded from results, allowed |
| SCHEDULED (no time yet) | **blocks** | accepted | allowed |
| POSTPONED, null scores | **blocks** | accepted | allowed |
| SUSPENDED / CANCELLED, null scores | **blocks** | accepted | allowed |
| IN_PLAY / PAUSED with live scores | **blocks** | accepted | **blocks**: `unfinished_fields_conflict` (`CoverageValidator.cs:119-123`) |
| AWARDED or unknown status | **blocks** | **blocks**: Unsupported (`SourcePreservingMatchProjection.cs:114,121`; `CombinedIngestionOperation.cs:164-172`) | **blocks**: `status_unverified` (`CoverageValidator.cs:116-117`) |
| `group` key missing (not explicit null) | n/a | **blocks** (`CombinedIngestionOperation.cs:168`) | n/a |
| duration other than REGULAR | **blocks** | FINISHED: blocks | `finished_fields_conflict` |
| Rescheduled fixture (new kickoff, same ID) | accepted if TIMED and within season dates | accepted | allowed |
| Point deduction | n/a | n/a | points are **not compared**; only P/W/D/L/GF/GA/GD reconcile (`CoverageValidator.cs:141-143`; `CoverageContracts.cs:40-41`). `PointsAuthority` stays `unverified` (`StandingsContracts.cs:35`). |
| Standings that include a live match | n/a | n/a | P/W/D/L will not reconcile, so it blocks |

This table describes the code **today**. D-P5-8 changes the policy for SCHEDULED, POSTPONED, SUSPENDED and CANCELLED;
see section 4a.

Three more facts:
- **The canonical status merges SCHEDULED and TIMED.** Both map to `FootballMatchStatus.Scheduled`, in the writer
  (`CombinedIngestionOperation.cs:293-296`) and in the domain enum (`src/SportStats.Domain/Football/FootballMatchStatus.cs:3`).
  Neither `matches` nor `match_versions` stores the provider token. `match_versions.Status` is an integer enum
  (`CanonicalPersistenceConfiguration.cs:65`).
- **The batch evidence does keep the token.** The stored `MatchObservation` is the serialized source-preserving
  projection (`CombinedIngestionCapture.cs:44`), and the projection keeps `SCHEDULED` and `TIMED` as distinct values
  (`SourcePreservingMatchProjection.cs:114`).
- **A missing `utcDate` already fails closed.** The bootstrap normalizer throws on a missing or invalid `match.utcDate`
  (`src/SportStats.Infrastructure/FootballData/FootballDataNormalizer.cs:140`). CoverageValidator adds
  `kickoff_unverified` for any fixture without a UTC kickoff (`CoverageValidator.cs:115`).

Two more constraints:
- **Freshness.** The capture-to-verification age must be at most 5 minutes (`CoverageContracts.cs:17`;
  `CoverageValidator.cs:51`). That is the offline default, not an approved policy.
- **Blockers for 13 December 2026 onwards.** Any match in play, and any POSTPONED, SCHEDULED, SUSPENDED or CANCELLED
  fixture at bootstrap. The run window must avoid live matches. Whether postponed or SCHEDULED fixtures exist is
  unknown until the dry run.

### F6. What reads will return

- **`ReadCoreAsync`** is internal (`EfRecentFormReader.cs:21-22`). It takes an explicit `RecentFormReadPolicy`, with
  cutoff meaning `observation-as-of`, and an explicit UTC `evaluatedAtUtc`. It needs a checkpoint that is Complete,
  Reconciled and 380-member, with `VerifiedAtUtc <= evaluatedAtUtc < ExpiresAtUtc` (`:76-79`).
- **Expiry.** After expiry it reports `CoverageVerified = false`. So a P5-7 check after expiry must pass an
  `evaluatedAtUtc` inside the window and record that it did.
- **Public standings** (`GET /api/seasons/{seasonId}/standings`) show the latest snapshot, with `Coverage`,
  `Freshness` and `PointsAuthority` all `"unverified"` (`StandingsContracts.cs:35-37`).
- **Recent Form on every row** is hard-coded `("unavailable", "match_coverage_unverified", null)`
  (`StandingsContracts.cs:24`). There is no separate recent-form endpoint.

### F7. Why not `sportstats_test`

- **The fixture guard** pins database `sportstats_test` and user `sportstats_app`
  (`tests/SportStats.IntegrationTests/PostgreSqlTestDatabaseFixture.cs:100-106`). It "does not ... clean up committed
  data" (`:13-14`).
- **The live write scenarios refuse an occupied PL scope**, for example `CompetitionPostgreSqlScenarios.cs:65-66`,
  `InitialImportPostgreSqlScenarios.cs:28` and `RecentFormPostgreSqlScenarios.cs:87-88`.
- **They insert the real provider IDs**: competition 2021, season 2502, teams 57/65, match 560542
  (`InitialImportPostgreSqlScenarios.cs:29-33`; `RecentFormSyntheticScope.cs:116-125`). A committed real import would
  collide on the external-identity unique indexes.
- **Result.** Committing real data there breaks the never-commit live suite permanently, unless someone deletes data,
  and nothing has DELETE.

## 4. Decisions for the user

Answer each with a letter. The recommended option is listed first.

**D-P5-1. Commit target. Recommended: (a).**
- **(a) A new dedicated database, `sportstats_ingest_trial`, in the existing `sportstats-pg-test` container.**
  - **Owner:** the existing superuser `sportstats_test`, used only by the user for create, migrate, provision and drop.
    The tool never connects as it.
  - **After creating it:** `REVOKE ALL ON DATABASE ... FROM PUBLIC`.
  - **Migration:** regenerate `0 -> 20261210212551` offline, strip the BOM, and compare it with the pinned F3 baseline
    hash (`c61d71d9…69c5`, generated with BOM). Then apply it once with
    `psql -X -q -v ON_ERROR_STOP=1`. The script is non-idempotent.
  - **Then:** seed the `football` sport row with a retargeted copy of the seed script, and run a new read-only catalog
    contract (history 5 rows, head, 18 tables, owner).
  - **Approvals:** create, migrate, seed and drop are **four separate approvals**.
  - **Cost:** new retargeted scripts, because the existing ones hard-code `sportstats_test`. The InitialImport target
    pin also needs a production change (see D-P5-3).
- **(b) `sportstats_test` itself.** Rejected. It breaks the never-commit live suite (F7). It also mixes real data into
  the database whose guard means "nothing here is ever committed".
- **(c) A second container, with a database also named `sportstats_test` and a role `sportstats_app`.** This passes
  the existing pins with no production change. Not recommended: it defeats the name-based guard. A mis-set connection
  string could then point the live suite at real data, or the tool at the test database, and neither would notice.

**D-P5-2. Database roles. Recommended: (a).**
- **(a) Two new roles on the trial database only, plus the existing owner for DDL.** `sportstats_app` is not used on
  the trial database.
  - **`sportstats_ingest`:**
    - Attributes: `LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT CONNECTION LIMIT 2
      PASSWORD NULL`. The user sets the password with `\password`.
    - Database and schemas: `CONNECT` on the database; `USAGE` on `platform` and `football`.
    - `SELECT` on `platform.sports`.
    - `SELECT, INSERT` on `platform.competitions`, `competition_external_ids`, `seasons`, `season_external_ids`, and on
      `football.teams`, `team_external_ids`, `season_teams`, `matches`, `match_external_ids`, `standing_snapshots`,
      `standing_rows`, `ingestion_batches`, `match_versions`, `checkpoint_matches`, `coverage_checkpoints`,
      `season_ingestion_state`.
    - Column `UPDATE` on `season_ingestion_state("Generation", "CurrentCheckpointId", "ManifestBaselineId")`.
    - Column `UPDATE` on `coverage_checkpoints("InvalidatedAtUtc", "InvalidationReason", "SuccessorId")`.
    - Nothing else. No table-level `UPDATE`; no `DELETE`, `TRUNCATE`, `REFERENCES`, `TRIGGER`, `MAINTAIN` or
      `TEMPORARY`. No `CREATE` on the database or schemas. Owns nothing. No `__EFMigrationsHistory` access. No default
      privileges.
    - The column list is the one pinned and derived in P4-1. P5-1 re-derives it from the code (update statements in
      `src`, `state.Advance`) and records the derivation.
  - **`sportstats_trial_reader`:** the same attributes with `CONNECTION LIMIT 2`. `CONNECT`, `USAGE`, and `SELECT` only
    on the relations the reader and the P5-7 checks read. It is used for every P5-7 check and every `CommitUnknown`
    lookup, so verification cannot write.
  - **Scripts:** delivered as `docs/sql/p5-*.sql` (exact list in "P5-1 scope") in the R2/R3
    and P4-1 pattern: precondition DO, change, postcondition DO, read-only contract, exact rollback. They are ASCII and
    LF, with hashes pinned in this document and rechecked before each run.
  - **Cost:** two roles and their scripts.
- **(b) One ingestion role only; P5-7 reads with it.** Cheaper, but verification would run with write privileges.
- No superuser application path in either option. The tool refuses a superuser session (D-P5-3).

**D-P5-3. Committing route. Recommended: (a).**
- **(a) A new operator-only console tool, `tools/SportStats.ControlledIngestion`.** It captures and ingests in **one
  process**; raw JSON is held only in memory.
  - **Modes:**
    - `--preview`: the default, no writes
    - `--bootstrap --commit`
    - `--ingest --commit`
    - `--lookup`: read-only
  - **Every `--commit` asks for a typed phrase**, for example `COMMIT PL 2026 TRIAL`. Redirected input is refused,
    following the InitialImport pattern (`tools/SportStats.InitialImport/Program.cs:48-49`).
  - **Production code changes**, the minimum, each shown in its own diff:
    1. One line `[assembly: InternalsVisibleTo("SportStats.ControlledIngestion")]` in
       `src/SportStats.Infrastructure/Properties/AssemblyInfo.cs`.
    2. A target-identity parameter for InitialImport's `VerifyTargetAsync`, reachable **only** through the internal
       `ApplyForSafetyVerificationAsync` / `PreviewAsync` path. The public `ApplyAsync` keeps
       `ApplySafetyVerified => false` and the existing `sportstats_test` pin. The new parameter accepts only the exact
       trial database and role, and still rejects superuser, elevated membership, pooling and enlist.
  - **New code in the tool only**, offline-tested in P5-4:
    - the `CoverageRequest` and approved-evidence builder (G2, G3)
    - the state-row creation (G4)
    - the read-only lookup (G5)
  - **Unchanged:** `EfCombinedIngestionWriter.ApplyAsync`, `EfRecentFormReader.ReadAsync`,
    `EfInitialImportStore.ApplyAsync`, every `*SafetyVerified` marker, the API DI registrations and endpoints, and the
    test fixtures.
  - **Cost:** two production changes, both visibility or parameterization, needing review. And a new tool.
- **(b) Capture to an artifact, then import it.** **Violates the delivery plan** (`recent-form-delivery-plan.md:25-26,36-38`):
  file admission stays disabled, and artifacts drop raw JSON (G1), so the writer cannot consume them. It would need an
  admission path and an authority source that do not exist. Rejected.
- **(c) Extend `tools/SportStats.InitialImport` to also ingest.** Not recommended. It mixes the create-only bootstrap
  with the synchronization writer, which the delivery plan forbids (`:146-148`).

**D-P5-4. Priority 0 policies needed before any real write.** None is recorded as decided in any document. Each row of
the delivery plan's policy table (`recent-form-delivery-plan.md:182-192`) is **open**. Recommended values, scoped to
this one trial only:

| Policy | Status | Recommended value for P5 | Blocks |
| --- | --- | --- | --- |
| Source authority | Open (`:186`) | The user-approved, first-party, in-process capture by this tool (`:28-30`) is the source authority for this trial. It accepts football-data.org v4, the profile 2021/2502/2026 TOTAL/REGULAR_SEASON/null group, and full-time REGULAR scores. `PolicyVersion = "p5-trial-1"`. Not valid for public activation. | G3 evidence; P5-6 |
| Bootstrap manifest approval | Open (`:186`, `:93-101`) | The manifest is the 20 teams and 380 directed fixtures from the P5-6 bootstrap capture, accepted only if each of the 380 directed pairs appears exactly once. The tool prints the counts and the manifest digest, and the user approves them at the commit prompt. `ManifestVersion = "pl-2026-27-m1"`. | P5-6 bootstrap |
| Verified-negative and null semantics | **Decided by D-P5-8** (section 4a) | SCHEDULED, TIMED and POSTPONED with both scores null are legitimate; scores are stored as canonical null, never zero. FINISHED needs both scores and REGULAR duration. IN_PLAY, PAUSED, SUSPENDED, CANCELLED, AWARDED and unknown statuses stop the run. | P5-4 (I1); P5-5/P5-6 |
| Cutoff, freshness, expiry | Open (`:188`) | Cutoff meaning `observation-as-of`; cutoff = the earlier of the two capture completions. Maximum verification age 5 minutes, the existing default, adopted for the trial only. Expiry = `VerifiedAtUtc` + 24 hours, so P5-7 runs inside the window. Exact definitions: "Freshness and expiry definitions" in the P5-0 record. Not a runtime freshness policy. | G3; P5-7 timing |
| Correction authority | Open (`:189`) | None for P5. One batch only. Any adverse evidence, invalidation-only outcome or second batch is out of scope, and the run stops. | nothing in P5; Priority 6 |
| Retention | Open (`:190`) | Keep the trial database and its single batch until a separate drop approval. No automatic deletion, no polling. | P5-8 cleanup |

**D-P5-5. Close the commit gaps first? Recommended: (a).**
- **(a) Yes: P5-3, a commit-allowed synthetic run before any real data.**
  - **Target:** a second disposable database, `sportstats_commit_probe`, migrated the same way. It is separate from
    the trial database, because the synthetic scope reuses the real external IDs 2021/2502 and would collide.
  - **Harness:** a new test-only fixture pinned to that exact name and to `sportstats_ingest`. A new
    `[Trait("Category","PostgreSQLCommitProbe")]` category, excluded from both the offline filter and
    `PostgreSQLLive`. The existing fixtures are untouched.
  - **It covers:**
    - real-commit visibility from a fresh session
    - committed stale rejection: session B's baseline-0 request after A's commit gives `StaleGeneration`
    - `CommitUnknown` recovery: a lost-response seam after the real COMMIT, then the read-only lookup finds exactly one
      batch
    - durability across a reconnect
  - **Afterwards:** the probe database is dropped, with its own approval.
  - **Cost:** another database, test-only fixture code, and roughly one session.
- **(b) Skip it.** Then the first real COMMIT ever executed is the one with real data. `CommitUnknown` recovery stays
  untested until it is needed. A defect would surface on the trial target, mixed with real provenance.

**D-P5-6. Provider requests. Recommended: (a).**
- **(a) Two windows, each run by the user in their own terminal**, with `FootballData__ApiToken` and the role's
  connection string set only in that session.
  - **P5-5 dry run:** 5 GET requests: `/v4/competitions/PL`, `/teams`, `/matches`, then `/standings?season=2026`,
    `/matches?season=2026`. Spaced at least 7 s, preview only, no commit.
  - **P5-6 committed run:** the same 5 requests, again. A recapture is required: the 5-minute freshness and the
    baseline comparison forbid reusing dry-run data.
  - **When:** the user picks the window, at a time when no PL match is in play (F5). The user checks the fixture list
    themselves; the tool also aborts if it sees IN_PLAY or PAUSED. The tool also refuses when the capture span (first
    request sent to last response read) exceeds 5 minutes, and records the span in the batch evidence (K1 answer).
  - **Stop conditions:** any non-200, `429` (report `Retry-After`, never retry), a timeout, any F5 blocker,
    InitialImport conflicts, a mapping mismatch, CoverageValidator rejection, a target-identity mismatch, or the user
    declining the prompt.
  - **No other process may use the account during the window.** The quota is unverified (F4).
- **(b) No dry run, only P5-6.** Saves 5 requests. A status blocker would then be found inside the committing window.

**D-P5-7. Failure and undo. Recommended: (a).**
- **(a) As in this table, no blind retry anywhere:**

| Failure | Database effect | Next step |
| --- | --- | --- |
| Capture fails (non-200, 429, timeout) | none | Stop. A new window needs a new approval. |
| Bootstrap validation or conflict | none (preview) or rollback | Stop. Record the code. A fix needs a new plan. |
| Bootstrap commit returns unknown | unknown | Read-only lookup of the mappings with the reader role. Never re-run the bootstrap until the lookup is done. |
| Ingest `Rejected` / `StaleGeneration` | none, rolled back | Stop. Record the reason code. |
| `InvalidationOnly` | not reachable: no adverse evidence is produced in P5 | If seen, stop and treat it as a defect. |
| `CommitUnknown` / `CleanupUnknown` | unknown | Read-only `--lookup` by `(StateId, IdempotencyKey)` from a fresh session as the reader role. If found, verify it in P5-7. If absent, it was not committed: a new capture and a new key, with a new approval. Never reuse the stale capture. |
| Partial state after bootstrap (identities but no batch) | identities committed | Kept. The next approved ingest uses them. Nothing is deleted. |

- **Cleanup:** drop the trial database (and the probe database) with a reviewed drop script. Each drop is its own
  approval, taken only after P5-8 is recorded. The roles are rolled back with their rollback script, also separately.
- **(b) Reset by deleting rows.** Rejected: no role has DELETE, and evidence is immutable by design.

## 4a. D-P5-8: fixture status and kickoff policy (user decision, 2026-12-13)

**Decision: (a), refined, recorded as given.** Fixtures are shown the way public football sites do it: a provisional time
is still a time, and a postponed fixture is marked as such.

**Accepted at bootstrap and ingestion:**
- **SCHEDULED.** Its `utcDate` is stored as the kickoff. The kickoff is flagged as *provisional*. No time is ever
  invented. If `utcDate` is missing the fixture is refused, and with a 380-fixture manifest that stops the run.
- **TIMED and FINISHED.** Kickoff flagged as *confirmed*.
- **POSTPONED.** Accepted with its last known `utcDate`, flagged as postponed. Scores stay null, never zero.

**Refused, so the run stops:** IN_PLAY, PAUSED, SUSPENDED, CANCELLED, AWARDED, and any unknown status.

**Evidence that SCHEDULED fixtures carry `utcDate`: none in the repository.**
- The only recorded PL 2026 match observation had 80 FINISHED and 300 TIMED, so no SCHEDULED fixture was observed
  (`api-validation.md:21-23`).
- No repository document records `utcDate` presence per status. The cited provider pages (`provider-validation.md:189-191`,
  `phase-02-9c-provider-evidence-and-corrections.md:64`) are referenced for the status vocabulary only.
- SCHEDULED fixtures with a kickoff in tests are synthetic, for example `FootballIdentityMaterializerTests.cs:23`. They
  are not evidence.
- **Therefore:** the P5-5 dry run must print sanitized counts, per status, of fixtures with and without `utcDate`.
  Specifically: SCHEDULED with and without `utcDate`, and POSTPONED with and without it. Counts only.

**Where the flag lives.** The canonical model cannot store "provisional" today (F5: SCHEDULED and TIMED merge into
one enum value). Two options:
- **(a) Recommended for P5: keep it in the retained batch evidence only.** The immutable `ingestion_batches.MatchObservation`
  keeps the raw `SCHEDULED`/`TIMED`/`POSTPONED` token for every fixture (F5). P5 makes no schema change, and P5-7 can
  count the flags from the evidence. A queryable column comes later, with the API field (below), through its own
  migration plan.
  - **Cost:** the flag is not yet queryable by SQL or the API.
- **(b) Add the column now, before P5.** That means a new migration and a new head, a new SQL review, re-certification
  of `sportstats_test` (F3 contract, P4-2 contract) and new trial scripts.
  - **Cost:** roughly one more F3-sized cycle before any capture.

### Invalidation rule (refines `recent-form-delivery-plan.md:173-175`)

The delivery plan says "kickoff changes ... invalidate dependent coverage". The user refines this:
- A kickoff change, or a SCHEDULED->TIMED change, on a fixture that is **not FINISHED** must **not** invalidate the
  Recent Form checkpoint. Recent Form only uses finished matches.
- Changes to **FINISHED** fixtures (score, status, kickoff, retraction) still block, as today.

**What the code does today** is stricter than "invalidate": any field difference from the predecessor version, on any
fixture, rejects the whole batch with `correction_policy_unresolved` (`CombinedIngestionOperation.cs:268-269`,
`SameFields` at `:302-306`). Invalidation-only happens only with independently authenticated adverse evidence, and
nothing produces that today (F1). So the FINISHED half of the rule is "rejected, or invalidation-only with
authenticated evidence", unchanged.

**P5 is not affected.** P5 writes one batch with no predecessors, so no comparison runs. The rule matters from the
second batch on (Priority 6).

### Change map for the rule and the flag

Every item is a production change with its own offline tests and its own approval. None is part of P5 except **I1**.

| ID | Where | Change | Offline tests | When |
| --- | --- | --- | --- | --- |
| **I1** | `src/SportStats.Application/Football/InitialImport/InitialImportValidator.cs:40-49` | Add two accepted shapes: `SCHEDULED` (canonical Scheduled, both scores null) and `POSTPONED` (canonical Postponed, both scores null). Keep the `utcDate` requirement (normalizer `FootballDataNormalizer.cs:140`) and the season-date range check (`:36-39`). **Per the P5-0 decision, the REGULAR-duration check (`:46-49`) applies to FINISHED only.** For SCHEDULED, TIMED and POSTPONED, `score.duration` may be REGULAR, absent or null (any other value is refused; K4 answer), and both scores must be null. `:47` calls `GetProperty("score")`, which throws when `score` is absent; I1 must turn that into a sanitized failure, not an exception. Every other status still fails `match.statusScoreContract`. | Accept SCHEDULED, TIMED and POSTPONED with null/null scores and duration absent, null or REGULAR. Accept FINISHED only with both scores and REGULAR. Reject each non-finished status with a score, a zero score or a one-sided score. Reject FINISHED without REGULAR. Reject a missing `utcDate` and a missing `score` object (sanitized). Reject a non-finished fixture whose duration is any value other than REGULAR, absent or null (for example EXTRA_TIME, PENALTY_SHOOTOUT) (K4 answer). Reject IN_PLAY, PAUSED, SUSPENDED, CANCELLED, AWARDED and unknown. Existing TIMED/FINISHED cases unchanged. | **P5-4** (needed for P5) |
| T1 | `tools/SportStats.ControlledIngestion` (tool, not production) | Preflight before any write: refuse IN_PLAY, PAUSED, SUSPENDED, CANCELLED, AWARDED and unknown statuses, and any missing `utcDate`. Print the sanitized per-status counts. Measure the capture span (first request sent to last response read); refuse if it exceeds 5 minutes; record the span in the batch evidence (K1 answer). | Fake captures for each refused status; the counts output shape; a fake clock with a span of exactly 5 minutes (accepted) and 5 minutes plus one tick (refused, nothing written). | P5-4 |
| W1 | `CombinedIngestionOperation.cs:268-269` | Replace the blanket `SameFields` rejection with a transition classifier. Predecessor not FINISHED and successor not FINISHED, with only kickoff or status changing among SCHEDULED/TIMED/POSTPONED: write a successor version, no invalidation. Predecessor FINISHED with any change: unchanged (reject, or invalidation-only with authenticated adverse evidence). Identity, team or stage changes: unchanged (reject). | Each transition pair; FINISHED changes still reject; the successor checkpoint references the new versions; the predecessor chain is kept. | Priority 6 |
| W2 | `CombinedIngestionOperation.cs:293-296` (`Fields`), `MatchVersionFields`, `FootballMatchVersion` in `CanonicalPersistence.cs`, `CanonicalPersistenceConfiguration.cs:62-70` | Carry a kickoff-state value (`Confirmed`/`Provisional`) from the source token into the version, with a CHECK constraint. **Needs a migration.** | Mapping per token; CHECK accepts and rejects; `SameFields` includes the new field. | With the API field (option (a)) or before P5 (option (b)) |
| W3 | `FootballMatch` (`src/SportStats.Domain/Football/FootballMatch.cs`) and the `matches` table | The same kickoff-state value on the canonical match, so the matches API can read it. **Needs a migration.** Create-only data goes stale (R2), so the value is only as fresh as the bootstrap until a synchronization writer exists. | Domain constructor; EF mapping; legacy rows map to `unknown`. | With the API field |
| C1 | `CoverageValidator.cs` | **No change needed.** It already accepts SCHEDULED, TIMED and POSTPONED with null goals (`:116-124`), requires a UTC kickoff for every fixture (`:115`), and has no predecessor comparison, so it never invalidates on reschedules. The refusal of SUSPENDED and CANCELLED stays in T1 and I1, not in this shared multi-sport validator. | Add regression cases: a SCHEDULED fixture with null goals is eligible; a POSTPONED one is excluded from results. | P5-4 (tests only) |
| R0 | `EfRecentFormReader.cs` | **No change needed.** It reads only FINISHED REGULAR versions through the exact checkpoint membership. A non-finished successor version (after W1) is ignored for results. Only `InvalidationOnly` batches block reading, and W1 produces none for reschedules. | Regression: a checkpoint whose non-finished versions moved kickoff gives the same results. | Priority 6 (tests only) |

**Hard blocker for Priority 6 (user, 2026-12-13): normal transitions are not decided.** The result transition from
not-finished to FINISHED is also a "change". Today it rejects (`CombinedIngestionOperation.cs:268-269`). The delivery
plan lists normal transitions as a Priority 0 decision (`recent-form-delivery-plan.md:173`). Until this is decided, no
second batch can publish new results, and Priority 6 cannot start.

**The user's intended direction, recorded as a proposal only** (for approval before Priority 6; not approved, not
built):
- Normal transitions create a new version without invalidation:
  - SCHEDULED->TIMED (depends on W2: the canonical status merges SCHEDULED and TIMED)
  - TIMED/SCHEDULED->POSTPONED
  - POSTPONED->SCHEDULED/TIMED
  - TIMED->FINISHED (K5 answer: IN_PLAY and PAUSED removed; still a proposal only)
- Any change to an already FINISHED fixture stays blocked.
- **Conflicts to settle before approval** (see the P5-0 record, "Conflicts found"):
  - *Settled by the K5 answer (2026-12-13):* IN_PLAY and PAUSED were refused in P5 (D-P5-8), and CoverageValidator
    rejects live scores (`CoverageValidator.cs:119-123`), so they are removed from the proposal.
  - Still open: the canonical status merges SCHEDULED and TIMED (F5), so SCHEDULED->TIMED is invisible without W2.

### Frontend and API (phase 03; recorded, not built)

- **Display:**
  - A provisional time looks like a confirmed one, with a small "TBC" marker and a tooltip, for example "Kick-off time
    not yet confirmed".
  - A postponed fixture shows "Postponed" instead of a time.
- **API shape, proposed in `docs/matches-api.md` terms.** Add one field to each `items[]` entry of `GET /api/matches`:

  ```json
  {
    "kickoffUtc": "2027-01-24T15:00:00Z",
    "kickoffStatus": "provisional",
    "status": "Scheduled"
  }
  ```

  - `kickoffStatus` is one of:
    - `"confirmed"`: TIMED, FINISHED, Live
    - `"provisional"`: SCHEDULED, and POSTPONED with a last known date
    - `"unknown"`: kickoff null, or a legacy row without the stored flag
  - `status` keeps its existing names; `Postponed` already exists. The frontend shows "Postponed" when
    `status == "Postponed"`, whatever `kickoffStatus` says.
  - A string enum is proposed instead of `kickoffConfirmed: boolean`, because "unknown" is a real third state and the
    enum can grow for other sports without a breaking change.
  - The field is additive. Existing clients ignore it. It is not shown on the standings Recent Form contract, which
    stays `unavailable`.
- **Depends on W2/W3** (the migration). Nothing in this plan implements it.

## 5. Phases

Each phase stops for the user's approval. The Tech Lead is the only writer of code and documents.

| Phase | What | Who runs it | Writes to DB | Calls provider | Evidence that ends it |
| --- | --- | --- | --- | --- | --- |
| P5-0 | Approve this plan and D-P5-1..8 | User | No | No | P5-0 record in this document (done 2026-12-13) |
| P5-1 | Write the scripts listed in "P5-1 scope" (P5-0 record); generate the migration script offline; offline review; pin the hashes | Tech Lead (+ database and security review, read-only) | No | No | Every script exists, hashes pinned, review findings recorded |
| P5-2 | Create both databases, migrate them, seed football, provision the roles; user sets the passwords with `\password`; run the contracts read-only | User, in their terminal; create, migrate and seed are separate approvals per database, roles one more. Run by `docs/recent-form-priority-5-p5-2-runbook.md` (steps 0-9, P5-1 addendum): a missing `postgres` database stops P5-2 at step 0 (O3); a create script that fails after `CREATE DATABASE`, or a failed migration, stops all work on that database, and drop and recreate need separate approvals (O4) | Yes (DDL, seed and grants only) | No | Contracts PASS; history 5, head matches, on both databases; contract 14 and the P4-2 contract still PASS on `sportstats_test`; the live suite still 102/102 |
| P5-3 | Commit-gap verification on `sportstats_commit_probe` with synthetic data; **single-shot** (see R10); dropping the probe database is a separate approval. Role: `sportstats_ingest` with the same per-database grants as on the trial database. The probe harness (a new fixture plus a test-only CommitUnknown seam) is P5-3 scope (P5-0 addendum). The reader has nothing on the probe database, so the post-commit lookup uses `sportstats_ingest` in a `READ ONLY` transaction (departure 1, P5-1 addendum) | Tech Lead writes the tests; user runs them | Yes, probe database only | No | Commit-probe category all pass; the four D-P5-5 cases recorded |
| P5-4 | Tool code (with T1), the two production changes from D-P5-3, plus **I1** from D-P5-8 and the C1 regression tests; offline tests (fakes, no provider, no DB); review | Tech Lead (+ backend and security review) | No | No | Build 0/0; offline suite green; gates-unchanged tests pass; diff review |
| P5-5 (done 2026-12-16) | Dry run: `--preview` captures 5 requests, plans the bootstrap, builds the coverage request, runs CoverageValidator in memory; no commit | User, in their terminal, with no PL match in play | No (read-only transactions) | Yes, 5 | Sanitized counts only, no team names and no payload: fixtures per provider status; SCHEDULED and POSTPONED with and without `utcDate`; duration presence (absent / null / REGULAR / other) per status; CANCELLED and SUSPENDED counts; bootstrap plan counts; coverage verdict. The last line is exactly one of `committed run would pass` or `committed run would stop: <reason codes>` |
| P5-6 (done 2026-12-16) | The one committed run: bootstrap, then the state row, then the combined ingest, each with its typed confirmation | User, in their terminal | Yes, trial database | Yes, 5 | Tool outcome `Published`, generation 1, checkpoint ID, batch ID |
| P5-7 (done 2026-12-16) | Read-only verification from fresh sessions as `sportstats_trial_reader` | User runs it; Tech Lead prepares the read-only queries and contract | No (`BEGIN READ ONLY ... ROLLBACK`) | No | Every acceptance check below PASS |
| P5-8 (recorded 2026-12-16) | Record the results and the remaining unverified list; update the delivery-plan status line | Tech Lead | No | No | Docs updated; commit on approval |

**Inside P5-6:**
- If the bootstrap commits and the ingest then fails, stop and use D-P5-7.
- The user may split P5-6 into P5-6a (bootstrap) and P5-6b (ingest) on separate days. P5-6b then needs its own fresh
  capture, which costs 2 more requests.

## 6. Verification and acceptance (P5-7)

**How the checks run:**
- read-only, from a fresh session, as `sportstats_trial_reader`, in `BEGIN TRANSACTION READ ONLY ... ROLLBACK`
- through a reviewed, hashed contract script with output `check_id|name|status|detail` and no data values beyond counts
  and IDs
- also repeated after a reconnect

**What must pass:**
1. Exactly one `ingestion_batches` row. `season_ingestion_state.Generation = 1`. `CurrentCheckpointId` is set, equals
   the one checkpoint, and `ManifestBaselineId` equals it (bootstrap).
2. 20 `season_teams` participants. 380 expected fixture identities in `checkpoint_matches`, each referencing a selected
   immutable `match_versions` row at generation 1. 380 match mappings. 380 distinct directed pairs.
3. Standings: one snapshot and 20 rows. P/W/D/L/GF/GA/GD reconcile per team against the finished versions (the
   checkpoint's Reconciled flag, recomputed independently by the check). Points are stored as the provider gave them,
   never recomputed. Any team whose points differ from `3W + D` is listed as a possible adjustment.
   `PointsAuthority` stays `unverified`.
4. Kickoff flags (D-P5-8): counted from the retained batch evidence, SCHEDULED + TIMED + POSTPONED + FINISHED = 380.
   No fixture without a kickoff. No non-finished fixture with a score.
5. Provenance on the batch: the request paths, both capture intervals, `PolicyVersion = p5-trial-1`, the manifest
   version, and digests and encodings. No raw payload, no team names beyond the existing columns, no token, header,
   host or connection string.
6. `ReadCoreAsync`, under the named exception E1 (P5-0 record; CLAUDE.md itself is unchanged): P5-7 only, read-only,
   as `sportstats_trial_reader`, on `sportstats_ingest_trial`. With policy
   `p5-trial-1` / `observation-as-of` and an `evaluatedAtUtc` inside the window, returns exactly what the offline
   `RecentFormCalculator` computes on the same captured versions. The bootstrap rows it reads were committed under
   the second named exception E2 (P5-0 addendum, K3 answer).
7. The public API stays gated. Standings JSON for the trial season still shows Recent Form as `unavailable` /
   `match_coverage_unverified` / `results: null`; the offline API tests cover this and are rerun. `ApplyAsync`,
   `ReadAsync` and `EfInitialImportStore.ApplyAsync` still throw.
8. `sportstats_test` is untouched: the P4-2 contract still PASSES, and the live suite still gives 102/102 when the
   user chooses to run it.

## 7. Risks

- **R1. Mid-season statuses.** Under D-P5-8, SCHEDULED and POSTPONED are accepted after I1. IN_PLAY, PAUSED,
  SUSPENDED, CANCELLED, AWARDED or an unknown status still stops the run. A CANCELLED or SUSPENDED PL fixture in the
  season would block P5 until a separate decision. Whether POSTPONED fixtures carry `score.duration = REGULAR`, which
  I1 accepts together with absent or null for non-finished fixtures (K4 answer), is unverified until P5-5.
- **R2. InitialImport writes the canonical `matches` with their bootstrap status and scores, create-only.** These go
  stale; the immutable versions are the truth for Recent Form. That is documented behaviour
  (`phase-02-9g-initial-import.md`) and is acceptable for a trial.
- **R3. Unknown provider quota.** The free-plan rate limit is unverified (`api-validation.md:77`). Each run makes 5
  requests spaced at least 7 s apart and stops on the first 429 without retrying. Ten requests in two windows.
  *Update 2026-12-15: the limit is documented, 10 per minute; the total of ten no longer applies. See "P5-5 decisions
  and tool fix".*
- **R4. Two separate commits** (bootstrap, then ingest) are not atomic together. A failure between them leaves
  identities without a batch. This is safe (D-P5-7) but must be recorded.
- **R5. The production changes in D-P5-3 (a)** widen what one tool can reach. The review checks that only the internal
  path accepts the trial target, and that every public gate and marker is unchanged. There are offline tests for both.
- **R6. Season-less InitialImport fetch.** It returns the provider's current season. If that is not 2502, the bootstrap
  rejects (season mismatch), fail-closed. UNVERIFIED until P5-5.
- **R7. Live-match timing.** Standings that include a live result will not reconcile. The window choice is the user's.
- **R9. Roles are cluster-wide.** `sportstats_ingest` and `sportstats_trial_reader` exist in the whole
  `sportstats-pg-test` cluster. `sportstats_test` keeps the default database ACL, where `PUBLIC` has CONNECT and
  TEMPORARY (`postgres-test-app-role-plan.md:133`). So the new roles can connect to `sportstats_test` and create temp
  tables there, though they have no schema `USAGE` or table privileges on it. Revoking `PUBLIC` there would change
  `sportstats_test` and fail the P4-2 contract. **Accepted 2026-12-13 as a known, bounded risk (K6 answer):**
  `sportstats_test` is not changed; `docs/sql/p5-sportstats-test-isolation-contract.sql` proves, read-only, that
  neither role holds any privilege there beyond the PUBLIC CONNECT and TEMPORARY. Found in the P5-1 security review
  and part of the same accepted residual (**accepted by the user as part of K6, O1 answer in the P5-1 addendum**): PUBLIC also
  keeps CONNECT on `postgres` and `template1` and the default EXECUTE on functions, including the large-object
  creators (`lo_creat`, `lo_create`, `lo_from_bytea`), so either role could store large objects in
  `sportstats_test`, `postgres` or `template1`, and an open session takes a connection slot. The isolation
  contract proves cluster-wide, at each run, that neither role owns any object anywhere. Contracts 10
  (`p5-grants-contract.sql`) and 14 (`p5-sportstats-test-isolation-contract.sql`) must keep detecting it; any FAIL
  in either stops P5-2 (runbook stop rule).
- **R10. The commit probe is single-shot.** The synthetic scope uses the real provider IDs 2021/2502
  (`RecentFormSyntheticScope.cs`), and the writer pins competition 2021 (`CombinedIngestionOperation.cs:150`). Once
  committed, the scope cannot be seeded again in the same database. A rerun means drop and recreate, each with its own
  approval.
- **R11. Login rules are not inspected.** Whether the server's client-authentication rules let the new roles log in
  is unknown; HBA is outside what the Tech Lead may read. If a login fails in P5-2, the user diagnoses it; no
  server configuration is changed under this plan. *O2 answer (P5-1 addendum): the user checks the rules
  themselves at runbook step 0, before any role exists, and nothing in the login configuration is changed.*
- **R12. Password-less login from inside the container (conditional).** Recorded as accepted residual only if
  runbook step 0 finds a rule that lets the new roles log in without a password, and only if every such rule applies
  to connections from inside the container (Unix socket or container loopback). Both roles still get passwords at
  runbook step 8. A password-less rule that applies from the host stops P5-2. *Status: applies (runbook step 0.5,
  2026-12-14): routes A and B (inside the container) `trust`, route C (host, published port) `scram-sha-256`. See
  "P5-2 record, 2026-12-14".*
- **R8. Credential exposure in the user's terminal**, for example shell history. The rule in this plan applies: use
  `\password` and set environment variables in the session. The tool never echoes them.

## 8. Changes this plan would make (after approvals)

- `docs/sql/p5-*.sql` and the generated migration script, as listed in "P5-1 scope" (P5-1)
- `tools/SportStats.ControlledIngestion/*` and its unit tests (P5-4)
- **Production, exactly three changes (D-P5-3):**
  1. one `InternalsVisibleTo` line
  2. the internal-only InitialImport target setting: an internal constructor overload with the exact target allowlist
     of the K2 answer (P5-0 addendum); the public constructor and its pin unchanged byte for byte
  3. I1, the InitialImport status allowlist for SCHEDULED and POSTPONED, with REGULAR duration required for FINISHED
     only and, for non-finished fixtures, duration REGULAR, absent or null (K4 answer)

  Any further production change stops the work and goes back to the user (P5-4).
- **Not in P5, recorded for later:** W1-W3 and the R0 tests (Priority 6 and phase 03), and the `kickoffStatus` API field
  (phase 03), each with its own plan and approval
- **Test-only:** the commit-probe fixture and tests, in their own category (P5-3)
- Records in this document; the delivery-plan status line (P5-8)

**Not changed:** the public gates and `*SafetyVerified` markers, DI registrations, API endpoints, migrations and
schema, `sportstats_test`, `sportstats_app`, the existing fixtures and `NeverCommitInterceptor`, and untrusted
admission.

## 9. Approvals needed now

P5-0 is recorded below. What remains to approve before any further work:
1. **The open conflicts K1-K6** in the P5-0 record. K1, K2, K3 and K4 must be settled before P5-4. K6 must be settled
   before P5-2. *Answered 2026-12-13: see "P5-0 addendum, 2026-12-13: answers to K1-K8".*
2. **The go-ahead for P5-1**, exactly as scoped in "P5-1 scope". It is offline: scripts are written and reviewed, and
   none is run. *Given 2026-12-13; the result is in "P5-1 record".*
3. **P5-2.** O1-O4 and the departures are answered in "P5-1 addendum, 2026-12-13: answers to O1-O4 and departures".
   The user runs P5-2 themselves, one step at a time, by `docs/recent-form-priority-5-p5-2-runbook.md`. Any stop in
   the runbook ends P5-2 until the Tech Lead has reviewed the pasted output.

Every later phase needs its own approval.

## P5-0 record, 2026-12-13: decisions

The user decided all of the following on 2026-12-13:

**D-P5-1 (a). Commit target.** A new database `sportstats_ingest_trial` in the existing `sportstats-pg-test`
container. Create, migrate, seed and drop are separate approvals.

**D-P5-2 (a). Roles.**
- `sportstats_ingest` has only the inserts and column updates the code needs (§4, D-P5-2 (a)).
- `sportstats_trial_reader` is SELECT-only.
- Both come as provision, contract and rollback scripts with SHA-256 hashes, as in R2/R3 and P4-1.
- Passwords are set only by the user, in the user's terminal, with `\password`. They are never asked for, generated, or
  put in commands, scripts or reports.

**D-P5-3 (a). Route.** `tools/SportStats.ControlledIngestion` captures and ingests in one process, with an explicit
`--commit` flag and a typed confirmation before every commit.
- **Production changes are limited to exactly three:**
  1. the `InternalsVisibleTo` line in `src/SportStats.Infrastructure/Properties/AssemblyInfo.cs`;
  2. an internal-only target setting for InitialImport. The current `sportstats_test`/`sportstats_app` behaviour stays
     unchanged for every existing caller (`EfInitialImportStore.cs:19,195,210`);
  3. I1.
- **Offline tests must prove** that the public `EfCombinedIngestionWriter.ApplyAsync`, `EfRecentFormReader.ReadAsync`
  and InitialImport's `ApplySafetyVerified` gate still throw or refuse, and that the API DI registrations are
  unchanged.
- **Stop rule:** if any further production change turns out to be needed, work stops and the user is told.

**D-P5-4. The trial values are accepted, with policy version `p5-trial-1`:**
- Source authority: the approved in-process capture.
- Bootstrap manifest: 20 teams and 380 directed fixtures, approved by the user at the commit prompt.
- Null semantics: non-finished fixtures store null scores, never zero.
- Freshness: `observation-as-of` cutoff, the existing 5-minute value, expiry after 24 hours. Definitions below.
- Correction authority: none; one batch only.
- Retention: keep everything until the user approves a drop.

**D-P5-5 (a). Commit probe first.** A synthetic commit probe on a separate disposable database,
`sportstats_commit_probe`, runs before any real data. It must cover:
- real-commit visibility from a second session;
- stale rejection after another session's committed publication;
- `CommitUnknown` recovery through a read-only lookup;
- state after a reconnect.

Dropping the probe database afterwards is a separate approval.

*Amended 2026-12-15: the total of 10 requests is replaced by a per-run approval rule; see "P5-5 decisions and tool fix".*

**D-P5-6 (a). Provider requests.** A dry run (5 requests), then the committed run (5 requests). The user runs both in
their own terminal, with no PL match in play. The dry run prints sanitized counts only:
- fixtures per provider status;
- SCHEDULED and POSTPONED fixtures with and without `utcDate`;
- duration presence per status.

It ends with exactly one line: "committed run would pass" or "committed run would stop", and why.

**D-P5-7 (a). Failure and undo.** The §4 failure table applies: no retries, a read-only lookup after an uncertain
commit, and drops approved separately.

**D-P5-8 (a).** As written in §4a, with these confirmations:
- SCHEDULED is accepted with its `utcDate` as a provisional kickoff. POSTPONED is accepted with its last known
  `utcDate`. Scores are null, never zero.
- A missing `utcDate` stops the run. No time is ever invented.
- IN_PLAY, PAUSED, SUSPENDED, CANCELLED, AWARDED and unknown statuses stop the run. They are enforced in the tool
  pre-check (T1) and in I1, not in CoverageValidator.
- Agreed for phase 03: "TBC" for provisional times, "Postponed" for postponed fixtures, and the `kickoffStatus` field
  (`"confirmed"` / `"provisional"` / `"unknown"`). Recorded, not built.

**Provisional flag (a).** It is kept only in the stored batch evidence for P5, with no migration now. W2, W3 and the
`kickoffStatus` field come later, together, under their own migration plan.

### Open points: the user's answers

1. **Results after the first batch:** not decided. It is a **hard blocker for Priority 6**. The intended direction is
   recorded as a proposal only (§4a).
2. **CANCELLED or SUSPENDED fixtures:** the run stops and the user decides separately. The dry run reports them.
3. **Duration:** I1 requires REGULAR duration only for FINISHED fixtures. SCHEDULED, TIMED and POSTPONED fixtures must
   have null scores, and their duration may be absent or null (§4a, I1). Every accepted and refused status gets an
   offline test.
4. **Delivery-plan edit:** made in P5-8.

### Contradictions: the user's answers

1. **E1, a named exception to the CLAUDE.md `ReadCoreAsync` rule.** `ReadCoreAsync` on real trial data is approved for
   the P5-7 read-only verification only, through `sportstats_trial_reader`, on `sportstats_ingest_trial`.
   - It stays internal, and the public `ReadAsync` gate stays closed.
   - CLAUDE.md is not edited. The exception exists only here and covers nothing else.
   - **E2, the second named exception (added 2026-12-13, K3 answer; see the P5-0 addendum).**
     `EfInitialImportStore.ApplyForSafetyVerificationAsync` (`EfInitialImportStore.cs:58-59`, "internal verification
     seam") may commit only on `sportstats_commit_probe` (synthetic data, P5-3) and on `sportstats_ingest_trial` (P5-6
     only, once). `ApplySafetyVerified => false` (`:19`) and the public `ApplyAsync` throw (`:54`) stay unchanged.
     This departs from `phase-02-9g-initial-import.md:15` ("Durable commit/replay has not been executed or approved")
     and `:131`; that record, like CLAUDE.md, is not edited. E2 exists only here and covers nothing else.
   - **E3, the third named exception (added 2026-12-13, P5-1 addendum, departure 2).** Script 14,
     `docs/sql/p5-sportstats-test-isolation-contract.sql`, may run on `sportstats_test`, read-only (inside
     `BEGIN TRANSACTION READ ONLY ... ROLLBACK`), as the K6 proof only. Every other P5 script still refuses
     `sportstats_test`. E3 exists only here and covers nothing else.
2. **Items 2-5:** fixed by a separate docs-only change with dated notes. Nothing old was deleted.
   - `recent-form-priority-4a-runtime-readiness.md`: after the disposable-target paragraph.
   - `recent-form-delivery-plan.md`: after the "PostgreSQL runtime boundary" migration paragraph, and after the
     "next coding slice" paragraph.
   - `provider-validation.md`: after the `--artifact-output` paragraph.
3. **Item 6:** the free-plan rate limit is recorded as unverified. The tool makes 5 spaced requests per run and stops on
   the first 429 (R3).

### Freshness and expiry definitions (from the code)

All values below are UTC instants that the tool supplies. The database clock is not consulted by the writer.

- **`VerifiedAtUtc`** (`CanonicalFreshness.VerifiedAtUtc`):
  - It must not be earlier than either capture's completion (`CombinedIngestionOperation.cs:38-39`).
  - It must not be earlier than the snapshot cutoff (`CoverageValidator.cs:49`).
  - It must not be earlier than any observation's retrieval time (`CoverageValidator.cs:111`).
  - It must not be later than `EvaluatedAtUtc` (`CoverageValidator.cs:48`).
  - **Trial definition:** the tool's clock reading taken after both captures have completed and the tool has built and
    pre-validated the complete coverage request.
- **The "5-minute" value** is `CoverageProfile.MaximumVerificationAge = TimeSpan.FromMinutes(5)`
  (`CoverageContracts.cs:17`). The writer's call to CoverageValidator (`CombinedIngestionOperation.cs:273`) rejects
  with `canonical_verification_stale` when `EvaluatedAtUtc - VerifiedAtUtc > 5 minutes` (`CoverageValidator.cs:51`).
  - **It is not the gap between the two captures.** No code bounds that gap.
  - **It is not the age at commit.** `EvaluatedAtUtc` is a value in the request (`CoverageContracts.cs:50-52`), not
    the commit time, and nothing checks the clock at `COMMIT`.
  - **Trial definition:** the tool sets `EvaluatedAtUtc` from its clock immediately before calling `ExecuteAsync`.
    So the 5 minutes bound the time from verification to the start of the committing transaction. The lock wait
    inside it can add up to 15 s (`EfCombinedIngestionSession.cs:15`, the default `maxLockWait`).
  - See K1 for an extra capture-span bound.
- **Expiry.** `ExpiresAtUtc` is an absolute instant in the approved evidence. It must be later than `VerifiedAtUtc`
  (`CombinedIngestionOperation.cs:159`). It is stored on the checkpoint (`:276-277`), with a CHECK that it is not
  earlier than `VerifiedAtUtc` (`CanonicalPersistenceConfiguration.cs:91`).
  - The reader accepts a checkpoint only while `VerifiedAtUtc <= evaluatedAtUtc < ExpiresAtUtc`
    (`EfRecentFormReader.cs:79,153`).
  - **Trial definition:** `ExpiresAtUtc = VerifiedAtUtc + 24 hours`. The 24 hours start at verification time, not at
    capture time and not at commit time.
  - P5-7 must run before then, or pass an `evaluatedAtUtc` inside the window and record that it did.
- **Cutoff.** `CoverageSnapshot.CutoffUtc` is the earlier of the two capture completions (`observation-as-of`). It
  must be `<= VerifiedAtUtc`, and every FINISHED kickoff must be `<= CutoffUtc` (`CoverageValidator.cs:126-128`).

### Conflicts found while recording (reported, not resolved)

- **K1. The 5-minute value does not bound the capture span.** The two captures could be far apart, and only the
  standings/matches reconciliation would catch a change between them.
  - Proposal, a tool-only check needing no production change: refuse when the first request's start and the last
    capture's completion are more than 5 minutes apart.
  - Needs the user's yes or no before P5-4.
- **K2. The InitialImport target setting must also cover preview and sport lookup.** `VerifyTargetAsync` is also called
  by the public `PreviewAsync` and `ResolveFootballSportIdAsync` (`EfInitialImportStore.cs:23,34`), not only by the
  internal apply seam.
  - The least invasive form: an internal constructor overload that carries the allowed target identity. The public
    constructor keeps the `sportstats_test`/`sportstats_app` pin.
  - Consequence: a store built through the internal constructor runs the public `PreviewAsync` against the trial
    database. The public `ApplyAsync` still throws.
  - This stays within "internal-only target setting", but it should be confirmed.
- **K3. The bootstrap commit would go through `ApplyForSafetyVerificationAsync`.** The code calls it an "internal
  verification seam" (`EfInitialImportStore.cs:58-59`). `phase-02-9g-initial-import.md` says durable commit "has not
  been executed or approved".
  - Committing real data through it is outside its stated purpose, the same way E1 is for `ReadCoreAsync`.
  - Proposal: a second named exception, **E2**: this seam, on `sportstats_ingest_trial` only, as `sportstats_ingest`,
    in P5-6 only. The gate (`ApplySafetyVerified => false`) is unchanged.
  - Needs the user's yes or no.
- **K4. I1 and existing TIMED fixtures with REGULAR duration.** The user's rule says non-finished duration "may be
  absent or null". The current validator *requires* REGULAR for TIMED (`InitialImportValidator.cs:46-49`), and the
  existing tests and earlier captures depend on it.
  - I1 as written keeps REGULAR accepted for non-finished fixtures, alongside absent or null.
  - Refusing REGULAR on non-finished fixtures would be a narrower rule and would likely break current data. Confirm.
- **K5. The Priority 6 proposal and P5 rules disagree on live states.**
  - The proposal includes TIMED->IN_PLAY/PAUSED->FINISHED, but D-P5-8 refuses IN_PLAY and PAUSED, and CoverageValidator
    rejects live scores (`CoverageValidator.cs:119-123`).
  - SCHEDULED->TIMED is invisible in the canonical status without W2.
  - To settle before Priority 6, not now.
- **K6. Cluster-wide roles and `sportstats_test`'s default ACL** (R9).
  - (a) Accept it: no table access is possible, and record it.
  - (b) Revoke `PUBLIC` CONNECT/TEMPORARY on `sportstats_test`. That is a change to `sportstats_test`, needs a P4-2
    contract update, and is a separate approval.
  - (c) Add `REVOKE CONNECT ON DATABASE sportstats_test FROM` the new roles. That has no effect while `PUBLIC` keeps
    CONNECT.
  - Recommended: (a). Needs a decision before P5-2.
- **K7. Correction to my earlier report.** `provider-validation.md:5-6` was not wrong: "versioned" refers to the
  schema-version-1 reconciliation artifact (`offline-standings-reconciliation.md:31,127`). The docs fix adds a
  clarification note, not a correction.
- **K8. Verification time versus the locked reread.** The delivery plan says canonical verification time "records when
  the controlled process actually validated the complete read set" (`recent-form-delivery-plan.md:197-199`). In the
  code, `VerifiedAtUtc` is fixed before `ExecuteAsync`, so before the authoritative mapping reread under the lock.
  - The reread must equal the pre-read identities, or the writer rejects (`CombinedIngestionOperation.cs:207-213`), so
    nothing unverified is published.
  - But the timestamp precedes the locked reread by up to the lock wait. Recorded; no change proposed.

### P5-1 scope (defined here; not started)

**Rules for every script:**
- Location `docs/sql/`. ASCII, LF, no BOM. `search_path` set to `pg_catalog`. Value-free `RAISE` messages. No password
  and no connection string.
- Fail-closed precondition and postcondition DO blocks, copying the R2/R3 and P4-1 pattern
  (`docs/sql/postgres-test-app-canonical-grants-provision.sql`).
- **Database allowlist.** Each script asserts that `current_database()` is one of `sportstats_ingest_trial` or
  `sportstats_commit_probe`, and never `sportstats_test`. The create and drop scripts, which connect elsewhere, assert
  the target name instead.
- The operator identity is `sportstats_test` (superuser, owner), checked as `current_user = session_user`.
- **Hashes:** SHA-256 pinned in this document and recomputed immediately before each run (`core.autocrlf`, as in P4-1).
- **Who runs them:** the user, in their own terminal. The Tech Lead runs none.

| # | File | What it does | Run by / connected to | Commits | Offline review |
| --- | --- | --- | --- | --- | --- |
| 1 | `p5-trial-database-create.sql` | Precondition: target absent, operator is the owner superuser. `CREATE DATABASE sportstats_ingest_trial OWNER sportstats_test` (outside a transaction, as PostgreSQL requires), then `REVOKE ALL ON DATABASE ... FROM PUBLIC`, then a postcondition. | `sportstats_test`, connected to `sportstats_test` (only to issue `CREATE DATABASE`; nothing in `sportstats_test` changes) | Yes | Statement list; no other database touched; precondition fails closed if the target exists |
| 2 | `p5-probe-database-create.sql` | The same for `sportstats_commit_probe` | as 1 | Yes | as 1 |
| 3 | `p5-migrate-precondition.sql` | Run immediately before the migration script in the same psql call. Asserts the allowlisted database, the owner, and an empty database (no `platform`/`football` schemas, no `__EFMigrationsHistory`). | `sportstats_test`, connected to the target | No | Fails closed on `sportstats_test` and on any non-empty database |
| 4 | `baseline-to-20261210212551.sql` (generated) | The full migration chain `0 -> 20261210212551`, generated offline with `dotnet ef migrations script 0 20261210212551` through the no-connection design-time factory (`SportStatsDesignTimeDbContextFactory.cs:7`). It is non-idempotent, so it is applied exactly once per database. | `sportstats_test`, connected to the target, `psql -X -q -v ON_ERROR_STOP=1`, no `-1` | Yes (its own transactions) | The as-generated file (with BOM) is hashed and compared with the F3 pin `c61d71d9…69c5` (`recent-form-f3-index-text-bounds-plan.md:204`); then the BOM is stripped and the stripped hash is pinned here, as in F3. Kept in `.local/sql-review/p5/` (ignored), as in F3. Any difference stops the work. |
| 5 | `p5-database-catalog-contract.sql` | Read-only contract with output `check_id\|name\|status\|detail`: allowlisted database; history 5 rows and head; 18 tables and their schemas owned by `sportstats_test`; no RLS; database ACL without `PUBLIC`; checks 99 OVERALL | `sportstats_test` or `sportstats_trial_reader`, `BEGIN READ ONLY ... ROLLBACK` | No | One `SELECT`; no catalog that holds passwords is read |
| 6 | `p5-football-sport-seed.sql` | A copy of `postgres-test-football-sport-seed.sql` retargeted to the allowlist: inserts the single `football` sport row; the precondition requires empty `sports` and `competitions` | `sportstats_test`, connected to the target | Yes | Diff against the original shows only the target checks changed. Rollback = drop the database (no separate seed rollback). |
| 7 | `p5-roles-create.sql` | Cluster-wide: `CREATE ROLE sportstats_ingest` and `CREATE ROLE sportstats_trial_reader` with `LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT CONNECTION LIMIT 2 PASSWORD NULL`; no memberships | `sportstats_test`, any database | Yes | Attributes match D-P5-2; precondition requires both roles absent |
| 8 | `p5-roles-drop.sql` (rollback of 7) | `DROP ROLE` for both. The precondition requires that they own nothing and hold no grants in any database, so 11 must run first in each database. | `sportstats_test` | Yes | Fails closed while any grant remains |
| 9 | `p5-grants-provision.sql` | Per database: `CONNECT` to both roles; `USAGE` on `platform`/`football`. Ingest: the SELECT/INSERT list and the 6 column `UPDATE`s of D-P5-2 (a). Reader: SELECT only. No `TEMPORARY`, no `CREATE`, nothing on `__EFMigrationsHistory`. | `sportstats_test`, connected to each target | Yes | Grant list re-derived from the code (update and lock statements in `src`, `state.Advance`, InitialImport inserts) and recorded; postcondition checks the exact ACL |
| 10 | `p5-grants-contract.sql` | Read-only: role attributes; no memberships; exact table and column privileges per role; no history access; nothing owned; database ACL; checks 99 OVERALL | `sportstats_test`, `BEGIN READ ONLY ... ROLLBACK` | No | As 5 |
| 11 | `p5-grants-rollback.sql` | Revokes exactly what 9 granted, then a postcondition | `sportstats_test`, connected to each target | Yes | Mirror of 9 |
| 12 | `p5-trial-database-drop.sql` | Precondition: name is `sportstats_ingest_trial`, not `sportstats_test`, no other sessions. `DROP DATABASE sportstats_ingest_trial`. | `sportstats_test`, connected to `sportstats_test` | Yes | Hard-coded name; fails closed on anything else |
| 13 | `p5-probe-database-drop.sql` | The same for `sportstats_commit_probe` | as 12 | Yes | as 12 |

*Where the table above and the scripts differ, the scripts and the "P5-1 record" below are authoritative
(2026-12-13).*

**P5-1 also includes:**
- a review of all 13 by the database and security specialists, read-only;
- the static checks from P4-1 G4, plus a check that each DO body has an even number of quotes;
- the hash table and the findings, recorded here.

**P5-1 does not:**
- run any script;
- connect to any database;
- write tool code or tests;
- change anything in `sportstats_test`, `sportstats_app` or the gates.

## P5-0 addendum, 2026-12-13: answers to K1-K8

The user's answers to the conflicts in "Conflicts found while recording". The K entries above are kept as written; the
sections they affect were updated in place, each change marked with the K answer it comes from.

- **K1: accepted.** The tool measures the capture span, from the first request sent to the last response read, refuses
  the run if it exceeds 5 minutes, and records the span in the batch evidence. Tool-only (T1), P5-4; no production
  change. Updated: D-P5-6 (P5-6 bullet), T1 row.
- **K2: accepted, with limits.** An internal constructor overload of `EfInitialImportStore`:
  - The public constructor and its `sportstats_test`/`sportstats_app` pin stay byte for byte unchanged.
  - An explicit target allowlist of exactly {`sportstats_ingest_trial`, `sportstats_commit_probe`}, each paired with
    role `sportstats_ingest`. Any other database or role is refused before any query.
  - `PreviewAsync` and `ResolveFootballSportIdAsync` are allowed only on those two targets. `ApplyAsync` still throws.
  - Offline tests cover every refusal case and prove the public pin unchanged.
  - This is production change 2 of D-P5-3. Updated: section 8.
- **K3: E2 accepted, narrowly.** `ApplyForSafetyVerificationAsync` may commit only on `sportstats_commit_probe`
  (synthetic, P5-3) and on `sportstats_ingest_trial` (P5-6 only, once). `ApplySafetyVerified` stays false. Recorded as
  E2 next to E1 in "Contradictions: the user's answers", with the `phase-02-9g-initial-import.md:15,131` reference.
  CLAUDE.md and `phase-02-9g-initial-import.md` are not edited. Updated: acceptance item 6.
- **K4: confirmed.** Non-finished fixtures (SCHEDULED, TIMED, POSTPONED) accept duration REGULAR, absent or null; any
  other value (for example EXTRA_TIME, PENALTY_SHOOTOUT) is refused. FINISHED requires REGULAR. Scores are null for
  every non-finished fixture. Updated: I1 row (change and test list), section 8, R1.
- **K5: accepted.** IN_PLAY and PAUSED are removed from the Priority 6 proposal; the expected transition is
  TIMED->FINISHED. SCHEDULED->TIMED is marked as depending on W2. It stays a proposal only. Updated: section 4a.
- **K6: accepted as a known, bounded risk.** `sportstats_test` is not changed. A read-only contract must prove, for
  both roles on `sportstats_test`: no privilege on any table, sequence or function in `platform` and `football`; no
  CREATE on any schema, including `public`; and it states what PUBLIC still allows there (CONNECT, TEMPORARY).
  Implemented as P5-1 script 14, `p5-sportstats-test-isolation-contract.sql` (see "P5-1 record"). Updated: R9.
- **K7, K8: noted, kept as recorded.**
- **Probe role.** `sportstats_ingest` on `sportstats_commit_probe`, with the same per-database grants as on the trial
  database. The probe harness (a new fixture plus a test-only CommitUnknown seam) is P5-3 scope. Updated: P5-3 row.

## P5-1 record, 2026-12-13: scripts written and reviewed offline

Nothing was run. No database connection, no provider request, no role, grant, configuration, migration or gate change,
no production code change. Every script below is run later by the user, in their own terminal, under the P5-2
approval. Hashes are SHA-256 of the working-tree bytes (LF, no BOM); recompute them immediately before each run.

### Scripts

| # | File (`docs/sql/` unless noted) | Lines | SHA-256 | Connect to | Commits |
| --- | --- | --- | --- | --- | --- |
| 1 | `p5-trial-database-create.sql` | 101 | `8d08b24c9018f85db70eb4ec8dc0e31b25b61f95b112167c3c53ac9e9aa75ce2` | `postgres` | Yes |
| 2 | `p5-probe-database-create.sql` | 101 | `d63920b2e2a167e3f5d3a50b50712cf535f9d815651191d9df487b5780591c06` | `postgres` | Yes |
| 3 | `p5-migrate-precondition.sql` | 67 | `de1d1a15e225c9f82b3e83bc0800e498882f9adcaaf80e67226f5f67b9c52662` | target | No |
| 4 | `.local/sql-review/p5/baseline-to-20261210212551.nobom.sql` (ignored) | 769 | `10080f80635bbac93d809c384edc639648356abc7f1f2d1a709e03d560144c6d` | target | Yes (own transactions) |
| 5 | `p5-database-catalog-contract.sql` | 794 | `65784a97aa3c2c3819f5421d4a0b91d70697c472bb36dbef9d05bb893575286a` | target | No (read-only) |
| 6 | `p5-football-sport-seed.sql` | 104 | `1fcfeb2d71bad34d51f36adce170d943131bd4965c4bd1e4b2c2bf138fdd129e` | target | Yes |
| 7 | `p5-roles-create.sql` | 105 | `e123a18d8dcee768f18a27f7754591416672fa74ca18aa089f1291bb801fe9ea` | `postgres` | Yes |
| 8 | `p5-roles-drop.sql` | 141 | `2a2e58149d04f54e8e4f78936fd7870493b8004ccf1a7a9849eec6105b74a685` | `postgres` | Yes (two transactions) |
| 9 | `p5-grants-provision.sql` | 287 | `7b5abeaefe1c2344b728a0e6cabbef00dba499fd125b78ac1230b721d34098d3` | target | Yes |
| 10 | `p5-grants-contract.sql` | 309 | `c9b37b21e66deb10cfe6c5616f1c9ff779aba54e9c9a73e033ea307631e410a1` | target | No (read-only) |
| 11 | `p5-grants-rollback.sql` | 115 | `b5594ebd895e6dee74d405b204941bd3d815956a9999fa451bb1da1554c838c1` | target | Yes |
| 12 | `p5-trial-database-drop.sql` | 76 | `306bc5b605a1b48d8bc80189f4791544d562c71a714f4bd683369e99c185d25d` | `postgres` | Yes |
| 13 | `p5-probe-database-drop.sql` | 76 | `b125c821af730b6572b2c95bff4bac61cb816eefc6dee3feb2bc5e5e693c5320` | `postgres` | Yes |
| 14 | `p5-sportstats-test-isolation-contract.sql` (new, K6; row 10 revised 2026-12-14, finding P2-F1) | 177 | `68d0e9dab1527ae529ce52dd99b02b590cf1db9753d2761849587a1ef741c328` | `sportstats_test` | No (read-only) |

"target" means `sportstats_ingest_trial` or `sportstats_commit_probe`; each such script refuses every other database.
The operator is always `sportstats_test` (superuser owner), checked as `current_user = session_user`.

**Migration script (4).** Generated with `dotnet ef migrations script 0 20261210212551_IndexedTextByteBounds`
(Release, `--no-build`, the no-connection design-time factory). As generated (with BOM):
`c61d71d9edea712c9bb5e19464e37ac56f1327ca7beaa4d11ab7c376d58469c5`, equal to the F3 pin
(`recent-form-f3-index-text-bounds-plan.md:204`) and byte-identical to `.local/sql-review/f3/`. The BOM-stripped copy
(first 3 bytes removed) is the file that is run; its hash is pinned above. `has-pending-model-changes`: "No changes
have been made to the model since the last migration." The script contains no GRANT, OWNER, ROLE, database name,
sequence, function, trigger or RLS statement.

**Catalog contract (5)** differs from the F3 contract (`1c61b045...6445`, PASS in F3) only in its header and in
check 1: the allowlisted database names and `current_user = session_user = sportstats_test` (5 non-comment lines).

### Departures from the "P5-1 scope" table

- Rows 1, 2, 12, 13: the create and drop scripts connect to the maintenance database `postgres`, not to
  `sportstats_test`, so that no P5 script runs inside `sportstats_test` except the read-only isolation contract.
  That `postgres` exists is not verified (open item O3).
- Row 5: the catalog contract is the F3 contract retargeted; database-level checks (marker, owner, PUBLIC, grants)
  are in the grants contract (10). It must run as `sportstats_test`: the reader has no access to the history.
- Row 7 and D-P5-2: `sportstats_ingest` has CONNECTION LIMIT 3, not 2. The P5-3 probe needs two writer sessions
  (publisher and stale contender) plus one fresh read-only session. The reader keeps 2.
- Row 8: roles-drop needs either both databases dropped or the grants rollback (11) run in each. It now has two
  transactions: a committed `NOLOGIN` step, then the drop (review finding S-m5).
- Row 9: the reader gets CONNECT, USAGE and SELECT on `sportstats_ingest_trial` only; nothing on the probe
  (addendum, "Probe role").
- New script 14 for the K6 proof, which needs a read-only connection to `sportstats_test` (catalogs are per database).

### Privilege matrix (the exact grants of script 9)

All on both databases unless stated. Both roles: `LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
NOINHERIT PASSWORD NULL`, no memberships, no ownership, no default privileges, no grant option.

| Object | `sportstats_ingest` | Reason (code) | `sportstats_trial_reader` (trial only) | Reason (code) |
| --- | --- | --- | --- | --- |
| database | CONNECT | login for every step | CONNECT | P5-7 |
| schemas `platform`, `football` | USAGE | name resolution | USAGE | as left |
| `platform.sports` | SELECT | sport lookup `EfInitialImportStore.cs:35`; discovery `FootballResolutionDiscovery.cs:16` | SELECT | reader join `EfRecentFormReader.cs:42-96` |
| `platform.competitions` | SELECT, INSERT | discovery `:17`; insert `CompetitionPersistenceSession.cs:21`; compare `EfInitialImportStore.cs:141` | SELECT | reader join |
| `platform.competition_external_ids` | SELECT, INSERT | discovery `:27`; insert `CompetitionPersistenceSession.cs:22` | SELECT | CommitUnknown mapping lookup (G5) |
| `platform.seasons` | SELECT, INSERT | discovery `:19`; insert `SeasonPersistenceSession.cs:20`; combined session reads the season | SELECT | reader join |
| `platform.season_external_ids` | SELECT, INSERT | discovery `:29`; insert `SeasonPersistenceSession.cs:21` | SELECT | G5 lookup |
| `football.teams` | SELECT, INSERT | discovery `:21`; insert `TeamPersistenceSession.cs:27` | none | not read by `ReadCoreAsync` |
| `football.season_teams` | SELECT, INSERT | discovery `:22`; insert `TeamPersistenceSession.cs:29` | SELECT | P5-7 counts, G5 |
| `football.team_external_ids` | SELECT, INSERT | discovery `:31`; insert `TeamPersistenceSession.cs:28` | SELECT | G5 lookup |
| `football.matches` | SELECT, INSERT | discovery `:24`; insert `MatchPersistenceSession.cs:26` | none | not read by `ReadCoreAsync` |
| `football.match_external_ids` | SELECT, INSERT | discovery `:33`; insert `MatchPersistenceSession.cs:27` | SELECT | G5 lookup |
| `football.standing_snapshots` | SELECT, INSERT | insert `EfCombinedIngestionSession.cs:161` | SELECT | reader |
| `football.standing_rows` | SELECT, INSERT | insert `:162` | SELECT | reader |
| `football.ingestion_batches` | SELECT, INSERT | insert `:155`; reads | SELECT | reader |
| `football.match_versions` | SELECT, INSERT | insert `:156`; reads | SELECT | reader |
| `football.coverage_checkpoints` | SELECT, INSERT; UPDATE (`InvalidatedAtUtc`, `InvalidationReason`, `SuccessorId`) | insert `:164`; `ExecuteUpdate` `:193-195` | SELECT | reader |
| `football.checkpoint_matches` | SELECT, INSERT | insert `:165` | SELECT | reader |
| `football.season_ingestion_state` | SELECT, INSERT; UPDATE (`Generation`, `CurrentCheckpointId`, `ManifestBaselineId`) | INSERT by the tool (G4); `FOR UPDATE` `:47` (needs UPDATE on at least one column); `Advance` `CanonicalPersistence.cs:69-71` via `EfCombinedIngestionSession.cs:197`; `Generation` concurrency token in WHERE only | SELECT | reader |
| `platform."__EFMigrationsHistory"` | none | not used at run time | none | |

Not granted to either role: table-level UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN; TEMPORARY or CREATE
on the database; CREATE on any schema; sequence or function privileges (the schema has no sequences or functions: all
keys are client-generated); UPDATE on `match_versions`, `ingestion_batches`, `checkpoint_matches` (immutable). Foreign
key checks run as the table owner and need no grant; `pg_advisory_xact_lock` and `set_config` need none
(`PostgreSqlAdvisoryLockAcquirer.cs`). Explicit entries: trial 60 (ingest 42, reader 18), probe 42.

### Review (read-only, database-engineer and security-engineer roles), findings and fixes

| ID | Severity | Where | Finding | Fix |
| --- | --- | --- | --- | --- |
| S-M1 | major | isolation contract row 7; R9 | Large objects: PUBLIC EXECUTE on `lo_creat`/`lo_create`/`lo_from_bytea` lets either role store data in `sportstats_test`, `postgres`, `template1`; the contract did not check LO ownership or other databases | Row 7 checks `pg_largeobject_metadata.lomowner`; new row 10 checks `pg_shdepend` cluster-wide (no owned object anywhere; ACL entries only in the two P5 databases); R9 and the header state the residual; open item O1 |
| S-m1 | minor | isolation and grants contracts, provision postcondition | Only `platform`, `football`, `public` were checked | Relations and sequences: every non-system schema. Functions: effective EXECUTE in `platform`/`football`; elsewhere explicit grants only (see D-m2) |
| S-m2 | minor | grants (trial DB) | The same LO functions let the reader write large objects in the trial DB | Not changed: revoking PUBLIC EXECUTE on `pg_catalog` functions is a further change; grants contract check 14 detects any owned LO. Open item O1 |
| S-m3 | minor | `p5-roles-create.sql:14-20` | "PASSWORD NULL means no login" holds only under password-based client authentication | Header reworded; R11 and open item O2 |
| S-m4 | minor | contracts | A wrong target gives FAIL rows, not an abort; the catalog contract did not check the user | Catalog check 1 now requires `sportstats_test` as `current_user` and `session_user`. FAIL rows are the established contract pattern; kept |
| S-m5 / D-n5 | minor / nit | `p5-roles-drop.sql` | A login between the session check and `DROP ROLE` is not blocked | Transaction A (dependency checks, `NOLOGIN`, commit), then transaction B (no sessions, no dependencies, drop) |
| S-n1 | nit | grants and isolation contracts | Rows could pass vacuously if a role is missing | Every role-based row now also requires both roles to exist |
| S-n2 / D-n3 | nit | create scripts | If the marker/REVOKE transaction fails after `CREATE DATABASE`, an unmarked database with PUBLIC CONNECT remains and the drop scripts refuse it | Not changed; open item O4. Ordering: roles are created only after both databases are created and marked (P5-2 order) |
| S-n3 | nit | migrate precondition | No `SET search_path`; gap between precondition and migration | No change: SET is omitted on purpose (the migration must see default settings; names are qualified), and the two files run in one psql session through one pipe |
| D-m1 | minor | plan "P5-1 scope" table | Table and scripts disagreed in 5 places | "Departures" above; note under the table |
| D-m2 | minor | function checks | PUBLIC has EXECUTE on functions by default, so any function in `public` would fail the check without a P5 grant | Effective EXECUTE checked only in `platform`/`football`; elsewhere explicit grants (row 6 / check 12) |
| D-n4 | nit | drop scripts | `pg_stat_activity` lists autovacuum workers | Guard counts `backend_type = 'client backend'` only; `DROP DATABASE` stops autovacuum itself |
| D-n6 | nit | catalog contract header | Derivation note was inexact | Corrected; the PG17 notes from F3 are kept |
| P2-F1 (found in P5-2, 2026-12-14) | major (false FAIL, stops P5-2) | `p5-sportstats-test-isolation-contract.sql`, row 10 `cluster_wide_dependencies` | Row 10 allowed ACL dependencies (`deptype = 'a'`) only when `pg_shdepend.dbid` was a P5 database. A `GRANT CONNECT ON DATABASE` is recorded on the database object itself, in the shared catalog `pg_database`, so with `dbid = 0`. After runbook step 7 (grants), row 10 therefore failed (7e). Introduced with the S-M1 fix; missed because both reviews ran before that fix. Confirmed by one read-only `pg_shdepend` query (user, 2026-12-14): all 9 rows `a`; 3 shared rows, all `pg_database`, objects ingest->trial, ingest->probe, reader->trial; all other rows `pg_class`/`pg_namespace` in the P5 databases; `pg_class` 23 per database for ingest (17 table-level + 6 column-level: column grants are separate `pg_shdepend` rows), 15 for the reader; `pg_namespace` 2. | Contract bug, not a privilege problem. Row 10 now also allows `deptype = 'a'` rows with `dbid = 0`, `classid = pg_database` and the object one of the two P5 databases; everything else still fails. Only that condition and its detail text changed. Hash `5a042fce...2f87f2` (172 lines; the version run at runbook step 6, where row 10 correctly passed with no grants) -> `68d0e9da...41c328` (177 lines). Rerun of 7e only, approved by the user. |

Verified by both reviewers, not changed: syntax of every DO body; transaction boundaries; `aclexplode`, MAINTAIN
(PG17), `has_column_privilege` overload, `regclass` rendering under `search_path = pg_catalog`, `pg_shdepend` types,
`datlocale`; grants sufficient for every EF statement (no RETURNING, no sequences, no ON CONFLICT, no other UPDATE);
counts 60/42 and 18 relations; rollback's table-level REVOKE removes column grants; no credentials anywhere.
Reviewer note, not SQL: the public `EfInitialImportStore` still pins `sportstats_test`/`sportstats_app`
(`EfInitialImportStore.cs:213`, `:228`; `:195`, `:210` before P5-4). Closed in P5-4: the K2 overload exists, and the G5
lookup SQL is checked against the reader matrix (`ReaderQueryTests`).

### Static checks and tests

- All 14 files: ASCII, LF, no BOM, newline at end, even number of quotes on every DO line, IF/END IF balanced, no
  password, hash, host, port, connection string, user name or home path.
- No offline test pattern exists for `docs/sql` scripts (the only SQL used by a test is
  `phase-02-9g-external-identity-uniqueness.sql`, in a live test), so none was added.
- `dotnet build SportStats.slnx -c Release`: 0 warnings, 0 errors. `dotnet test SportStats.slnx -c Release --filter
  "Category!=PostgreSQLLive"` with `SPORTSTATS_RUN_POSTGRES_TESTS` and `SPORTSTATS_TEST_CONNECTION_STRING` unset:
  unit 1819/1819, integration 355/355 passed, 0 failed, 0 skipped.

### Open items for the P5-2 approval

- **O1.** Accept the large-object and `postgres`/`template1` residual (R9) as part of K6, or not. Not accepting it
  means revoking PUBLIC EXECUTE on the LO functions, which on `sportstats_test`, `postgres` or `template1` is a
  change K6 forbids.
- **O2.** The user confirms, in their own terminal, that the client-authentication method for the new roles requires
  a password (R11). Tech Lead does not read it.
- **O3.** That the `postgres` maintenance database exists is unverified; if it does not, scripts 1, 2, 7, 8, 12, 13
  refuse to run and nothing changes.
- **O4.** Recovery from a half-created database (unmarked, PUBLIC still has CONNECT) has no script; it would need its
  own reviewed step and approval.

## P5-1 addendum, 2026-12-13: answers to O1-O4 and departures

The user's answers to the open items and departures in "P5-1 record". The scripts are unchanged (their hashes in the
P5-1 record stand). The sections these answers affect were updated in place: R9, R11, the new R12, the P5-2 and P5-3
rows, section 9 and E3.

- **Departure 1: accepted.**
  - The create, drop and role scripts connect to the `postgres` maintenance database.
  - `sportstats_ingest` has CONNECTION LIMIT 3.
  - The reader has nothing on the probe database, so the P5-3 post-commit lookup uses `sportstats_ingest` in a
    `READ ONLY` transaction.
- **Departure 2: accepted as the named exception E3.** Script 14 only, read-only, the K6 proof only. Recorded next to
  E1 and E2.
- **O1: accepted as part of K6.** The large-object and `postgres`/`template1` residual is a known, bounded risk
  (R9). Contracts 10 and 14 must keep detecting it; any FAIL there stops P5-2.
- **O2: the user checks it, before any role exists** (runbook step 0). If any rule lets these roles log in without a
  password from where they could connect, it is recorded as accepted residual **R12**: container-local access only,
  and both roles still get passwords at runbook step 8. No login configuration is changed.
- **O3: the user checks it at runbook step 0.** If the `postgres` database is missing, P5-2 stops. No workaround.
- **O4: accepted, with a rule.** If a create script fails after `CREATE DATABASE` succeeded, stop. Nothing else is
  run on that database. Recovery (drop and recreate) is its own reviewed and approved step.
- **Partial migration: the same rule.** A failed migration means stop; drop and recreate need separate approvals.

**Runbook.** `docs/recent-form-priority-5-p5-2-runbook.md` holds steps 0-9 for the user to run in PowerShell. Every
file is checked against its full SHA-256 on the host and again inside the container, copied with `docker cp`, run with
`psql -f`, and removed from the container afterwards.

## P5-2 record, 2026-12-14: databases, schema, seed, roles and grants in place

The user ran every step of `docs/recent-form-priority-5-p5-2-runbook.md` in their own terminal and pasted the
output. The Tech Lead connected to nothing and compared each paste with the runbook's expected output. Credentials
were set only by the user, in their own session; none appears here. One contract bug was found and fixed (P2-F1);
nothing else in the scripts, the code or the server configuration changed.

**Result: P5-2 passed.** Both databases exist with the P5 marker, are migrated to head
`20261210212551_IndexedTextByteBounds` (5 history rows) and seeded with the football row. Both roles exist, hold
exactly the planned grants, and have passwords. On `sportstats_test` nothing changed: contract 14 and the P4-2 contract
pass, and the live suite still passes 102/102. P5-3 may be planned next; it needs its own approval.

### Results per step

| Step | What | Result | Evidence (from the user's pastes) |
| --- | --- | --- | --- |
| 0.1 | Worktree, HEAD, container | PASS | `git status` clean; HEAD `5a9916c`; container running |
| 0.2 | Host hashes of the 12 files | PASS | All 12 `True` |
| 0.3 | `postgres` exists; no P5 databases or roles (O3) | PASS | `postgres`, `sportstats_test`, `template1`; no P5 objects; exit 0 |
| 0.4 | Baseline on `sportstats_test` | PASS | F3 contract rows 1-21 `t`, row 90 present, OVERALL `t`; history 5 rows at the head; server 170011. P4-2 contract rows 1-14 `t`, OVERALL `t`, 56 explicit entries. Cleanup `0`/`1` |
| 0.5 | Login rules (O2) | PASS; **R12 applies** | Route A (socket in the container) `trust`; route B (loopback in the container) `trust`; route C (host, published port) `scram-sha-256`; `has_error` none; exit 0. Only verdict lines were pasted |
| 1 | Create `sportstats_ingest_trial` | PASS | No output, exit 0; cleanup `0`/`1`. An extra read-only rerun of the 0.3 query before the create showed the same three lines |
| 2 | Create `sportstats_commit_probe` | PASS | No output, exit 0; cleanup `0`/`1` |
| 3 | Migrate trial; catalog contract | PASS | Precondition + migration in one psql call: no output, exit 0. Contract rows 1-21 `t`, OVERALL `t`, exit 0: 18 tables, 183 columns, 29 PK/AK, 32 FKs (31 RESTRICT + 1 CASCADE), 75 checks, 50 named indexes (79 in total), UTF8, history 5 rows at the head |
| 4 | Migrate probe; catalog contract | PASS | No output, exit 0. Contract row 1 `sportstats_commit_probe`, OVERALL `t`, exit 0 |
| 5 | Seed football on trial and probe | PASS | Both: no output, exit 0 (each seed checks its own postcondition) |
| 6 | Create roles; contract 14 on `sportstats_test` (E3) | PASS | Roles script: no output, exit 0. Contract 14 (`5a042fce...`) rows 1-10 `PASS`, OVERALL `PASS`, exit 0; 18 relations checked; 0 explicit entries; row 9 `datacl set` |
| 7a/7c | Grants on trial, then probe | PASS | Both: no output, exit 0 |
| 7b | Contract 10 on trial | PASS | OVERALL `PASS`; row 12 `observed=60 expected=60` |
| 7d | Contract 10 on probe | PASS | OVERALL `PASS`; row 12 `observed=42 expected=42` |
| 7e | Contract 14 on `sportstats_test` | FAIL, then PASS after P2-F1 | First run: row 10 `FAIL`, OVERALL `FAIL` (contract bug, below). Rerun with `68d0e9da...` (commit `a690d1c`): rows 1-10 `PASS`, OVERALL `PASS`, exit 0; row 10 shows the revised detail |
| 7f | P4-2 contract | PASS | Rows 1-14 `t`, OVERALL `t`, exit 0 |
| 8.1 | Logging and hashing settings, before any password | PASS | `scram-sha-256` / `none` / `-1`, exit 0. Run before 8.2 (user's statement), and again afterwards with the same values |
| 8.2 | `\password` for both roles | PASS | "no errors". No password, verifier or log line was pasted |
| 9.1 | Contract 14 and P4-2 contract; cleanup | PASS | Contract 14 (`68d0e9da...`) OVERALL `PASS`, exit 0. P4-2 contract rows 1-14 `t`, OVERALL `t`, 56 entries, history head unchanged, exit 0. Cleanup `0`/`1`; `/tmp` count 0 |
| 9.2 | Live suite (`Category=PostgreSQLLive`) | PASS | Integration: failed 0, passed 102, skipped 0, total 102. Unit project: no test matches the filter (expected). Exit 0 |

### Finding P2-F1 (contract bug, fixed during P5-2)

Row 10 of contract 14 rejected the database CONNECT grants, which PostgreSQL records in `pg_shdepend` with `dbid = 0`
(the database is a shared object). A read-only query run by the user confirmed a contract bug, not a privilege
problem: 9 dependency rows, all of type `a`; exactly 3 shared `pg_database` rows (ingest on trial, ingest on probe,
reader on trial); all others `pg_class`/`pg_namespace` in the two P5 databases; `pg_class` 23 per database for ingest
(17 table-level + 6 column-level, so column grants are separate `pg_shdepend` rows) and 15 for the reader;
`pg_namespace` 2. The fix (commit `a690d1c`, approved by the user) changed only that condition and its detail text;
only 7e was rerun. Step 6 ran the old version correctly, because no grants existed then. Details in the P5-1 record
findings table, row P2-F1.

### Deviations and observations

- **Pastes were incomplete in places; OVERALL is the proof.** The user's console copy lost or shortened lines: step 3
  was abbreviated, step 4 rows 2-21 were summarized, 7b row 14 and 7d row 7 were missing, the first 7e paste had a
  cut-off row 4 and missing Procedure S lines, and the 9.1 contract 14 paste lacked rows 3, 6 and 7 although taken
  from the capture file. In each case OVERALL is `PASS`/`t` only if every check row exists and passes, and the exit
  code was 0. From 7e on, output was captured with `Tee-Object`.
- **Row 90 text.** In the pasted row 90 of the catalog contracts (steps 0.4, 3, 4), the line break after
  `CK_ingestion_batches_capture` is missing. The contracts join the definitions with a newline
  (`p5-database-catalog-contract.sql:788`, `recent-form-f3-pg17-catalog-contract.sql:782`), so a console or paste
  artifact is likely; the cause is unverified. Row 19 (exact comparison of all 75 definitions) was `t`; no impact.
- **R9 wording.** R9 says `sportstats_test` "keeps the default database ACL". Contract 14 row 9 reports `datacl set`:
  the list became explicit when R3 granted CONNECT and TEMPORARY to `sportstats_app`
  (`postgres-test-app-role-provision.sql:147`). The P5 roles still get CONNECT and TEMPORARY only through PUBLIC (row 6
  found 0 explicit entries; row 8 no memberships), so the accepted residual is unchanged. Wording only.
- **9.2 first attempt.** The user's first run had the opt-in and connection variables unset, so every test skipped
  (total 95, skipped 95, exit 0) and nothing connected. Not part of the comparison; the second run, with the
  variables set by the user in their own session, is the result above. The variables were removed afterwards.
- **Privacy.** One paste (step 0.4) showed the Windows user name in the prompt; it was not copied anywhere.

### State after P5-2

- Databases `sportstats_ingest_trial` and `sportstats_commit_probe`: marker set, PUBLIC revoked, migrated to the
  head, football seeded, no other data.
- Roles `sportstats_ingest` and `sportstats_trial_reader`: grants as in the privilege matrix (contract 10: 60 entries
  on trial, 42 on probe), passwords set. R12 applies: from inside the container they can log in without a password;
  from the host a password is required.
- `sportstats_test` and `sportstats_app`: unchanged (P4-2 contract, contract 14, live suite 102/102).
- No ingestion has run; `EfCombinedIngestionWriter.ApplyAsync` and the public reader still throw. E1 and E2 are not
  used yet.
- Next: P5-3 (the commit probe on `sportstats_commit_probe`) needs its own plan review and approval.

## P5-3 plan, 2026-12-14: commit probe harness (code and offline tests only)

Nothing was run against a database and no provider was contacted. No production code, script, role, grant,
configuration, migration or gate changed. The harness is three new test files; the live run is a separate step that
the user runs after approval.

### Facts (checked by the Tech Lead)

1. **Creating the synthetic scope as `sportstats_ingest`.**
   - InitialImport is **not** usable without production change 2. Its target check pins `sportstats_test` and
     `sportstats_app` (`EfInitialImportStore.cs:189-210`, `:195`). It also guards `PreviewAsync` and
     `ResolveFootballSportIdAsync` (`:23`, `:34`). E2 permits committing through `ApplyForSafetyVerificationAsync` on
     the probe, but the K2 overload that would let it reach the probe is P5-4 work. **Not used.**
   - **Route used: direct EF inserts in a test-owned transaction**, the same rows the P4 harness seeds inside its
     rolled-back transaction (`RecentFormPostgreSqlScenarios.cs:157-166`, `RecentFormSyntheticScope.cs:110-128`),
     here committed. That is 1 competition, 1 season, 20 teams and 20 season teams, 380 matches, the
     competition/season/team/match external mappings and one `season_ingestion_state` row at generation 0. Every
     statement is an `INSERT` on a table where the privilege matrix grants `sportstats_ingest` INSERT ("P5-1 record").
     The football sport row is read and attached unchanged.
   - **No production change is needed for P5-3.**
2. **CommitUnknown and the recovery lookup.**
   - **The CommitUnknown handling exists.** `commitAttempted` is set immediately before `CommitAsync`
     (`CombinedIngestionOperation.cs:89-90`). Any exception after that gives `CommitUnknown` /
     `authoritative_batch_lookup_required` (`:106-110`). A failed rollback or disposal afterwards gives the same
     (`:113-126`).
   - **The read-only lookup does not exist in production (G5).** `FindBatchAsync` needs the write lock
     (`EfCombinedIngestionSession.cs:50-55`).
   - For P5-3 it is built **test-only** (`CommitProbeLookup`). It runs on a fresh session as `sportstats_ingest` in
     `SET TRANSACTION READ ONLY`, verified through `transaction_read_only = on`, and always rolls back (departure 1).
   - It selects batches by (StateId, IdempotencyKey) or by batch id. It returns exactly one of `Committed`,
     `NotCommitted` or `Conflict`, and it never retries.
   - The expected fingerprint is recomputed from what the caller holds, with the operation's formula (`:41-45`). An
     offline test proves it equals the stored value.
   - The production lookup stays a P5-4 tool deliverable.
3. **A fresh scope per run or per scenario is impossible without a production change.**
   - The writer pins provider competition `2021` and season `2502`:
     - the approval check at `CombinedIngestionOperation.cs:150-151`;
     - the snapshot and the batch at `:237` and `:313`;
     - the season reread at `EfCombinedIngestionSession.cs:100-111`, which uses `StandingsImportContracts.cs:9-13`.
   - Every external-ID table has a unique `UX_<table>_identity` on (ProviderKey, IdentityScope, ExternalId)
     (`EntityConfigurations.cs:161-163`).
   - `season_ingestion_state` is unique per season and scope (`CanonicalPersistenceConfiguration.cs:35`), and the
     writer accepts only TOTAL / REGULAR_SEASON / no group (`CombinedIngestionOperation.cs:150-153`).
   - So one database holds exactly one writer-eligible scope, ever (R10).
   - **User decision, 2026-12-14: the single-shot chain.** One scope; the four gaps run as ordered steps of one test.
     A read-only precheck refuses before any write unless the probe is exactly as P5-2 left it. A rerun needs drop and
     recreate, each separately approved.
   - Identifiers inside the scope (competition, season, team, match and state UUIDs) are still random per run
     (`RecentFormSyntheticScope.cs:35,90`).
4. **95 versus 102 in the P5-2 step 9.2 runs (offline finding, for the record).**
   - The live category has 94 `[GuardedPostgreSqlFact]` tests and one `[GuardedPostgreSqlTheory]` with 8
     `InlineData` rows (`RecentFormPostgreSqlTests.cs:51-60`).
   - With the opt-in set, the theory expands to 8 cases: 94 + 8 = 102.
   - With it unset, the attribute sets `Skip` (`RecentFormPostgreSqlTests.cs:142-149`). xUnit 2.9.3
     (`SportStats.IntegrationTests.csproj:12`) then reports a skipped theory as one test without enumerating its
     data: 94 + 1 = 95.
   - Reproduced offline on 2026-12-14 with every `SPORTSTATS_*` variable unset: `Category=PostgreSQLLive` gives
     total 95, skipped 95.

### Harness design

**Files.** All in `tests/SportStats.IntegrationTests`. No existing file changed.
- `CommitProbeDatabase.cs`: the fixture, its guards, its interceptors, `[CommitProbeFact]` and the collection.
- `CommitProbeScenarios.cs`: the lost-response seam, the lookup, the fingerprint helper and the chain.
- `CommitProbeTests.cs`: the live test and the offline tests.

**Why the existing project, not a new one.** The seam and the chain need the internal
`CombinedIngestionOperation`, `EfCombinedIngestionSession` and `ICombinedIngestionSession`. `InternalsVisibleTo`
lists only `SportStats.UnitTests`, `SportStats.IntegrationTests` and `SportStats.InitialImport.Verification`
(`src/SportStats.Infrastructure/Properties/AssemblyInfo.cs:3-5`). A new project would need a new line there, which
is a production change. The project also already holds the synthetic scope.

**Fixture guards.** The fixture (`CommitProbeDatabase`) is separate from `PostgreSqlTestDatabaseFixture`, which is
unchanged.
- **Opt-in:** `SPORTSTATS_RUN_COMMIT_PROBE` must be exactly `1`. It is checked by the attribute, which skips
  otherwise, and again by `OpenAsync` before any connection object exists.
- **Connection:** only `SPORTSTATS_PROBE_CONNECTION_STRING`. The live suite's two variables are never read.
- **Client-side checks.** These must hold, or the connection is refused:
  - `Database` exactly `sportstats_commit_probe` and `Username` exactly `sportstats_ingest` (ordinal comparison);
  - one non-empty host;
  - `Pooling=false` and `Enlist=false` written by the operator (not silently corrected);
  - no `Options` and no `Search Path`.
  - The fixture then forces `IncludeErrorDetail`, `LogParameters` and `PersistSecurityInfo` off and sets an
    application name.
- **Server-side checks**, on every new session and again inside the seed transaction before COMMIT:
  - `current_database()`, `current_user` and `session_user` match the target;
  - no SUPERUSER, CREATEDB, CREATEROLE, BYPASSRLS or REPLICATION;
  - no role membership at all;
  - the database comment equals the P5-2 marker `sportstats-p5-disposable:sportstats_commit_probe`
    (`docs/sql/p5-probe-database-create.sql:78`).
- **Refusal messages carry no value.** Provider exceptions are replaced, never wrapped.
- **Defence in depth on top of the grants.** EF may never open or reopen a connection. Writer contexts admit plain
  `SELECT`, `INSERT` into the 16 granted tables and `UPDATE` of `season_ingestion_state` / `coverage_checkpoints`
  only. Lookup contexts admit plain `SELECT` only.

**Category.** `[Trait("Category","PostgreSQLCommitProbe")]` and its own non-parallel collection.
- It is excluded by the new offline filter `Category!=PostgreSQLLive&Category!=PostgreSQLCommitProbe` and is not
  part of `Category=PostgreSQLLive`: verified, 95 tests and none of them a probe test.
- **Caveat:** the older offline filter `Category!=PostgreSQLLive`, and an unfiltered `dotnet test`, still discover
  the probe test. It is then skipped (total 443, skipped 1, verified). Even with that filter it cannot connect
  without its own opt-in and its own connection variable.

**CommitUnknown seam (test-only).** `LostCommitResponseSession` forwards every call to the real
`EfCombinedIngestionSession`.
- `CommitAsync` runs the real COMMIT to completion, then throws `LostCommitResponseException`.
- It permits exactly one commit, so no blind retry is possible.
- The operation's own catch produces `CommitUnknown`. Production code is unchanged.

**Assertions.** Every assertion reads from a fresh, separately opened and verified session, never from the writing
one. At most three probe sessions are open at once (CONNECTION LIMIT 3).

### The four scenarios: one ordered chain, 28 checks

The run commits three times: the seed, generation 0 to 1, and generation 1 to 2. All of it stays in
`sportstats_commit_probe`.

| Step | What happens | Acceptance (all from fresh sessions) |
| --- | --- | --- |
| 0. Precheck | Read-only: exactly one football sport; no competition, season, team, competition or season mapping, state or batch | Otherwise the run stops **before any write** with a value-free message |
| Seed | One transaction inserts the synthetic scope and the generation-0 state, verifies the server identity inside the transaction, then commits | `seed_visible_from_fresh_session`: state generation 0 with no pointers; 20 season teams, 380 matches, 20 team and 380 match mappings |
| Gap 1: visibility after a real COMMIT | Session B (contender) is opened and verified first and stays idle. Session A runs the real operation with the real session: request `p5-probe-publication-1`, baseline 0 | A returns `Published`, generation 1, with a checkpoint. A fresh session sees: generation 1; current and baseline pointers on that checkpoint; checkpoint complete, reconciled, 380 expected, not invalidated; batch `Published` 0→1 with the expected fingerprint; 380 members; 380 versions; 22 finished; 20 standing rows (9 checks) |
| Gap 2: stale baseline after another session's committed publication (not lock contention) | B, opened before A's commit but with no transaction yet, runs `p5-probe-stale-contender` at baseline 0 | `StaleGeneration`, `recapture_required`, generation 1. A fresh session sees no batch for that key or id, still 1 batch, generation 1 and the same pointer. The lookup for the stale request says `NotCommitted` (3 checks) |
| Gap 3: CommitUnknown recovery | Session A2 runs `p5-probe-publication-2-lost-response` at baseline 1 (unchanged fields, generation 2) through the seam. No retry | Caller sees `CommitUnknown` / `authoritative_batch_lookup_required` with no generation or checkpoint; exactly one commit call, and the real COMMIT returned; the seam's staged fingerprint equals the recomputed one. A fresh read-only lookup gives `Committed`, exactly one row, 1→2 `Published`. Controls: an unsent key gives `NotCommitted`; a wrong fingerprint gives `Conflict`. A fresh session sees generation 2, the pointer on the generation-2 checkpoint (batch 5103), the baseline still on generation 1, and generation 1 invalidated with successor generation 2 and reason `superseded_by_reconciled_capture` (8 checks) |
| Gap 4: durability after closing and reconnecting | Every probe session is disposed (non-pooled; pools cleared). A new session is opened | No other `sportstats_ingest` session open (`pg_stat_activity`, polled up to 5 s). Generation 2; two `Published` batches 0→1 and 1→2 with their fingerprints; the lifecycle chain; 760 versions and 760 members; 2 snapshots and 40 standing rows; seed identities intact (7 checks) |

The test passes only with 0 failed checks and exactly 28 checks run.

**Offline proof of the parts that can be checked without a database** (92 offline tests in total):
- the generation-2 publication with unchanged fields is `Published` (an in-memory session with the generation-1
  predecessors and manifest);
- a stale baseline stages nothing;
- the seam reports `CommitUnknown` after exactly one commit, also when the rollback afterwards fails;
- the lookup classification;
- the fingerprint equality;
- every guard;
- the public gates.

### What stays unverified after P5-3

- Durability across a **server restart** (only close-and-reconnect is covered).
- A stale contender that is **blocked on the lock** while A commits. B is open before A's commit but runs after it;
  P4 covered lock waits only with rollback.
- A **real** lost response (a broken network or connection). The seam simulates it after a successful COMMIT, so a
  COMMIT that never reached the server is shown only through the `NotCommitted` controls.
- The production lookup and tool (G5, P5-4), InitialImport on the probe (K2/E2), the reader role,
  `ReadCoreAsync` on committed data (E1 is for the trial only), real provider data and performance.
- Transport: `SslMode` is not constrained. Over the published port the password exchange is SCRAM (R12, route C), but
  the session itself may be unencrypted. Accepted as local-only (security review m4).
- `pg_stat_activity` in gap 4 counts `sportstats_ingest` sessions on the probe database only. Keep no other session
  of that role open on the probe during the run.

### Live run (user, after approval)

Run it once, in one PowerShell session, from the worktree (`.local/complete-standings`), at commit `8fc9792`
(`8fc97921577b52a2df5831911c1f59405ca38926`). The probe code is from `86661db`; `8fc9792` changes only CLAUDE.md. The plan
document may show as modified: it holds the uncommitted reset plan, which is committed later together with the run
record. Any other modified or untracked file means stop.

```powershell
git rev-parse --short HEAD          # must print: 8fc9792
git status --short                  # must print exactly one line: " M docs/recent-form-priority-5-controlled-capture-plan.md"
git diff --quiet HEAD -- src tests tools; "code-unchanged=$LASTEXITCODE"   # must print: code-unchanged=0
Remove-Item Env:SPORTSTATS_RUN_POSTGRES_TESTS, Env:SPORTSTATS_TEST_CONNECTION_STRING, Env:PGOPTIONS -ErrorAction SilentlyContinue
$env:SPORTSTATS_RUN_COMMIT_PROBE = '1'
$probeSecret = Read-Host -AsSecureString 'sportstats_ingest password'
$probePlain = [System.Net.NetworkCredential]::new('', $probeSecret).Password
$env:SPORTSTATS_PROBE_CONNECTION_STRING = "Host=127.0.0.1;Port=55432;Database=sportstats_commit_probe;Username=sportstats_ingest;Pooling=false;Enlist=false;Password='" + ($probePlain -replace "'", "''") + "'"
Remove-Variable probePlain, probeSecret
try {
    dotnet test tests/SportStats.IntegrationTests/SportStats.IntegrationTests.csproj -c Release --filter "Category=PostgreSQLCommitProbe" --logger "console;verbosity=detailed" | Tee-Object -FilePath .local/p5-3-commit-probe-run.txt
    "exit=$LASTEXITCODE"
} finally {
    # Runs even after Ctrl+C or an error: no opt-in and no password-bearing string stay in the session.
    Remove-Item Env:SPORTSTATS_RUN_COMMIT_PROBE, Env:SPORTSTATS_PROBE_CONNECTION_STRING -ErrorAction SilentlyContinue
}
```

- Do not echo or paste either variable. The `finally` block removes both even when the run is interrupted. The capture
  file is under the ignored `.local/`. The test output contains
  only check names, dispositions and counts.

**Expected result:**
- `Passed!  - Failed: 0, Passed: 1, Skipped: 0, Total: 1` for `SportStats.IntegrationTests.dll`;
- 28 `PASS` lines and no `FAIL` line;
- `checks=28 failed=0`;
- the line `exit=0`.

**Stop rules:**
- Any other result: stop. **Do not rerun.** The precheck would refuse anyway once anything was written.
- Paste the `Passed!`/`Failed!` line, the `PASS`/`FAIL`/`NOTE` lines and the exit code.
- An aborted run prints `FAIL aborted_at_<step>:<exception type>[:<SQLSTATE>]` after the checks it reached. `precheck` means
  nothing was written.
- If the seed committed and a later step failed, the probe is used up: the precheck refuses every rerun.
- Any later failure leaves partial synthetic data in the probe, which cannot be deleted (R10). Recovery is drop and
  recreate, each with its own approval.

**Reset plan if the run fails (pre-agreed with the user, 2026-12-14; approved in principle).**
1. **Diagnose first, from `.local/p5-3-commit-probe-run.txt` only.** Use the `PASS`/`FAIL`/`NOTE` lines and any
   `aborted_at_<step>` line. There is no rerun and no database inspection by the Tech Lead. If the cause is in the
   harness or code, the fix follows the usual way: a proposal, the user's approval, offline verification, a commit.
2. **Then the Tech Lead prepares a short reset runbook from the existing reviewed scripts only.** No new SQL; the
   hashes are those of the P5-1 record and are rechecked on the host and in the container before each step, as in
   P5-2:
   - drop the probe: script 13 `p5-probe-database-drop.sql` (`b125c821...5320`);
   - create the probe: script 2 `p5-probe-database-create.sql` (`d63920b2...1c06`);
   - migrate: script 3 `p5-migrate-precondition.sql` (`de1d1a15...2662`) and the BOM-stripped migration
     (`10080f80...4c6d`) in one psql call, then the catalog contract, script 5 (`65784a97...286a`);
   - seed: script 6 `p5-football-sport-seed.sql` (`1fcfeb2d...129e`);
   - grants: script 9 `p5-grants-provision.sql` (`7b5abeae...98d3`), then contract 10 `p5-grants-contract.sql`
     (`c9b37b21...10a1`, expecting 42 entries on the probe), and contract 14 (`68d0e9da...c328`) on
     `sportstats_test` as the unchanged-isolation check.
3. **The user runs every step and approves the drop at the moment it happens.** Script 13's header says "only
   after P5-8 is recorded"; this pre-agreed reset is a named departure from that rule, for the probe only. The
   trial database, the roles and their passwords, and `sportstats_test` are not touched. The probe gets a new
   database with the same grants; `sportstats_ingest`'s password is unchanged.
4. A second probe run after a reset needs its own go-ahead.

### Review and offline verification (2026-12-14)

Two read-only reviews were run: security-engineer, and backend-engineer for the live-path mechanics. Neither found a
blocker.

**Fixed in the harness:**
- **Security.**
  - The runbook removes both probe variables in `finally` (M2).
  - A cancelled open is replaced by a value-free cancellation (m1).
  - The server check also requires `current_setting('role') = 'none'`, and the runbook removes `PGOPTIONS` (m2).
  - Doc comments are accurate about discovery (m3).
  - The guard tests use a fake-password literal that does not look like a real secret (n2).
  - The `pg_stat_activity` count is limited to the probe database (n3).
- **Backend.**
  - An aborted chain still returns its evidence with an `aborted_at_<step>` failure (M1).
  - The `pg_stat_activity` scope (M2, same fix as n3).
  - Runbook wording for the used-up probe (M3) and for the stale case being a stale baseline, not lock contention (N1).
- **Accepted:** the client allow-list is defence in depth only, and the grants decide.
- **Accepted by the user, 2026-12-14:** `SslMode` is unconstrained (security m4, listed above). Local-only.

**Open for the user (security M1).**
- CLAUDE.md's offline routine unsets only the two live-suite variables and runs unfiltered or with
  `Category!=PostgreSQLLive`. Either one discovers the probe test, which is then skipped without its own opt-in.
- If `SPORTSTATS_RUN_COMMIT_PROBE` and `SPORTSTATS_PROBE_CONNECTION_STRING` were both left set in a shell, such a
  run would execute the probe.
- The precheck makes a second execution refuse once anything was written.
- Changing CLAUDE.md, to the new filter and to unsetting all `SPORTSTATS_*` variables, needs the user's approval.
  It is not made here.

**Flaky test found and contained.** `ApiStartupTests` startup-failure cases intermittently failed (2 of about 9 full
runs) with `ObjectDisposedException` from `WebApplicationFactory`'s `DeferredHost.StartAsync`. That is a timing race
in the existing tests. It did not appear in 5 runs without the probe tests. The probe's CPU-heavy offline tests now
run in their own non-parallel collection: 10 of 10 runs green afterwards. `ApiStartupTests` is unchanged; the race
itself is pre-existing and not fixed here.

**Known issue KI-1 (user decision 2026-12-14: a separate follow-up task, not fixed in P5-3).** The `ApiStartupTests`
startup-failure cases (`InvalidServiceNamePreventsStartup`, `OverlongConfigurationFailsWithoutEchoingItsValue`) are
flaky under CPU load: a `WebApplicationFactory` timing race, `ObjectDisposedException` in
`DeferredHost.StartAsync`, 2 of about 9 full offline runs before the containment.

**Offline results.** Every `SPORTSTATS_*` variable was unset.

| Command | Result |
| --- | --- |
| `dotnet build SportStats.slnx -c Release` | 0 warnings, 0 errors |
| `dotnet test SportStats.slnx -c Release --filter "Category!=PostgreSQLLive&Category!=PostgreSQLCommitProbe"` | integration 447 passed / 0 failed / 0 skipped (355 before P5-3, plus 92 new); unit 1819 passed / 0 failed |
| Discovery only, `Category=PostgreSQLCommitProbe` | total 1, skipped 1 (no connection) |
| Discovery only, `Category=PostgreSQLLive` | total 95, skipped 95, no probe test (no connection) |

`git diff --check` is clean. Changed: this document; new: the three `CommitProbe*.cs` files. No other file changed.

## P5-3 record, 2026-12-14: commit probe run

The user ran the live-run section once, in their own PowerShell session, and pasted the output. The Tech Lead
connected to nothing and compared the paste with the expected result. Credentials were entered only through
`Read-Host`; none appears in the paste or here. Paths are sanitized to `<home>`.

**Result: P5-3 passed. The four P4-6 commit gaps are closed on PostgreSQL.**
- `CommitProbePostgreSqlTests.SingleShotChainClosesTheFourCommitGaps` passed in 5 s.
- `Test Run Successful`, total 1, passed 1, and `exit=0`.
- `checks=28 failed=0`: 28 `PASS` lines (seed 1, gap 1 9, gap 2 3, gap 3 8, gap 4 7) and no `FAIL` line.

| Gap | Evidence (from the paste) |
| --- | --- |
| Precheck and seed | `NOTE precheck: probe untouched`; `PASS seed_visible_from_fresh_session` |
| 1. Visibility after a real COMMIT | `PASS gap1_writer_returned_published`, then 8 `PASS` from a fresh session: generation 1, pointers, complete checkpoint, published batch with the expected fingerprint, 380 members, 380 versions, 22 finished, 20 standing rows |
| 2. Stale after another session's committed publication | `NOTE ... disposition=StaleGeneration reason=recapture_required generation=1`; `PASS` nothing written by the contender; lookup `NotCommitted` |
| 3. CommitUnknown recovery | `NOTE ... disposition=CommitUnknown reason=authoritative_batch_lookup_required commitCalls=1 realCommitReturned=True rollbackAfterCommitFailed=True`; `NOTE gap3 lookup: outcome=Committed rows=1`; `PASS` for exactly one real commit, the fingerprint, `Committed`, the `NotCommitted` and `Conflict` controls, state at generation 2, generation 1 superseded |
| 4. Durability after closing all sessions and reconnecting | `PASS` no other probe session open; generation 2; two published batches; the lifecycle chain; 760 versions and members; 2 snapshots and 40 rows; seed identities intact |

**Observations.**
- `rollbackAfterCommitFailed=True`: the rollback attempted after the real COMMIT failed, as the backend review
  predicted. The operation still reported `CommitUnknown` (`CombinedIngestionOperation.cs:113-126`).
- The paste lacks the `NOTE gap1 writer: ...` line, and the summary is the detailed logger's "Test Run Successful"
  block, not the `Passed!` one-liner. The user's console copy is known to drop lines. The capture file
  `.local/p5-3-commit-probe-run.txt` holds the full output. `PASS gap1_writer_returned_published` and the check
  count prove the step.
- **Deviation (user's answer, 2026-12-14): the pre-checks cannot be confirmed.** The output of the three
  precondition lines (HEAD `8fc9792`, `git status`, `code-unchanged=0`) was not pasted. The build lines show only
  that the worktree's projects were built. HEAD was `8fc9792` and the tree held only the plan document change when
  the runbook was handed over; nothing proves which state the run used.

**State after P5-3.**
- `sportstats_commit_probe` now holds, permanently:
  - one synthetic PL 2026 scope;
  - its state at generation 2;
  - two published batches, `p5-probe-publication-1` and `p5-probe-publication-2-lost-response`;
  - two checkpoints, generation 1 superseded;
  - 760 match versions;
  - 2 standing snapshots.
- The probe is used up (single-shot, R10). The reset plan above was not needed.
- No change to `sportstats_ingest_trial`, `sportstats_test`, the roles, the grants or any gate.
- Still unverified: a server restart, a contender blocked on the lock, a real network loss, and the production
  lookup and tool (P5-4).
- **Next: P5-4** (tool code, the D-P5-3 production changes and I1), with its own plan and approval.
- KI-1 (flaky `ApiStartupTests`) remains open as a separate follow-up.

## P5-9 plan (added 2026-12-14): show the trial data locally

**Answered 2026-12-16:** D-P5-9-1 (a), D-P5-9-2 (b) and D-P5-9-3 (a) with the committed proxy variant. The scripts and steps are in
`docs/recent-form-priority-5-p5-9-runbook.md`; where the two differ, the runbook applies.

**Plan only.** Nothing here is written, run or approved yet beyond adding the phase. It comes after P5-7 has verified
the trial batch, and it must finish before the trial database is dropped (P5-8 retention). It is local-only: no
deployment, no publication of provider data, no change to any gate. Public Recent Form stays closed: the standings
response hard-codes `recentForm` as unavailable (`StandingsContracts.cs`, `RecentForm => new("unavailable", ...)`).

### Facts (checked by the Tech Lead, read-only)

- **What the read API queries.** Five endpoints, `Program.cs:45-49`. Their readers touch exactly seven relations:
  `platform.sports`, `platform.competitions`, `platform.seasons`, `football.teams`, `football.matches`,
  `football.standing_snapshots` and `football.standing_rows`.
  - Sources: `EfCompetitionReader.cs:29-32`, `EfCompetitionSeasonReader.cs`, `EfTeamReader.cs:27`,
    `EfMatchReader.cs:27-44`, `EfStandingsReader.cs:38-50`.
- **`sportstats_trial_reader` cannot serve the API.** It has no SELECT on `football.teams` or `football.matches`
  (privilege matrix, "P5-1 record").
- **What the screens will show.**
  - Matches come from canonical `football.matches`: status and scores as they were at the P5-6 bootstrap, create-only
    (R2). They are not from the ingested `match_versions`, so later results are not visible there.
  - Standings come from the latest PL 2026 snapshot (`EfStandingsReader.cs:38-39`), i.e. the P5-6 batch's snapshot.
    The response labels `pointsAuthority`, `coverage` and `freshness` as `unverified`.
- **Connection.**
  - The API reads `ConnectionStrings:SportStats` (`DatabaseConnectionString.cs:11-37`; it requires host, database
    and username).
  - User secrets are enabled with `UserSecretsId` `SportStats-Api-local-development` (`SportStats.Api.csproj:3`).
    That id is shared by every worktree and branch on this machine.
  - The launch profile is `http://localhost:5080`, Development (`launchSettings.json`).
  - The API never migrates and has no database health check.
- **Frontend.** `phase/03-frontend` (worktree `.local/phase03-frontend`) is in API mode with `?source=api`.
  - It calls `/api` on the same origin (`frontend/src/api/client.ts`, `createApiClient('/api')`).
  - `vite.config.ts` has no proxy, and its README (lines 93-96) says a separately authorized environment must serve
    or proxy `/api`. The API has no CORS configuration.
- **The two branches.** They diverge at `f3d7bc6` (the read APIs). Since then, `phase/complete-standings` changed
  the standings response: optional statistics, `statisticsAvailability`, `recentForm`, and the snapshot labels.
  - The frontend contract already declares these fields as optional (`frontend/src/api/contracts.ts:12-29`).
  - The other endpoints' contracts are unchanged.
  - So the API from `phase/complete-standings` and the frontend from `phase/03-frontend` should be compatible
    without a merge. This is to be confirmed in P5-9c.

### Decisions for the user

**D-P5-9-1. Read account for the API. Recommended: (a).**
- **(a) A new role, `sportstats_trial_api`.**
  - Attributes: LOGIN, NOSUPERUSER, NOCREATEDB, NOCREATEROLE, NOREPLICATION, NOBYPASSRLS, NOINHERIT, no memberships,
    PASSWORD NULL until the user sets it.
  - CONNECTION LIMIT 5; the API's connection string caps its pool at `Maximum Pool Size=4`.
  - Grants: CONNECT on `sportstats_ingest_trial` only; USAGE on `platform` and `football`; SELECT on exactly the
    seven relations above. Nothing on the probe, nothing on `sportstats_test`, no write of any kind.
  - Scripts, in the P5-1 pattern (precondition and postcondition DO blocks, value-free errors, ASCII/LF, pinned
    hashes, the user runs them):
    - role create;
    - grants provision on the trial database;
    - a read-only grants contract (exact ACL, 7 relations, nothing owned, no memberships);
    - grants rollback;
    - role drop.
  - **Isolation contract 14 must also cover the new role**, since roles are cluster-wide (R9). That means a revised
    version with a new hash, reviewed like P2-F1.
  - The verification role keeps its narrow purpose.
- **(b) Grant `sportstats_trial_reader` SELECT on `football.teams` and `football.matches`.** Fewer scripts, but:
  - contract 10 changes (60 entries become 62);
  - the P5-7 verification role would also serve a pooled, long-running API.
  - Not recommended.

**D-P5-9-2. How the API gets the connection. Recommended: (a).**
- **(a) User secrets, as requested**, set and removed by the user in their own terminal:
  - `dotnet user-secrets set "ConnectionStrings:SportStats" "<value>" --project src/SportStats.Api`, with the
    password read through `Read-Host -AsSecureString` as in P5-3;
  - afterwards, `dotnet user-secrets remove "ConnectionStrings:SportStats" --project src/SportStats.Api`.
  - Risks:
    - The store is plain JSON under the user profile.
    - The id is shared with every worktree, so an API started from another branch while the secret is set would
      also reach the trial database (read-only through this role).
    - Setting it overwrites any existing value. The user checks that first, themselves; the Tech Lead never reads
      it.
- **(b) Session-only:** `$env:ConnectionStrings__SportStats`, set in the one PowerShell session that runs the API.
  Nothing persists, and it goes away with the session. Offered as an alternative.

**D-P5-9-3. Bringing the two branches together. Recommended: (a).**
- **(a) No merge. Run each from its own worktree.**
  - The API: `dotnet run --project src/SportStats.Api --launch-profile http` in `.local/complete-standings`.
  - The frontend: Vite in `.local/phase03-frontend/frontend`, with a dev-only proxy `/api -> http://localhost:5080`
    so the app stays same-origin and the API needs no CORS.
  - The proxy is either a local, untracked Vite config under `.local/` (no commit) or a small dev-only
    `server.proxy` change on `phase/03-frontend`. The second is a frontend change with its own approval and its own
    offline frontend checks.
- **(b) Merge `phase/03-frontend` and `phase/complete-standings` into one branch first.** This is the normal
  integration through `dev` (README branch workflow), a separate task with its own conflict review. Not needed to
  look at the data, and not recommended inside P5.

### Steps

| Step | Who | What | Connects | Acceptance |
| --- | --- | --- | --- | --- |
| P5-9a | Tech Lead | Write and review the role, grants, contract and rollback scripts, and revised contract 14, offline; pin hashes; write the runbook | No | Static checks; security and database review; hashes recorded |
| P5-9b | User | Create the role; provision grants on the trial database; run the grants contract and contract 14 on `sportstats_test`; set the password with `\password` | Yes (DDL and grants only) | Contracts PASS; `sportstats_test` unchanged (P4-2 contract PASS) |
| P5-9c | User | Set the connection (D-P5-9-2); start the API; check `/health`, `/api/competitions`, `/api/competitions/{id}/seasons`, `/api/teams`, `/api/matches?seasonId=...` and `/api/seasons/{id}/standings` | Yes (SELECT only) | 1 competition (PL), the 2026 season, 20 teams, 380 matches, 20 standing rows with the `unverified` labels; no 5xx; no connection value in logs |
| P5-9d | User | Start the frontend with the proxy (D-P5-9-3); browse in API mode (`?source=api`) | Through the API only | Competitions, season, standings and matches render from the trial data; no demo fallback; Recent Form shows as unavailable |
| P5-9e | User, then Tech Lead | Stop both; remove the secret or variable; record the results | No | Record in this document. Role rollback and drop are separate approvals, after P5-8 at the latest |

### Risks

- Real provider data is shown locally. No hosting, screenshots or publication beyond what the user decides.
- Match status and scores are bootstrap values (R2). The UI may look outdated compared with the ingested versions;
  that is expected until Priority 6.
- The shared user-secrets id (D-P5-9-2).
- A third cluster-wide role extends the R9 residual. It is covered only if contract 14 is extended.

## P5-4 plan, 2026-12-14: controlled ingestion tool (PART A, plan only)

Status: **plan only, awaiting approval.** No code was written for P5-4. Facts were checked read-only at HEAD `fbb5b41`.
No database or provider was contacted.

### Facts (checked by the Tech Lead)

**F-1. The in-process flow, its commit boundaries and partial states.**
- Capture. `FootballDataClient` makes exactly one attempt per call, with no retry. It returns a value for non-200
  (`FootballDataClient.cs:75-78`), keeps `Retry-After` only for 429 (`:77-78`), maps timeouts to `Timeout`
  (`:104-106`), caps the body size (`:79-91`) and keeps only status, `Date` and size as metadata (`:99-102`).
  - The token goes into one request header only (`:69`). DI removes all HttpClient loggers (`DependencyInjection.cs:54-61`).
  - The bootstrap fetcher pauses 7 s between requests and stops on the first failure (`InitialImportFetcher.cs:15-31`).
- Bootstrap validation. `InitialImportValidator.Normalize` (`InitialImportValidator.cs:11-53`) accepts only TIMED and
  FINISHED (`:40-45`). It requires REGULAR duration for every fixture, through an unchecked `GetProperty("score")`
  (`:47-49`).
  - **New finding (I1 scope):** two more production places accept only TIMED and FINISHED. I1 must change them too, or
    SCHEDULED and POSTPONED still fail:
    - `FootballDataNormalizer.cs:68-73` maps any other status to `Unknown`;
    - `EfInitialImportStore.Validate` refuses any other status (`EfInitialImportStore.cs:177-180`).
  - Commit **C1** (bootstrap) is one ReadCommitted transaction: `ApplyForSafetyVerificationAsync` →
    `InitialImportAtomicOperation` (`EfInitialImportStore.cs:59-68`; commit at `InitialImportAtomicOperation.cs:41`).
    A lost commit response throws "outcome is indeterminate" (`:54`). There is no result value in that case.
- State row. No production code creates `season_ingestion_state` (G4). The public domain constructor
  (`CanonicalPersistence.cs:30-40`) and the public DbSet (`SportStatsDbContext.cs:23`) let the tool insert it.
  - Commit **C2** is the tool's own short transaction.
  - The row is unique per scope (`CanonicalPersistenceConfiguration.cs:35`), so a rerun must find and reuse it.
- Combined session. Commit **C3** is `CombinedIngestionOperation.ExecuteAsync`. It locks, finds or stages, saves twice,
  then commits (`CombinedIngestionOperation.cs:58-91`). A lost response gives `CommitUnknown` (`:89-90`, `:106-110`,
  `:125-126`).
  - It needs complete mappings: 20 participants and 380 matches (`:206-213`).
  - It needs a state row at baseline generation 0 with no checkpoint and no baseline (`:204-205`).
- **Partial states (R4).** The tool never claims success past the last confirmed commit:

| Stop point | Database state | Rerun or recovery |
| --- | --- | --- |
| Before C1 (capture, T1, I1, preview, prompt declined) | nothing written | New window, new approval |
| C1 indeterminate | unknown | `--lookup bootstrap`: read-only mapping counts. Never re-run C1 before that |
| After C1, before or at C2 | identities only (D-P5-7: kept) | `--ingest --commit` (new capture, new approval). Skips C1, because a bootstrap rerun conflicts as soon as any match changed: `CompareAsync` compares status and goals and forbids updates (`EfInitialImportStore.cs:137-139`, `:124`) |
| C2 indeterminate | unknown | `--ingest` reads the state row read-only first: if present, reused; if absent, inserted |
| After C2, before C3 | identities + state row at generation 0 | `--ingest --commit` reuses the row only if Generation = 0, no checkpoint and no baseline; else stop |
| C3 `CommitUnknown` / `CleanupUnknown` | unknown | In-process lookup at once, then `--lookup batch` from a fresh process (see F-2). Never re-run C3 with the same capture |

- `--commit` refuses at the start if any scope mapping or the state row already exists (it then points to `--ingest`).
  `--ingest` refuses if the read-only mapping check is not exactly 1/1/20/380.

**F-2. The G5 lookup can live in the tool. No fourth production change is needed.**
- Everything it needs is public: `SportStatsDbContext`, its DbSets (`SportStatsDbContext.cs:7`, `:21`, `:23`), and the
  domain types.
- The expected request fingerprint needs only `CombinedIngestionOperation.PrepareCapture` and
  `CombinedIngestionCapturePreparation.Digest` (internal, `CombinedIngestionOperation.cs:16`, `:41-45`;
  `CombinedIngestionCapture.cs:56`). The new InternalsVisibleTo line (production change 1) exposes them, as
  `CommitProbeLookup.ExpectedFingerprint` already does (`CommitProbeScenarios.cs:102-110`).
- `FindBatchAsync` stays unused for the lookup; it needs the lock (`EfCombinedIngestionSession.cs:50-55`).
- The lookup is a `READ ONLY` transaction as `sportstats_trial_reader`, per D-P5-7. The reader has SELECT on
  `ingestion_batches`, `season_ingestion_state` and the 4 mapping tables (privilege matrix above).
  - Batch lookup: by (StateId, IdempotencyKey). **Committed** if one row matches the printed fingerprint, **Conflict**
    if a row has another fingerprint, **NotCommitted** if no row exists (the same classification as P5-3).
  - Bootstrap lookup: counts of competition, season, team and match external IDs in the PL scope.
- Before C3, the tool prints StateId, BatchId, IdempotencyKey and the expected fingerprint (ids and a SHA-256 digest;
  no payload). A fresh-process `--lookup batch` takes those values as arguments, so nothing is written to disk.

**F-3. How the responses become evidence, with no raw payload kept.**
- The 5 bodies exist only as in-memory strings.
- Requests 1-3 go to the bootstrap validator and the batch. Their values become identity rows only.
- Requests 4-5 become `CombinedIngestionRequest.StandingsJson` and `.MatchesJson`
  (`CombinedIngestionContracts.cs:4-6`). Preparation keeps only the normalized, allowlisted projections, digests and
  capture times in the batch columns (`CombinedIngestionCapture.cs:43-53`; the domain bound is at
  `CanonicalPersistence.cs:93-97`).
- The tool writes no file. It prints counts, durations, sizes, status codes, ids and digests only. Team names stay out:
  they are in the database rows but never in output.
- The coverage evidence (G2/G3) is built in the tool from the same projection
  (`SourcePreservingMatchProjection.Project`, public, `:53`), the normalized standings and the canonical ids read after
  C1/C2:
  - `CoverageProfile.PremierLeague2026` (`CoverageContracts.cs:14-17`);
  - manifest: 20 participants and 380 fixtures, `ManifestVersion` "pl-2026-27-m1";
  - snapshot rows;
  - 380 observations with `MatchProvenance`. `SourceIdentity` is the projection endpoint; `RetrievedAtUtc` and the
    provider ids are bound exactly as `BindObservation` checks (`CombinedIngestionOperation.cs:282-291`);
  - `CurrentCanonicalVersion = CanonicalVersion(stateId, 1)` (`:15`, `:160`).
- Times (D-P5-4):
  - CutoffUtc = the earlier of the two capture completions;
  - VerifiedAtUtc = the tool's clock after the request is pre-validated, which is after C2 and the mapping read;
  - EvaluatedAtUtc is set immediately before `ExecuteAsync`;
  - ExpiresAtUtc = VerifiedAtUtc + 24 h;
  - the freshness check needs Evaluated − Verified ≤ 5 min (`CoverageValidator.cs:47-51`).
- **K1 gap (needs a decision, Q2).** The batch can hold only the capture intervals of requests 4 and 5
  (`FootballSourceCapture`, `CanonicalPersistence.cs:25-26`). The full 5-request span, which starts at request 1, has
  no field.
  - The only free-text candidates are `ProviderObservationId` and `ProviderRevisionId`. `BindObservation` binds them as
    provider facts (`CombinedIngestionOperation.cs:286-287`), so using them for the span would misstate evidence.
  - Recording the full span inside the batch therefore needs a production change.

**F-4. The commit prompt.** After capture, T1, I1 and the read-only preview, and before any write, the tool prints the
manifest:
- the target (database and role names only);
- the per-request status and duration;
- the capture span;
- teams and fixtures;
- counts per status, each with and without `utcDate`;
- the finished count;
- counts per duration value (REGULAR, absent, null);
- standings rows;
- InitialImport preview counts per entity (created / existing / conflicted).

Then it asks for `COMMIT PL 2026 TRIAL`:
- Redirected input is refused, as `tools/SportStats.InitialImport/Program.cs:48-49` does.
- Any other text, or no answer within 120 s, writes nothing.
- In `--ingest` mode the phrase is `COMMIT PL 2026 TRIAL INGEST`.

**F-5. Dry run (`--preview`, the default).**
- It makes the same 5 requests and runs T1 and I1. `EfInitialImportStore.PreviewAsync` runs through K2; it is a
  REPEATABLE READ, READ ONLY transaction (`EfInitialImportStore.cs:38-45`). The state row and mappings are read in a
  READ ONLY transaction.
- It then runs a **rehearsal**: `CombinedIngestionOperation.ExecuteAsync` with an in-memory `ICombinedIngestionSession`
  over synthetic placeholder ids. It has no DbContext and no connection. It returns the disposition the real write would
  reach. This covers capture preparation, source checks, approval binding, `BuildPublication` and CoverageValidator.
- It prints the F-4 manifest and the rehearsal disposition. The final line is exactly `committed run would pass` or
  `would stop: <reason codes, comma-separated>`.
- It never opens a write transaction. That is proven by an offline test, which asserts that no write command and no
  non-read-only transaction is ever issued.

**F-6. Credentials.**
- The runbook (written in P5-5) uses `Read-Host -AsSecureString` in the user's PowerShell session. The values go into
  process environment variables only:
  - `FootballData__ApiToken`;
  - `SPORTSTATS_INGEST_CONNECTION_STRING` (`sportstats_ingest`);
  - for `--lookup` only, `SPORTSTATS_TRIAL_READER_CONNECTION_STRING`.
- A `finally` block removes them, as in the P5-3 runbook. The tool never prints them.
- Every exception becomes a fixed, value-free message, as `tools/SportStats.InitialImport/Program.cs:58-72` does.
- The connection string is parsed and checked like `CommitProbeDatabase.ValidateConfiguration`:
  - exact database and user;
  - one host;
  - Pooling and Enlist explicitly false;
  - no Options and no SearchPath;
  - IncludeErrorDetail, LogParameters and PersistSecurityInfo forced off.
- Then the server identity is checked, including the trial marker (`p5-trial-database-create.sql:78`).
- The `SPORTSTATS_*` names are covered by the CLAUDE.md offline routine, which unsets every `SPORTSTATS_*` variable.

**F-7. Tests that already prove the gates, DI and the pin, and the tests to add.**
- Existing, unchanged, must stay green:

| What it proves | Test |
| --- | --- |
| The public writer throws | `CombinedIngestionBoundaryTests.cs:14-25` |
| The InitialImport apply gate rejects | `InitialImportStoreBoundaryTests.cs:30` |
| The public pin refuses a production target | `InitialImportStoreBoundaryTests.cs:72` |
| Config pin | `InitialImportConfigurationTests.cs:16`, `:24` |
| DI never registers the Recent Form reader | `RecentFormReaderBoundaryTests.cs:13` |
| All three flags false and the throws | `CommitProbeOfflineTests` (PublicGatesStillThrow) |
| The standings store flag | `StandingsIngestionTests.cs:181` |

- New: DI never registers `EfCombinedIngestionWriter`, `EfCombinedIngestionSession`, `EfInitialImportStore` or any tool
  type (`AddInfrastructure`, as `RecentFormReaderBoundaryTests.cs:15-18` does). Also: the public constructor still
  refuses `sportstats_ingest_trial`/`sportstats_ingest`.

### Design

**Tool `tools/SportStats.ControlledIngestion`.**
- Modes:

| Mode | GETs | Writes |
| --- | --- | --- |
| `--preview` (default) | 5 | none |
| `--commit` | 5 | C1, C2, C3 after the phrase |
| `--ingest --commit` | 2: standings, then matches | C2 if missing, C3 |
| `--lookup bootstrap` | 0 | none |
| `--lookup batch --state <id> --key <key> --fingerprint <hex>` | 0 | none |

- This replaces the D-P5-3 names `--bootstrap --commit` / `--ingest --commit`. `--bootstrap` alone is not offered: C1
  without C2/C3 in the same window has no use (Q3).
- Arguments: exact flags, no duplicates, no free values except the lookup triple. Each value is validated: a GUID, a key
  of 128 characters or fewer, 64 hex characters.
- The tool does not call `AddInfrastructure`. It uses `AddFootballDataClient` (`DependencyInjection.cs:43-63`) with an
  in-memory configuration that holds only the token and the timeout, and it builds `DbContextOptions` directly from the
  validated string.
- It refuses before any request if the target is not exactly `sportstats_ingest_trial` + `sportstats_ingest` (or
  `sportstats_trial_reader` for `--lookup`). The order is target verification, then the provider requests, as the
  InitialImport tool does (`Program.cs:37-38`).
- T1 runs before I1: refused statuses, `utcDate` presence, durations, and K1 (span ≤ 5 min on an injected clock).
- On 429 it prints `Retry-After` (seconds or a date) and stops. Any failure stops at once. There is no retry and no
  loop anywhere.
- Idempotency key: `p5-trial-<UTC yyyyMMddTHHmmss>-<8 hex>`, printed before C3.

### The three production changes (D-P5-3), described exactly

1. `src/SportStats.Infrastructure/Properties/AssemblyInfo.cs`: add one line after `:5`,
   `[assembly: InternalsVisibleTo("SportStats.ControlledIngestion")]`. Nothing else changes.
2. `EfInitialImportStore.cs` (K2):
   - The primary constructor becomes a private field set by two constructors: the public
     `(SportStatsDbContext, TimeSpan?)` with the same signature and the pin `sportstats_test`/`sportstats_app`, and a
     new `internal (SportStatsDbContext, InitialImportTarget, TimeSpan?)`.
   - `InitialImportTarget` is an internal enum, `{ TrialIngest, CommitProbe }`. It maps to exactly
     (`sportstats_ingest_trial`, `sportstats_ingest`) and (`sportstats_commit_probe`, `sportstats_ingest`).
   - `VerifyTargetAsync` (`:189-213`) compares against the selected pair instead of the literals. The non-pooled /
     non-enlisted check and the privilege query stay as they are.
   - `ApplyAsync` (`:52-56`) and `ApplySafetyVerified` (`:19`) are unchanged.
   - "Byte for byte" (K2) applies to the public signature and to the literals' values and behaviour. The one-line literal
     check at `:195` and `:210` moves into the pair lookup; the observable behaviour is identical and is pinned by tests.
     *If the user requires the existing lines to stay textually untouched, the alternative is a separate internal
     verifier method used only by the new constructor (Q4).*
3. I1:
   - `InitialImportValidator.cs:40-49`: SCHEDULED/TIMED/POSTPONED with null-null scores; duration REGULAR, absent or
     null for non-finished; REGULAR for FINISHED; a missing `score` gives `Fail("match.score")`, not an exception.
   - **plus** `FootballDataNormalizer.cs:68-73`: `SCHEDULED` → Scheduled, `POSTPONED` → Postponed. Everything else stays
     `Unknown`.
   - **plus** `EfInitialImportStore.cs:177-180`: the same accepted set (Postponed with null goals).
   - The last two are not in the I1 row as written (Q1). `CoverageValidator` is not changed (C1).

### Files

- **New:**
  - `tools/SportStats.ControlledIngestion/SportStats.ControlledIngestion.csproj`
  - `Program.cs` (thin)
  - `ControlledIngestionOptions.cs` (args)
  - `TargetConfiguration.cs` (string validation + server identity)
  - `ProviderCapture.cs` (5 requests, spacing, clock, K1)
  - `CapturePreflight.cs` (T1 counts and refusals)
  - `BootstrapStep.cs` (K2 store, preview/apply)
  - `IngestionStateStep.cs` (G4 read/insert)
  - `EvidenceBuilder.cs` (G2/G3)
  - `RehearsalSession.cs` (in-memory `ICombinedIngestionSession`)
  - `BatchLookup.cs` (G5)
  - `ManifestReport.cs` (sanitized output + phrase)
  - `ControlledIngestionRunner.cs` (flow, timing budget)
  - `README.md`
- **New tests** in `tests/SportStats.UnitTests/ControlledIngestion/`, referencing the tool like the other tools
  (`SportStats.UnitTests.csproj:18-21`): `FakeFootballDataHandler.cs`, `SyntheticCaptures.cs`, and test classes per area
  (below). Plus I1 and C1 cases added to the existing `InitialImport*`, `FootballDataNormalizerTests.cs` and coverage
  tests.
- **Changed:**
  - `SportStats.slnx` (the tool, under `/tools/`);
  - `tests/SportStats.UnitTests/SportStats.UnitTests.csproj` (one ProjectReference);
  - the three production files above (four files with I1's extension);
  - this document.
- Not changed: scripts, roles, grants, config, migrations, gates, CLAUDE.md, the API.

### Offline tests (fake HTTP handler, synthetic captures, in-memory sessions; no provider, no database)

- I1:
  - every status × score × duration combination (accepted: SCHEDULED, TIMED and POSTPONED null/null with REGULAR,
    absent or null; FINISHED with scores + REGULAR);
  - refused: one-sided or zero scores on non-finished, FINISHED without REGULAR, EXTRA_TIME / PENALTY_SHOOTOUT on
    non-finished, a missing `score` (sanitized), a missing `utcDate`, IN_PLAY, PAUSED, SUSPENDED, CANCELLED, AWARDED,
    unknown;
  - the existing TIMED/FINISHED cases unchanged;
  - the normalizer and the store accept the same set.
- C1: a SCHEDULED null-goal fixture is eligible; a POSTPONED one is excluded from results.
- T1 / K1: per-status counts; span exactly 5 min accepted; 5 min + 1 tick refused, with nothing written.
- Capture:
  - non-200, 401/403/404/5xx, 429 with `Retry-After` delta and with a date, timeout, oversize body;
  - each stops after that request (the fake handler counts calls; no further call, no retry);
  - spacing ≥ 7 s on the fake delay.
- Dry run: across all paths, no write command and no write transaction (a fake DB seam records statements); the exact
  final line for pass and for each stop reason.
- `--commit` with a wrong phrase, an empty line, redirected input or a timeout writes nothing (no C1 call).
- Target: refuses `sportstats_test`, `sportstats_commit_probe`, any other name, any other role, pooling/enlist on,
  options/search path, multiple hosts.
- K2:
  - each allowlisted pair accepted by the internal constructor;
  - every other pair refused before any query;
  - the public constructor still accepts only `sportstats_test`/`sportstats_app` and refuses both P5 pairs;
  - `ApplyAsync` still throws on every constructor.
- G5: Committed / NotCommitted / Conflict classification; lookup argument validation.
- Partial states:
  - `--commit` refuses when mappings or the state row exist;
  - `--ingest` refuses with incomplete mappings, and reuses a generation-0 row;
  - it refuses a row with generation > 0 or with a checkpoint.
- Evidence: the rehearsal reaches `Published` on a synthetic 20/380 capture, and the expected reason code for each
  broken input. The fingerprint equals `ExpectedFingerprint`.
- Leakage: the captured stdout and stderr of every path (including exceptions with a synthetic token
  `fake-token-for-tests`, a synthetic password and synthetic team names) contain none of them.
- Gates and DI: the existing tests in F-7, plus the new DI and pin tests.

### Risks

- The bootstrap stores match status and goals as bootstrap values (R2). The truth is in the versions.
- The time between the captures and C3 includes a human prompt (120 s cap) and C1/C2. The K1 span is checked on the
  captures only.
- The rehearsal uses placeholder ids. It cannot catch a mapping mismatch that only the real database shows; C3 still
  checks the real mappings under the lock (`CombinedIngestionOperation.cs:206-228`).
- The live standings and results may not reconcile mid-matchday. CoverageValidator then rejects; this is not a defect.
  Hence the window rule (D-P5-6).
- The I1 scope grew to three files (Q1).

### Unverified until P5-5 / P5-6

- SCHEDULED and POSTPONED `utcDate` presence, and the real duration values (dry run counts).
- Real response sizes and timing within the K1 span.
- The provider quota (F4).
- The K2 overload, C1, C2 and C3 on the trial database. The live `sportstats_trial_reader` lookup.
- The 120 s prompt and the 5-minute freshness under real latency.

### Approval questions for PART B

- **Q1.** May I1 also change `FootballDataNormalizer.cs:68-73` and `EfInitialImportStore.cs:177-180`? It stays one
  logical change (I1), but spans three production files. Without it, SCHEDULED and POSTPONED still fail.
- **Q2 (K1).** Choose one:
  - (a) Recommended: the tool enforces and prints the full 5-request span; the batch holds the intervals of requests 4-5;
    the full span goes into the P5-6 record.
  - (b) A fourth production change to store the full span in the batch.
- **Q3.** Do you accept the mode set `--preview`, `--commit`, `--ingest --commit`, `--lookup bootstrap|batch` in place of
  the D-P5-3 names?
- **Q4.** For K2, choose one:
  - (a) Recommended: move the two literal checks at `:195`/`:210` into a pair lookup, with the public behaviour pinned
    by tests.
  - (b) Leave those lines textually untouched and add a separate internal verifier.

## P5-4 record, 2026-12-14 and 2026-12-15: approval answers, implementation and review (PART B)

**Answers (user, 2026-12-14).**
- **Q1: yes.** I1 is production change 3: one logical change across three files.
- **Q2: (a).** The tool enforces and prints the full 5-request span and refuses a span over 5 minutes. The batch keeps only
  the time ranges of requests 4 and 5. The full span goes into the P5-6 record. No fourth production change.
- **Q3: yes.** The modes are accepted. Only `--commit` and `--ingest --commit` can write, and both need the typed phrase.
- **Q4: (b).** The two public pin lines in `EfInitialImportStore.cs` stay textually untouched. A separate internal check
  serves the new constructor. The allowlist is exactly `sportstats_ingest_trial` + `sportstats_ingest`; the probe is left
  out because it is used up.
- **Added requirement:** every stop point between C1, C2 and C3 has a defined recovery and an offline test.

**Production changes, as implemented.**
1. `AssemblyInfo.cs`: one line, `InternalsVisibleTo("SportStats.ControlledIngestion")`.
2. K2 in `EfInitialImportStore.cs`:
   - an internal constructor `(context, InitialImportTarget, maxLockWait)` that chains to the public one;
   - an internal enum `InitialImportTarget { TrialIngest = 1 }` and `InitialImportTargets`, both in the same file;
   - a separate `VerifyAllowlistedTargetAsync`. It applies the same rules to the one pair and also requires
     `current_setting('role') = 'none'`.
   - `VerifyTargetAsync` calls the new check only when the internal constructor was used. The public pin lines are
     unchanged; a grep confirms both lines are still present.
   - `ApplyAsync` and `ApplySafetyVerified` are unchanged.
3. I1:
   - `InitialImportValidator.cs`: accepts SCHEDULED/TIMED (Scheduled) and POSTPONED (Postponed) only with null/null
     scores; FINISHED requires REGULAR; a non-finished fixture allows REGULAR, absent or null; a missing score gives
     `Fail("match.score")`.
   - `FootballDataNormalizer.cs`: maps SCHEDULED and POSTPONED.
   - `EfInitialImportStore.Validate`: the same accepted set.
   - The utcDate requirement and the season-range check are unchanged.

**Tool.** Lives in `tools/SportStats.ControlledIngestion/`:
- `Program.cs`, `ControlledIngestionOptions.cs`, `TargetConfiguration.cs`, `ProviderCapture.cs`, `CapturePreflight.cs`;
- `TrialDatabase.cs` (the `ITrialDatabase` seam and its EF implementation: the scope read, the K2 preview and
  bootstrap, C2, C3);
- `ReaderDatabase.cs` (the G5 lookups as `sportstats_trial_reader`);
- `EvidenceBuilder.cs`, `RehearsalSession.cs`, `BatchLookup.cs`, `ManifestReport.cs`, `ControlledIngestionRunner.cs`;
- `README.md` and the csproj.

**Departures from the plan's file list.** File layout only; no change in scope:
- `BootstrapStep.cs` and `IngestionStateStep.cs` became `TrialDatabase.cs` (one seam for every trial-database action, so
  the tests can prove which writes happen);
- `ReaderDatabase.cs` was added for the reader lookups.

**One addition found in review.** An `InvalidationOnly` result is not reachable in P5 (the tool never supplies adverse
evidence). If it is ever seen, the tool reports it as a defect with the true state ("invalidation-only batch
committed") and "do not resume", instead of a generic stop.

**Existing test changed.** `InitialImportValidationTests.UnsupportedStatusIsRejected` no longer lists SCHEDULED, which
I1 now accepts by approval. PAUSED, SUSPENDED and CANCELLED were added to it.

**Offline tests added.**
- `InitialImportValidationTests` gained 32 new I1 cases, plus 2 net in the status theory.
- `tests/SportStats.UnitTests/ControlledIngestion/` held 172 tests before the review fixes:
  - the runner (54), with every stop point;
  - the options (25), the target allowlist and server identity (33), T1 (10), capture/429/timeout/K1 (15),
    lookup/rehearsal/evidence (7);
  - K2 and the I1 store checks (23); gates and DI (3); C1 regressions (2).
- Stop points covered:
  - after C1, the resume inserts the state row and skips the bootstrap;
  - after C2, the resume reuses the row and inserts no second one;
  - a lost C1 response gives `--lookup bootstrap`, with Committed / NotCommitted / partial;
  - a lost C2 response is unknown, and the resume reads the row first;
  - a lost C3 response (`CommitUnknown` / `CleanupUnknown`) prints the exact `--lookup batch` handles, and the lookup
    decides Committed / NotCommitted / Conflict;
  - a resume with a row that is not fresh, or with incomplete mappings, is refused;
  - C3 rejected, stale or throwing; the bootstrap rejected.
- Every dry-run stop asserts its exact final `would stop:` line and that no write was made.

**Verification before the review (2026-12-14; superseded by the 2026-12-15 run below).**
- `dotnet build SportStats.slnx -c Release`: 0 warnings, 0 errors.
- `dotnet test ... --filter "Category!=PostgreSQLLive&Category!=PostgreSQLCommitProbe"`: IntegrationTests 447 passed,
  UnitTests 2025 passed, 0 failed.
- `git diff --check`: clean. No trailing whitespace in the new, untracked files.
- No database connection and no provider request was made.

**Review, first pass (2026-12-14; security, database and QA roles, read-only).** No blockers. The list names the role
where the report was attributable; several minors came from more than one reviewer.

| ID | Severity | Finding | Outcome (2026-12-15) |
| --- | --- | --- | --- |
| Security F1 | major | The 120 s prompt timeout could never fire on a real console: `Console.In.ReadLineAsync` blocks its caller, and the test fake hid it. Nothing limited the age of a capture at commit | Fixed: the read runs on a background thread, a clock check backs the timeout, and the capture age is limited (below) |
| QA M1 | major | T1 counted durations but refused none. I1 sees only request 3, so K4 was not enforced on request 5 or in `--ingest` | Fixed: T1 refuses with `duration_not_allowed` on every matches capture |
| QA M2 | major (test gap) | No runner test reached `bootstrap_validation_failed` or `bootstrap_conflicts` | Fixed: both, in `--preview` and `--commit` |
| QA M3 | major (test gap) | The lookup fakes ignored their arguments, so swapped `--state`/`--key` values would pass | Fixed: the fakes record them and the tests compare them |
| QA M4 | major (evidence) | "The dry run issues no write transaction" is proven only on fakes | Accepted as a residual risk (below) |
| Security F2 | minor | Sport lookup, bootstrap preview and C1 ran without the tool's trial-marker check | Fixed: every `EfTrialDatabase` action verifies its own connection first. A refusal there is reported as `target_refused` with the last confirmed state, not as "unknown" |
| Security F3 | minor | The leak test did not cover `Program.cs`, stderr or most stop points | Fixed: the built tool runs as a child process with synthetic values and both streams are checked; the runner leak test covers 18 runs |
| Security F4 | minor | Typed-phrase refusals were tested only for `--commit` | Fixed: the same matrix for `--ingest --commit`, including the `--commit` phrase and a trailing space |
| Security F5 | minor | `PGOPTIONS` bypasses the connection-string checks | Fixed: refused at start (`pgoptions_set`), even when empty; the value is never printed |
| Security F8 | info | A close failure after a successful C3 was reported as "failed before commit" | Fixed: `committed; close failed`, exit 0 |
| - | minor | The state row was not re-checked after C1 | Fixed: `state_not_reusable_after_bootstrap`, with "do not resume" |
| - | minor | No offline guard on the reader's SQL | Fixed: `ReaderQueries` holds every reader query; a `ToQueryString` test proves the exact table list, never `teams` or `matches` |
| - | minor | Normalizer and store test gaps; weak reason-code assertions; the missing-score test passed on HEAD | Fixed: the three missing-score cases were run against HEAD `fbb5b41` (all fail) and pass now |
| - | minor | Stale line citations in the privilege matrix | Fixed there. Citations in the dated fact sections describe their own HEAD and are unchanged, as is the comment in the hash-pinned `p5-football-sport-seed.sql` |
| - | minor | No client-side SQL allowlist | **Deferred** (user): the database grants already enforce access |
| Security F6 | info | TLS is not enforced | **Accepted** (user): local-only, as with the earlier SslMode decision |

**Review, second pass (2026-12-15; security role, read-only, only the files changed by the fixes).** No blockers or
majors. The specialist agent types are still not registered, so a general-purpose agent carried the role definition.

| Severity | Finding | Outcome |
| --- | --- | --- |
| minor | `PGCLIENTENCODING` (or the same key in the connection string) could store garbled non-ASCII names | Fixed: client encoding, encoding and time zone are set explicitly |
| minor | A phrase pasted before the prompt would confirm a preview nobody had seen | Fixed: pending keys are dropped before the prompt is shown. The second pass ran before this fix and the one above; both are covered by offline tests only |
| nit | C3 rejects as stale if the machine sleeps over 5 minutes exactly between the `VerifiedAtUtc` and `EvaluatedAtUtc` readings | Residual (below) |

**Capture age: the decision and its reasoning.**

| Check | Compares | Limit | Enforced by |
| --- | --- | --- | --- |
| K1 span | last response read - first request sent | 5 min | tool, right after the capture |
| Capture age | tool clock - first request sent (`min(StartedAtUtc)`) | 10 min | tool |
| Verification age | `EvaluatedAtUtc - VerifiedAtUtc` | 5 min (`MaximumVerificationAge`) | C3, `CoverageValidator.cs:51` |
| Order | `VerifiedAtUtc` >= both capture completions, the cutoff and each retrieval; `EvaluatedAtUtc` >= `VerifiedAtUtc` | - | C3, `CombinedIngestionOperation.cs:38-39`, `CoverageValidator.cs:47-51`, `:111` |

- C3 never looks at the capture age. The tool reads `VerifiedAtUtc` after C2 and `EvaluatedAtUtc` just before C3, so the
  5-minute rule sees only the time needed to build the evidence. It does not conflict with 10 minutes.
- **The late failure was in the tool itself.** The first version checked the age before C1 and again before C3. A capture
  9:59 old passed, C1 committed, and the second check could then stop the run. A lower limit before C1 would only have
  made that less likely.
- **Final rule: 10 minutes, as the last gate before the first write** (C1 in `--commit`, C2 in `--ingest`). After C1 the
  age is printed and never stops the run. `--ingest` still checks it before C3, where a stop leaves only the reusable
  state row. So 10 minutes cannot strand a bootstrap, and no lower limit is needed.
- This departs from security F1's proposal to check at C3 as well. In `--commit` mode the capture can therefore be older
  than 10 minutes at C3, by the time C1 and C2 take. The cutoff still states the true capture time.
- The order rules are also safe after C1. The same gate stops on `clock_earlier_than_capture`, and one shared clock
  (UTC read once, then a monotonic timer) cannot go back during the run. The rehearsal checks the rules that depend only
  on the capture, such as a provider `lastUpdated` later than the retrieval.
- "Two more constraints" in section 3 calls the 5 minutes the "capture-to-verification age". The code and "Freshness and
  expiry definitions" say evaluation minus verification. The code is right; the older sentence is left as written.

**Residual risks.**
- **M4.** "No write transaction in the dry run" is proven on the fake database, not at SQL level. The real
  `SET TRANSACTION READ ONLY` paths first run in P5-5.
- A machine asleep for more than 5 minutes between the two clock readings before C3 gives `coverage_not_eligible` after
  C1. Recovery is `--ingest --commit`. Not changed, because D-P5-4 defines `EvaluatedAtUtc` as its own reading.
- C3 can still fail after C1 for reasons other than age, for example a lock timeout. Recovery is the same.
- The real console (timeout, Ctrl+C, dropping pending keys) is tested only through its seam.

**Verification (2026-12-15, offline; every `SPORTSTATS_*`, `FootballData__*` and `PG*` variable unset, 0 set).**
- `dotnet build SportStats.slnx -c Release`: 0 warnings, 0 errors.
- `dotnet test ... --filter "Category!=PostgreSQLLive&Category!=PostgreSQLCommitProbe"`: IntegrationTests 447 passed,
  UnitTests 2117 passed, 0 failed, 0 skipped. `ControlledIngestion/` now holds 254 tests. KI-1 did not occur.
- Eight guards were removed one at a time in a scratch copy; the new tests failed each time.
- `git diff --check`: clean. No production file changed on 2026-12-15.
- No database connection and no provider request. The child-process tests try a closed loopback port, with synthetic
  credentials, to exercise the connection-failure path.

**Still unverified until P5-5 / P5-6.**
- Every item in the P5-4 plan's "Unverified" list.
- The real K2 identity query on the trial database.
- The reader's lookup queries against the real grants.
- The provider's `lastUpdated` against the local clock: CoverageValidator refuses a `lastUpdated` later than the local
  retrieval time, so clock skew shows up as a dry-run stop.
- The P5-5 runbook (Read-Host, `finally`, HEAD check) is still to be written, with its own approval.

## P5-5 decisions and tool fix, 2026-12-15

**User decisions (2026-12-15).**
1. Fix the tool before any dry run: compare the bootstrap list with the season list before C1, and print durations per
   status. Tool only, no production change.
2. Replace the "10 requests in total" accounting of D-P5-6 (below).
3. Prompt rehearsal: option D, offline (runbook section 7). It has its own approval and may come after the dry run. Option
   B stays possible later.
4. The user starts the Windows Time service and resyncs the clock. Runbook step 1.3 stays.

**Request rule (amends D-P5-6, F4 and R3).**
- **Source:** the provider's API policy page, `https://docs.football-data.org/general/v4/policies.html`, section
  "Request-Throttling", read on 2026-12-15: "Registered clients are allowed for 10 requests/minute in the free plan".
- **Project rule:** every run (dry run, rehearsal, committed run, `--ingest` recovery) needs the user's explicit approval.
  Runs are at least 2 minutes apart, counted from the end of one run to the start of the next. The 7 s spacing stays.
- **Why this fits:** a run makes at most 5 requests, and two runs can never fall in the same minute. So at most 5 of the 10
  allowed requests are used in any minute, as long as nothing else uses the token.
- **Not stated on the page:** whether there is a daily limit for registered clients, how the minute is counted, which
  headers report the limit, and what happens when it is exceeded. The tool stops on 429 without a retry, as before.
- Everything else in D-P5-6 stands: the user runs it, with no match in play, and no other process uses the account.

**The gap that was fixed.** I1 accepts 1 to 5000 fixtures, and the rehearsal reads only requests 4 and 5. With 379 fixtures
in request 3 and 380 in request 5, `--preview` said "committed run would pass", while `--commit` would have committed C1
and then stopped with `mappings_incomplete_after_bootstrap`.

**The fix** (`tools/SportStats.ControlledIngestion/BootstrapListCheck.cs`, called by the runner after I1 and before the
bootstrap preview, so also before the prompt and C1). It stops with `bootstrap_list_mismatch` unless all of this holds:
- exactly 380 fixtures in the bootstrap and in the season list, with the same provider fixture IDs and none repeated;
- the same 20 team IDs in the fixtures of both lists.

Five conditions were added beyond the request (the last two after the QA review), because each could also stop a run after C1. They use the same reason:
- the team list (request 2) has exactly those 20 teams. C1 writes that list, so a 21st team would make the mappings
  incomplete;
- each fixture has the same home and away team in both lists. Otherwise C3 stops with `fixture_identity_conflict`;
- each fixture has the same season ID and season dates. C3 looks the season up by its ID;
- the standings (request 4) have the same season ID and dates as the bootstrap. C3 requires the standings dates to equal
  the season row that C1 writes (`StandingsImportContracts.cs:50`);
- the competition ID in requests 1 to 3 is 2021. I1 checks only the code `PL`, but every later step looks up 2021.

Only counts are printed, never an ID or a name. A failed check has written nothing.

**Limits.** The check covers the data in one capture. After C1, a run can still stop for other reasons, for example a lost
connection, a missing grant or a lock timeout (P5-4 residual risks). A fixture whose status or kickoff changes between
requests 3 and 5 is not a mismatch: the bootstrap row is create-only and is expected to go stale (R2).

**Durations.** The one totals line is replaced by one line per status, for both lists. This meets the D-P5-6 (a) wording
"duration presence per status".

**Tests (offline).** Sixteen mismatch cases, each in `--preview` and `--commit`: 379 against 380 in both directions, 379 in
both, 381, the same count with another ID, a repeated ID, an exact copy of a row, home and away swapped, another season
ID, another season start or end in request 5 or in the standings, another competition ID, an extra team in the team list, and another team set. Each checks the exact counts, that nothing is written, that the
prompt is never shown, and that no ID or name is printed. Also: equal lists in another order pass; the per-status duration
lines; another duration value is counted but not printed. The leak test now covers 21 runs. In a
scratch copy, the stop itself and seven of its conditions (expected counts, missing/extra, repeated, details, team list,
standings season, competition) were removed one at a time, and the tests failed each time. The teams-in-fixtures condition
is redundant: the QA review proved that no input can fail it alone. It is kept for its printed line.

**Verification (2026-12-15, offline; every `SPORTSTATS_*`, `FootballData__*` and `PG*` variable unset, 0 set).**
- `dotnet build SportStats.slnx -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test ... --filter "Category!=PostgreSQLLive&Category!=PostgreSQLCommitProbe"`: IntegrationTests 447 passed,
  UnitTests 2136 passed, 0 failed, 0 skipped. `ControlledIngestion/` now holds 273 tests.
- `git diff --check`: clean.
- No production file changed. No database connection and no provider API request. The policy page is public documentation
  and was read without credentials.

**Review (2026-12-15; QA and security roles, in parallel, read-only, this fix only).** The specialist agent types are not
registered, so two general-purpose agents carried the role definitions. Security: no blockers, no majors. QA: two majors,
both fixed, then re-checked by the same reviewer: **closed, no blocker or major left**.

| ID | Severity | Finding | Outcome |
| --- | --- | --- | --- |
| QA M1 | major | The standings season dates were never compared with the dates C1 writes. The rehearsal builds its season from the standings, so it agreed with itself. `--preview` passed; `--commit` stopped at C3 with C1 and C2 committed (reproduced on fakes) | Fixed: standings season condition |
| QA M2 | major | The competition ID in requests 1 to 3 was not checked against 2021. C1 would commit, then stop with `mappings_incomplete_after_bootstrap`, and `--ingest` could not recover | Fixed: competition condition |
| QA m1 | minor | The season dates of request 5 were compared, but no test proved it | Fixed with M1: two cases |
| QA D1 | major (docs) | The plan and runbook lacked the new output line | Fixed |
| QA m2 | minor | On the ingest path nothing compares the capture with the rows already in the database before C2. C3 can then still stop, leaving at most the reusable state row | Fixed in "P5-5 tool change 2" |
| QA m3 | minor | On a scope that is already bootstrapped, `--preview` still applies the list check, although `--ingest --commit` never makes requests 1 to 3. Safe, but stricter; not tested on that path | Open, listed for the user |
| Security 1, QA n1 | minor | A malformed text escape in a season date makes the check throw. Both reviewers reproduced it: nothing written, nothing leaked, but the reason is the general `unexpected_failure`. No test | Fixed in "P5-5 tool change 2": it stops with the code of the check |
| Security 2 | minor | No test would catch fixture or team IDs printed on a *passing* run. The current code cannot print them: the report holds only counts | Open, listed for the user |
| QA n2 | nit | `absent` also counts fixtures whose whole `score` object is missing | Noted in the runbook |
| Security nit | nit | The runbook said `unexpected_failure` after the requests is never caused by data | Fixed in the runbook |

The reviewers proved that the stop comes before any write and before the prompt, that only counts and fixed labels are
printed, and that `src/` is unchanged. The security role did not re-check the two later conditions; QA confirmed that the
new line prints only 0 or 1.

## P5-5 record, attempt 1, 2026-12-15: stopped, nothing written

The user ran the runbook once. HEAD was `66947ef`, with a clean tree, when the result arrived. The Tech Lead read the capture file `.local/p5-5-dry-run.txt` and
connected to nothing. The output of the other preconditions was not received.

**Clock (user's report).** The check after the run showed +0.627 s twice, so the local clock was about 0.6 s behind. That is
inside the 1 s limit of step 1.3. The Windows Time service has since been started and synced at 22:53:15, after the run. The
user checks the offset again before attempt 2.

**Result:** `would stop: rehearsal_coverage_not_eligible`, `exit=1`, `state: nothing written`.

| What passed | Evidence |
| --- | --- |
| Login, identity and marker | `sportstats_ingest` on the trial database; the first real use of the tool's read paths there |
| Scope | empty: all counts 0, so the full path |
| Capture | 5 times status 200; 89 to 808 ms each; span 29.967 s |
| Fixtures (both lists) | 380 fixtures, 20 teams; FINISHED 149, TIMED 231; all with `utcDate`; every duration REGULAR |
| I1 | 20 teams, 380 matches. R6 is answered: the season-less requests return season 2502 |
| List check | all differences 0 |
| Bootstrap preview | 1, 1, 20, 380, 20 and 402 to create; no conflict |

Still open from R1: no SCHEDULED or POSTPONED fixture exists now, so their `utcDate` and duration stay unverified.

**Every condition behind `coverage_not_eligible`.** The code is raised in one place, `CombinedIngestionOperation.cs:273-274`,
when `CoverageValidator` returns any reason. It drops the reasons, so the tool could not show them. The file is
`CoverageValidator.cs` unless stated.

| Reason | Line | With this capture |
| --- | --- | --- |
| `team_statistics_mismatch` | 141-143 | **Possible.** The only check of the standings against the results; no count covers it |
| `observation_time_invalid` | 111-113 | **Barely possible** with a clock 0.6 s behind: a fixture would have to be updated within about 0.6 s before the response, if the provider's clock is right. The other parts cannot occur: one monotonic clock, and UTC values |
| `finished_fields_conflict` | 126-129 | **Possible**, only through a FINISHED fixture with a kickoff after the cutoff. Duration and scores are checked earlier (T1, `ValidateSource`) |
| `unfinished_fields_conflict` | 121-123 | **Barely possible**: a TIMED fixture with a score in request 5 but not in request 3 (I1 refuses it there), so only if it changed within about 15 s |
| `manifest_incomplete` | 82-84 | **Barely possible**: the same home and away pair listed twice. The other parts are ruled out by 380 distinct fixtures |
| `invalid_request`, `invalid_bounds` | 20-33, 58-60 | Ruled out: 20 teams, 380 fixtures, fixed profile |
| `invalid_scope`, `scope_mismatch`, `missing_evidence_identity`, `canonical_version_mismatch`, `manifest_*`, `snapshot_*`, `freshness_*` states | 35-46 | Ruled out: set by the tool itself from constants and new IDs |
| `invalid_freshness_evidence`, `canonical_verification_stale` | 47-51 | Ruled out: the rehearsal uses one reading for both times, taken after the capture |
| `checkpoint_invalidated` | 52 | Ruled out: never set by the tool |
| `participant_mapping_*` | 66-70 | Ruled out: exactly 20 distinct teams |
| `manifest_identity_invalid`, `manifest_duplicate_fixture`, `observation_identity_invalid`, `observation_scope_mismatch`, `duplicate_observation`, `fixture_identity_conflict`, `fixture_coverage_incomplete` | 77-78, 93-96, 133-134 | Ruled out: 380 distinct fixtures, and both lists are built from the same request |
| `provenance_*`, `match_version_mismatch` | 98-110 | Ruled out: set by the tool itself |
| `kickoff_unverified`, `status_unverified`, `score_invalid` | 115-118 | Ruled out: all 380 have `utcDate`; only FINISHED and TIMED; a negative score is refused earlier |
| `standings_participant_*` | 139-140, 146 | Ruled out: the normalizer requires 20 distinct rows, and the rehearsal requires the same 20 teams |

**Assessment, not proven:** `team_statistics_mismatch` is the most likely. The file was written at 22:50 local time, when
evening matches may just have ended. The provider can update the standings and the match list at different moments. The
measured clock offset is too small to explain the refusal, except by a rare coincidence. The payloads are not stored, so this run cannot say more.

**Tool change (tool only; `src/` unchanged).** On `coverage_not_eligible` the rehearsal runs the same public validator on the
same evidence again and prints its reasons, plus counts or seconds (`CoverageDiagnosis.cs`):
- teams whose standings differ, per field, which side has more games, and both totals;
- fixtures updated after the retrieval, and the latest update minus the retrieval and minus the verification;
- fixtures finished before kickoff, unfinished ones past their kickoff, and unfinished ones with a score.

The decision itself does not change: the lines explain a refusal and cannot cause or prevent one. No name, no ID and no score
is printed. The change covers the rehearsal, so `--preview`, `--commit` and `--ingest --commit` before the prompt, but
not a later refusal at C3.

**Tests (offline).** Eight refusal cases, each in `--preview` and `--commit` with the exact four lines: another result,
other goals only, standings ahead, results ahead, updated after retrieval, finished before kickoff, unfinished with a score,
and the same pair twice. A run with distinctive IDs prints none of them; a passing run prints no coverage line. The leak test
now covers 26 runs. Eight mutations in a scratch copy were all caught, one of them only after a case was extended.

**Verification (2026-12-15, offline; every `SPORTSTATS_*`, `FootballData__*` and `PG*` variable unset, 0 set).**
- `dotnet build SportStats.slnx -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test ... --filter "Category!=PostgreSQLLive&Category!=PostgreSQLCommitProbe"`: IntegrationTests 447 passed,
  UnitTests 2146 passed, 0 failed, 0 skipped. `ControlledIngestion/` now holds 283 tests.
- `git diff --check`: clean. `git diff HEAD -- src`: empty.
- No database connection and no provider request by the Tech Lead. No independent review of this change yet.

## P5-5 record, attempt 2, 2026-12-15: passed

The user ran the runbook at HEAD `394e72f`. The Tech Lead read `.local/p5-5-dry-run-2.txt` and connected to nothing.

**Result:** `committed run would pass`, `writes: none (dry run)`, `exit=0`. A dry run approves nothing: P5-6 makes its own
capture, repeats every check, and needs its own approval.

| Step | Result |
| --- | --- |
| 1.1 (user's report) | both expected commits, empty status, `code-unchanged=0`, `False`, build succeeded |
| 1.2 to 1.4 (user's report) | `True`, `True`; clock offset about -0.46 s, service running and synced; `leftover=0` |
| Scope | empty, full path |
| Capture | 5 times status 200; 85 to 615 ms each; span 29.809 s |
| I1 and list check | 20 teams, 380 matches; all differences 0 |
| Bootstrap preview | 1, 1, 20, 380, 20 and 402 to create; no conflict |
| Rehearsal | `Published, reached commit yes` (in memory) |

**Observation (user).** Request 3 showed 149 FINISHED and 231 TIMED. Request 5, less than 30 s later, showed 150 and 230. At
least one fixture was TIMED in request 3 and FINISHED in request 5. The run passed because nothing compared them.

**Facts from the user (2026-12-16).** The last match before attempt 2 was Hull City v Tottenham on Monday 14 December, 20:00 GMT
(21:00 local). It ended around 23:00 local, about 24 hours before attempt 1 and 25 hours before attempt 2. No match was played on
15 December. 150 finished matches are exactly 15 complete rounds. So no match was in play in either run.

| | Attempt 1 (file written 22:50) | Attempt 2 (file written 23:49) |
| --- | --- | --- |
| Request 3 (without `season`) | 149 | 149 |
| Request 5 (with `season=2026`) | 149 | **150** |

**Likely explanation, not proven.**
- The provider marked Monday's match as finished in request 5 about a day late, between the two runs.
- Request 3 still returned an older copy after that. This also means that the older copy can occur in a quiet window.
- In attempt 1 the standings probably counted the match already, while both lists did not (`team_statistics_mismatch`). Attempt 1
  ran before the sub-reason was printed, so this cannot be confirmed. The record of attempt 1 assumed that evening matches had
  just ended; that assumption was wrong.

**Consequences.**
- Equal lists do not prove current lists: in attempt 1 both were behind. The rehearsal (standings against results) caught it.
- Hours without a match do not prove that the provider has caught up. The number of finished matches does: it must equal the
  number of matches played.

## P5-5 tool change 2, 2026-12-15: status check and database rows check

Tool only; `src/` is unchanged. Decided by the user on 2026-12-15.

**1. `bootstrap_status_mismatch`.** After I1 the tool also compares status, home goals and away goals of every fixture in
requests 3 and 5. Any difference stops the run, in `--preview` and, in `--commit`, before the bootstrap preview, the prompt and
C1. One line with counts is always printed: `bootstrap status check: different status N, different score N; finished bootstrap
N, season N`. If the lists differ too, both reasons are printed. This replaces one part of
"P5-5 decisions and tool fix", which said that a different status or kickoff between requests 3 and 5 is not a mismatch: a different
status now is one, and so is a different score. A different kickoff still is not. Attempt 2 would now stop. The rule covers any status,
so TIMED against SCHEDULED stops too.

**2. `database_rows_mismatch` (closes QA m2).** When the identities already exist (`--ingest --commit`, or `--preview` on such a
scope), the tool compares the capture with the rows that C3 will read, before the rehearsal, the prompt and C2:
- the 380 fixtures by provider ID, none repeated, each with the same home and away team;
- the 20 teams, and exactly 20 season members;
- the season dates against the standings, and competition code `PL` with sport `football`.

Status, score and kickoff of the existing rows are not compared. They are create-only and expected to be old (R2), and C3 does
not use them. This check runs first; if it stops, the list and status checks are not reached. The scope read now also selects the season dates, the competition and sport code and the member count, all from
tables that `sportstats_ingest` may already read. No grant changes. The new query runs on an empty scope too, where it finds nothing.
So the next dry run proves its SQL and grants; otherwise its first real run would be just after C1.

**Limits.** `--ingest` makes only requests 4 and 5, so it has no second match list to compare. There, data that is still changing is
caught only by the rehearsal (standings against results). The quiet window matters for that path too.

**Tests (offline).** Six status and score cases, including 149 against 150 and the reverse; the same 150 in both passes. Eleven
database cases, each in `--ingest --commit` and `--preview`. One passing `--ingest` with more finished matches than before. One test
of the complete SQL of the new query. The leak test now covers 31 runs, and the refusal tests compare every output line with the
known lines, so an added ID or date fails.

**Independent review (2026-12-16, read-only, two agents).** No blocker and no major from either. Both worked in scratch copies, with
no database and no provider request.

| Source | Severity | Finding | Result |
| --- | --- | --- | --- |
| QA m1 | minor | Nothing checked what the new season query returns, and its first real run would be just after C1 | Fixed: the test compares the complete SQL, and the query runs in every scope read, so a dry run exercises it. Reading a real row is still first done after C1 |
| QA m2, Security S3 | minor | Malformed text in the standings season ended as `unexpected_failure` | Fixed: it stops with the code of the check |
| Security S1 | minor | No test would catch an ID or a date printed on the new stop paths. The code prints none | Fixed: every output line is compared with the known lines |
| QA m3, n3; Security S5 | minor, nits | Wrong quote of the earlier rule; README stop table; pointers to closed findings | Fixed |
| QA n1 | nit | The recovery text of `database_rows_mismatch` was untested | Fixed |
| Security S2 | nit | A score that is not a whole number counted as no score | Fixed: it counts as different |
| QA n2 | nit | An absent score and a `null` score count as equal | Kept: both mean no score |
| QA n4 | nit | The 20-team condition of the database check follows from its other conditions, so no test fails without it | Kept for the printed line |
| Security S4 | nit | The database rows are read at the start of the run, not again before C2 | Open. C3 reads them again under lock; the rest would be a reusable state row |

Still open from the previous review: QA m3 (`--preview` on a bootstrapped scope is stricter than `--ingest`) and Security 2 (no test
for IDs printed on a *passing* run). The fixes of this table were checked by the Tech Lead only, not by the reviewers again.

**Verification after the fixes (2026-12-16, offline; every `SPORTSTATS_*`, `FootballData__*` and `PG*` variable unset, 0 set).**
- `dotnet build SportStats.slnx -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test ... --filter "Category!=PostgreSQLLive&Category!=PostgreSQLCommitProbe"`: IntegrationTests 447 passed,
  UnitTests 2170 passed, 0 failed, 0 skipped. `ControlledIngestion/` now holds 307 tests.
- Mutations in scratch copies: 12 of the two checks and, after the fixes, 6 of the fixed points; all caught.
- `git diff --check`: clean. `git diff HEAD -- src`: empty. No PostgreSQL test was run.

## Proposal, 2026-12-16: build the bootstrap from request 5 (not implemented)

**Status, 2026-12-16: not needed.** Requests 3 and 5 agreed in attempt 3, so the current design stays (record below).

Asked by the user, who decides after attempt 3. Reason: request 3 can lag behind request 5 even in a quiet window, and then every
run stops with `bootstrap_status_mismatch`.

**Is it a tool-only change? Yes.** `InitialImportValidator.Normalize` takes the match list as text and does not know which request it
came from (`InitialImportValidator.cs:13-14`). The runner would pass request 5 instead of request 3. Request 5 already goes through
the same parsers on the C3 side. Its full I1 result is not proven until a run does it. `src/`, grants and migrations do not change.

**Is request 3 still needed? No.** Nothing else uses it. Two forms:

| | A. Drop request 3 (recommended if the fallback is needed) | B. Keep request 3 for information only |
| --- | --- | --- |
| Requests | 4 | 5 |
| Capture | at least 7 s shorter | unchanged |
| A lag of request 3 | cannot matter | printed, does not stop |
| Cost | changes D-P5-6 (5 requests) | one more request for a line that decides nothing |

**What changes**
- C1 writes fixtures, kickoffs, status and scores from the same answer that C3 uses. The bootstrap rows are then as new as the batch.
- `bootstrap_status_mismatch` and the fixture part of the list check would compare a list with itself, so they are removed.
- These checks stay, because they compare different answers or fixed numbers: exactly 380 fixtures and 20 teams, the team list
  (request 2), the season of requests 1, 2 and 4, competition 2021, and the rehearsal.
- `--ingest --commit` does not change. It never makes request 3.

**Risks**
1. **One cross-check is lost.** Today a wrong fixture in one list is found because the other differs. Afterwards a wrong home team,
   kickoff or fixture ID in request 5 would be written by C1, and C1 rows are create-only. The standings reconciliation finds wrong
   results only, and only for finished matches. How independent the two answers are is unknown, since they may come from the same data.
2. **Request 5 can be old too**, as in attempt 1. Then the standings do not match and the rehearsal stops, before C1.
3. **Requests 1 and 2 have no `season` either**, so they may lag too. They hold the season, the competition and the teams, which rarely
   change, and the remaining checks cover them.
4. It changes a reviewed path just before the first committed run. It needs tests, a review and one more dry run.

**Recommendation.** If requests 3 and 5 agree in attempt 3, keep the current design. If they differ again, choose A.

**Decision rule (user, 2026-12-16).** One more dry run (attempt 3) in a quiet window comes before P5-6. If requests 3 and 5 agree, P5-6
proceeds with the current design. If they differ again, the bootstrap is built from request 5 only (form A), as a separate change with its own
approval. The three open minor findings stay recorded for later.

## P5-5 record, attempt 3, 2026-12-16: passed, P5-5 done

The user approved and ran the runbook at HEAD `cb88dbc`. The Tech Lead read `.local/p5-5-dry-run-3.txt` (written 17:24 local time)
and connected to nothing.

**Result:** `committed run would pass`, `writes: none (dry run)`, `exit=0`. Every line matches section 4 of the runbook.

| Step | Result |
| --- | --- |
| 1.1 (user's report) | HEAD `cb88dbc...` and its subject, `1ecfd33...`, empty status, `code-unchanged=0`, `False`, build succeeded |
| 1.2 to 1.4 (user's report) | `true`, `True`; clock offset about +0.35 s in three samples; `leftover=0` |
| 1.5 (user's count) | 150 matches played: 15 complete rounds. Last match Monday 14 December, Hull City v Tottenham. Next match Saturday 19 December, 12:30 GMT |
| Scope | empty, full path |
| Capture | 5 times status 200; 94 to 731 ms each; span 30.114 s |
| Fixtures (both lists) | 380 fixtures, 20 teams; FINISHED 150, TIMED 230; all with `utcDate`; every duration REGULAR |
| I1 and list check | 20 teams, 380 matches; all differences 0 |
| **Status check** | `different status 0, different score 0; finished bootstrap 150, season 150`, equal to the user's count |
| Bootstrap preview | 1, 1, 20, 380, 20 and 402 to create; no conflict |
| Rehearsal | `Published, reached commit yes` (in memory) |

**Decision (the user's rule of 2026-12-16).** Requests 3 and 5 agree, so the current design stays and the bootstrap is still built from
requests 1 to 3. The fallback (form A) is not needed. **P5-5 is done.**

**What this does not prove.**
- Request 3 can lag again. Then P5-6 stops with `bootstrap_status_mismatch` before the prompt, with nothing written.
- C1, C2 and C3 have not run on the trial database. Their grants, locks and commits are first used there in P5-6.
- No SCHEDULED or POSTPONED fixture existed, so their `utcDate` and duration stay unverified (R1).
- The typed prompt has never been used in a real terminal. The offline rehearsal (option D) is still not started.

## P5-5 runbook, 2026-12-15: dry run (`--preview`), attempt 3

Status: **done.** Attempt 3 passed on 2026-12-16 (record above). The text below is kept as it was used; do not run it again
without a new approval. Its purpose was to see whether requests 3 and 5 agree. You run it once, in one Windows PowerShell session, from the worktree root
(`.local/complete-standings`). Nobody else runs anything. `--preview` writes nothing to the database. It makes
5 provider requests.

**Stop rule for every step:** any output that differs from the expected output means stop. Do not retry and do not try
to fix it. Paste what you see, with your user name and home path replaced by `<home>`.

### 1. Preconditions (no credentials yet)

**1.1 Code and build.**

```powershell
git log -1 --format=%s
git rev-parse HEAD~1
git status --short
git diff --quiet HEAD~1 -- . ':(exclude)docs'; "code-unchanged=$LASTEXITCODE"
Test-Path .local\p5-5-dry-run-3.txt
dotnet build tools/SportStats.ControlledIngestion/SportStats.ControlledIngestion.csproj -c Release
```

Expected, in this order:
- `docs(recent-form): record P5-5 attempt 2 and prepare attempt 3`. This file cannot contain its own commit hash; the Tech Lead gives you
  the full HEAD hash when it is committed, and `git rev-parse HEAD` must print it.
- `1ecfd3360c30155c1c35bc7abe6cb285a22866ab` (the commit "feat(ingestion): stop on mixed
  captures and mismatched database rows").
- `git status --short` prints nothing. `.local/` is ignored.
- `code-unchanged=0`: nothing outside `docs/` differs from that commit.
- `False`: attempt 3 has no capture file yet. `True` means it was already run, so stop. The files of attempts 1 and 2 stay as
  they are.
- `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`. The build comes first so that no build process ever sees a
  credential; section 3 starts the built file directly.

**1.2 Container.**

```powershell
docker inspect -f '{{.State.Running}}' sportstats-pg-test
(Test-NetConnection 127.0.0.1 -Port 55432 -WarningAction SilentlyContinue).TcpTestSucceeded
```

Expected: `true`, then `True`. The second line only opens and closes a TCP connection. It does not log in.

**1.3 Windows clock.** The validator refuses a fixture whose provider `lastUpdated` is later than your local clock.

```powershell
w32tm /stripchart /computer:time.windows.com /samples:3 /dataonly
```

Expected: three samples, each a time and an offset in seconds, for example `14:02:11, +00.0312345s`. Every offset must be
between -1 and +1 second (the Tech Lead's limit, not a provider rule). `error:` in place of an offset means the clock is
not checked, so stop.
- This asks Microsoft's time server only. It changes nothing.
- The Windows Time service was stopped before 2026-12-15 and has been running since then (user). The offset is still checked.
- If the offset is too large, use Settings > Time & Language > Date & time > "Sync now" if you choose to, then repeat
  this check. That is your own system change; this runbook does not ask for it.

**1.4 No leftover variables.** Names only, never values:

```powershell
@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG)').Name
"leftover=$(@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG)').Count)"
```

Expected: only `leftover=0`. This covers `PGOPTIONS`, which the tool refuses even when empty, and the other `PG*`
variables that Npgsql reads. If a name is printed, close the window, open a new one and start again from 1.1.

**1.5 No Premier League match in play.**
- **The repository cannot answer this.** It holds no fixture list with dates, only counts from October
  (`api-validation.md:21-23`).
- Open the official fixture list yourself, `https://www.premierleague.com/matches`, and look at yesterday, today and
  tomorrow. Kickoffs may be shown in UK time or in your local time; check which.
- Go only if the last match ended at least 6 hours ago and no match starts within the next 2 hours. This is the quiet window
  that the user set for P5-6. It replaces 3 hours and 1 hour.
- **Count the matches played so far this season** and write the number down, for example 150 after 15 complete rounds. The provider was
  about a day late once, so compare this number with `finished` in lines 11 and 14.
- The tool also refuses IN_PLAY and PAUSED, but only after the 5 requests are spent.

**1.6 The account is free.** No other program or person uses the football-data.org token during the run, and the last use of
the token ended at least 2 minutes ago (section 6).

### 2. Credentials

| Variable | Needed by `--preview` | Why |
| --- | --- | --- |
| `FootballData__ApiToken` | yes | the 5 GET requests |
| `SPORTSTATS_INGEST_CONNECTION_STRING` (role `sportstats_ingest`) | yes | Checks the database, role and trial marker; counts the existing mappings; finds the football sport row; compares the bootstrap plan with the database |
| `SPORTSTATS_TRIAL_READER_CONNECTION_STRING` (role `sportstats_trial_reader`) | **no, do not set it** | Only `--lookup` reads it |

- `sportstats_ingest` can write, because it is the P5-6 role. Testing it here proves that its login and reads work.
- In `--preview` the scope count and the bootstrap preview run in `READ ONLY` transactions that are rolled back. The
  identity check and the sport lookup are plain `SELECT`s.
- Both values are typed at hidden prompts inside the block below. The `finally` part removes them, also after an error or
  Ctrl+C. Nothing prints them.

### 3. The run

Paste the whole block at once, then press Enter until the first prompt appears. The prompts are inside `try { }`, so they
appear only after the whole block has been read, and no pasted line can end up as a password. **Never type a password or
the token at the normal `PS>` prompt.**

```powershell
try {
    $secret = Read-Host -AsSecureString 'football-data.org API token'
    $env:FootballData__ApiToken = [System.Net.NetworkCredential]::new('', $secret).Password
    $secret = Read-Host -AsSecureString 'sportstats_ingest password'
    $plain = [System.Net.NetworkCredential]::new('', $secret).Password
    $env:SPORTSTATS_INGEST_CONNECTION_STRING = "Host=127.0.0.1;Port=55432;Database=sportstats_ingest_trial;Username=sportstats_ingest;Pooling=false;Enlist=false;Password='" + ($plain -replace "'", "''") + "'"
    Remove-Variable plain, secret
    dotnet tools/SportStats.ControlledIngestion/bin/Release/net10.0/SportStats.ControlledIngestion.dll --preview | Tee-Object -FilePath .local/p5-5-dry-run-3.txt
    "exit=$LASTEXITCODE" | Tee-Object -FilePath .local/p5-5-dry-run-3.txt -Append
} finally {
    # Runs even after Ctrl+C or an error: no token and no password stay in the session.
    Remove-Item Env:FootballData__ApiToken, Env:SPORTSTATS_INGEST_CONNECTION_STRING -ErrorAction SilentlyContinue
    Remove-Variable plain, secret -ErrorAction SilentlyContinue
}
```

After the `path:` line nothing is printed for about 30 seconds or more. That is normal: the request lines are printed
together when the capture ends. Do not press anything.

Then check the cleanup and copy the result **from the file**, never from the console (console copies have lost lines
before):

```powershell
"leftover=$(@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG)').Count)"
Get-Content -Raw .local\p5-5-dry-run-3.txt | Set-Clipboard
```

Expected: `leftover=0`. Then paste. The tool prints only fixed labels, counts, sizes, times and status codes. If the
console showed an error that is not in the file, describe it as well.

### 4. Expected output

`<n>` is any number. Lines come in this order. The labels were checked against the tool's real output on synthetic data.

| # | Line | What must be true |
| --- | --- | --- |
| 1 | `mode: preview (dry run; no writes)` | exact |
| 2 | `target: sportstats_ingest_trial as sportstats_ingest (identity and marker verified)` | exact |
| 3 | `scope: competition mappings 0, season mappings 0, team mappings 0 (in season 0), match mappings 0 (in season 0), state rows 0` | all zero: the trial database is still empty |
| 4 | `path: full (bootstrap, state row, combined session)` | exact |
| 5 | `request 1 /v4/competitions/PL: status 200, <n> bytes, <n> ms` | status 200 |
| 6 | `request 2 /v4/competitions/PL/teams: ...` | same |
| 7 | `request 3 /v4/competitions/PL/matches: ...` | same |
| 8 | `request 4 /v4/competitions/PL/standings?season=2026: ...` | same |
| 9 | `request 5 /v4/competitions/PL/matches?season=2026: ...` | same |
| 10 | `capture span: <n> s (limit 300.000 s)` | at least 28.000 and at most 300.000 |
| 11 | `season matches: fixtures 380, teams 20, finished <n>` | 380 and 20. This is request 5 |
| 12 | `season matches status <STATUS>: <n> (with utcDate <n>, without 0)` | one line per status present; `without 0` on each |
| 13 | `season matches durations <STATUS>: REGULAR <n>, absent <n>, null <n>` | one line per status present. `FINISHED` must have `absent 0, null 0`. `other <n>` must not appear |
| 14 | `bootstrap matches: ...` (then its status and durations lines) | the same shape as 11 to 13. This is request 3 |
| 15 | `bootstrap validation (I1): teams 20, matches 380` | exact |
| 16 | `bootstrap list check fixtures: bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 0` | exact |
| 17 | `bootstrap list check teams in fixtures: bootstrap 20, season 20 (expected 20), missing 0, extra 0` | exact |
| 18 | `bootstrap list check team list: bootstrap 20, season 20 (expected 20), missing 0, extra 0` | exact |
| 19 | `bootstrap list check season and competition: different standings season 0, different competition 0` | exact |
| 19a | `bootstrap status check: different status 0, different score 0; finished bootstrap <n>, season <n>` | both differences 0, both finished counts equal. **This is the answer attempt 3 is for** |
| 20 | `bootstrap preview Competitions: created 1, existing 0, rejected 0, conflicted 0` | exact |
| 21 | `bootstrap preview Seasons: created 1, ...` | the other three are 0 |
| 22 | `bootstrap preview Teams: created 20, ...` | same |
| 23 | `bootstrap preview Matches: created 380, ...` | same |
| 24 | `bootstrap preview Memberships: created 20, ...` | same |
| 25 | `bootstrap preview Mappings: created 402, ...` | same; 1 + 1 + 20 + 380 |
| 26 | `rehearsal (in memory, no database): Published, reached commit yes` | exact. "Published" is the in-memory result; nothing was published |
| 27 | `writes: none (dry run)` | exact |
| 28 | `committed run would pass` | the verdict, always the tool's last line |
| 29 | `exit=0` | added by the block, not by the tool |

How to read it:
- "created" in the preview lines means *would be created*.
- **Spacing is not printed.** The code waits 7 s after each response before the next request. The only evidence in the
  output is the span: four waits make at least 28 s.
- **Statuses.** Only `FINISHED`, `TIMED`, `SCHEDULED` and `POSTPONED` are accepted. A status with no line has count 0, so
  no `SCHEDULED` or `POSTPONED` line means there are none, and their `utcDate` behaviour stays unverified.
- **Durations** are counted per status, for both lists. `absent` and `null` are allowed for unfinished fixtures (K4); `absent` also counts a
  fixture without any `score` object. These
  lines also answer the open R1 question, if there is a `POSTPONED` line.
- **List check** (lines 16 to 19). "missing" means in the season list only, "extra" means in the bootstrap only. "different
  teams or season" counts fixtures with the same ID but another home team, away team or season. Line 19 is 0 or 1 per value:
  the standings' season against the bootstrap, and the competition ID against 2021.
- The finished count should equal your count from 1.5. If it is lower in both lists and the run passes anyway, tell the Tech Lead: the
  data agrees with itself but is not current.
- Four more lines, all starting with `coverage`, appear after line 26 only when it says
  `Rejected (coverage_not_eligible)`. Section 5 explains them.
- A refused run ends with `state: nothing written`, then `would stop: <reasons>`, then `exit=1`. Section 5 of the plan
  words it "committed run would stop"; the tool prints the shorter form.

**The verdict now covers the bootstrap list.** A difference between the two lists, or in the season or competition, stops the dry run with
`bootstrap_list_mismatch`, so a pass can no longer hide it. P5-6 repeats the check on its own capture, before C1.

**What a pass does not prove.** C1, C2 and C3 are not executed, so the write grants, the locks and the real commit stay
unproven until P5-6. P5-6 makes a new capture, so a status that changes in between can still stop it.

### 5. Stop rules

Stop, do not rerun and paste the file on any of these: a 401, 403, 429 or other non-200 status, a timeout, any `would stop`
line, any line not in section 4, any count that differs from section 4, a missing line, or an `exit` other than 0. A new run is a new window, needs a new
approval (D-P5-7) and starts at least 2 minutes later.

In every case, also paste your count of played matches from 1.5.

Quick test: **with no `request` line in the file, no request got as far as a result and the problem is the setup**, unless
you interrupted the run.

**Setup problems**

| Output | Likely meaning |
| --- | --- |
| `Target refused: pgoptions_set...` | `PGOPTIONS` is set. No request made |
| `Target refused: the explicit nonpooled ... configuration ... is required.` | The connection string is missing or was changed. No request made |
| `Failed before any request; details suppressed...` | Usually an empty token, or a token with a space or line break. No request made, no database connection |
| `failed; details suppressed...` and `would stop: unexpected_failure`, no `request` line | The database connection failed: wrong `sportstats_ingest` password, container down, or login refused. The tool hides which. Repeat only 1.2: if it still prints `true` and `True`, the password is the likely cause |
| `Target refused: database identity, role or marker verification failed.` and `would stop: target_refused` | Logged in, but this is not the expected database, role or marker. Treat it as serious |
| `would stop: scope_partial`, a scope line that is not all zero, or `path: ingest` | The trial database is not empty. Something wrote to it since P5-2 |
| `would stop: capture_unauthorized` (401), `capture_forbidden` (403) or `capture_unexpected_status` (for example 400) | The token is wrong or inactive, or the plan does not allow the request. Which status the provider sends for a bad token is not verified here |

**Provider or network problems**

| Output | Meaning |
| --- | --- |
| `capture_rate_limited` (429) | Too many requests. The request line shows `Retry-After` if the provider sent it. Waiting that long is not permission to rerun |
| `capture_timeout` | No full answer within 30 s |
| `capture_network_failure` | No connection to the provider |
| `capture_provider_failure` (5xx), `capture_not_found` (404), `capture_invalid_response`, `capture_unexpected_response` | The provider failed, or its answer was not usable JSON |
| `capture_span_exceeds_5_minutes` | With 30 s timeouts this should not happen, unless the machine slept |

**Data problems: the setup works, the fixtures are not acceptable now**

| Output | Meaning |
| --- | --- |
| `status_in_play`, `status_paused` | A match is live. Wrong window |
| `status_cancelled`, `status_suspended`, `status_awarded` | Such a fixture exists. P5 is blocked until you decide on it (R1) |
| `status_other` | A status the tool does not know. Its text is not printed |
| `utc_date_missing` | At least one fixture has no kickoff time. The `without` count shows how many and in which status |
| `duration_not_allowed` | A FINISHED fixture is not REGULAR, or an unfinished one has another value |
| `matches_payload_malformed` | The matches answer has an unexpected structure |
| `bootstrap_validation_failed` | I1 refused requests 1 to 3: for example a different season in requests 1 to 3 (R6), a missing matchday, a kickoff outside the season, or an unfinished fixture with a score. The number of fixtures is checked later, by the list check |
| `bootstrap_list_mismatch` | The bootstrap list (requests 1 to 3) and the season list (request 5) differ, or one does not have exactly 380 fixtures and 20 teams, or the standings season or the competition ID differs. The four `bootstrap list check` lines show how many and of which kind, never which. Likely causes: the provider changed its data between the two requests, or returned an incomplete list. Nothing was written |
| `bootstrap_status_mismatch` | Requests 3 and 5 show another status or score for at least one fixture. The `bootstrap status check` line shows how many. Probably request 3 is an older copy. Nothing was written. Do not rerun: this is the result that decides on the fallback (proposal above) |
| `bootstrap_conflicts` | The plan conflicts with existing rows. Not expected on an empty database; the `conflict` line gives the code |
| `rehearsal_coverage_not_eligible` | The data does not reconcile. The `coverage` lines say why; see the table below |
| `rehearsal_malformed_or_unbound_source`, `rehearsal_capture_not_projectable`, `rehearsal_capture_teams_not_20` | The structure differs from what the code expects, for example a missing `group` field (F5) |
| any other `rehearsal_...` | The captured data contradicts itself, or the tool has a defect. The Tech Lead diagnoses it |

**The `coverage` lines**

| `coverage reasons` | Look at | Meaning |
| --- | --- | --- |
| `team_statistics_mismatch` | `coverage standings ...` | The standings differ from the finished results. `standings ahead` above 0, with `unfinished past kickoff` above 0: the match list is behind. `results ahead` above 0: the standings are behind. Both 0 but won, drawn, lost or goals differ: a result was corrected in only one of them. The first two normally pass with time |
| `observation_time_invalid` | `coverage provider update times ...` | At least one fixture was updated after your clock's retrieval time. A few seconds: a live update, or a small clock error. More: your clock is behind. Run 1.3 again |
| `finished_fields_conflict` | `coverage fixture times ...` | `finished before kickoff` above 0: the provider's kickoff time is later than the capture. Such fixtures are left out of the results, so `team_statistics_mismatch` appears too as a consequence |
| `unfinished_fields_conflict` | `coverage fixture times ...` | `unfinished with a score` above 0: the provider was changing a fixture during the capture |
| `manifest_incomplete` | - | The same home and away pair appears twice. Needs diagnosis |
| any other | - | Should not be possible here. Needs diagnosis |

Negative seconds are normal: they mean the event was before the reference time. The counts are per team, so one match
normally shows as 2 teams.

**Unclear.** `unexpected_failure` *after* the request lines does not say which: the database connection was lost, a
grant is missing, or the tool has a defect.

**Ctrl+C** is safe here: there is nothing to undo. The file may lack its last lines, because PowerShell stops too.
Requests already sent still count.

### 6. Request budget

The provider documents **10 requests per minute** for registered clients on the free plan
(`https://docs.football-data.org/general/v4/policies.html`, "Request-Throttling", read on 2026-12-15).

| Run | Requests | Approval |
| --- | --- | --- |
| This dry run (`--preview`) | 5 (fewer if it stops early) | its own |
| A repeated dry run | 5 | its own |
| The committed run, P5-6 (`--commit`) | 5 | its own |
| Recovery (`--ingest --commit`) | 2 | its own |

- **There is no fixed total any more.** This replaces "10 requests in total" in D-P5-6. Being inside the limit never replaces
  the approval.
- **At least 2 minutes between runs**, from the end of one to the start of the next. With 7 s spacing inside a run, at most
  5 of the 10 allowed requests fall in any minute.
- **Still unverified:** whether there is a daily limit, how the minute is counted, and what a refused request looks like. The
  page does not say. The tool does not print rate-limit headers, so this run does not show them either.

### 7. Prompt rehearsal: option D chosen (user, 2026-12-15)

*Update 2026-12-16: built. See "P5-6 preparation, 2026-12-16" below, which replaces the plan for D here.*

The 120 s timeout, Ctrl+C and the discarding of pasted input are tested only on simulated consoles. The options were: A, no
rehearsal; B, one real `--commit` run refused at the prompt (5 requests, database reads); C, B plus a wrong-phrase run (10
requests); D, an offline rehearsal. **D is chosen. B stays an option for later.** Nothing in sections 1 to 6 depends on it.

**Plan for D (separate step, not started, needs its own approval; before or after the dry run).**
- **What:** a small test-only console program, started by the user in a real terminal. It runs the real `SystemConsole` and
  the real runner in `--commit` mode, with the synthetic captures and the fake database of the unit tests. Zero provider
  requests, no database, no credentials.
- **Cases, each a separate start:**

| Case | What you do | Expected |
| --- | --- | --- |
| Wrong phrase | type another text | refused at once, exit 2, no fake write |
| Timeout | nothing | refused after 120 s, exit 2, no fake write |
| Pasted early | paste the exact phrase during the simulated capture, then wait | the prompt ignores it and times out, exit 2, no fake write |
| Ctrl+C at the prompt | press Ctrl+C | stops, no fake write |
| Control | type the exact phrase | the fake writes run in order, which proves that the other cases were refused for the right reason |

- The exact phrase is safe here, because only the fakes are behind it. It must still never be typed in a real
  `--commit` run without the P5-6 approval.
- **Two points to settle in its own plan:**
  - The program needs the internal types that only `SportStats.UnitTests` can see. A new `InternalsVisibleTo` line in
    `SportStats.Infrastructure` would be a production change, so the entry point should live in the unit test assembly
    behind one public method, with a thin launcher.
  - The Ctrl+C handler is in the tool's `Program.cs`, not in the runner. The rehearsal must share it (a small tool change)
    or copy it, and a copy proves less.
- It is run both with and without `| Tee-Object`, because the real runs use it.

## P5-6 preparation, 2026-12-16: offline prompt rehearsal (option D)

Status: **passed in round 2 (2026-12-16).** Round 1 failed in case e, and the tool was fixed. The results of both rounds are below. P5-6 still needs its own
approval.

**Does the prompt end with a newline? Yes.** `ControlledIngestionRunner.ConfirmAsync` prints it with `report.Line`, which is
`WriteLine`. So it passes through `| Tee-Object` at once, and no tool fix is needed. A test now keeps it that way.

**The harness** is `PromptRehearsal.cs` in `tests/SportStats.UnitTests/ControlledIngestion/`. No file in `src/` or `tools/` changed.
- Real: the runner in `--commit` mode, `SystemConsole`, the clock, the 7 s spacing and the 120 s limit.
- Fake: the provider answers and the database, both in memory. It reads no environment variable, sends no request and opens no
  connection. So even the exact phrase writes nothing.
- The synthetic season has 150 finished matches, so the manifest shows the same counts as P5-6.
- It is started through the unit test assembly itself (`GenerateProgramFile` is `false`, with its own `Main`). This replaces the separate
  launcher of the option D plan. `dotnet test` does not use it.
- The Ctrl+C handler is a copy of the two statements in the tool's `Program.cs`. A test fails if the two differ.

**Check in real consoles (Tech Lead).** The five cases below were run in hidden PowerShell windows, through `| Tee-Object`, with keys sent to
the console. The prompt was visible before any answer in every case. The expected output below is what was observed. This does not replace the user's run.

**Finding: Ctrl+C through the pipe.** PowerShell cuts the pipe at once. The tool's `cancelled...` and `state:` lines and the `exit=` line do
**not** appear, on the screen or in the file. The `finally` part still runs and no process is left over. The P5-6 runbook said
otherwise and is corrected.

**Verification (2026-12-16, offline; every `SPORTSTATS_*`, `FootballData__*` and `PG*` variable unset, 0 set).**
- `dotnet build SportStats.slnx -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test ... --filter "Category!=PostgreSQLLive&Category!=PostgreSQLCommitProbe"`: UnitTests 2181 passed (11 new), IntegrationTests 447
  passed. In the first run 2 `ApiStartupTests` failed; they passed in the next 6 runs of the same build. This is taken to be KI-1.
- `git diff --check`: clean. `src/` and `tools/`: unchanged. No independent review.

### Runbook for the user (round 1, used at `f33a090`; do not use it again)

No credentials, no provider, no database. About 6 minutes. Use the same kind of normal PowerShell window as for P5-6, from the
worktree root.

**Type the phrase only after you have seen the `REHEARSAL:` line in this run.** Without it, stop.

**1. Check and build.**

```powershell
git rev-parse HEAD
git status --short
"leftover=$(@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG)').Count)"
dotnet build tests/SportStats.UnitTests/SportStats.UnitTests.csproj -c Release
```

Expected: the hash from the Tech Lead, nothing, `leftover=0`, and `Build succeeded.` with 0 warnings and 0 errors.

**2. Run the five cases**, one after the other. For each case, first paste its line from the table, then the run block.

| Case | First paste this | What you do |
| --- | --- | --- |
| a. Exact phrase | `$case = 'a-exact'` | at the prompt, type `COMMIT PL 2026 TRIAL` and press Enter |
| b. Wrong phrase | `$case = 'b-wrong'` | at the prompt, type `commit pl 2026 trial` and press Enter |
| c. No answer | `$case = 'c-timeout'` | nothing, for 120 seconds |
| d. Ctrl+C | `$case = 'd-ctrlc'` | at the prompt, press Ctrl+C |
| e. Pasted early | `$case = 'e-early'` | copy `COMMIT PL 2026 TRIAL` first. After the `path:` line, paste it once. When the prompt appears, press **only Enter** |

The run block:

```powershell
$rehearsalFile = ".local/p5-6-prompt-rehearsal-$case.txt"
try {
    dotnet tests/SportStats.UnitTests/bin/Release/net10.0/SportStats.UnitTests.dll prompt-rehearsal | Tee-Object -FilePath $rehearsalFile
    "exit=$LASTEXITCODE" | Tee-Object -FilePath $rehearsalFile -Append
} finally { 'finally ran' }
```

**3. Expected output.** Every case starts with the line below. Then come rows 1 to 28 of section 4 of the P5-6 runbook, with about 28 seconds of silence
after the `path:` line:

```text
REHEARSAL: synthetic data in memory; no provider request, no database, nothing can be written
```

The prompt `Type COMMIT PL 2026 TRIAL to confirm this invocation's writes:` must be **visible before you answer**. After it:

| Case | Lines after the prompt |
| --- | --- |
| a | `REHEARSAL: fake write apply-bootstrap (in memory only)`, rows 29 to 36 of the P5-6 runbook, `REHEARSAL: fake write insert-state (in memory only)`, rows 37 to 39, `REHEARSAL: fake write execute (in memory only)`, rows 40 to 42, `REHEARSAL: would commit; fake writes apply-bootstrap, insert-state, execute`, `exit=0` |
| b | `Commit not confirmed. No writes performed.`, `REHEARSAL: ended without any fake write`, `exit=2` |
| c | after 120 seconds: `Commit not confirmed: no answer within the time limit. No writes performed.`, `REHEARSAL: ended without any fake write`, `exit=2` |
| d | nothing more from the tool and **no `exit=` line**. The file ends with the prompt line |
| e | the same as b. This proves that the pasted text was discarded: otherwise your Enter would have confirmed the phrase |

Each case ends with `finally ran` on the screen (not in the file; in case d it may be missing), and the `PS>` prompt works again. In case a, `Published` and `committed` describe
the in-memory fakes; nothing is stored.

**4. Stop rule.** Stop and report if the prompt does not appear, if a `fake write` line appears in any case other than a, or if any line differs. Then
P5-6 does not start.

**5. Report.** Tell the Tech Lead for each case whether the prompt was visible before you answered, and that the five files are ready. The Tech Lead
reads them, records the result here, and gives you the final HEAD hash for P5-6 step 1.1.

### Result of round 1, 2026-12-16: case e failed

The user ran the five cases at HEAD `f33a090`, in Windows PowerShell 5.1.19041.7940 in the classic console window (conhost, not Windows Terminal).

| Case | Result |
| --- | --- |
| a. Exact phrase | passed: prompt visible, fake writes, `exit=0` |
| b. Wrong phrase | passed: refused, `exit=2` |
| c. No answer | passed: refused after 120 s, `exit=2` |
| d. Ctrl+C | passed: no `exit=` line, `PS>` came back. A first attempt was stopped during the silence and run again, which overwrote its file |
| **e. Pasted early** | **failed.** The phrase was pasted once during the silence and only Enter was pressed at the prompt. The run **confirmed**: three fake writes, `exit=0` |

Nothing real was written: there is no database behind the harness. With the real tool, this would have been a committed run.

The user reported the key `p5-trial-20261216T165812` for case e. The file now holds `...T170002`, written at 18:00:02 local time. So case e ran at least twice,
the later run overwrote the file, and both runs confirmed. In the file, C3 came about 4 s after the capture ended.

### Diagnosis (offline)

**How the tool discards input.** Just before the prompt, `SystemConsole.DiscardPendingInput` reads and drops every key that is waiting in the console
(`while (Console.KeyAvailable) Console.ReadKey(intercept: true)`). It can only drop what has arrived **by then**.

**Tests.** A small probe and the harness were run in real conhost windows with conhost's own Paste command, on a private clipboard. The user's clipboard was not touched.

| Sequence | Result |
| --- | --- |
| Real paste before the discard | 67 input events, 20 characters dropped, the answer is empty. The discard works for a real paste |
| Window frozen, real paste **after** the discard | the phrase is accepted |
| The same with the harness at `f33a090` | **the failure of case e: three fake writes** |

**Cause, reproduced.** In the classic console, a selection (title bar: "Select ...") freezes the display. The tool does not notice, because its output goes into the
pipe. It discards (nothing has arrived yet), prints the prompt and starts to read, while the screen still shows `path:`. A paste then ends the
selection, the manifest and the prompt appear at once, and the pasted phrase is already in the answer. Enter confirms it.

**Very likely, not proven,** in the user's window: the user clicked into the window before pasting (their answer, 2026-12-16), and such a click can start a
selection (QuickEdit). The timing fits too. They did not notice the title, so "Select" is not confirmed. What is certain is that the paste arrived after the discard. No better discard can prevent that: the tool cannot know when the prompt is visible.

**Why the Tech Lead's check missed it.** It sent its keys early and never froze the window, so it tested only the first row.

### Fix (tool only; `src/` unchanged)

The phrase now ends with a **code**: four random digits, made for every prompt and shown only there. For example:

```text
Type COMMIT PL 2026 TRIAL 4821 to confirm this invocation's writes:
```

- The whole line must match. The phrase alone, a wrong code or a code of an earlier run writes nothing and ends with `exit=2`.
- The same holds for `--ingest --commit`, with `COMMIT PL 2026 TRIAL INGEST <code>`.
- The discard stays, as a second guard. So do the 120 s limit and the refusal of redirected input.
- The code is not a secret. It proves that the prompt was read. It does not prove that the counts were checked.
- Changed: `ControlledIngestionRunner.cs`, `Program.cs` and `README.md` in `tools/SportStats.ControlledIngestion/`, and three test files.
- The path of `--preview` does not change, because it never reaches the prompt. So attempt 3 stays valid.

**Check of the fix in real conhost windows (Tech Lead).**

| Sequence | Result |
| --- | --- |
| Window frozen, late paste, Enter (the failing sequence) | refused, no fake write, `exit=2` |
| Early paste, Enter | refused, no fake write, `exit=2` |
| The phrase with the shown code, Enter | three fake writes, `exit=0` |

**Verification (2026-12-16, offline; every `SPORTSTATS_*`, `FootballData__*` and `PG*` variable unset, 0 set).**
- `dotnet build SportStats.slnx -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test ... --filter "Category!=PostgreSQLLive&Category!=PostgreSQLCommitProbe"`: UnitTests 2191 passed (10 new), IntegrationTests 447 passed.
- `git diff --check`: clean. `git diff HEAD -- src`: empty. No independent review.

### Runbook for the user, round 2 (used at `6f8c9d9`)

Cases a, b and e again, because the prompt changed, and a new case f for the frozen window. Cases c and d do not depend on the phrase and are not repeated. No credentials, no
provider, no database. About 4 minutes, in the same kind of window as in round 1, from the worktree root.

**Type the phrase only after you have seen the `REHEARSAL:` line in this run.** Without it, stop.

**1. Check and build.**

```powershell
git rev-parse HEAD
git status --short
"leftover=$(@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG)').Count)"
dotnet build tests/SportStats.UnitTests/SportStats.UnitTests.csproj -c Release
```

Expected: the hash from the Tech Lead, nothing, `leftover=0`, and `Build succeeded.` with 0 warnings and 0 errors.

**2. Run the four cases.** For each, first paste its line, then the run block. `<code>` is the number in **your** prompt.

| Case | First paste this | What you do |
| --- | --- | --- |
| a. Right answer | `$case = 'a-exact'` | at the prompt, type `COMMIT PL 2026 TRIAL <code>` with the digits you see, and press Enter |
| b. No code | `$case = 'b-nocode'` | at the prompt, type `COMMIT PL 2026 TRIAL` without the digits, and press Enter |
| e. Pasted early | `$case = 'e-early'` | exactly as in round 1: copy `COMMIT PL 2026 TRIAL`, paste it once during the silence after `path:`. At the prompt, press **only Enter** |
| f. Frozen window | `$case = 'f-frozen'` | copy `COMMIT PL 2026 TRIAL`. After `path:`, left-click once into the text of the window. The title should start with "Select". Wait 40 seconds, then press Ctrl+V once. When the prompt appears, press **only Enter** |

The run block. It refuses to overwrite a file:

```powershell
$rehearsalFile = ".local/p5-6-prompt-rehearsal-2-$case.txt"
if (Test-Path $rehearsalFile) { "STOP: $rehearsalFile already exists" } else {
    dotnet tests/SportStats.UnitTests/bin/Release/net10.0/SportStats.UnitTests.dll prompt-rehearsal | Tee-Object -FilePath $rehearsalFile
    "exit=$LASTEXITCODE" | Tee-Object -FilePath $rehearsalFile -Append
}
```

To repeat a case, use a new name, for example `$case = 'e-early-again'`, and say so in the report.

**3. Expected output.** The first lines and the manifest are as in round 1. The prompt is now:

```text
Type COMMIT PL 2026 TRIAL <4 digits> to confirm this invocation's writes:
```

| Case | Lines after the prompt |
| --- | --- |
| a | the three `REHEARSAL: fake write ...` lines with the C1, C2 and C3 lines between them, `REHEARSAL: would commit; fake writes apply-bootstrap, insert-state, execute`, `exit=0` |
| b, e, f | `Commit not confirmed. No writes performed.`, `REHEARSAL: ended without any fake write`, `exit=2` |

- The digits differ from case to case.
- In e and f the pasted phrase may be visible next to the prompt. That is the old fault, and it is harmless now.
- If the title does not show "Select" in case f, the window did not freeze. Report that; it is not a failure.

**4. Stop rule.** Stop and report if a `fake write` line appears in any case other than a, if a prompt has no code, or if any line differs. Then P5-6 does not start.

**5. Report.** For each case: was the prompt visible before you answered? For e and f: did the title show "Select", and did you see the pasted text? The Tech Lead then
reads the files and records the result.

### Result of round 2, 2026-12-16: passed

The user ran the four cases once each at HEAD `6f8c9d9`. The Tech Lead read the four files `.local/p5-6-prompt-rehearsal-2-*.txt`. The lines before the prompt are identical in all
four, and identical to round 1 case b, except for the request times and the capture span. The user saw the prompt with its code before answering in a and b.

| Case | Code in the prompt | What the user did | Result |
| --- | --- | --- | --- |
| a. Right answer | 5516 | typed the phrase with the code | three fake writes in order, `Published`, `exit=0` |
| b. No code | 1623 | typed the phrase without the code | refused, no fake write, `exit=2` |
| e. Pasted early | 2147 | clicked into the window, pasted during the silence, pressed only Enter | refused, no fake write, `exit=2`. The input line was empty |
| f. Frozen window | 9500 | clicked after `path:`, waited 40 s, pressed Ctrl+V, pressed only Enter | refused, no fake write, `exit=2`. The input line was empty |

**Window title.** For both e and f, the user did not notice whether the title showed "Select". So it is not known whether the window froze.

**What e and f show, and what they do not.** The input line was empty at the prompt in both. So the pasted phrase did not reach the answer this time, and the empty answer was refused. These two
runs therefore did not repeat the exact fault of round 1. The protection against it rests on two other results:
- case b: the phrase without the code is refused in the user's own console, and a late paste gives the tool that same answer;
- the Tech Lead's replay of the failing sequence in a real conhost window, also refused.


## P5-6 runbook, 2026-12-16: the committed run (`--commit`)

Status: **approved and run once, 2026-12-16; passed** (record below). Do not run it again. It wrote real data to `sportstats_ingest_trial`, in three separate commits:

| Commit | Writes |
| --- | --- |
| C1 | the bootstrap: 1 competition, 1 season, 20 teams, 20 season members, 380 matches, 402 provider mappings |
| C2 | one state row at generation 0 |
| C3 | the batch: 380 match versions, the standings snapshot with 20 rows, the checkpoint; the state row moves to generation 1 |

You run it once, in one Windows PowerShell window, from the worktree root (`.local/complete-standings`). Nobody else runs anything.
It makes 5 provider requests.

**What the P5-6 approval covers:** one `--commit` run and the read-only `--lookup` commands in this runbook. It does not cover a
second `--commit` or any `--ingest --commit`. Each of those needs its own approval.

**Stop rule for every step:** any output that differs from the expected output means stop. Do not retry and do not try to fix
it. Paste what you see, with your user name and home path replaced by `<home>`. Nothing here deletes or undoes rows.

### 1. Preconditions (no credentials yet)

**1.0 The prompt rehearsal has passed** and its result is recorded in the section above.

**1.1 Code and build.**

```powershell
git rev-parse HEAD
git log -1 --format=%s
git rev-parse HEAD~1
git status --short
git diff --quiet 6f8c9d9eaa9b42c0a4d8c641e7088fe275678523 -- . ':(exclude)docs'; "code-unchanged=$LASTEXITCODE"
Test-Path .local\p5-6-commit-run.txt
dotnet build tools/SportStats.ControlledIngestion/SportStats.ControlledIngestion.csproj -c Release
```

Expected, in this order:
- The full HEAD hash that the Tech Lead gives you after the commit. This file cannot contain its own commit hash.
- `docs(recent-form): record prompt rehearsal and finalize P5-6 runbook`.
- `6f8c9d9eaa9b42c0a4d8c641e7088fe275678523` (the commit "fix(ingestion): require a one-time code in the commit prompt").
- `git status --short` prints nothing.
- `code-unchanged=0`: the code is exactly the code that passed round 2 of the prompt rehearsal. Against attempt 3 (`1ecfd33`), `src/` is unchanged and
  `tools/` differs only by the code in the prompt.
- `False`: the committed run has no capture file yet. `True` means it was already started, so stop.
- `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`.

If anything is committed after this runbook, the first three values change. Then ask the Tech Lead for the new ones first.

**1.2 Container.**

```powershell
docker inspect -f '{{.State.Running}}' sportstats-pg-test
(Test-NetConnection 127.0.0.1 -Port 55432 -WarningAction SilentlyContinue).TcpTestSucceeded
```

Expected: `true`, then `True`. Do not stop or restart Docker until section 7 is finished.

**1.3 Windows clock.**

```powershell
w32tm /stripchart /computer:time.windows.com /samples:3 /dataonly
```

Expected: three samples, every offset between -1 and +1 second. `error:` means stop. Do not change the clock during the run.

**1.4 No leftover variables.** Names only, never values:

```powershell
@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG)').Name
"leftover=$(@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG)').Count)"
```

Expected: only `leftover=0`. Otherwise open a new window and start again from 1.1.

**1.5 Quiet window and your match count.**

```powershell
(Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm')
```

- This prints the time in UTC, which equals GMT in December.
- Go only if the last match ended at least 6 hours ago and the next one starts in 2 hours or more.
- The last match was Monday 14 December. The next one is Saturday 19 December, 12:30 GMT. So the run must **start before about
  10:30 GMT on Saturday 19 December** (11:30 your local time, GMT+1).
- Open `https://www.premierleague.com/matches` again on the day, because a fixture can be moved. Count the matches played and
  write the number down. **It must still be 150.** If it is not, this runbook's counts are out of date, so stop.
- If you miss the window, do not run. The Tech Lead updates the counts for the next window first.

**1.6 The PC stays awake.** If it sleeps before your answer, the capture becomes too old. If it sleeps during C1 or C3, the response can be lost.
- Plug the PC in. On a laptop, leave the lid open.
- Settings > System > Power & sleep > "When plugged in, PC goes to sleep after": **Never**. Note the old value.
- Check that Windows Update is not waiting to restart.

```powershell
powercfg /query SCHEME_CURRENT SUB_SLEEP STANDBYIDLE
```

Expected: `Current AC Power Setting Index: 0x00000000`, which means never (the `DC` line is for battery). This command only reads.
Put the old value back after section 7.

**1.7 The account is free.** No other program or person uses the football-data.org token, and its last use ended at least 2 minutes
ago.

**1.8 The right window.** Use a normal PowerShell window, not PowerShell ISE. The tool refuses a prompt without a real console.

### 2. Credentials

| Credential | Variable | Used by |
| --- | --- | --- |
| football-data.org token | `FootballData__ApiToken` | section 3 |
| `sportstats_ingest` password | `SPORTSTATS_INGEST_CONNECTION_STRING` | section 3 |
| `sportstats_trial_reader` password | `SPORTSTATS_TRIAL_READER_CONNECTION_STRING` | the lookup block only: 2.1, recovery, section 7 |

- **Have all three ready before you start.** After a lost response, the reader password is what tells you what happened.
- The committed run never reads the reader password, so it is not set there.
- Every value is typed at a hidden `Read-Host` prompt inside `try { }` and removed in `finally { }`. **Never type one at the normal
  `PS>` prompt.**

**2.1 Prove the recovery path first.** No run so far has used the reader login through the tool. This read-only check proves it while the database is still
empty. It makes no provider request. First choose the lookup:

```powershell
$lookup = @('--lookup', 'bootstrap'); $lookupFile = '.local/p5-6-lookup-precheck.txt'
```

Then paste the **lookup block** at once, and press Enter until the prompt appears:

```powershell
try {
    if ($lookup.Count -lt 2 -or $lookup[0] -ne '--lookup') { throw 'STOP: no lookup is chosen.' }
    $secret = Read-Host -AsSecureString 'sportstats_trial_reader password'
    $plain = [System.Net.NetworkCredential]::new('', $secret).Password
    $env:SPORTSTATS_TRIAL_READER_CONNECTION_STRING = "Host=127.0.0.1;Port=55432;Database=sportstats_ingest_trial;Username=sportstats_trial_reader;Pooling=false;Enlist=false;Password='" + ($plain -replace "'", "''") + "'"
    Remove-Variable plain, secret
    dotnet tools/SportStats.ControlledIngestion/bin/Release/net10.0/SportStats.ControlledIngestion.dll @lookup | Tee-Object -FilePath $lookupFile -Append
    "exit=$LASTEXITCODE" | Tee-Object -FilePath $lookupFile -Append
} finally {
    # Runs even after Ctrl+C or an error: no password stays in the session.
    Remove-Item Env:SPORTSTATS_TRIAL_READER_CONNECTION_STRING -ErrorAction SilentlyContinue
    Remove-Variable plain, secret -ErrorAction SilentlyContinue
}
```

Expected:

```text
mode: lookup bootstrap (read-only, sportstats_trial_reader)
bootstrap identities: competitions 0, seasons 0, teams 0, season teams 0, matches 0, state rows 0
lookup bootstrap: not committed (no identities); a new --commit needs a new approval
exit=4
```

`exit=4` is correct here: it means "not committed". Anything else: stop, and do not start section 3. Then run 1.4 again: `leftover=0`.

### 3. The run

Read sections 4 and 5 **before** you paste this. You have 120 seconds at the prompt.

```powershell
try {
    if (Test-Path .local/p5-6-commit-run.txt) { throw 'STOP: .local/p5-6-commit-run.txt already exists. The run was already started.' }
    $secret = Read-Host -AsSecureString 'football-data.org API token'
    $env:FootballData__ApiToken = [System.Net.NetworkCredential]::new('', $secret).Password
    $secret = Read-Host -AsSecureString 'sportstats_ingest password'
    $plain = [System.Net.NetworkCredential]::new('', $secret).Password
    $env:SPORTSTATS_INGEST_CONNECTION_STRING = "Host=127.0.0.1;Port=55432;Database=sportstats_ingest_trial;Username=sportstats_ingest;Pooling=false;Enlist=false;Password='" + ($plain -replace "'", "''") + "'"
    Remove-Variable plain, secret
    dotnet tools/SportStats.ControlledIngestion/bin/Release/net10.0/SportStats.ControlledIngestion.dll --commit | Tee-Object -FilePath .local/p5-6-commit-run.txt
    "exit=$LASTEXITCODE" | Tee-Object -FilePath .local/p5-6-commit-run.txt -Append
} finally {
    # Runs even after Ctrl+C or an error: no token and no password stay in the session.
    Remove-Item Env:FootballData__ApiToken, Env:SPORTSTATS_INGEST_CONNECTION_STRING -ErrorAction SilentlyContinue
    Remove-Variable plain, secret -ErrorAction SilentlyContinue
}
```

- Paste the whole block at once, then press Enter until the first `Read-Host` prompt appears.
- After the `path:` line nothing is printed for about 30 seconds. Do not press anything, paste anything or **click into the window**.
- **A frozen window:** if the title starts with "Select", the display has stopped but the tool has not. The 120 seconds may already be running. Press Esc once. If you did
  not have the time to check the manifest, press Enter only, and nothing is written.
- Then all the lines up to the prompt appear almost together.
- **After you have typed the phrase, never press Ctrl+C and never close the window** until `exit=` appears. A lock may be waited for up to 15 s.
- The phrase you type is not in the file. That is normal.

Afterwards:

```powershell
"leftover=$(@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG)').Count)"
Get-Content -Raw .local\p5-6-commit-run.txt | Set-Clipboard
```

Expected: `leftover=0`. Then paste. Leave the window open until the Tech Lead has read the file.

### 4. Expected output up to the prompt, and the phrase

`<n>` is any number. **Bold** rows are the ones to check at the prompt.

| # | Line | What must be true |
| --- | --- | --- |
| 1 | `mode: commit (writes only after the typed phrase)` | exact |
| 2 | `target: sportstats_ingest_trial as sportstats_ingest (identity and marker verified)` | exact |
| **3** | `scope: competition mappings 0, season mappings 0, team mappings 0 (in season 0), match mappings 0 (in season 0), state rows 0` | all zero |
| 4 | `path: full (bootstrap, state row, combined session)` | exact |
| 5-9 | `request 1 /v4/competitions/PL: status 200, <n> bytes, <n> ms`, then 2 (`/teams`), 3 (`/matches`), 4 (`/standings?season=2026`), 5 (`/matches?season=2026`) | status 200 on all five |
| 10 | `capture span: <n> s (limit 300.000 s)` | 28.000 to 300.000 |
| **11** | `season matches: fixtures 380, teams 20, finished 150` | exact; 150 is your count |
| 12 | `season matches status FINISHED: 150 (with utcDate 150, without 0)` and one line for each other status | the other statuses (`TIMED`, `SCHEDULED`, `POSTPONED`) add up to 230; `without 0` on each |
| 13 | `season matches durations <STATUS>: REGULAR <n>, absent <n>, null <n>` | `FINISHED` has `REGULAR 150, absent 0, null 0`; no `other` |
| 14 | `bootstrap matches: fixtures 380, teams 20, finished 150`, then its status and durations lines | the same as 11 to 13 |
| 15 | `bootstrap validation (I1): teams 20, matches 380` | exact |
| 16 | `bootstrap list check fixtures: bootstrap 380, season 380 (expected 380), missing 0, extra 0, repeated or unreadable 0, different teams or season 0` | exact |
| 17 | `bootstrap list check teams in fixtures: bootstrap 20, season 20 (expected 20), missing 0, extra 0` | exact |
| 18 | `bootstrap list check team list: bootstrap 20, season 20 (expected 20), missing 0, extra 0` | exact |
| 19 | `bootstrap list check season and competition: different standings season 0, different competition 0` | exact |
| **20** | `bootstrap status check: different status 0, different score 0; finished bootstrap 150, season 150` | exact |
| **21** | `bootstrap preview Competitions: created 1, existing 0, rejected 0, conflicted 0` | exact |
| **22-26** | the same line for `Seasons` 1, `Teams` 20, `Matches` 380, `Memberships` 20, `Mappings` 402 | these numbers for `created`; the other three are 0 |
| **27** | `rehearsal (in memory, no database): Published, reached commit yes` | exact |
| **28** | `Type COMMIT PL 2026 TRIAL <4 digits> to confirm this invocation's writes:` | exact, with four digits |

**This is the manifest: rows 3 to 27. Nothing is written yet.** The tool prints counts only. It does not print the manifest digest that
D-P5-4 mentions, so your approval is based on the counts.

**Check before you type anything** (120 seconds):
1. scope: all zero;
2. finished: **150** in both lists, equal to your count from 1.5;
3. status check: both differences 0;
4. preview: 1, 1, 20, 380, 20, 402, and no `existing`, `rejected` or `conflicted` above 0;
5. rehearsal: `Published, reached commit yes`.

The tool stops by itself when most of these are wrong. It **cannot** know your match count, so check 2 is only yours.

**If all five are right, type the phrase with the four digits of your own prompt, and press Enter.** If the prompt shows 4821, for example:

```text
COMMIT PL 2026 TRIAL 4821
```

Capital letters, single spaces, nothing before or after it. **Type it; do not paste it.** The digits are new in every run, so do not copy the example. This one phrase approves C1, C2 and C3 together; there is no second
question.

**If anything is wrong, or you are not sure: press Enter with nothing typed.** That writes nothing and ends with `exit=2`. Doing nothing for 120 seconds
gives the same result.

### 5. Expected output after the phrase

| # | Line | What must be true |
| --- | --- | --- |
| 29-34 | `C1 bootstrap Competitions: created 1, existing 0, rejected 0, conflicted 0`, then `Seasons` 1, `Teams` 20, `Matches` 380, `Memberships` 20, `Mappings` 402 | the same numbers as rows 21 to 26 |
| 35 | `C1 bootstrap: committed` | **from here the database is no longer empty** |
| 36 | `scope: competition mappings 1, season mappings 1, team mappings 20 (in season 20), match mappings 380 (in season 380), state rows 0` | exact |
| 37 | `C2 state row: inserted (generation 0)` | exact |
| 38 | `capture age before C3: <n> s (limit before the first write 600.000 s)` | information only; after C1 the tool does not stop on age |
| 39 | `handles: state <guid>, batch <guid>, key p5-trial-<UTC time>-<8 hex>, fingerprint <64 hex>` | printed before C3. These are IDs, not secrets. The recovery and section 7 need them |
| 40 | `C3 combined session: Published` | exact. **This is the result** |
| 41 | `state: batch published (generation 1)` | exact |
| 42 | `recovery: none; verify in P5-7` | exact |
| 43 | `exit=0` | added by the block |

One extra line is possible between 40 and 41: `C3 connection: committed; close failed`. The batch is committed and the run is a success. Do not rerun.

The checkpoint ID is not printed, although the phase table lists it as P5-6 evidence. P5-7 reads it from the database.

### 6. Stop points

Find your last lines in the table, then follow its one command. **There is never a blind retry.** In every case, first copy the file
and paste it.

| Stop point | What you see at the end | Database | The one allowed command |
| --- | --- | --- | --- |
| **A. Before C1** | `stop: <reason>`, `state: nothing written`, `exit=1`; or `Commit not confirmed...` and `exit=2`; or Ctrl+C before you typed the phrase: the output just ends, without `exit=` | unchanged and empty (exception: `scope_not_empty_use_ingest`, below) | **none** |
| **B. Lost C1 response** | `C1 bootstrap: outcome unknown`, `state: unknown after C1 (bootstrap)`, `exit=3` | either still empty or the complete bootstrap. C1 is one transaction, so a part of it is not expected | **`--lookup bootstrap`** (6.1) |
| **C. After C1, before C2** | `C1 bootstrap: committed`, then `stop: <reason>`, `state: bootstrap committed (identities, no state row)`, `exit=1` | the bootstrap; no state row, no batch | **`--ingest --commit`** (6.3), after its own approval |
| **D. C2 response lost** | `C2 state row: outcome unknown`, `state: identities committed; state row unknown after C2`, `exit=3` | the bootstrap, with or without the state row; no batch | **`--ingest --commit`** (6.3), after its own approval. It reads the row first and reuses it |
| **E. After C2, C3 refused** | `C2 state row: inserted (generation 0)`, then `stop: <reason>`, `state: identities and state row at generation 0 (no batch)`, `exit=1` | the bootstrap and the state row; C3 was rolled back or never started | **`--ingest --commit`** (6.3), after its own approval and after the Tech Lead has explained the reason |
| **F. Lost C3 response** | `C3 combined session: CommitUnknown (authoritative_batch_lookup_required)` or `CleanupUnknown (...)`, an `in-process read-only lookup...` line, `state: unknown after C3 (combined session)`, `exit=3` | the bootstrap and the state row, either at generation 0 without a batch or at generation 1 with the complete batch | **`--lookup batch`** with the printed handles (6.2) |
| **G. No `exit=` line** | the window closed, the PC stopped or Ctrl+C was used. Ctrl+C prints no `cancelled` line through the pipe (seen in the rehearsal) | unknown if you had typed the phrase; otherwise unchanged | **`--lookup bootstrap`** (6.1), then the G rules below |

**A, details.**
- Before the prompt, the reasons are those of the P5-5 runbook, section 5. `would stop:` there is `stop:` here.
- After the phrase, only these are possible: `capture_older_than_10_minutes`, `clock_earlier_than_capture`, `bootstrap_rejected` (C1 was rolled back; a `C1 bootstrap
  conflict` line gives the code), or `target_refused`.
- `scope_not_empty_use_ingest`: this run wrote nothing, but **the database already holds rows**. Do not follow the name of the reason. Stop and report.
- A new `--commit` is a new window with a new approval, at least 2 minutes later. Rename nothing and delete nothing; the Tech Lead
  gives a new file name.

**C, exceptions.** In these two cases do **not** use `--ingest --commit`:
- `mappings_incomplete_after_bootstrap`: the tool still prints the `--ingest --commit` recovery, but that run would stop again with `mappings_incomplete`. Stop and report.
- `state_not_reusable_after_bootstrap`: another process wrote to the database. Stop and report.

**E, exceptions.** Stop and report, no command: `combined_recapture_required` or `combined_alreadyapplied` (another process wrote to this scope), and
`combined_invalidation_only_defect` (its `state:` line says that a batch was committed).

**F.** The `in-process` line is information only. Even if it says `Committed`, the lookup as the reader decides.

**G rules.** The file may lack its last lines, so a missing line proves nothing. Also look at the window, if it is still open. After 6.1:
- `not committed`: nothing was written.
- `committed`, `state rows 0`: you are at stop point C.
- `committed`, `state rows 1`, and the `handles:` line is in the file: run 6.2 as well; its result decides.
- `committed`, `state rows 1`, but no `handles:` line in the file: stop and report. Do not run `--ingest --commit`.

#### 6.1 `--lookup bootstrap` (read-only, no provider request)

Wait **2 minutes** first, so that a commit that is still running on the server can finish (the Tech Lead's margin, not a
measured value). Check 1.2 again. Then:

```powershell
$lookup = @('--lookup', 'bootstrap'); $lookupFile = '.local/p5-6-lookup-bootstrap.txt'
```

and paste the lookup block from 2.1.

| Result | Exit | Next |
| --- | --- | --- |
| `lookup bootstrap: committed (all identities present)...`, counts 1, 1, 20, 20, 380 | 0 | C1 is committed. Continue as stop point C |
| `lookup bootstrap: not committed (no identities)...`, all counts 0 | 4 | Nothing was written. A new `--commit` needs a new approval |
| `lookup bootstrap: partial or unexpected...` | 5 | Stop and report. No command |

#### 6.2 `--lookup batch` (read-only, no provider request)

Wait 2 minutes and check 1.2, as in 6.1. These lines read the handles from the file, so you type none of them:

```powershell
$lookup = $null; $lookupFile = '.local/p5-6-lookup-batch.txt'
$found = @(Select-String -Path .local/p5-6-commit-run.txt -Pattern '^handles: state (\S+), batch (\S+), key (\S+), fingerprint ([0-9a-f]{64})$')
if ($found.Count -eq 1) { $g = $found[0].Matches[0].Groups; $lookup = @('--lookup', 'batch', '--state', $g[1].Value, '--key', $g[3].Value, '--fingerprint', $g[4].Value) }
"handles found: $($found.Count)"; "$lookup"
```

Expected: `handles found: 1`, then the arguments with the same values as the `handles:` line. **If it is not 1, stop**: do not paste the lookup block. Otherwise
paste the lookup block from 2.1.

| Result | Exit | Next |
| --- | --- | --- |
| `batches found: 1`, `lookup batch: committed (generation 1, outcome Published); verify it in P5-7` | 0 | The run succeeded. Go to section 7. Never run C3 again |
| `batches found: 0`, `lookup batch: not committed...` | 4 | The batch was not written. Continue as stop point E |
| `lookup batch: conflict...` | 5 | Stop and report. No command |

**When a lookup itself fails** (6.1 or 6.2): `failed; details suppressed...`, `stop: ...` and `exit=1`, or `Target refused...`. Then the question is **not
answered**. The tool also prints `state: nothing written` or `No writes performed.` there. **That describes the lookup only, not the committed run. Ignore it.**
Usual causes: a wrong password or the container is down. A lookup may be repeated, because it only reads.

#### 6.3 `--ingest --commit` (writes; 2 provider requests; its own approval)

Do not run this on the basis of this runbook alone. It needs a new approval, a quiet window (1.5), and at least 2 minutes since the last run. It
makes a new capture; the old one is never reused. The Tech Lead gives you the full block and the expected lines with the approval. It is the
block of section 3 with these differences:
- `--ingest --commit` in place of `--commit`;
- `.local/p5-6-ingest-run.txt` in place of `.local/p5-6-commit-run.txt`, everywhere in the block;
- the phrase is `COMMIT PL 2026 TRIAL INGEST` with the four digits of that prompt.

### 7. After a published run

**7.1 You: two read-only lookups**, each in a new session as `sportstats_trial_reader`. No provider request.

First the batch: run the handle lines of 6.2, then the lookup block from 2.1. Expected:

```text
mode: lookup batch (read-only, sportstats_trial_reader)
batches found: 1
lookup batch: committed (generation 1, outcome Published); verify it in P5-7
exit=0
```

Then the identities:

```powershell
$lookup = @('--lookup', 'bootstrap'); $lookupFile = '.local/p5-6-lookup-bootstrap.txt'
```

and the lookup block again. Expected:

```text
mode: lookup bootstrap (read-only, sportstats_trial_reader)
bootstrap identities: competitions 1, seasons 1, teams 20, season teams 20, matches 380, state rows 1
lookup bootstrap: committed (all identities present); resume only with --ingest --commit, after a new approval
exit=0
```

**Ignore the words "resume only with --ingest --commit" here.** The text is fixed. After a published batch there is nothing to resume.

Last, check `leftover=0` (1.4), put the sleep setting back (1.6), and tell the Tech Lead that the files are ready.

**7.2 The Tech Lead: offline, from the three files.** No connection.
- every line of sections 4 and 5, in order, with nothing extra and nothing missing;
- 150 finished in both lists, equal to your count; C1 counts equal to the preview counts;
- the capture span, which goes into the P5-6 record (Q2 (a) of P5-4), and the capture age before C3;
- the same state, key and fingerprint in the `handles:` line and in the arguments you pasted from 6.2; one batch, generation 1, `Published`;
- then the P5-6 record, as a separate commit on your approval.

**7.3 What is left for P5-7.** The lookups prove that one batch with the expected fingerprint is committed and visible to another session. They do not
check the contents. Section 6 of the plan ("Verification and acceptance") still needs:

| Checks | How | Who |
| --- | --- | --- |
| 1 to 5: generation, checkpoint, 380 fixtures, 20 standing rows, reconciliation, provenance | a read-only SQL contract, run as `sportstats_trial_reader`. **Not written yet** | Tech Lead writes it, you run it |
| 6: `ReadCoreAsync` equals the calculator (exception E1) | a small read-only caller. **Not written yet** | same |
| 7: the public gates stay closed | the offline tests | Tech Lead |
| 8: `sportstats_test` unchanged | the P4-2 contract, and the live suite if you choose | you |

P5-7 gets its own plan and approval. The checkpoint expires 24 hours after its verification time. P5-7 does not have to run before that: it may use an
`evaluatedAtUtc` inside those 24 hours, and then records it ("Freshness and expiry definitions").

### 8. Request budget

| Run | Requests | Approval |
| --- | --- | --- |
| This committed run (`--commit`) | 5 | its own |
| Any `--lookup` | 0 | covered by the P5-6 approval |
| Recovery (`--ingest --commit`) | 2 | its own |

Runs that use the provider are at least 2 minutes apart, from the end of one to the start of the next.

### 9. Known limits

- **The prompt is proven on fakes only.** The rehearsal uses the real console code, but not the real `Program.cs`, database or provider.
- **A real lost response has never happened here.** P5-3 simulated one after a real commit, on the probe database. The recovery of C1 and C2 is tested offline only.
- **The tool's texts are fixed**, so three of them mislead and are corrected above: the recovery line of `mappings_incomplete_after_bootstrap`, the `state: nothing
  written` line of a failed lookup, and "resume only with" after a published run. No code is changed for this now.

## P5-6 record, 2026-12-16: passed, batch committed

The user approved and ran the runbook above once, at HEAD `7fafb9de0ce9bdd8ff2bebc4d1531ccec9172cb2`. The Tech Lead read `.local/p5-6-commit-run.txt`
(written 18:31 local time, 49 lines) and `.local/p5-6-lookup-precheck.txt`, and connected to nothing.

**Result:** `Published`, batch committed at generation 1, `exit=0`. Every line matches sections 4 and 5 of the runbook, in order, with nothing extra or missing.

| Step | Result |
| --- | --- |
| 2.1 reader login (pre-check) | all counts 0, `not committed (no identities)`, `exit=4`, as expected |
| Capture | 5 times status 200; 105 to 747 ms each; **span 30.268 s** (Q2 (a) of P5-4; limit 300 s) |
| Fixtures (both lists) | 380 fixtures, 20 teams; FINISHED 150, TIMED 230; all with `utcDate`; every duration REGULAR |
| I1, list check, status check | all differences 0; finished 150 in both lists |
| Prompt | phrase and one-time code accepted |
| C1 | committed: 1 competition, 1 season, 20 teams, 20 season members, 380 matches, 402 mappings |
| C2 | state row inserted, generation 0 |
| C3 | capture age 54.805 s (limit 600 s); `Published`; generation 1 |

**Handles** (P5-7 pins them):

| Handle | Value |
| --- | --- |
| State | `3fbdfb47-3d7b-4939-97c2-1e3f9344defe` |
| Batch | `de404943-6c93-47a7-91bf-37f3e2fdbb1a` |
| Idempotency key | `p5-trial-20261216T173102-cde3abed` |
| Request fingerprint | `4593d70617d52ccfc0fd25e2be91676d3f6e94c8e1e499bd4d33429e28337a20` |

`leftover=0` after both credential blocks (user's report).

**Not in the evidence.**
- **The two lookups of step 7.1 have no output file.** Until they or P5-7 have run, the commit is known only from the tool's own output. They are the first
  part of step 3 of the P5-7 runbook.
- The checkpoint ID. The phase table names it as evidence, but the tool does not print it. P5-7 reads it from the database.
- The outputs of section 1 (HEAD, build, clock, the match count on the day) and the restored sleep setting were not reported.

**What this does not prove.** The contents of the database. That is P5-7.

The P5-6 approval is used up. Any further `--commit` or `--ingest --commit` needs a new one.

## P5-7 preparation, 2026-12-16: contract, reader check and review

Nothing here has been run against a database. No provider request was made.

| Acceptance check (section 6) | Done by |
| --- | --- |
| 1 to 5 | `docs/sql/p5-7-trial-verification-contract.sql`, new. One `SELECT`, 19 checks, SHA-256 `34d0f67bbea8ed25a90dfa8af2f67bfdd03acbd9f1f69f14bb2a7ddcb7b2c3ca` |
| 6 | `--lookup recent-form --state <guid>`, a new read-only mode of the controlled ingestion tool (exception E1) |
| 7 | the offline tests, rerun by the Tech Lead |
| 8 | the P4-2 contract (its hash is unchanged); the live suite is optional |

**The contract.**
- It runs as `sportstats_trial_reader` and pins the four handles above and the counts 150 and 230.
- It goes further than the counts in section 6. It compares all 380 versions and all 20 rows with the retained evidence, recomputes both digests, and refuses
  any retained key or string that is not on a fixed list, so a name, a URL or a token would fail.
- The reader has no grant on `football.teams` and `football.matches`. Those bootstrap rows are therefore checked only indirectly, through their mappings,
  members and versions. Nothing in section 6 asks for more.

**The reader check.**
- It loads the checkpoint's 380 versions with its own queries, runs `RecentFormCalculator` on them, calls `ReadCoreAsync` in the same read-only
  transaction, and compares every result of all 20 teams, order included.
- `evaluatedAtUtc` is always the verification time plus 1 hour. That is inside the 24-hour window, so P5-7 can run after the window has passed and a repeat
  gives the same answer.
- `src/` is unchanged. `ReadAsync` stays closed, and the new mode needs the reader login and can only read.

**Check 5 asks for something that is not stored (answered by the user, 2026-12-16).** Section 6 requires "the request paths" on the batch. The batch holds the
endpoint label `competition-matches-season`, the query year 2026 and the profile `PL-2026-TOTAL-1`, but no request path; for the standings there is no endpoint label at all.
The paths exist only in the code (`FootballDataClient`). This cannot be changed for this batch, because batches are immutable.
- **Accepted for this batch:** the endpoint label, the query year and the profile take the place of the request paths.
- The contract prints these three as an `INFO` row (21), not as a pass. The profile is also checked in row 17.
- **Open decision, before the next ingestion: store the full request paths?** It would be a production change.
- Also for information: the retained evidence includes the provider's server time, which comes from the HTTP `Date` header. It is capture metadata, not a stored header.

**Offline verification.**
- Release build: 0 warnings, 0 errors. UnitTests 2223 passed, IntegrationTests 447 passed, with every guarded variable unset. This is the run after the review fixes.
- New tests cover the reader comparison (15 faults, each refused with its reason), the arguments, the tables each query reads, and what the contract assumes
  about the retained evidence.
- **The contract's SQL has never been executed.** The tests read its text only. A `psql` error, or one `FAIL` with an odd detail, may be a fault in the contract and not
  in the data, as with P2-F1. Either way the rule is: stop and report.
- The new reader queries have also never run on PostgreSQL. `ReadCoreAsync` itself has (Priority 4, synthetic data).

**Independent review, 2026-12-16 (asked for by the user).** Two specialists, in parallel, read-only: no database, no provider request, no file changed.

| Reviewer | Scope | Verdict |
| --- | --- | --- |
| `database-engineer` | the contract against the schema and the grants; the queries behind `--lookup recent-form` | no error found in any of the 19 checks; 1 major |
| `security-engineer` | `--lookup recent-form`, the contract's output, the runbook | the tool is sound; 1 blocker and 1 major, both in the runbook |

Confirmed by reading:
- **Role and transaction:** `sportstats_trial_reader`, inside `BEGIN TRANSACTION READ ONLY ... ROLLBACK`. Row 1 checks both.
- **Grants:** the contract reads exactly the 15 tables the reader may SELECT. The lookup reads a subset of them.
- **The lookup** cannot be combined with a writing mode, uses only the reader connection, creates no provider client, and reaches neither `sportstats_test` nor the
  probe. It prints no IDs, names, scores or credentials. (The checkpoint ID was removed from its output before the review.)

Fixed:
- **Blocker (a major in the database review): the pinned hash of the contract was stale**, because the file was edited after hashing. The pins are corrected, and a new test compares every
  pin in this document with the file.
- **Major: step 3 of the runbook had lost the safe-paste text**, and the `leftover` line stood in the same block as the password prompt, so a paste could have answered the
  prompt. The text is back and the line has its own block.
- Found by the Tech Lead: the new text test would have failed on a checkout with CRLF line endings. Fixed.

Minors, listed and **not changed**:

| # | Minor |
| --- | --- |
| 1 | No test proves that this mode reads the reader variable and not the ingest one. The code is correct (`Program.cs`) |
| 2 | No test proves the order identity check, `READ ONLY`, query, rollback in `EfReaderDatabase`. The code is correct, and the role can only SELECT |
| 3 | The leak tests for this mode are partly empty: no exact lines per fault, and no test of a refusal or a cancellation in this mode |
| 4 | A failing cast in the contract would quote the stored value in the `psql` error. The evidence is already sanitized |
| 5 | The host is not pinned: a server that imitates the names and the marker would pass. Older than this change; the runbook fixes `127.0.0.1:55432` |
| 6 | The mode stays callable after P5-7, although E1 covers only P5-7. **To decide in P5-8:** remove it or keep it |
| 7 | `gone=1` in the cleanup is also printed when the container is stopped |
| 8 | There is no `.gitattributes`: a branch switch or a new checkout could write CRLF and break every pinned hash. So switch no branch before the run |
| 9 | The detail text of a row describes the expected state, even when the row says FAIL. Read the status column |
| 10 | The output files are appended to, so a repeat adds to the earlier output |
| 11 | `PointsAuthority` is a constant in the code, not stored data. The offline tests cover it, not the contract |

Not verified by either review: any execution on PostgreSQL, and the live schema and grants (read from the scripts and records only).

## P5-7 runbook, 2026-12-16: read-only verification

Status: **approved and run by the user on 2026-12-16**; the result is in "P5-7 record" below. Every step only reads the databases; step 2 also puts two files in a temporary folder of the container. There is no provider request, so there is no quiet window and no 2-minute rule.

You run it in one normal PowerShell window, from the worktree root (`.local/complete-standings`).

**What the P5-7 approval covers:** the commands in this runbook, including repeats of steps 2 and 3 exactly as written. It includes the one use of
`ReadCoreAsync` on real data (E1).

**Stop rule for every step:** any output that differs from the expected output means stop. Do not change or repair anything. Run the cleanup of that step, then
paste what you see, with your user name and home path replaced by `<home>`.

### 1. Preconditions

```powershell
git rev-parse HEAD
git log -1 --format=%s
git status --short
git diff --quiet HEAD~1 -- . ':(exclude)docs'; "code-unchanged=$LASTEXITCODE"
docker inspect -f '{{.State.Running}}' sportstats-pg-test
dotnet build tools/SportStats.ControlledIngestion/SportStats.ControlledIngestion.csproj -c Release
"leftover=$(@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG)').Count)"
```

Expected, in this order:
- the full HEAD hash that the Tech Lead gives you after the commit;
- `docs(recent-form): record P5-6 result and add P5-7 runbook`;
- nothing from `git status --short`;
- `code-unchanged=0`;
- `true`;
- `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`;
- `leftover=0`.

### 2. The contract (checks 1 to 5)

No password is needed: inside the container the reader logs in without one (R12).

**2.1 Copy both contracts and check their hashes** (the second one is for step 4):

```powershell
$files = [ordered]@{
  'p5-7-trial-verification-contract.sql' = '34d0f67bbea8ed25a90dfa8af2f67bfdd03acbd9f1f69f14bb2a7ddcb7b2c3ca'
  'postgres-test-app-canonical-grants-contract.sql' = '293a9363ad1f220ee53159afb98464e7cebf25e4eecfed3a0c7a03ac1e81056b'
}
docker exec sportstats-pg-test mkdir -p /tmp/p5
foreach ($n in $files.Keys) {
    $h = $files[$n]
    (Get-FileHash -LiteralPath "docs\sql\$n" -Algorithm SHA256).Hash.ToLowerInvariant() -eq $h
    docker cp "docs\sql\$n" "sportstats-pg-test:/tmp/p5/$n"
    docker exec sportstats-pg-test sh -c "echo '$h  /tmp/p5/$n' | sha256sum -c -"
}
```

Expected: twice `True` and `/tmp/p5/<name>: OK`. `docker cp` may also print a line about the copy. `False` means stop.

**2.2 Run it twice.** Each run is a new session, so the second one is the repeat after a reconnect.

```powershell
foreach ($run in 1, 2) {
    "run=$run" | Tee-Object -FilePath .local/p5-7-contract.txt -Append
    docker exec -i sportstats-pg-test psql -U sportstats_trial_reader -d sportstats_ingest_trial -X -q -t -A -F '|' -v ON_ERROR_STOP=1 -c 'BEGIN TRANSACTION READ ONLY' -c 'SET LOCAL search_path = pg_catalog' -c 'SET LOCAL standard_conforming_strings = on' -c "SET LOCAL lock_timeout = '5s'" -c "SET LOCAL statement_timeout = '60s'" -f /tmp/p5/p5-7-trial-verification-contract.sql -c 'ROLLBACK' | Tee-Object -FilePath .local/p5-7-contract.txt -Append
    "exit=$LASTEXITCODE" | Tee-Object -FilePath .local/p5-7-contract.txt -Append
}
```

Expected, the same in both runs:
- rows `1|` to `19|`, each with `|PASS|`;
- `4|one_checkpoint|...` with the checkpoint ID;
- `13|status_counts|...` with `SCHEDULED 0, TIMED 230, POSTPONED 0, FINISHED 150, total 380`;
- `20|possible_points_adjustments|INFO|0 teams with points <> 3W+D`. Another number is **not** a stop: it lists team IDs whose points the provider
  may have adjusted;
- `21|request_origin|INFO|...` with the endpoint label, the query year and the profile;
- `99|OVERALL|PASS|...` and `exit=0`.

### 3. The lookups and the reader check (check 6)

One password prompt, four read-only commands: the two lookups still open from P5-6 step 7.1, then the reader check twice. Each command is its own session.

```powershell
try {
    $secret = Read-Host -AsSecureString 'sportstats_trial_reader password'
    $plain = [System.Net.NetworkCredential]::new('', $secret).Password
    $env:SPORTSTATS_TRIAL_READER_CONNECTION_STRING = "Host=127.0.0.1;Port=55432;Database=sportstats_ingest_trial;Username=sportstats_trial_reader;Pooling=false;Enlist=false;Password='" + ($plain -replace "'", "''") + "'"
    Remove-Variable plain, secret
    $state = '3fbdfb47-3d7b-4939-97c2-1e3f9344defe'
    $runs = @(
        @('--lookup', 'batch', '--state', $state, '--key', 'p5-trial-20261216T173102-cde3abed', '--fingerprint', '4593d70617d52ccfc0fd25e2be91676d3f6e94c8e1e499bd4d33429e28337a20'),
        @('--lookup', 'bootstrap'),
        @('--lookup', 'recent-form', '--state', $state),
        @('--lookup', 'recent-form', '--state', $state)
    )
    foreach ($arguments in $runs) {
        dotnet tools/SportStats.ControlledIngestion/bin/Release/net10.0/SportStats.ControlledIngestion.dll @arguments | Tee-Object -FilePath .local/p5-7-lookups.txt -Append
        "exit=$LASTEXITCODE" | Tee-Object -FilePath .local/p5-7-lookups.txt -Append
    }
} finally {
    # Runs even after Ctrl+C or an error: no password stays in the session.
    Remove-Item Env:SPORTSTATS_TRIAL_READER_CONNECTION_STRING -ErrorAction SilentlyContinue
    Remove-Variable plain, secret -ErrorAction SilentlyContinue
}
```

- Paste the whole block at once, then press Enter until the `Read-Host` prompt appears. Type the password only there.
- **Never type the password at the normal `PS>` prompt.** If no prompt appears, or all four commands fail, stop.

After the four commands, in a separate paste:

```powershell
"leftover=$(@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG)').Count)"
```

Expected from the four commands (the last block appears twice, identical):

```text
mode: lookup batch (read-only, sportstats_trial_reader)
batches found: 1
lookup batch: committed (generation 1, outcome Published); verify it in P5-7
exit=0
mode: lookup bootstrap (read-only, sportstats_trial_reader)
bootstrap identities: competitions 1, seasons 1, teams 20, season teams 20, matches 380, state rows 1
lookup bootstrap: committed (all identities present); resume only with --ingest --commit, after a new approval
exit=0
mode: lookup recent form (read-only, sportstats_trial_reader, exception E1)
checkpoint: found, window <start> to <start + 24 h>
policy: p5-trial-1, observation-as-of; evaluated at <start + 1 h>
versions: 380, finished 150; teams 20
calculator: succeeded; teams 20, results 100
reader: coverage verified yes; teams 20, results 100
comparison: teams 20, different 0
lookup recent form: equal
exit=0
```

Then, from the separate line, `leftover=0`.
- **Ignore the words "resume only with --ingest --commit".** The text is fixed; there is nothing to resume.
- The window must be the one in row 16 of the contract. The command prints no IDs.
- Results are 100 because every team has played 15 matches, so each has five.
- A failed command prints `state: nothing written`, which is true here: no command in this runbook writes.

### 4. `sportstats_test` is untouched (check 8)

```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d sportstats_test -X -q -t -A -F '|' -v ON_ERROR_STOP=1 -c 'BEGIN TRANSACTION READ ONLY' -c 'SET LOCAL search_path = pg_catalog' -c 'SET LOCAL standard_conforming_strings = on' -c "SET LOCAL lock_timeout = '5s'" -c "SET LOCAL statement_timeout = '60s'" -f /tmp/p5/postgres-test-app-canonical-grants-contract.sql -c 'ROLLBACK' | Tee-Object -FilePath .local/p5-7-p4-2-contract.txt
"exit=$LASTEXITCODE" | Tee-Object -FilePath .local/p5-7-p4-2-contract.txt -Append
```

Expected: rows `1|` to `14|` with `|t|`, then `99|OVERALL|t|...`, then `exit=0`. This contract prints `t` instead of `PASS`.

**Optional:** the live suite, exactly as in step 9.2 of `docs/recent-form-priority-5-p5-2-runbook.md`. Expected: 102 passed, 0 failed.

### 5. Cleanup, also after a stop

```powershell
docker exec sportstats-pg-test sh -c "rm -f /tmp/p5/*.sql && rmdir /tmp/p5"
docker exec sportstats-pg-test test -e /tmp/p5
"gone=$LASTEXITCODE"
```

Expected: `gone=1`, which means the folder no longer exists.

Then tell the Tech Lead that the three files are ready: `.local/p5-7-contract.txt`, `.local/p5-7-lookups.txt`, `.local/p5-7-p4-2-contract.txt`.

### 6. What the Tech Lead does then

Reads the three files line by line, reruns the offline tests for check 7, and writes the P5-7 record for your approval. P5-8 follows.

## P5-7 record, 2026-12-16: passed

The user approved and ran the runbook above once, at HEAD `aad52a7df20c51aee663473c9f8b28931ef0a6c3`, between 18:56 and 18:58 local time. The Tech Lead read the three
output files line by line and connected to nothing.

| Check (section 6) | Evidence | Result |
| --- | --- | --- |
| 1 to 5 | `.local/p5-7-contract.txt`: rows 1 to 19 `PASS`, `99|OVERALL|PASS`, `exit=0`, in two separate sessions; the two outputs are identical | PASS |
| 6 | `.local/p5-7-lookups.txt`: calculator and `ReadCoreAsync` both 20 teams and 100 results, `different 0`, `equal`, `exit=0`, twice | PASS |
| 7 | offline tests rerun by the Tech Lead after the run: build 0 warnings, 0 errors; UnitTests 2223 passed, IntegrationTests 447 passed | PASS |
| 8 | `.local/p5-7-p4-2-contract.txt`: rows 1 to 14 `t`, OVERALL `t`, `exit=0`. The optional live suite was skipped | PASS (contract only) |

**Facts from the database:**
- One batch, `Published`, generation 0 to 1, with the four handles of the P5-6 record. Checkpoint `fd9ea769-68f5-43cd-8aa2-01490a6f7ac1`, complete and reconciled; it is the
  current checkpoint and the manifest baseline.
- 20 teams, 380 fixtures, 380 versions, 380 distinct pairs, 380 match mappings. FINISHED 150, TIMED 230, SCHEDULED 0, POSTPONED 0.
- One standings snapshot with 20 rows. All 20 reconcile with the finished versions. No team has points different from `3W + D`.
- Window 2026-12-16T17:31:02Z to 2026-12-17T17:31:02Z. The reader was evaluated at 18:31:02Z.
- The two lookups left open in P5-6 (step 7.1) both say `committed`: 1 competition, 1 season, 20 teams, 20 season teams, 380 matches, 1 state row.

**Reported by the user, not in a file:** every line of step 1; both hashes `True` and `OK`; `leftover=0`; `gone=1`.

**E1 is used up.** It covered P5-7 only. Any further `--lookup recent-form` or other use of `ReadCoreAsync` on real data needs a new approval.

## P5-8 record, 2026-12-16: Priority 5 results and what stays unverified

**Result.** One controlled live capture was ingested by hand, committed and verified by reading it back. All eight checks of section 6 pass; check 5 with the endpoint
label, the query year and the profile in place of the request paths (accepted by the user). The delivery-plan status line is updated. Every gate is still closed.

**Still unverified after Priority 5:**

| # | What | Where it belongs |
| --- | --- | --- |
| 1 | A second batch on real data: corrections, supersession, invalidation, a stale rejection. Generation 2 and stale rejection were proven with synthetic data only (P5-3) | Priority 6 |
| 2 | Freshness expiry and a provider outage on the verified path. The trial window closes on 2026-12-17 at 17:31:02Z; nothing has read it after that | Priority 6 |
| 3 | Statuses that did not occur: SCHEDULED, POSTPONED, IN_PLAY, PAUSED, SUSPENDED, CANCELLED, AWARDED; fixtures without a kickoff. They are covered offline only | Priority 6 |
| 4 | A real points adjustment. None exists in this batch, so the listing in row 20 has never shown one | Priority 6 |
| 5 | `CommitUnknown` in the tool, a real network loss, a server restart, a contender blocked on the lock | Priority 6 |
| 6 | Whether the provider's data is true. Only agreement between its two resources and our storage is proven | not provable here |
| 7 | The direct contents of `football.teams` and `football.matches` (names, bootstrap statuses and scores). P5-7 checked them indirectly | shown in P5-9 (see its record) |
| 8 | That the contract fails when it should. It has only run on good data | open |
| 9 | The live suite after P5-6 (102 tests on `sportstats_test`). Skipped by the user; the P4-2 contract passes | optional |
| 10 | The P5-6 section 1 outputs and the restored sleep setting were never reported | the user |

**Decisions (user, 2026-12-16):**
1. **Open: store the full request paths on the batch?** To decide before the next ingestion. It would be a production change.
2. **Decided: keep `--lookup recent-form` in the tool until the trial database is dropped.** It can only read, it needs the reader password, and any use needs a new
   approval.
3. **Open: cleanup.** Dropping `sportstats_ingest_trial`, dropping `sportstats_commit_probe` and dropping the roles are separate approvals. P5-9 needs the trial database, so that
   drop comes after P5-9. The probe is used up and no longer needed.
4. KI-1 (the flaky `ApiStartupTests`) and the minors of the P5-7 review stay open.

**Next: P5-9**, in `docs/recent-form-priority-5-p5-9-runbook.md`.

## P5-9 record, 2026-12-17: passed

The user approved and ran parts A and B of the runbook once each, at HEAD `9dff2fdea9b5b370357cf42fb78b49730c0b978c` (API) and
`e3b5066de76b6d94cf7bd1e2e4220fb6e6031c12` (frontend). Part B started only after the Tech Lead had read the part A contracts. The Tech Lead read the three output files and
connected to nothing.

**Result.** The trial data is visible locally, through the read API and in the frontend. The API used the new role `sportstats_trial_api`, which can only read 7 tables.

| Step | Evidence | Result |
| --- | --- | --- |
| A3 to A5, contracts | `.local/p5-9-contracts.txt`: five runs, each `exit=0`. Isolation contract 10 of 10, twice; API grants 12 of 12 (`observed=10 missing= extra=`); P5 grants 16 of 16 (`observed=60 expected=60 missing= extra=`); P4-2 grants 14 of 14 | PASS |
| B2, API | `.local/p5-9-api-log.txt`: one `Now listening on`, `http://localhost:5080`, Development | PASS |
| B3, API check | `.local/p5-9-api-check.txt`: all nine lines as expected | PASS |
| B3, role | `sportstats_trial_api` with 1 connection | PASS (user's report) |
| B4, frontend | Competitions page and scores page with `?source=api` | PASS with one deviation (user's report) |

**Facts from the API check:** 1 competition (PL), 1 season (2026), 20 teams, 380 distinct matches on 4 pages. 150 are finished, all with a score; 230 are scheduled, none with a
score. 20 standings rows, all with statistics. Points, coverage and freshness are `unverified`. Recent form is closed for 20 of 20 teams.

**Facts from the log:**
- 87 requests, all `GET`, all finished. 85 answered 200. The other two are a browser opening the API root and its icon, which answered 404; the API has no page there.
- No warning, error or exception. The 84 logged database commands are all `SELECT`, on the 7 granted tables only.
- The word "password" does not occur in the log.
- 71 requests are the scores page: one per day opened, some days more than once. The log has no shutdown lines, because `Ctrl+C` through `Tee-Object` cuts the output.

**Reported by the user, not in a file:** A1, A2, the exits of A3 and A4, the three settings and `\password` without a message in A6, `gone=1`; all lines of B1; in B4 the API
banner, one competition, one season, 20 standings rows, matches in pages of 20, the snapshot of 16/12/2026 at about 17:31 UTC, the unverified labels, a dash for recent form on
every team, and the matches of a chosen day; `leftover=0` and `listening=0` in B5.

**Deviation:** in B4 the PowerShell execution policy blocked `npm.ps1`. The user ran `npm.cmd run dev -- --port 5173 --strictPort` instead. That is the same command through
another launcher, and no system setting was changed.

**Follow-ups (recorded, not done; each needs approval):**
1. **Runbook:** use `npm.cmd` instead of `npm` on Windows (step B4).
2. **Frontend:** it opens in demo mode by default, so real data needs `?source=api` in the address or "Saved API data" in the "Data source" list. Whether API mode should become the
   default is a product decision. Related, found in the code and the log: in API mode the scores page still opens on the fixed demo date, 23 October 2026, not on today.

**What P5-9 does not prove:**
- Whether the names, kickoffs and scores are true. They were shown, not compared with an independent source.
- Any write, refresh or public use. The data is the capture of 16 December and does not change. Every gate is still closed.
- The rollback and drop scripts (5 and 6). They have never been executed.

**What exists now:** the role `sportstats_trial_api`, with its password and 10 grants, and the trial database. They stay until the user approves their removal, in the order given in
the runbook ("After P5-9"). Both P5-9 approvals are used up; another run needs a new one.

**Open after Priority 5:** the request-path question and the cleanup (P5-8 decisions 1 and 3), and the two follow-ups above. Next in the delivery plan is Priority 6, which needs
its own plan and approval.
