# Canonical coverage artifact adapter validation boundary

Inspection date: 2026-10-27. Decision: stop before implementing an adapter that
produces `CoverageRequest` from the current version-1 reconciliation artifacts.
The artifacts support deterministic provider reconciliation, but do not retain
all source distinctions or supply the separately validated canonical evidence
required for a faithful coverage input. No placeholder identities, versions,
provenance or freshness assertions were introduced.

## Inspected contracts and guarantees

`ReconciliationArtifactCodec` in
`tools/SportStats.ProviderValidation/ReconciliationArtifact.cs` is the existing
source projection and strict parser. `OfflineReconciliationRunner.InspectAsync`
checks compatibility and statistical reconciliation. The new coverage contracts
and `CoverageValidator.Validate` require a broader canonical evidence boundary.
`MatchProviderObservation` already models missing/null/value for numeric and
timestamp fields; its adapter-supplied source and retrieval metadata explicitly
grant no authority. External identity entities associate provider/scope/external
IDs with canonical IDs without verifying any current match field.

Version-1 JSON is bounded to 4 MiB and depth 32, rejects unknown members and
duplicate JSON member names, and admits only the exact PL 2026/27 profile. The
projection excludes names, credentials, headers and arbitrary provider fields.
`FromMatchesAsync` and `FromStandingsAsync` run the corresponding source inspector
before projecting. These are sanitization and structural validation guarantees,
not capture authentication. Parsing a locally edited artifact cannot attest that
the exporter produced it or that its values remain current.

The runner bounds file reads, suppresses paths, contents and exception details,
checks the paired capture interval and season date equality, detects duplicate
teams/fixtures and reconciles seven team statistics. It expressly leaves canonical
coverage unverified and Recent Form unavailable. A schema parse alone does not
perform all runner reconciliation checks.

## Supported and missing evidence

| Evidence | Version-1 support and limits |
| --- | --- |
| Provider boundary | Provider, competition code/ID, query year, season ID and date interval are retained and strictly profile-checked. They identify a provider observation, not canonical entities. |
| Standings scope | TOTAL, REGULAR_SEASON stage and null group are retained. A separate domain `Scope` value is not recorded; its relationship to the admitted source profile needs explicit policy rather than a guessed source field. |
| Provider fixture identities | Match ID and home/away provider team IDs are retained. Canonical competition, season, participant and fixture mappings are absent. Counts and round-robin shape cannot supply them. |
| Standing statistics | Position, P/W/D/L/GF/GA/GD and official points are retained. No canonical snapshot ID, effective cutoff or canonical version is supplied. |
| Kickoff and status | UTC kickoff and allowlisted status are retained. Missing/unknown source status is rejected before a valid artifact can be emitted; the artifact cannot later reproduce that missing observation. No per-field verification decision is retained. |
| Match stage/group | The inspector requires REGULAR_SEASON and null group. The exporter writes those admitted constants, so it does not preserve source member presence or an independent broader scope assertion. This is adequate for its narrow reconciliation profile. |
| Goals | Nullable nonnegative full-time goals are retained. `Goal` collapses missing, explicit null and unusable source values to null when projection is allowed. FINISHED observations lacking usable paired goals fail validation. |
| Duration | `RegularDuration` retains only REGULAR versus null. For nonfinished observations, absent, explicit-null and unsupported duration values can collapse to the same null. Unsupported duration is not equivalent to missing evidence. FINISHED duration must be REGULAR. |
| Capture metadata | Request start, retrieval and optional HTTP server Date are retained and bounded. No capture/observation identity, sanitized endpoint discriminator or evidence/content binding is retained. Server Date and retrieval time are transport metadata, not revisions or canonical freshness. |
| Provider revision metadata | Provider observation ID, revision ID and lastUpdated are not retained. They are optional where genuinely unavailable; their absence alone must not cause fabricated values or become a universal rejection rule. |
| Canonical authority | Mapping-set validation, immutable canonical generation, manifest identity and membership, snapshot binding, verified field provenance and rejection/invalidation lineage are absent. No separately validated sidecar currently supplies them. |
| Canonical freshness | No canonical verification identity, verified version/read set, verification time, policy or invalidation evidence is supplied. A close capture window and mathematical reconciliation cannot fill this gap. |

The existing reported 380 fixtures, 80 FINISHED matches and successful statistics
remain useful provider evidence. No new actual capture or canonical data was
inspected in this review. Synthetic test identities demonstrate software behavior
only and cannot be reused as actual evidence.

## Why a coverage-input adapter stops here

