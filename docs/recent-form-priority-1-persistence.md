# Recent Form Priority 1: offline persistence slice

Scope: the five logical persistence components and a source-preserving Application
projection from `recent-form-delivery-plan.md`. No writer, reader, migration,
provider capture, public activation or deployment is introduced. Existing
uncommitted work is retained.

## Policy boundary established before implementation

- Source authority and bootstrap manifest approval remain undecided. Stored
  capture metadata, digests, policy names and verification timestamps do not
  establish authority. Optional provider identifiers may only carry actual
  supplied values; local IDs are never provider revisions.
- Missing, explicit null, supported values and unsupported values are distinct.
  Their storage does not approve verified-negative semantics. In particular,
  unfinished scores stay nullable and are never converted to zero. FINISHED
  needs complete full-time goals, kickoff and REGULAR duration; structural
  completeness alone does not establish trusted evidence.
- Correction ordering, retractions, mapping/manifest replacement and successor
  publication rules remain undecided. Lifecycle columns store neutral facts;
  no acceptance, invalidation or transition engine is added.
- Freshness, cutoff meaning, capture compatibility, expiry, scheduling and
  retention remain explicit operational decisions. No proposed five-minute
  default becomes runtime policy through this change.

## Identity and persistence contract

Canonical IDs come from existing entities or authoritative identity resolution,
never names, positions, fixture counts or timestamps. Callers supply actual local
batch/version/checkpoint IDs and a stable idempotency key for a logical batch;
retry must reuse that key and read the authoritative result after an uncertain
commit. Source digests do not replace idempotency or establish source ordering.
Provider fixture identity retains provider, identity scope and external ID.

Membership stores the expected identity set with exact selected immutable
versions, including unfinished matches. A baseline checkpoint retains that set
after invalidation. Complete membership, reconciliation and authoritative mapping
rereads remain aggregate transaction responsibilities; neither a row check nor
an in-memory constructor proves them. Retained references use restrictive FKs.
No general directed-pair uniqueness is imposed on all football matches.

## Remaining PostgreSQL runtime blockers

The intended target remains unverified/unapplied. Independently establish target
identity/classification, authorized access, actual migration baseline/history,
effective ownership/grants and a disposable verification target. Separately
authorize migration generation and application. Existing migration artifacts
were not regenerated or applied here.

Offline EF metadata and SQL translation cannot prove PostgreSQL FK/check/unique
enforcement, transaction atomicity, concurrency fencing, lock ordering, rollback
visibility, uncertain-commit recovery, invalidation visibility, execution plans,
UUID ordering or cache coherence. Read, ingestion and migration roles still need
separate least-privilege runtime verification.

## Exact next coding step (Priority 2; not implemented here)

Build a concrete **disabled** combined ingestion store using a dedicated context
and one outer ReadCommitted transaction. Accept an already captured bounded
source pair and its original baseline generation; acquire the common season/scope
state lock, reject a stale baseline and reread authoritative mappings and season
participants. Reuse resolver savepoints without treating them as outer commits.
Stage the actual batch, immutable versions, exact standings snapshot/rows and
complete baseline-bound membership. Use the existing CoverageValidator once for
publication eligibility after approved source/null policy is available.

Model publication and authenticated adverse-evidence invalidation-only as
distinct outcomes. Advance generation and switch/clear the checkpoint pointer in
that same transaction; do not let a generic rollback helper restore obsolete
coverage. Quarantine unresolved corrections. Test cancellation, stale baselines,
failure before commit and indeterminate commits with synthetic sessions, retaining
the disabled apply gate. These tests will remain offline lifecycle evidence.
Do not turn InitialImport into a synchronization writer or enable
`EfStandingsImportStore.ApplySafetyVerified` to bypass this work.

## Changed files in this slice

- `src/SportStats.Domain/Football/CanonicalPersistence.cs`: the five entities,
  capture bundle, source-presence enum and neutral scope/field contracts.
