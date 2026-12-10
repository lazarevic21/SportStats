# Recent Form Priority 2: disabled combined writer

This slice implements offline-testable transaction components for the combined
canonical ingestion workflow. It does not authorize ingestion or establish source
authority. Priority 1 model work and all earlier uncommitted changes are retained.

## Policy and execution boundary

The public writer rejects before accessing a connection. No ingestion endpoint,
background service, dependency-injection registration or operational caller is
added. Existing initial-import/standings apply gates and the public Recent Form
unavailable contract remain unchanged.

There is no production producer of trusted source or adverse-evidence decisions.
Internal synthetic tests can supply explicit evidence assertions to exercise the
transaction lifecycle; these assertions are not independent authentication.
Neither a digest, a Verified flag, a timestamp nor a policy-name string grants
authority. Enabling the writer requires an independently approved controlled
capture process and policy binding to the exact source pair and target generation.

Source authority, full-time score semantics, verified-negative fields,
capture compatibility, freshness/cutoff/expiry, normal transitions, adverse
correction authority, correction closure, bootstrap manifest approval and manifest
revision remain unresolved. This change does not choose acceptance rules for
them. Provider timestamps are not revision ordering. Untrusted or malformed
observations must not write evidence or invalidate coverage.

## Reuse and scope

The writer reuses the Priority 1 entities and existing DbContext, provider profile
and source-preserving contracts, standings preparation and CoverageValidator.
Transaction ownership/cleanup follows the existing initial-import conventions;
resolver savepoints remain provisional under an outer transaction. This slice
does not convert InitialImport into a synchronization writer or create another
validation/authority framework.

Existing canonical mappings and participants must be reread inside the outer
transaction. Missing or conflicting identities are rejected, rather than creating
canonical IDs from names, fixture positions or statistics. Any unsupported
bootstrap or correction branch remains disabled and is listed with the final
implementation limits below.

## PostgreSQL runtime verification still required

No PostgreSQL connection, migration generation/application or live provider
request is part of this work. Independently establish the intended disposable
nonproduction target, access authorization, actual migration history and reviewed
schema bundle, effective grants and least-privilege read/write/migration roles.
The current model intentionally differs from the existing migration snapshot.

Runtime proof must cover actual row/advisory locks and their ordering, all
cooperating identity/correction writers, generation races, FK/unique/check
enforcement, both publication and invalidation-only visibility, rollback on
failure/cancellation, uncertain commit recovery through authoritative reads,
cleanup failure, bounded query plans and retained evidence integrity. Offline
synthetic tests and SQL translation do not establish PostgreSQL atomicity,
isolation, locking or constraints.

## Exact next step: Priority 3 (not implemented)

Implement a disabled checkpoint-bound Recent Form reader. Select the exact
standings snapshot/checkpoint/generation consistently; do not attach form to an
unrelated latest snapshot or fall back to old available coverage. Join the exact
immutable membership, constrain visible page teams and trusted finished REGULAR
full-time results at the explicit cutoff, rank at most five per team and return
ascending calculator order with bounded constant query count. Preserve
`unavailable`, `match_coverage_unverified`, `results: null` and existing JSON.

Use connection-rejecting SQL translation and synthetic ordering/result tests;
PostgreSQL UUID ordering, execution plans, freshness/invalidation visibility and
cache coherence still need separately authorized runtime verification. Do not
enable the writer or public form as part of that reader implementation.

## Implemented transaction flow

The internal orchestration accepts the original capture baseline and stable batch
ID/idempotency key. It snapshots bounded evidence collections, parses both source
payloads without requests, preserves source field states, and stores only
sanitized typed observations. Actual SHA-256 digests and a versioned encoding
identify those stored bytes; the request fingerprint binds their capture metadata,
baseline, batch identity and internal policy/evidence assertions. No digest is
treated as authority or provider ordering. Verification must not precede either
capture's completion.

The concrete EF session owns one clean-context ReadCommitted transaction. It
acquires existing global football advisory coordination before the state row's
parameterized FOR UPDATE lock. Under those locks it first resolves an existing
idempotency key; identical fingerprints return AlreadyApplied without another
commit, while changed requests conflict. A new request must match the originally
captured generation, otherwise it requires recapture.

