# Recent Form: consolidated delivery plan

Review: 2026-10-27, `phase/complete-standings`. This document consolidates the
existing designs into an initial PL 2026/27 delivery scope. It does not enable
anything or certify a database. Existing uncommitted work is preserved.

## Decision and intended flow

Proceed with a concrete persistence slice after the policy decisions below. Do
not build another validation or authority framework. No runtime code is justified
in this consolidation task: the missing writer, schema and null/correction
semantics must be designed together. Adding another preparation wrapper or an
isolated EF column now would leave the operational gap unchanged.

```mermaid
flowchart LR
    A[Approved provider capture] --> B[Source-preserving normalization]
    B --> C[Canonical identity resolution]
    C --> D[Atomic version and standings persistence]
    D --> E[Coverage validation and durable checkpoint]
    E --> F[Checkpoint-bound Recent Form query]
    F --> G[Explicit public availability gate]
```

C through E share one outer transaction; the diagram does not imply separate
commits. Untrusted artifact import is a separate, disabled admission path.

Trust should have a concrete origin: an explicitly approved first-party capture
process establishes source custody under an approved provider policy; authoritative
mapping reads establish canonical identity; a real successful local transaction
establishes commitment. None proves the provider's real-world accuracy. A digest,
sidecar Verified flag, local retrieval time or transaction identifier alone proves
none of those guarantees. This controlled ingestion path does not require a
sidecar proving that the first canonical commit already occurred.

Keep `ITrustedCanonicalEvidenceVerifier` and file admission disabled unless actual
external artifact import is required and an independent authority source exists.
Do not create a placeholder authority service to unblock first-party ingestion.

## Existing components and ownership of checks

| Step | A: implemented | Concrete missing work |
| --- | --- | --- |
| Provider API | `FootballDataClient`, selected-season clients and mocked transport tests | Approved operational capture, cadence/quota and failure policy; no requests in this task |
| Observation | Three-state `MatchProviderObservation`; four-state `ObservationArtifactV2` in tooling | Preserve duration, scope and four-state source semantics across the application ingestion boundary; retain genuine capture metadata |
| Normalization | Provider normalizers, standings normalizer, V2 sanitized projection | One production source-preserving projection; avoid Application depending on an executable tooling project |
| Canonical identity | External identity tuples, participant FKs, resolution planner/orchestrator and locking conventions | Authoritative mapping reread inside the combined transaction; match-field synchronization and mapping-generation invalidation |
| Atomic persistence | Create-only initial-import lifecycle/savepoints; standings preparation and staging | Dedicated combined writer for immutable match versions, standings, complete membership and checkpoint; current apply methods remain disabled |
| Coverage checkpoint | Pure `CoverageValidator` and synthetic manifest/reconciliation tests | Persist exact expected fixture identities and selected versions; publish/invalidate with generation consistency |
| Recent Form | Tested `RecentFormCalculator` | Bounded SQL over a valid checkpoint's immutable membership, matching calculator ordering |
| Public API | Bounded standings reader and unavailable wire contract | Consistent snapshot/checkpoint selection, freshness/invalidation gate and separately authorized activation |

The initial profile remains provider competition 2021, season 2502, query year
2026, TOTAL / REGULAR_SEASON / null group, 20 participants and 380 directed
fixtures. Actual canonical IDs come from authoritative mappings or legitimate
entity creation in an authorized transaction. Do not manufacture them from names,
positions or fixture counts. Provider revision IDs remain absent when unavailable.

Overlap exists, but deleting checks now would endanger compatibility:

- Profile, scope, identity and timestamp checks recur in source normalization,
  codecs, sidecar/admission, coverage and calculation. Assign ownership: source
  structure at normalization, mapping/version invariants in the transaction,
  publication rules in CoverageValidator, lifecycle/expiry at read time.
- V1 reconciliation and CoverageValidator both reconcile team statistics. Use
  CoverageValidator for canonical publication; retain V1 tooling as independent
  diagnostics and for backwards compatibility.
