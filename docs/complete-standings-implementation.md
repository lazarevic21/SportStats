# Complete standings implementation record

Worktree: `.local/complete-standings`; branch: `phase/complete-standings`.
The source checkout and `phase/03-frontend` were preserved. Ten validation files
were copied explicitly and hash-verified, without stash, commit or destructive
Git operations. Their originals remain in the source checkout.

## Backend changes

- `src/SportStats.Domain/Football/FootballStandingRow.cs`
- `src/SportStats.Domain/Football/FootballStandingSnapshot.cs`
- `src/SportStats.Application/Football/Standings/StandingsContracts.cs`
- `src/SportStats.Application/Football/Standings/StandingsImportContracts.cs`
- `src/SportStats.Infrastructure/FootballData/FootballDataStandingsNormalizer.cs`
- `src/SportStats.Infrastructure/Persistence/Standings/EfStandingsReader.cs`
- `src/SportStats.Infrastructure/Persistence/Standings/EfStandingsImportStore.cs`
- `src/SportStats.Infrastructure/Persistence/EntityConfigurations.cs`
- `src/SportStats.Infrastructure/Persistence/Migrations/20261025172836_CompleteStandingsStatistics.cs`
- `src/SportStats.Infrastructure/Persistence/Migrations/20261025172836_CompleteStandingsStatistics.Designer.cs`
- `src/SportStats.Infrastructure/Persistence/Migrations/SportStatsDbContextModelSnapshot.cs`
- `tests/SportStats.UnitTests/CompleteStandingsStorageTests.cs`
- `tests/SportStats.UnitTests/StandingsIngestionTests.cs`
- `tests/SportStats.UnitTests/StandingsReaderTests.cs`
- `tests/SportStats.UnitTests/DatabaseModelTests.cs`
- `tests/SportStats.IntegrationTests/StandingsApiTests.cs`
- `docs/standings-api.md`
- `docs/api-validation.md` (copied tooling update plus accepted user evidence)
- `docs/complete-standings-implementation.md`

## Preserved validation-tool changes copied into this worktree

- `src/SportStats.Application/Football/Ingestion/IFootballStandingsClient.cs`
- `src/SportStats.Infrastructure/FootballData/FootballDataClient.cs`
- `tools/SportStats.ProviderValidation/Program.cs`
- `tools/SportStats.ProviderValidation/ValidationOptions.cs`
- `tools/SportStats.ProviderValidation/StandingsResponseInspector.cs`
- `tools/SportStats.ProviderValidation/StandingsValidationRunner.cs`
- `tests/SportStats.UnitTests/FootballStandingsHttpClientTests.cs`
- `tests/SportStats.UnitTests/StandingsValidationTests.cs`
- `docs/provider-validation.md`
- `docs/api-validation.md` (also updated as described above)

## Operational limits

Nullable statistics, exact-profile normalization, bounded canonical identity
resolution, complete snapshot assembly, EF staging and the read API are prepared.
Public persistence is disabled. Enabling a writer requires separately authorized
target/role checks and guarded PostgreSQL transaction verification. No write gate
was removed. The migration is generated and unapplied with no defaults/backfill;
legacy source metadata stays unknown and legacy unsupported snapshots are excluded.
The API must not be deployed against an unmigrated database.

Recent form is unavailable, not an empty verified sequence. Official adjustment
semantics, match coverage and freshness remain unverified. The only supported
source profile is validated PL2026/provider season2502 TOTAL regular ungrouped.
New profiles require evidence. Query plans and real migration/write behavior were
not measured. No database, live provider, deployment, frontend, OS-security,
commit or push operation was performed.

See [API documentation](standings-api.md) for the full synthetic response and
frontend contract.

## Offline verification

- Full unit suite: 1,174 passed, including 27 ingestion cases.
- Offline integration suite (`Category!=PostgreSQLLive`): 328 passed.
- Release API build: passed, zero warnings/errors.
- EF pending-model check: no changes since the generated migration.
- Whitespace checks passed.
- An unrelated startup/disposal test failed on the first integration run, then
  passed in isolation and in the full rerun; no unrelated test was changed.
- Independent Backend, Database, Security, Performance and QA reviews completed.
  No runtime PostgreSQL behavior or execution-plan claim follows from these checks.