The session rereads scoped competition/season mappings, the complete season
participant set, provider team/fixture mappings, retained baseline membership,
latest immutable predecessors and the current checkpoint. Queries retain
duplicates for rejection and cap materialization at 2/21/381 as appropriate.
Predecessor lookup includes retained history even when the usable pointer is
cleared. No whole-history identity discovery or per-fixture SQL is used.

For normal publication, exact identities, source fields, provenance metadata and
standing statistics must match those rereads and the sanitized captures. Existing
standings preparation checks row structure; CoverageValidator performs aggregate
completeness and reconciliation. Staging creates the actual source batch, 380
immutable versions, the exact snapshot/20 rows, checkpoint and 380 membership
entries including unfinished fixtures. The first SaveChanges persists these
immutable rows. Set-based invalidation of older usable checkpoints, state
generation advancement and pointer switch are saved next, still inside that same
outer transaction; only then is COMMIT attempted.

Independently authenticated adverse assertions must bind the exact current state,
generation, checkpoint, computed source-pair digests and policy. The internal
synthetic seam models that independent decision; it does not authenticate it.
Bound adverse input skips replacement publication entirely and commits only its
source batch, invalidation metadata, generation advancement and cleared usable
pointer. Retained manifest identity history survives. Semantically conflicting
replacement mappings/history cannot prevent this branch. Genuine database I/O or
transaction failures still require rollback; the implementation cannot safely
write an invalidation into a failed transaction.

Changed predecessor fields, retracted predecessors and manifest replacement
cannot publish a successor without an approved correction workflow. After
invalidation-only, an advanced generation/retained baseline without a usable
checkpoint also blocks publication: unchanged pre-adverse fields cannot silently
close the correction. Even reconciled adverse evidence remains invalidation-only.

Precommit failures/cancellation trigger rollback with an independent bounded
cleanup token. A failed BEGIN response still triggers cleanup. Tracking clear and
transaction disposal are both attempted. Cancellation is propagated only after
confirmed cleanup; cleanup failures report CleanupUnknown. Any failure after a
commit attempt, including cancellation or disposal failure, reports CommitUnknown
and retains batch ID/idempotency key for authoritative lookup. There is no retry
loop, replacement ID allocation or success claim after an indeterminate commit.
The same-key lookup is exercised synthetically for a commit whose response was
lost; a real authoritative recovery/read route remains disabled with ingestion.

## Deliberately incomplete execution and policy-sensitive branches

- `EfCombinedIngestionWriter.ApplyAsync` unconditionally rejects. Its
  `ApplySafetyVerified` marker remains false; changing that marker alone would
  not enable the method. The concrete EF session and orchestration are separate
  internal components, deliberately unwired to a production execution method.
- No production code creates `CombinedIngestionApprovedEvidence` or
  `CombinedIngestionAdverseEvidence`, calls the operation, or registers the writer.
  Internal assertions and Verified fields in tests are synthetic fixtures.
- Missing scope-state rows or canonical mappings are rejected. State creation,
  legitimate identity creates/resolver-savepoint execution, approved manifest
  bootstrap and mapping/manifest replacement need their own reviewed integration.
  Existing resolvers/savepoint ownership are preserved, not invoked or enabled.
- Identical recaptures and first-version assembly can exercise publication in
  synthetic tests. Normal status/score/kickoff transitions, retractions and
  correction closure remain blocked; there is no timestamp-wins rule.
- The stored mapping generation is the state generation at the locked mapping
  reread, not a fabricated external mapping revision. All mapping/correction
  writers must participate in common fencing before activation. Existing
  cooperating resolvers share global advisory coordination, but this task does
  not retrofit their state-generation/invalidation behavior.
- Capture payloads are bounded to 4 MiB each and 32 JSON levels; match and standings
  collections are bounded. Internal approved-evidence scalar strings do not yet
  have a complete byte-budget contract. A real approval producer must bound those
  values before activation; the entire fingerprint input is not claimed to be
  limited to 4 MiB. Idempotent EF lookup currently materializes the existing batch
  source bundles; a scalar projection is an optional future allocation reduction.