- Sidecar validation/admission repeat mapping and reference checks intentionally
  across an untrusted-input boundary. They are optional import/review tools, not
  required sequential stages for a live ingestion.
- Existing metadata/synchronization engines provide advisory proposals, not
  authorized updates. Reuse applicable rules; do not interpret proposal success
  as write approval or build a second general policy engine.

Reuse existing profile constants where practical in the implementation slice;
retain boundary checks. Do not refactor all validators or remove V1 workflows as
part of shipping the writer.

## Minimum persistence model

Use existing domain constructors, EF configurations, PostgreSQL schemas, unique
external identity tuples, season-participant FKs and immutable standings rows.
The initial model needs five additional logical tables; names are proposals.

| Table | Minimum contents |
| --- | --- |
| `ingestion_batches` | Actual local batch ID; provider/profile; both bounded sanitized source observations and their encoding/digests; capture intervals; policy version; baseline/final generation; explicit outcome and verification time. Optional genuine provider metadata remains optional. |
| `match_versions` | Immutable canonical match/season/participant identity; exact provider fixture tuple; local observation reference into the batch; field presence and normalized kickoff/status/full-time goals/duration/scope; source policy/provenance; generation, predecessor and retraction disposition. One source bundle can prove all fields; never silently splice observations. |
| `season_ingestion_state` | One row per canonical season/provider/table scope, with generation, current checkpoint pointer and manifest baseline reference. This row is the common writer lock and stale-generation fence. |
| `coverage_checkpoints` | Exact immutable standings snapshot, batch, mapping/canonical generation, manifest version, cutoff semantics, policy version, verification/expiry, reconciliation/completeness outcome and invalidation/successor metadata. |
| `checkpoint_matches` | The complete expected fixture identity manifest and exact selected immutable match-version membership for the checkpoint, including excluded nonfinished fixtures. Persist all 380 entries, not only five results or 80 finished matches. |

The manifest is not inferred from successful statistics. For initial bootstrap,
an approved full observation plus the validated competition-format policy must
establish all expected identities, distinct participants and directed pairs.
Persist that baseline. Subsequent batches compare exact identities against it;
missing/replaced IDs, participants or mappings require reviewed manifest revision.
Checkpoint entries retain the immutable expected set even after their checkpoint
is invalidated. Keep an explicit baseline reference so invalidating score evidence
does not erase fixture identity history. If membership itself changes, invalidate
and replace that baseline atomically under the same policy.

Existing standings rows contain expected P/W/D/L/GF/GA/GD and official points.
Recompute reconciliation from immutable membership; no separate team-audit table
is necessary initially. Batch artifacts and match-version bundles retain source
evidence without another observation framework/table. Checkpoint lifecycle and
version predecessors retain invalidation lineage; a separate invalidation event
table is needed only if an actual audit requirement demands it. This narrows the
earlier broader proposal in `canonical-provenance-persistence.md`.

Required constraints/indexes:

- Preserve provider/scope/external-ID uniqueness and canonical season membership.
  Add composite season/version FKs so a checkpoint cannot reference another
  season's snapshot, batch, match or participants.
- Unique scope-state key, batch idempotency key, checkpoint/provider fixture and
  checkpoint/canonical match membership. Require distinct participants, bounded
  allowlisted statuses/duration/scope and nonnegative FINISHED paired goals.
  Directed-pair uniqueness belongs to the PL manifest policy, not all match data.
- Checkpoint/version and snapshot FKs are restrictive: retained checkpoints must
  never lose referenced versions. Keep normalized scope keys null-safe for group.
- Start with checkpoint membership indexes and version primary-key lookups.
  Add broader team/kickoff indexes only if the final query plan justifies them.
  Database row checks cannot prove a complete manifest or aggregate reconciliation.

A simple initial manual batch can create 380 immutable versions and entries.
Growth is `380 × batchCount`; approve cadence and retention before automation.
Preserve everything referenced by active or retained checkpoints. Defer content
deduplication until measured need, and never deduplicate away observation lineage.

