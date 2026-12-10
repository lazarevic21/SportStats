# Provider observation v2 and canonical evidence sidecar

This phase adds offline schema foundations. Observations and sidecars remain
untrusted input. Neither structural validity, a matching SHA-256 digest nor
successful reconciliation establishes canonical persistence, source authority or
freshness. Public Recent Form remains unavailable.

## Evidence boundaries

Version 1 remains the existing reconciliation format and workflow. Its nullable
goals and duration cannot recover source missing/null/unsupported distinctions.
Do not convert an old v1 null into a claimed source presence state. The v2 format
must be projected from a source observation retaining those distinctions.

The v2 observation contains the admitted provider competition/season and standings
scope, provider fixture/team identities, standings statistics, source capture
metadata and four-state fields for kickoff, status, full-time goals and duration.
Missing means no field was observed; Null means an explicit source null; Value
means a supported sanitized value; Unsupported records an unusable source value
without retaining arbitrary provider text. Zero goals are a value.

A valid observation can record an incomplete or unsupported field. That is useful
negative evidence, not permission to skip a fixture and return older results as
verified. Identity and scope ambiguity still reject the observation envelope.
Provider update metadata is retained only when genuinely supplied; source
timestamps do not establish canonical ordering or freshness. Provider revision
identifiers are not extracted by this format's initial source projection.

The concrete source APIs are `ObservationArtifactV2Codec.FromMatches` and
`FromStandings`, followed by `Serialize`/`Parse`. They do not read files, make
requests or change command defaults. The initial admitted profile is PL 2026,
competition 2021 / season 2502, TOTAL regular season and null group. Endpoint
discriminators and `PL-2026-TOTAL-1` name the projection policy; they do not attest
that a request happened. `providerUpdated` preserves source lastUpdated presence.
There is no provider revision extractor because a reliable revision contract has
not been established.

`FieldObservation` uses the exact state strings Missing, Null, Value and
Unsupported. Only Value has a value; numeric goals use canonical invariant decimal
strings and timestamps use canonical UTC round-trip strings. Unsupported uses
the fixed reason `unsupported_value` without the original value. Missing score
containers produce Missing child observations. Null or malformed score/fullTime
containers produce Unsupported children because they do not prove that either
individual goal was explicitly null. An explicit null goal member is Null.

Artifacts have a 4 MiB / JSON depth 32 bound; source projection is limited to
16 MiB. The initial profile admits at most 380 fixtures and 20 participants.
Duplicate JSON members, duplicate fixture identities, conflicting directed
fixtures, incompatible identity/scope and unknown artifact members are rejected.

The separately parsed canonical evidence sidecar carries claims about source
content bindings, real canonical mappings, versions and snapshot identity,
field authority, observation/commit metadata, freshness and invalidation.
Unknown metadata stays unknown. A deserialized verification claim remains a
claim until an independent trusted authority validates it. A content digest
identifies the exact versioned sanitized encoding; it authenticates nothing.

`ComputeDigest` hashes UTF-8 bytes of `SS-PROVIDER-OBS/2`, a newline, and the
canonical serialized v2 artifact. Record declaration order, normalized UTC
envelope times, explicit field states and numeric ordering by provider fixture or
team ID define that encoding. JSON whitespace and input collection order are not
evidence. A change to source values, presence state or bound metadata changes the
digest. A future encoding change needs a new digest schema and regression vectors.

The sidecar format has its own schema version 1 and declares the source digest
schema explicitly. `CanonicalEvidenceSidecarCodec` parses/serializes bounded
untrusted claims. `CanonicalEvidenceSidecarValidator` checks source bindings,
mapping/participant consistency, versions and timestamp/freshness consistency.
Its result always includes `independent_authority_unverified` and never sets
`IndependentlyVerified`, `AuthorizesCanonicalCoverage` or
`AuthorizesPublicRecentForm` to true. Rejected and invalidated claims retain their
negative state; an otherwise consistent sidecar remains Unknown. Optional commit
metadata must be supplied consistently rather than synthesized.

## Safety and compatibility

All new processing is bounded and in memory. New codecs use fixed diagnostics
and sanitized allowlists rather than retaining headers, credentials, names,
configuration, paths or raw unsupported strings. Canonical identifiers, revision
identifiers, database commit identifiers and timestamps are never generated as
evidence. Existing v1 codec, validation/reconciliation commands, CoverageValidator,
RecentFormCalculator and public API availability remain unchanged.

## Next adapter step

Implement an offline projection from v2 observations plus independently validated
canonical evidence into CoverageRequest. It must require exact provider and
canonical scope, complete unambiguous mapping membership, exact source digest
bindings, coherent immutable versions and an explicit effective standings cutoff.
It must preserve unknown, rejected, stale and invalidated evidence. It cannot use
retrieval time as canonical verification time or digest equality as authority.

Only conditional in-memory validation is possible at this boundary. Durable
coverage additionally requires the atomic persistence and invalidation design in
[canonical-provenance-persistence.md](canonical-provenance-persistence.md).
Source authority, trusted canonical mapping/version/freshness evidence and a
reviewed correction-ordering policy remain blockers before public activation.

The exact next implementation step is a separate admission boundary that accepts
these parsed claims and independently reviewed authority evidence, binds decisions
to the exact source content and canonical mapping generation, and preserves unknown
or negative evidence. Test it with explicitly synthetic authority fixtures before
projecting admitted evidence into `CoverageRequest`. A caller-supplied boolean or
a sidecar's Verified claim cannot substitute for that boundary. No authority
verifier or coverage-input adapter is implemented in this phase.

## Verification and changed files

This phase added only:

- `tools/SportStats.ProviderValidation/ObservationArtifactV2.cs`
- `tools/SportStats.ProviderValidation/CanonicalEvidenceSidecar.cs`
- `tests/SportStats.UnitTests/ObservationArtifactV2Tests.cs`
- `tests/SportStats.UnitTests/CanonicalEvidenceSidecarTests.cs`
- This document.

Backend unit tests passed: 1,521 total, including 39 new v2 cases and 20 new
sidecar cases. These cover four-state source presence, malformed containers,
identity/scope/duplicate rejection, timestamp compatibility, deterministic
serialization, a fixed SHA-256 regression vector, tampering, missing/conflicting
mappings, negative/unknown claims, freshness and invalidation. A complete synthetic
380-fixture mapping remains Unknown after sidecar round-trip and validation.
V1 compatibility and the existing unavailable public gate remain covered.

Offline integration tests passed: 330, with process-local
`SPORTSTATS_RUN_POSTGRES_TESTS=0` and `Category!=PostgreSQLLive`. Release solution
build passed with zero warnings and zero errors; all commands used `--no-restore`.
Independent Database, Data Integration, Performance, Security and QA reviews found
no remaining blocker within this foundation. Security's mutable-array concern was
resolved by bounded snapshots before digest and consistency checks.

Parsing is linear in bounded JSON bytes; deterministic output sorts at most 380
fixtures and 20 teams. Mapping checks use dictionaries and hash sets. Cancellation
is checked at validator entry and mapping loops; synchronous parsing and hashing
run to completion within their input caps. No runtime database or latency result
is claimed.

Only sanitized in-memory codecs/projections and tests were added. No CLI capture
mode was activated. Existing uncommitted work was preserved. No PostgreSQL
connection, migration generation/application, provider request, ingestion or
persistence activation, frontend edit, public activation, deployment, commit or
push occurred. All example canonical identities and authority claims in tests are
synthetic; no trusted actual sidecar or checkpoint was generated.