- Actual target/role guards, migrations, independent authority/null/correction
  policy implementations and operational recovery remain prerequisites, not
  approvals inferred from successful offline tests.

## Changed files in this slice

New production files:

- `src/SportStats.Application/Football/Ingestion/CombinedIngestionContracts.cs`
- `src/SportStats.Infrastructure/Persistence/CombinedIngestion/CombinedIngestionCapture.cs`
- `src/SportStats.Infrastructure/Persistence/CombinedIngestion/CombinedIngestionOperation.cs`
- `src/SportStats.Infrastructure/Persistence/CombinedIngestion/CombinedIngestionSession.cs`
- `src/SportStats.Infrastructure/Persistence/CombinedIngestion/EfCombinedIngestionSession.cs`
- `src/SportStats.Infrastructure/Persistence/CombinedIngestion/EfCombinedIngestionWriter.cs`

Additive edits to Priority 1 files:

- `src/SportStats.Domain/Football/CanonicalPersistence.cs`: pure state advancement
  and invalidation methods, optional immutable request fingerprint.
- `src/SportStats.Infrastructure/Persistence/CanonicalPersistenceConfiguration.cs`:
  fingerprint shape/length check and the actual predecessor lookup index
  `(StateId, MatchId, Generation)`. No migration artifact changed.

New tests and report:

- `tests/SportStats.UnitTests/CombinedIngestionTestFixture.cs`
- `tests/SportStats.UnitTests/CombinedIngestionOperationTests.cs`
- `tests/SportStats.UnitTests/CombinedIngestionBoundaryTests.cs`
- `tests/SportStats.UnitTests/EfCombinedIngestionSessionTests.cs`
- This document.

## Independent reviews and verification

Backend independently reviewed Database's adapter and domain transitions;
Database reviewed Backend's orchestration after fixes. QA independently tested
the lifecycle, and Data Integration reviewed exact source/identity binding.
Separate Security and Performance specialists reviewed the integrated slice.
All report no remaining blocking finding within the disabled Priority 2 scope.

Review fixes included adverse-evidence handling independent of failed replacement
planning, all-phase cleanup uncertainty, post-invalidation republication fencing,
exact full-season participant membership, ambiguous predecessor preservation for
independent invalidation, source-verification timing and full predecessor lineage.
Global advisory coordination intentionally serializes cooperating football
writers through commit; contention, transaction duration, SQL plans and index
write/storage costs require runtime measurement. Growth remains 380 versions and
membership rows per complete published batch; cadence/retention remain unapproved.

Final verification on 2026-10-28:

| Check | Result |
| --- | --- |
| Full backend unit suite (`dotnet test tests/SportStats.UnitTests/SportStats.UnitTests.csproj --no-restore`) | 1,668 passed; zero failed/skipped |
| Offline integration (`dotnet test tests/SportStats.IntegrationTests/SportStats.IntegrationTests.csproj --no-restore --filter 'Category!=PostgreSQLLive'`) | 330 passed; zero failed/skipped; live test classes excluded |
| Release solution build (`dotnet build SportStats.slnx --configuration Release --no-restore`) | Succeeded; zero warnings/errors |

The 61 added test cases cover synthetic publication/invalidation-only,
idempotency/fencing, missing/conflicting identities, exact membership and source
binding, failed reconciliation, untrusted/malformed rejection, precommit failures
and cancellation at every lifecycle phase, rollback/clear/disposal failures,
commit-response loss and explicit same-key lookup, unresolved correction closure,
parameterized scoped SQL translation, actual graph staging and the disabled public
gate. The two-writer test models stale baselines sequentially; it does not establish
concurrent PostgreSQL behavior. Existing API integration tests preserve the public
unavailable contract. PostgreSQL constraints, atomicity, locks and isolation remain
unproven by these offline results.

No PostgreSQL connection, live request, migration generation/application,
ingestion execution/activation, background polling, public activation, frontend
change, deployment, commit/push, private configuration/credential inspection or OS
security/permission change occurred. Priority 3 was not started.