## Transaction, corrections and source ordering

Use a dedicated context and one explicit outer ReadCommitted transaction. Reuse
resolver savepoints; savepoint success is provisional until the outer commit.
All ingestion, correction and identity writers must acquire the same season/scope
state lock with deterministic ordering. No HTTP request occurs inside this
transaction.

1. Before controlled capture, read the current generation as a baseline. After
   bounded capture/normalization, begin the transaction, lock state and compare
   that baseline. If another batch advanced it, reject and recapture; do not reuse
   delayed input against a newly read generation. Enforce one in-flight batch per
   scope initially. These measures prevent local stale work from overwriting a
   newer commit; they do not establish provider revision ordering.
2. Reread authoritative mappings and participant membership under the lock.
   Reuse identity resolution for legitimate creates and conflicts. InitialImport
   remains a create-only bootstrap; do not turn it into a synchronization writer
   by merely flipping `ApplySafetyVerified`.
3. Stage the actual batch, immutable match versions with source references, the
   standings snapshot/rows and all expected membership. Validate complete identity
   coverage, exact scope, field semantics and per-team reconciliation once with
   CoverageValidator using evidence established by this controlled path.
4. For eligible evidence, invalidate prior coverage as required, advance the
   generation, insert the successor checkpoint and switch the state pointer in
   the same transaction. Only successful commit makes the checkpoint visible.
   Cancellation/failure before commit cannot publish partial coverage. On an
   indeterminate commit response, perform an authoritative read before retrying;
   do not report success or generate a second batch blindly.
5. For authenticated new correction/conflict evidence that makes prior coverage
   obsolete but cannot reconcile a successor, commit an **invalidation-only**
   outcome: retain the evidence, advance generation, invalidate affected coverage
   and clear the usable pointer. Do not publish a replacement. Do not reuse a
   generic rollback-on-failure helper that restores known-obsolete availability.
   This is a distinct successful safety outcome, not partially successful ingestion.
6. Untrusted uploads, malformed input or unauthenticated hints perform zero
   writes, including zero invalidation writes. A transport failure alone supplies
   no authenticated correction; existing evidence expires under approved policy.

This invalidation-only branch refines the older blanket rollback-on-rejection
design. Authenticated adverse evidence must not disappear solely because new
standings fail reconciliation. Test it independently from successful publication.

Allow only approved normal status transitions. Scores/status reversals, kickoff
changes, retractions, identity changes and contradictory observations invalidate
dependent coverage. Without a real provider ordering guarantee, later retrieval
or lastUpdated does not win automatically. Quarantine unresolved corrections;
approve their ordering/revalidation rule before writing a successor. No revision
identifier or correction closure is invented.

## Policies and authorization decisions

Decide explicitly before enabling writes or public results:

| Decision | Required scope |
| --- | --- |
| Source authority | Accept the controlled provider/profile and full-time REGULAR score semantics; define bootstrap manifest approval and correction evidence. An uploaded digest/sidecar cannot bootstrap this trust. |
| Verified-negative fields | Define legitimate known nonfinished statuses with absent/null full-time goals/duration. Preserve source state and canonical null, never zero. FINISHED requires verified known kickoff and paired goals/REGULAR duration. Align sidecar Value-only claims and CoverageValidator's null rules with focused tests before any adapter uses them. |
| Freshness and cutoff | Approve maximum verification age, capture compatibility window, observation-as-of cutoff meaning, expiry boundary, provider lag assumptions and outage behavior. The existing five-minute profile value is a proposed offline default, not approved runtime policy. |
| Correction authority | Approve transition rules, unresolved-conflict invalidation-only writes, mapping/manifest changes and the evidence needed to publish a successor. |
| Retention and scheduling | Approve provider calls/quota, manual-first operation, later polling cadence and retention. No deletion or automatic polling follows from this plan. |
| Runtime target/access | Independently establish a nonproduction target, actual migration history and effective role permissions; authorize the bounded runtime checks separately. |
| Migration and operation | Separately authorize migration generation, exact bundle review/application, live capture, ingestion enablement and later public activation. These are distinct decisions. |

