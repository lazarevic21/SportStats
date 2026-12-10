# Offline canonical provenance and coverage foundation

Implemented on `phase/complete-standings`, 2026-10-27. Existing uncommitted
standings, provider tooling and migration files were preserved. This phase adds
application contracts, a pure evaluator, tests and documentation only.

## Architecture and evidence

The existing immutable application contracts and pure evaluator conventions fit
this boundary. No dependency, domain entity, EF mapping, DI registration, reader
or operational writer was added. The existing `RecentFormCalculator` and public
availability gate remain unchanged.

The user-reported PL 2026/27 evidence is 380 fixtures, 80 FINISHED matches with
valid scores and zero per-team statistical mismatches. Existing validation and
reconciliation documents distinguish that evidence from verified canonical
ingestion. No new real provider capture was inspected or fabricated. Provider
IDs establish mappings; observation timestamps and fingerprints establish
neither authority nor canonical freshness.

Missing durable provenance, current EF conventions and exact future schema,
constraints, transaction and query requirements are detailed in
[the persistence design](canonical-provenance-persistence.md).

## Implemented components

- `CoverageContracts.cs`: exact provider/canonical competition-season and table
  scope; participant mappings; complete fixture identities; observation metadata
  and optional real provider revision; per-field verification; snapshot/version
  bindings; explicit canonical freshness; correction lineage and lifecycle states.
- `CoverageValidator.cs`: bounded snapshots with cancellation, duplicate and
  unresolved identity detection, exact expected/observed manifest coverage,
  scope/version/cutoff checks, provenance checks, per-team P/W/D/L/GF/GA/GD
  reconciliation and deterministic fixed diagnostic codes.
- `CoverageCheckpointTests.cs`: synthetic success and failure cases, including
  the PL profile with 380 fixtures and 80 finished matches, source/season/scope
  isolation, partial ingestion, conflicts, missing field provenance, stale and
  invalidated evidence, correction/version consistency, cancellation and input
  enumeration bounds. Synthetic success proves evaluator behavior only.

The reusable manifest policy currently supports round-robin formats with an
explicit directed-pair multiplicity. Different tournament topology needs another
reviewed policy. PL constants exist only in the profile factory. Its five-minute
maximum canonical verification age is a proposed configurable offline policy,
not a measured provider guarantee or the reported reconciliation capture window.

Verified flags and version identifiers are trusted-adapter assertions about the
exact input bundle. This library cannot authenticate them. No such production
adapter is implemented. Local observation IDs are distinct from optional provider
observation/revision IDs; no provider revision is synthesized. Old retrieval time
alone does not imply stale canonical evidence when a separate trusted canonical
verification revalidates that exact immutable version.

`EligibleForAtomicCommit` describes conditional in-memory validation only. It
cannot establish that any transaction committed, and `AuthorizesPublicRecentForm`
is always false. A future transaction must revalidate authoritative generations
and membership under shared writer locking; a prepared result cannot authorize
publication by itself. Unknown, rejected, stale or invalidated evidence fails
closed. Corrections require a new version and successor validation; old evidence
cannot silently become current.

## Verification and reviews

- Backend unit suite: 1,462 passed, zero failed (36 new coverage cases).
- Offline integration suite: 330 passed, zero failed, with process-local
  `SPORTSTATS_RUN_POSTGRES_TESTS=0` and `Category!=PostgreSQLLive`.
- Release solution build: passed with zero warnings and zero errors, without
  restoring packages.
- Independent Database/Data Integration, Security, Performance and QA reviews
  completed. Security/Performance identified an enumeration-bound hardening
  opportunity; bounded snapshotting and regression tests resolve it.
- Expected evaluator cost is O(fixtures + teams log teams), with linear memory;
  hard limits are 65,536 fixtures and 256 teams. No database plan or latency
  measurement is claimed.

No PostgreSQL connection, live provider request, migration generation/application,
ingestion/persistence activation, frontend edit, deployment, commit or push was
performed. Existing migration changes predate this work.

## Remaining blocker and exact next step

Implement an offline adapter from sanitized versioned match/standings artifacts
and separately reviewed canonical mapping/version snapshots into these contracts.
Preserve unknown authority and freshness as unverified; never infer them from
timestamps, count equality or reconciliation success. Add golden synthetic
correction, missing-field and version-race fixtures. Review the expanded evidence
fingerprint encoding before using it for newly retained fields.

Only after that boundary is established should a separate phase implement the EF
model and connection-rejecting SQL translation tests specified in the persistence
design. Durable atomicity, trusted freshness policy, source correction ordering
and later public activation remain unimplemented and unverified.
