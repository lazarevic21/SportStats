# Canonical provenance and coverage persistence requirements

Design review for the offline foundation, 2026-10-27. This document proposes
future persistence; it does not introduce EF entities, migrations, database
access, ingestion, writers or public availability changes.

## Findings and evidence limits

The existing conventions are appropriate: domain invariants in constructors,
immutable application evidence/contracts, pure evaluators, infrastructure-only
EF mappings, explicit caller-owned transactions and disabled apply seams.
Continue these conventions without a new persistence framework or dependency.

`FootballMatch` retains canonical season, participants, kickoff, normalized
status and nullable goals. Composite season-participant foreign keys constrain
membership. External identity tables uniquely bind provider/scope/external ID to
canonical entities. Those associations establish no field-level authority.
`MatchProviderObservation` preserves missing/null/value and source endpoint,
provider last-updated and retrieval time. `UnverifiedObservationEvidence` and
its content fingerprint explicitly authenticate nothing. Existing metadata and
synchronization policies grant no update authorization. Preserve these boundaries.

Missing durable information is:

| Boundary | Required additions |
| --- | --- |
| Match observation | Explicit competition binding, stage/group/scope, raw allowlisted status, full-time score duration, observation ID, nullable real provider revision, capture interval and validated evidence reference |
| Canonical match | Immutable version ID/generation and linkage from each current field set to the exact verified observation, decision/policy version, verification state and sanitized rejection codes |
| Identity mappings | Reviewed mapping-set version/generation, competition/season consistency and invalidation lineage; existing mapping IDs alone do not verify match fields |
| Standings snapshot | Immutable content/version binding, explicit effective cutoff, observation/verification evidence, mapping generation and compatible canonical match version set |
| Coverage | Complete fixture identity manifest, manifest version, per-fixture canonical version membership, expected/observed counts, per-team reconciliation, checkpoint lifecycle, freshness evidence and invalidation dependencies |

The existing observation fingerprint format excludes retrieval time deliberately
and has no duration or stage/group inputs. Do not reinterpret that version as a
fingerprint covering the additional fields. A later expanded encoding needs an
explicit format version and regression vectors. A hash identifies content; it
does not attest provider authority, authenticity, ordering or completeness.

The current user-reported PL 2026/27 evidence is 380 fixtures, 80 FINISHED with
usable full-time scores, and zero statistical mismatches for all 20 teams, with
an approximately eight-second capture window (`api-validation.md`). Older
statements in the reconciliation workflow describe its historical boundary.
The evidence supports the initial profile, not canonical ingestion or current
freshness. No new actual capture was inspected or reconciled in this review.
The schema-version-1 sanitized artifacts are untrusted observations; neither
their timestamps nor a passing mathematical comparison creates a checkpoint.
There is no established provider revision/ordering guarantee to persist as fact.

## Proposed relational model

Names below are design names, subject to final EF naming review. Use the existing
`football` and `platform` schemas, application-generated UUID keys, explicit UTC
timestamp columns, restrictive foreign keys and bounded strings/reason enums.

| Table | Required fields and relationships |
| --- | --- |
| `football.match_observations` | Observation ID; complete provider identity tuple; provider competition/season IDs and scopes; query year/date interval; canonical competition/season/match and participant mappings as reviewed; source kind; capture start/end; nullable provider updated/revision; allowlisted status, UTC kickoff, score presence/goals/duration, scope/stage/group; versioned content fingerprint; verification state; evidence reference and policy version |
| `football.match_versions` | Immutable version ID; canonical match ID and season/participants; complete verified kickoff/status/full-time scores/duration/scope; observation/verification decision ID; mapping generation; predecessor version; correction/retraction disposition; canonical generation |
| `football.fixture_manifests` | Manifest ID/version; provider and canonical competition-season boundary; table/scope/stage/group; participant/mapping generation; expected fixture count; source evidence reference; verification state; explicit completeness assertion and policy version |
| `football.fixture_manifest_entries` | Manifest ID plus expected provider fixture identity and canonical match ID; home/away provider and canonical participant bindings; any profile-specific occurrence identity |
| `football.coverage_checkpoints` | Checkpoint ID; exact standings snapshot ID/version; manifest ID/version; canonical/mapping generation; cutoff; policy version; verification/freshness state and evidence reference; valid-until; expected/observed/eligible counts; rejection codes; created/invalidation time; superseding checkpoint reference |
| `football.coverage_checkpoint_matches` | Checkpoint ID and expected fixture identity; exact immutable match version ID and observation ID. This is the stable read set, including legitimately excluded fixtures |
| `football.coverage_checkpoint_teams` | Checkpoint ID/team ID; expected/observed fixtures and P/W/D/L/GF/GA/GD reconciliation values and outcomes |
| `football.coverage_invalidations` | Immutable invalidation ID; dependent checkpoint; corrected observation/match/mapping/manifest/snapshot version; sanitized reason; recorded time and superseding evidence reference |

An observation ID is a local record identity when no provider observation ID is
available. Name it accordingly; do not invent a provider revision or conflate a
local sequence with source ordering. Nullable provider revisions remain null.
Use a versioned bounded evidence reference, never credentials, arbitrary URLs,
raw payloads or exception text. Field-level links may share one immutable verified
field set when one observation proves the entire set; complementary observations
must not be silently spliced into a verified result.

Keep existing standings snapshots immutable. Add their provenance/version binding
in a separate one-to-one evidence record or an explicitly reviewed later model
extension. Link checkpoint snapshot/season with a composite foreign key, matching
the existing standing-row convention. Never backfill verification from retrieval
timestamps or from existing external IDs.

