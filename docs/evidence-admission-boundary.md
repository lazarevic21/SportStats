# Evidence admission boundary

This phase introduces offline admission inspection for version-2 observations and
canonical evidence sidecars. All inputs remain untrusted. Actual source authority,
canonical mapping authority, commit validity, correction ordering and freshness
have not been established. Canonical admission therefore remains disabled; no
successful synthetic inspection represents a trusted production sidecar.

## What offline inspection establishes

| Layer | Available evidence and limits |
| --- | --- |
| Structural validity | The existing bounded codecs validate schema versions, required fields, admitted provider/competition/season/scope, four-state observations and sanitized field values. This is not source authentication. |
| Content binding | Deterministic, domain-separated SHA-256 binds the sidecar's declared digests to the exact normalized source observations. Equality authenticates neither the artifacts nor canonical claims. |
| Internal consistency | Mappings, participants, versions, snapshot/manifest references, observation references and timestamp order can be checked for contradictions. Caller-supplied expected references are constraints, not authoritative current state. |
| Independent authentication | Requires a separately trusted authority that binds its decision to the exact sidecar content, source digests, scope and immutable versions. No such production source is available or enabled. |
| Canonical commitment | Requires authoritative confirmation of the complete atomic canonical read set and its actual committed generation. A commit identifier or timestamp in a sidecar is only a claim. |
| Freshness and completeness | Requires trusted verification of the exact generation/read set, complete fixture membership, correction closure, invalidation dependencies and an explicit policy/cutoff. Neither retrieval time nor matching statistics supplies it. |

The existing v2 source format preserves missing, explicit-null, supported-value
and unsupported states without retaining arbitrary unsupported values. Unknown
and rejected evidence must remain distinct. Missing correction history does not
prove no correction occurred. A later timestamp does not prove that one source
revision supersedes another.

## Admission behavior

Admission uses the existing v2 and sidecar codecs and consistency validator rather
than changing their schemas or relaxing the CanonicalCoverage validator. It
reports structural and content-binding facts separately from independent
authentication, commitment and trusted freshness/completeness. Those latter
guarantees cannot be upgraded by sidecar Verified claims, expected references,
claimed commit metadata or a digest match.

Explicit rejected, invalidated, retracted, superseded and conflicting evidence
fails closed. Unresolved corrections and absent authoritative correction history
cannot be ignored. Contradictory snapshot/version/observation references reject
the input; they are not repaired by choosing a newer retrieval time. Results use
deterministic fixed reason codes and retain no raw sensitive diagnostics.

`EvidenceAdmissionBoundary.Evaluate` accepts three JSON strings, an explicit UTC
evaluation instant and optional `EvidenceAdmissionExpectations`. Its result exposes
`StructurallyValid`, `ContentBound` and `ClaimsConsistent` independently. It always
returns false for `AdmissionEnabled`, `IndependentlyAuthenticated`,
`CanonicallyCommitted`, `FreshAndComplete`, `Admitted` and public authorization.
An absent expectation context also prevents consistent reference confirmation.

Expected snapshot/manifest identities and versions, canonical version and complete
provider-match-to-observation references are comparison constraints. Optional
canonical competition/season IDs, mapping version and cutoff also reject
mismatches; matching them grants no authority.
`ObservationCorrectionNotice` records superseded, invalidated or unresolved
observations as negative input only. Lists are snapshotted with cancellation and
limits of 380 observation references and 760 correction notices; underreported
collection counts cannot bypass those limits. Empty correction lists establish no
trusted correction closure. Recoverable exceptions from caller collection
enumerators produce `invalid_expectation_context` without exception text;
cancellation and fatal memory failures propagate.

`ComputeSidecarDigest` hashes UTF-8 bytes of `SS-CANONICAL-SIDECAR/1`, a newline
and deterministic sidecar serialization. The future `CanonicalAuthorityChallenge`
binds this digest, both source digests and the evaluation instant. Thus a future
authority decision must cover mapping and decision claims as well as source
observations. This is content binding only. Caller expectation/correction context
can add rejection reasons and cannot establish authority.

The future authority interface is a contract only. It has no enabled production
implementation, no dependency-injection or CLI activation and no source of
self-approved trust. `ITrustedCanonicalEvidenceVerifier` declares a future
`VerifyAsync` seam returning separate authentication, commit, freshness/completeness
and correction-closure assessments for one challenge. The disabled evaluator does
not consume assessments or invoke an authority implementation. Admission does not
produce a CoverageRequest, persist a
checkpoint or change public Recent Form availability. V1 parsing and
reconciliation remain unchanged.