Do not label capture completion as a provider revision or proven effective
standings time. If policy accepts a bounded observation pair as an as-of view,
store that explicit meaning and reconcile it; otherwise withhold the checkpoint.
Provider timestamps alone do not establish canonical freshness. Canonical
verification time records when the controlled process actually validated the
complete read set, and freshness remains subject to the approved policy.

## Query and public gate

Select the standings snapshot and its exact checkpoint/generation consistently in
one statement or a consistent read transaction. Never graft form from one batch
onto whichever standings snapshot is latest. If the currently selected snapshot
has no eligible checkpoint, retain unavailable form; do not silently fall back to
an older snapshot with form.

Anchor the result query to the exact checkpoint membership (at most 380 fixtures),
join immutable versions, restrict to visible page teams and project home/away
results with UNION ALL. Filter trusted scope, FINISHED, kickoff/cutoff, REGULAR
duration and nonnegative paired goals before ranking per team. Retain five,
present ascending, return at most `5 × pageTeams`, with constant query count and
no whole-history materialization or per-team SQL. Keep no-tracking pagination.

Verify PostgreSQL ordering against the calculator's `(KickoffUtc, Guid.CompareTo)`
tie-break. Define a stable sort key if actual relational ordering differs; offline
translation cannot certify database ordering or execution plans.

Availability requires an exact snapshot/checkpoint match, current generation,
approved source/policy, full membership/reconciliation, no invalidation or
unresolved correction, and unexpired trusted verification. Cache keys must include
generation/checkpoint and bounded expiry; cache invalidation must respect adverse
evidence. With verified coverage, zero through four results is valid and differs
from unavailable. Until every release condition passes, preserve `unavailable`,
`match_coverage_unverified`, `results: null` and existing JSON fields.

## PostgreSQL runtime boundary

The sanitized controlled-deployment record leaves target identity/access
unresolved and deployment NO-GO; its diagnostic wrapper is intentionally disabled.
This task neither runs it nor inspects private configuration, paths, credentials,
ACLs or operating-system security. Do not bypass it, switch targets silently,
change permissions, elevate the application or reinterpret successful historical
authentication as authorization.

Older documents report application of an initial migration to a historical
development target; the user states the current migrations are unapplied. Treat
the intended target as unverified/unapplied for planning. Reconcile the three
current migration artifacts (InitialCreate, ExternalIdentityUniqueness and the
uncommitted CompleteStandingsStatistics) with the actual target history only after
authorized access. Older documents listing two migrations are historical, not a
license to apply any range. No database state was inspected here.

> **Note 2026-12-13 (superseded):** the paragraph above describes the state on
> 2026-10-27. Since then the disposable test target `sportstats_test` has five
> migrations in its history, up to the certified head
> `20261210212551_IndexedTextByteBounds`. See the F3 Phase 5 record
> (`recent-form-f3-index-text-bounds-plan.md`, "Phase 5 record, 2026-12-10") and the
> P4-2 record (`recent-form-priority-4-runtime-verification-plan.md`). This applies to
> that test target only; the deployment target in `phase-02-9i-*` remains NO-GO. The
> text above is kept as written.

Runtime blockers are independently established target identity/classification,
authorized access, actual baseline/history, effective ownership and grants, and a
safe disposable verification target. API reads, ingestion writes and migration
ownership need separate least-privilege roles; do not fix missing privileges from
application code. Runtime proof must cover real FKs/checks/uniqueness, actual
rollback and commit uncertainty, concurrent writer locks/fencing, invalidation
visibility, SQL bounds/order/plans and cache coherence.

## Prioritized implementation and acceptance

Legend: A already implemented; B implementable/testable offline; C requires
PostgreSQL runtime verification; D requires authorization or policy decisions.