Required constraints/indexes:

- Preserve unique external identity tuples and season-participant foreign keys.
  Add composite keys/FKs to prevent cross-season snapshot, manifest, participant,
  observation and match-version membership. Enforce one canonical match version
  and one provider fixture identity per checkpoint and manifest.
- Require distinct participants, paired nonnegative full-time goals for verified
  FINISHED regular-duration results, explicit UTC fields, ordered capture times,
  nonnegative counts and nonempty bounded identifiers. An optional score remains
  null, never zero. Scope/state checks use allowlists. Enforce completeness and
  aggregate reconciliation in the transaction; row checks cannot prove them.
- A unique directed home/away pair is a rule of the initial double round-robin
  profile. Do not make it a universal match-table constraint: other formats may
  have repeated fixtures between the same participants.
- Index manifest entries by `(ManifestId, ProviderFixtureIdentity)` and canonical
  match; checkpoint memberships by `(CheckpointId, MatchVersionId)`; dependency
  lookups by match/observation/mapping version; checkpoints by exact snapshot,
  season/scope, state and generation. Use non-null scope discriminator keys or
  explicit null-safe uniqueness for nullable group/stage; SQL null equality must
  not accidentally permit two active scope records.
- Index immutable eligible match versions for both home and away lookups by
  season, participant, kickoff and deterministic tie-break key, including goals,
  opponent and version ID where justified by the final SQL. Do not promise a
  measured plan until relational testing is authorized.

## Atomicity, correction and invalidation

Future apply must use a dedicated context and one explicit outer transaction.
Reuse the existing resolution transaction/savepoint conventions without treating
savepoint release as a commit. Existing resolver isolation is ReadCommitted;
therefore acquire the same season/scope generation row lock for every writer,
including corrections and identity changes. Lock ordering must be deterministic.
This serializes admission and prevents a concurrent correction between validation
and checkpoint publication. A version comparison alone without writer locking or
equivalent serializable protection is insufficient.

Inside that transaction, re-read authoritative mappings and current generations;
compare the prepared snapshot/manifest/observation bindings; stage immutable
observations and match versions; verify the complete expected fixture set,
participant membership, field provenance, freshness and team reconciliation;
save snapshot and rows; save exact checkpoint memberships and reconciliation;
advance the canonical generation with compare-and-swap; publish a valid checkpoint
only against that same final generation. Commit all or none. Cancellation, partial
ingestion, mismatch, rejection or unknown freshness must roll back the publish
operation. Failed diagnostic evidence can be retained only through a separately
specified audit operation, never a valid checkpoint. Idempotency keys bind exact
input content/version, and an uncertain commit response must be resolved by a
read before retrying a write.

Corrections append a new immutable version and invalidate dependent checkpoints
in the same transaction that advances generation. This includes score/status,
kickoff/duration/scope changes, mapping reassignment, fixture addition/deletion,
manifest completeness changes and replacement standings evidence. Retraction
retains tombstone lineage; it is never a silent deletion from the read set. A
finished-to-nonfinished correction invalidates coverage even if totals happen to
reconcile. Do not choose latest by retrieval or lastUpdated alone. Unknown or
conflicting source ordering stays unverified/rejected pending reviewed evidence.

Do not reactivate an invalid checkpoint by updating a boolean. Revalidation
creates a successor bound to the new versions and cutoff. Staleness is evaluated
against trusted explicit freshness evidence plus expiration; a recent transport
timestamp cannot upgrade unknown freshness. Public reads also verify the current
scope generation and lifecycle state, so invalidation cannot leave a reusable
cached grant. Cached entries must include checkpoint/version/generation and a
bounded expiry. Historical checkpoints retain historical meaning, not current
availability.

## Bounded Recent Form reads

Keep the public gate unchanged in this phase. A later reader must select the exact
snapshot/checkpoint and all version bindings consistently in one statement or a
single consistent read transaction. Check exact scope, generation, cutoff,
verification, freshness and invalidation before reading result membership.
Use immutable checkpoint membership, never mutable current match rows.

For only the visible standings-page teams, use one set-based query: home and away
eligible membership projections via `UNION ALL`, rank per team by kickoff and the
agreed canonical match tie-break, retain five, then present ascending. Filter
trusted scope/status/score/duration/cutoff before ranking. Return at most five
results per visible team with constant query count and no whole-season client
materialization. Use `EXISTS` for identity checks to avoid multiplication. Verify
PostgreSQL UUID ordering against the calculator's `Guid.CompareTo`; if necessary,
persist a stable explicitly defined sortable key and test parity. Do not assume
database UUID ordering is equivalent.

## Independent Database and Data Integration review

Read-only inspection covered domain matches/snapshots, normalization and provider
observations, external identity constraints, evidence fingerprints, metadata and
synchronization policies, EF mappings, disabled standings apply, transaction
ownership and the reconciliation/calculator contracts. Existing model safeguards
are useful but cannot establish the proposed provenance/checkpoint guarantees.
No schema or operational persistence is approved by this design review. No
PostgreSQL connection, SQL execution, migration generation or migration application
was performed. No live provider request or private system inspection was needed.

The smallest next implementation step is an offline adapter that projects a
sanitized versioned match/standings artifact and separately reviewed canonical
mapping/version snapshots into the new coverage contracts. It must preserve
unverified authority/freshness whenever no real evidence exists. Add golden
synthetic correction, missing-field and version-race fixtures before writing EF
entities. Then review the exact EF model and generated SQL offline with a
connection-rejecting interceptor. Migration generation, guarded relational
atomicity/race tests, ingestion activation and public availability remain separate
future work requiring their applicable authorization and evidence.