`FixtureManifest` requires real manifest and canonical identities/version;
`CoverageSnapshot` requires an actual snapshot identity/version/cutoff;
`CanonicalFreshness` requires explicit canonical verification evidence; and
`MatchProvenance` requires the exact observation identity, source and field-set
binding. Empty GUIDs, a hash used as a made-up canonical version, retrieval time
used as verification time, or automatically setting Verified would misrepresent
the input even if a later validator happened to reject it.

An adapter could read version-1 values as untrusted observations, but cannot
recover lost source distinctions or authenticate a nonexistent sidecar. The
current safe result is a documented insufficient-evidence boundary, not a
synthetic successful request. No `CoverageValidator` contract or availability
gate is weakened to accommodate the artifact.

## Smallest safe source-schema extension

Keep version-1 parsing and reconciliation behavior unchanged. Specify and test a
separate version-2 source projection before adding an adapter. The minimal
extension must retain:

1. Explicit missing/null/value/unsupported distinctions for duration and goal
   fields, plus status presence/allowlisted value when representing incomplete
   observations. Unsupported values should use bounded codes, never arbitrary
   raw strings. Preserve exact kickoff presence with the same rule if incomplete
   source observations are admitted.
2. A bounded source endpoint discriminator and source scope policy identifier;
   retain the genuine capture interval. Do not manufacture a provider observation
   ID. If a collector uses a local capture ID, label its origin as local and bind
   it to the captured content rather than treating it as provider evidence.
3. Optional genuine provider observation/revision/updated metadata when present.
   Absence stays explicit. Require a separately reviewed ordering policy before
   any revision or timestamp is used to resolve corrections.
4. A versioned deterministic content encoding/binding for source values and their
   presence states, including duration and scope. A digest proves equality only;
   it grants no authenticity, version authority or freshness. Review duplicate
   handling and canonicalization vectors before choosing the encoding.

This extension records observations, never Verified flags or canonical IDs. It
does not require provider revisions that the source does not expose. No new live
capture is required to design and test it with synthetic source fixtures; lost
details of existing version-1 captures remain unknown and must not be backfilled.

## Separately supplied canonical evidence

A subsequent adapter needs an independently validated sidecar or trusted in-memory
evidence object containing exact provider tuples, real canonical competition and
season IDs, complete participant and fixture mappings, mapping generation, real
manifest/snapshot identities, immutable canonical version, effective standings
cutoff, exact source-content bindings, per-field verification decisions and
canonical freshness/invalidation evidence. Its validation authority and policy
must be an explicit application boundary. Deserializing a `verified: true` claim
from the same untrusted input does not validate it.

Validate canonical mappings as complete bijections for the admitted source
profile; reject duplicate provider keys, duplicate canonical targets, conflicting
participants, cross-season/cross-provider tuples and unresolved source IDs.
Match mappings must bind source match ID, both provider participants and both
canonical participants. Never resolve by team names, kickoff similarity, fixture
counts or enumeration position. Reject inconsistent source-content/version
bindings and impossible timestamp order. Unknown freshness stays unverified;
explicit rejected/invalidated decisions retain their negative state. No ordering
or freshness conclusion follows solely from retrieval time.

Deterministically order validated output by canonical/provider identity under
explicit ordinal comparisons. Use bounded input snapshots with cancellation,
fixed diagnostic codes and immutable result collections. Keep artifact parsing
in tooling/infrastructure; the application validator must not acquire a dependency
on the executable provider-validation project or perform filesystem IO.

## Acceptance tests for the next implementation

Use synthetic fixtures for source projection and a separately trusted synthetic
sidecar. Cover valid mappings; missing, duplicate, ambiguous and conflicting
mappings; wrong provider/competition/season; mismatched versions/content bindings;
missing source metadata; missing versus rejected status/scores/duration;
unsupported duration; partial fixtures; impossible capture/update/cutoff order;
unknown freshness; explicit rejection/invalidation; reconciliation compatibility;
input permutations; bounded enumeration/cancellation; and unchanged unavailable
Recent Form. Positive synthetic adapter output may reach conditional validation
eligibility only when all synthetic authority assertions are explicitly supplied.
It must never authorize public availability or claim a persisted checkpoint.

No adapter implementation or new tests were added at this boundary. The Tech
Lead verified the existing backend: 1,462 unit tests and 330 offline integration
tests passed; the Release solution build passed with zero warnings/errors.
Independent Database/Data Integration, Security, Performance and QA reviews
support this explicit stop. These checks establish current behavior only; they
do not claim the deferred adapter scenarios have been implemented or tested.
Only this document was added for the adapter task. Existing uncommitted work
was preserved. No operational database, provider, migration, persistence,
frontend, deployment, commit or push action was performed.