| Priority | Class | Deliverable and acceptance |
| --- | --- | --- |
| 0 | A + D | Keep all gates closed; approve the source/null/cutoff/freshness/correction decisions. Establish the approved runtime-access route without bypassing the existing boundary. Policy and access work can proceed independently. |
| 1 | B | Implement the five-table domain/EF model and source-preserving application projection, with no migrations or enabled writer. Test immutable source/version links, complete identity sets, null semantics, composite FKs, uniqueness, idempotency and backwards compatibility. Reuse contracts; do not route live code through executable tooling. |
| 2 | B | Implement a concrete disabled combined ingestion store using existing resolution/transaction conventions, including publication and invalidation-only outcomes. Test orchestration, cancellation, stale-generation rejection and uncertain-commit reporting with synthetic sessions; label these as offline lifecycle tests, not proof of PostgreSQL atomicity. |
| 3 | B | Implement the checkpoint-bound set-based reader behind the unchanged public gate. Use connection-rejecting SQL translation tests, synthetic ordering/result tests and API compatibility tests. No actual database call or public activation. |
| 4 | C + D | After access and migration-generation/application approvals, verify the reviewed schema on the authorized disposable target. Test real races, rollback visibility, retries, mapping changes and invalidation-only commits; verify bounded query execution/order/plans. Do not infer runtime safety from unit tests. |
| 5 | C + D | Authorize one controlled live capture and manual ingestion. Confirm actual 380-identity coverage, source provenance, standings reconciliation, committed generation and durable checkpoint; separately verify reader output while public form remains gated. No fabricated sidecar is needed. |
| 6 | C + D | Test correction, freshness expiry, outage, verified-empty form and cache invalidation on the verified path. Obtain explicit public activation approval. Enable only the validated profile; automate polling only after cadence/retention approval. |

Status 2026-12-13: Priority 4 verified on `sportstats_test` inside rolled-back transactions (102/102 `PostgreSQLLive`). Real-commit visibility and `CommitUnknown` recovery remain unverified; see `recent-form-priority-4-runtime-verification-plan.md` (P4-4 and P4-6 records). Gates stay closed.

Status 2026-12-16: Priority 5 verified. One controlled live capture of PL 2026/27 was ingested by hand and committed to the disposable database `sportstats_ingest_trial`: 380 fixtures, 150 finished, 20 reconciled standings rows, generation 1. It was then verified read-only, reader output included. Real-commit visibility and `CommitUnknown` recovery, unverified in the line above, were verified on 2026-12-14 with synthetic data in P5-3. Corrections, freshness expiry, outages and a second real batch remain unverified (Priority 6); the full list is in the P5-8 record of `recent-form-priority-5-controlled-capture-plan.md`. Gates stay closed, and public Recent Form stays `unavailable`.

The exact next coding slice is priority 1 after its small policy decisions. The
runtime-access blocker need not prevent offline model work, but it prevents claims
of durable correctness, deployment readiness or feature activation.

> **Note 2026-12-13 (superseded):** the sentence "The exact next coding slice is
> priority 1" was written on 2026-10-27. Priorities 1-4 are done (see the status line
> above). The next step is Priority 5, planned in
> `recent-form-priority-5-controlled-capture-plan.md`. The text above is kept as
> written.

## Review and changes in this task

Backend, Data Integration, Database, Performance, Security and QA reviewed the
current implementation and this direction. All recommend plan-only consolidation.
Key accepted findings are optional offline sidecars, one canonical publication
validator, minimum version/membership persistence, common writer fencing, and the
authenticated-conflict invalidation-only outcome. No new runtime framework or
authority implementation is needed.

Only this document was added. No runtime code, tests or existing documents were
changed. Tests/builds were not rerun for this documentation-only task. The most
recent recorded verification in `evidence-admission-boundary.md` is 1,575 unit and
330 offline integration tests passed, plus Release build with zero warnings/errors;
those are prior results, not runtime persistence evidence or a new test run.

No PostgreSQL connection, migration generation/application, provider request,
ingestion/persistence activation, public activation, frontend edit, deployment,
commit, push, private configuration inspection or OS security change occurred.