- `src/SportStats.Domain/Football/FootballStandingSnapshot.cs`: additive normalized
  stage/group keys; the existing uncommitted snapshot changes are preserved.
- `src/SportStats.Infrastructure/Persistence/CanonicalPersistenceConfiguration.cs`:
  keys, composite FKs, checks, indexes and EF immutable update behavior.
- `src/SportStats.Infrastructure/Persistence/SportStatsDbContext.cs`: five DbSets
  and model configuration registration.
- `src/SportStats.Application/Football/Ingestion/SourcePreservingMatchProjection.cs`:
  bounded pure projection using existing provider identity/profile contracts.
- `tests/SportStats.UnitTests/CanonicalPersistenceModelTests.cs` and
  `SourcePreservingMatchProjectionTests.cs`: focused offline coverage.
- `tests/SportStats.UnitTests/MigrationPreparationTests.cs` and
  `ExternalIdentityUniquenessMigrationTests.cs`: explicitly test the intentional
  pending model instead of claiming the unchanged migration snapshot matches it.
- This document. No migration artifact or existing delivery plan was edited.

The snapshot relationship includes null-safe normalized stage/group keys.
Membership references both selected version generation and checkpoint generation,
with a check forbidding future-version membership. Old versions may be reused.
The current checkpoint pointer binds the current state generation. Predecessors
retain the exact canonical match and provider fixture tuple. Source bundles,
versions and membership reject EF updates; this does not prohibit privileged SQL
or implement database retention permissions.

Snapshot provider competition/season IDs are checked by the checkpoint
constructor; nullable legacy snapshot fields are preserved. Their authoritative
mapping agreement, observation-index correspondence, policy approval, full
membership and reconciliation must still be checked by the future transaction.
Neither existing identity resolution nor the new projection is a substitute for
that reread. The SQL translation test is a membership/version join, not a
Priority 3 reader implementation or a measured execution plan.

## Independent reviews

Backend reviewed Database's implementation; Database independently reviewed the
Backend/Data Integration projection. QA independently reviewed the model and
added offline tests. Separate Security and Performance specialists reviewed the
integrated slice read-only. All report no remaining blocking finding within the
disabled Priority 1 scope.

Review fixes included exact existing identity scopes and season natural keys,
null-safe snapshot scope FKs, nonnullable checkpoint batch-scope columns,
membership generation binding, explicit SQL null guards for FINISHED duration
and invalidation reasons, UTF-8 capture bounds and removal of two unused alternate
keys. Remaining wide composite indexes serve integrity; runtime storage/write
costs are unmeasured. No broad team/kickoff indexes were added. Growth remains
380 versions and membership rows per complete batch, subject to cadence/retention
approval.

## Verification

Final verification on 2026-10-28:

| Check | Result |
| --- | --- |
| Full backend unit suite (`dotnet test tests/SportStats.UnitTests/SportStats.UnitTests.csproj --no-restore`) | 1,607 passed, zero failed/skipped |
| Offline integration (`dotnet test tests/SportStats.IntegrationTests/SportStats.IntegrationTests.csproj --no-restore --filter 'Category!=PostgreSQLLive'`) | 330 passed, zero failed/skipped; live classes excluded |
| Release solution build (`dotnet build SportStats.slnx --configuration Release --no-restore`) | Succeeded, zero warnings/errors |

The new focused tests comprise 14 persistence/model tests and 18 projection test
cases. Existing resolver tests exercise incomplete/conflicting mappings; existing
API integration tests preserve unavailable Recent Form and its JSON contract.
The first full unit run exposed two obsolete snapshot-equality assertions; their
replacement assertions now verify the intentional unmigrated model boundary.
No migration or snapshot was generated to make those tests pass.

No PostgreSQL connection, provider request, ingestion activation, public
activation, frontend change, deployment, commit/push, credential/private
configuration inspection or OS security/permission change occurred. Priority 2
was not started.