## Requirements before the CoverageRequest adapter

1. Establish and separately review the authority source and trust configuration.
   Bind its decision to exact normalized sidecar content and both source digests,
   schema/policy identifiers, canonical competition/season, mapping generation,
   snapshot and manifest identities/versions, cutoff and complete observation set.
2. Verify canonical commitment independently against the actual atomic read set.
   Require generation consistency across standings, mappings, matches and
   manifest membership. Uncertain or partial commits remain unverified.
3. Verify that every current observation is admitted by the reviewed correction
   policy. Authenticate supersession/retraction lineage and prove there are no
   unresolved corrections or current invalidations. Preserve negative evidence.
4. Verify trusted freshness for that exact generation and explicit evaluation
   cutoff, complete fixture membership and per-team reconciliation. Never fill
   gaps with IDs, timestamps, revisions or scores invented by the adapter.
5. Review the verified-null policy for legitimate non-finished fixtures before
   projection: the sidecar currently permits Verified source-field claims only
   for Value states, whereas the CoverageValidator requires non-finished goals
   to remain null. Do not coerce null goals to zero or skip affected fixtures.
6. Only then project immutable admitted evidence into CoverageRequest and test
   scope isolation, missing fields, corrections, invalidation, version races and
   fail-closed output. Its success is still only eligibility for a future atomic
   checkpoint transaction; it cannot authorize the public API.

The smallest safe next step is to specify the concrete independent authority
source and decision-to-content contract, then offline-test its rejection behavior
and exact binding with explicitly synthetic fixtures. Production trust requires
separately authorized real evidence. The atomic persistence, shared-writer locking
and invalidation requirements remain those in
[canonical-provenance-persistence.md](canonical-provenance-persistence.md).

## Database and Data Integration review

Read-only review covered v2 source projection and codecs, sidecar claims and
consistency checks, CanonicalCoverage contracts and validator, existing provenance
boundaries, the new admission component and the persistence design. No remaining
Database/Data Integration blocker was found within the rejection-only scope.
No database entity, mapping, constraint,
index, migration or transaction implementation is changed by admission. External
identity uniqueness proves associations only. No digest or commit string proves
that the proposed relational transaction committed.

Only this report is owned by the Database/Data Integration reviewer. Build and
test results are reported by the Tech Lead after integration. No PostgreSQL
connection, SQL execution, migration generation/application, provider request or
private system inspection was performed.

## Completed verification

This task added three files only:

- `tools/SportStats.ProviderValidation/EvidenceAdmission.cs`
- `tests/SportStats.UnitTests/EvidenceAdmissionTests.cs`
- This document.

The full backend unit suite passed: 1,575 tests, including 54 new admission cases.
These cover full synthetic 380-fixture inputs remaining untrusted, schema/profile
rejection, source and whole-sidecar tampering, missing/conflicting mappings,
versions and expected references, timestamps, absent authority, untrusted Verified
claims, supersession, invalidation, unresolved corrections, deterministic reasons,
bounded/throwing enumerators, cancellation, V1 compatibility and unchanged public
availability. All canonical evidence and authority claims in fixtures are
explicitly synthetic; no production authority implementation or fake trusted
sidecar was created.

Offline integration tests passed: 330, using process-local
`SPORTSTATS_RUN_POSTGRES_TESTS=0` and `Category!=PostgreSQLLive`. Release solution
build passed with zero warnings/errors. All commands used `--no-restore`.
Independent Database, Data Integration, Performance, Security and QA reviews found
no remaining blocker in this rejection-only scope. QA's throwing-enumerator
finding was fixed and tested.

Input work is bounded by three 4 MiB/depth-32 documents, the 380-fixture/20-team
profile and capped reference/correction lists. Hash-based consistency checks avoid
nested mapping scans. Synchronous parsing/hashing and a custom enumerator's
individual call cannot be interrupted mid-call; no latency guarantee is claimed.

Existing uncommitted work was preserved. No PostgreSQL connection, migration,
provider request, ingestion/persistence activation, frontend modification, public
activation, deployment, commit or push occurred. There is no admitted-evidence
certificate or adapter output: diagnostic booleans and a publicly constructible
future authority assessment must never be accepted as authorization by an adapter.
