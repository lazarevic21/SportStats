# Offline Recent Form calculation and activation boundary

Worktree: `.local/complete-standings`, branch `phase/complete-standings`.
The pure application component is implemented; public Recent Form stays
`unavailable / match_coverage_unverified / results: null`.

## Reviewed evidence

The user reports successful reconciliation of PL 2026/27 standings and matches:
20 matching teams, 380 fixtures, 80 FINISHED with complete scores, zero
P/W/D/L/GF/GA/GD mismatches and an observation window of approximately eight seconds.
This is accepted user-reported provider evidence. It does not demonstrate that
those fixtures or their current field values exist completely and consistently
in the canonical database. No new capture, database inspection or ingestion was
performed during this change.

`FootballMatch` holds canonical season/team/match IDs, status, nullable kickoff
and nullable goals. Its season determines competition and composite foreign keys
constrain participants. It does not retain sufficient field-source lineage,
regular-duration/stage/group evidence, observation revisions or durable coverage
checkpoints. External identity mappings establish associations, not current score
authority. Provider observations preserve missing/null/value distinctions, but
transient source metadata and `UnverifiedObservationEvidence` do not establish
canonical coverage. These gaps prevent public activation.

## Component and input boundary

`RecentFormCalculator.Calculate(scope, teamIds, matches, cutoffUtc, token)` is a
pure static application function. It performs no I/O, queries, HTTP, logging,
configuration reads, persistence or dependency injection registration.

- `RecentFormScope` pins canonical competition/season IDs and the admitted
  football-data.org profile: provider competition 2021, season 2502, query year
  2026, TOTAL / REGULAR_SEASON / null group. No fallback profile is admitted.
- `teamIds` is the complete participant set admitted by the caller for this
  calculation, not a paginated list of just the displayed teams. It accepts
  one through 20 distinct nonempty IDs. Every in-scope match participant must be
  in that set. Accepting a smaller synthetic set permits focused offline work;
  this is not proof that all 20 real season members have been supplied.
- `RecentFormMatchCandidate` carries canonical match/team IDs, canonical and
  provider scope, canonical positive integer provider match ID, raw status,
  nullable UTC kickoff/goals, duration and an explicit provenance assertion.
  Missing duration defaults to null, not REGULAR; missing provenance defaults to
  false. Only a future trusted adapter may assert verified field provenance.
- `ProvenanceVerified` is a caller assertion, not authentication, a completeness
  attestation or a mechanism for enabling API results. The calculator cannot
  verify database lineage or source authenticity from a boolean. No adapter from
  provider artifacts to fabricated canonical IDs was added.
- At most 380 candidate records are consumed, including out-of-scope entries.
  Requests and cutoffs are validated, both input sequences are traversed once,
  and cancellation is observed. Invalid data returns a fixed non-sensitive
  reason and an empty result dictionary; no partial five is returned.

## Eligibility, ordering and metadata

Known different competition, season, provider or standings scopes are excluded
before they can contribute or collide. A null/unknown candidate scope fails the
batch because it cannot be safely isolated. Within the selected scope,
canonical/provider match IDs and directed home/away fixture identities must be
unique; malformed or conflicting observations are not silently deduplicated.

Only exactly FINISHED matches with explicitly asserted field provenance,
REGULAR duration, two nonnegative integer full-time goals, a known UTC kickoff at
or before the cutoff and distinct admitted participants contribute results.
Scheduled/timed, in-play/paused, postponed, cancelled and suspended matches do
not contribute. Unknown, abandoned and awarded statuses fail the calculation.
An in-scope FINISHED match with missing scores, missing/invalid time, unknown
duration or unverified provenance also fails, even if older valid matches could
fill the five places. Missing values are never zero; actual zeroes are valid.

For each eligible match, compare each team's goals with the opponent's for W/D/L.
Keep the newest five by `(KickoffUtc, MatchId)` and return them oldest to newest
using that same tuple. Equal kickoffs use .NET `Guid.CompareTo` for canonical
match IDs. Input order does not affect the selection. A future relational query
must explicitly test parity with this comparator instead of assuming database
UUID ordering. Fewer than five, including an empty list, are valid mathematical
results; they do not imply that canonical coverage is complete.

`CalculatedRecentFormResult` retains match ID, provider match ID, kickoff,
home/away canonical team IDs, both full-time scores and team-perspective result.
Returned lists and dictionaries are copied read-only snapshots. `ToResponse()`
projects only match ID, kickoff and result into the existing
`StandingsFormResultResponse`. Home/away/score details remain internal calculation
metadata because the public result contract does not currently expose them.
No team names or additional public tooltip fields were introduced.

The algorithm retains at most five entries per team (six briefly during an
insertion), with bounded identity sets for the season. It does not scan the
input once per team, sort the whole season, or perform any per-team queries.

## Public availability and compatibility

`StandingRowResponse.RecentForm`, the standings reader, endpoint wiring and
public JSON contracts remain unchanged. Calculation success is represented as
`Succeeded / calculated_offline`, without a public availability flag. The API
continues to emit:

```json
{"availability":"unavailable","reason":"match_coverage_unverified","results":null}
```

Provider points and standings position are never inputs to the calculation and
are not recomputed or modified. API regressions exercise both successful and
rejected offline calculations and assert the exact existing row/form property
sets, null results, unverified coverage/freshness and preserved adjusted points
and ranking.

## Exact evidence required before a later activation change

All of the following are required; the provider reconciliation alone satisfies
none of the canonical persistence requirements:

1. **Identity and field provenance:** persist an unambiguous mapping from the
   exact admitted provider/competition/season/scope, all 20 participant IDs and
   fixture IDs to canonical IDs. Tie each current kickoff, status, full-time
   score, duration and scope to its accepted source observation/revision and
   verification policy. Resolve conflicts and unsupported statuses explicitly.
   A provider identity row or `ProvenanceVerified=true` assertion is insufficient.
2. **Complete identity-level manifest:** prove every relevant fixture and
   completed result through the chosen cutoff is represented once canonically,
   with no omitted or unresolved match that could affect a team's latest five.
   Validate the full source manifest, participant membership, eligible scores,
   duplicates and per-team P/W/D/L/GF/GA/GD reconciliation. Counts of 380/80 and
   matching aggregates alone are insufficient evidence of individual identities.
3. **Durable atomic checkpoint:** commit a coverage record tied to the selected
   standings snapshot ID, provider profile, observation/revision manifest and
   cutoff only after all corresponding canonical writes commit successfully.
   Readers must consume matching checkpoint/standings/match versions in a
   consistent read; a pending, partially committed or mismatched checkpoint
   cannot authorize availability.
4. **Explicit freshness policy and evidence:** define approved numeric limits
   for canonical checkpoint age and tolerated source lag. Verify trusted capture
   and successful-commit timestamps, capture order and any source revision
   guarantees. Require `nowUtc - lastVerifiedCommitUtc <= approvedMaximumAge`
   and source lag within its approved limit, with the checkpoint covering the
   selected standings cutoff. No freshness limit or provider delay guarantee is
   established by this implementation. The existing 300-second cross-resource
   observation window is not a freshness SLA.
5. **Updates, corrections and invalidation:** define and test how rescheduled,
   corrected, removed, awarded, abandoned and subsequently unresolved matches
   update or invalidate the checkpoint. Fail closed on gaps, conflicting/newer
   unresolved evidence, ingestion failure or expired freshness. Do not silently
   retain an older five as current verified form.
6. **Bounded reader integration and verification:** separately implement a
   set-based query for the paginated teams and exact proven source/scope, with
   deterministic ordering parity and at most five results per team. Verify
   translation/command count and ordering tests, then obtain separately
   authorized relational execution/performance evidence. Preserve points,
   ranking and existing response fields, and test available, verified-empty,
   unavailable, expired and invalidated cases before changing the public gate.

No migration, ledger, ingestion writer, feature flag or availability switch is
introduced here. Those remain separate future work and authorization boundaries.

## Verification and reviews (2026-10-26)

- Backend unit suite: 1,426 passed, including 77 new focused calculator cases.
- Offline integration suite with `Category!=PostgreSQLLive` and process-local
  `SPORTSTATS_RUN_POSTGRES_TESTS=0`: 330 passed on the full rerun, including two
  new public availability/wire-compatibility cases. The initial run encountered
  the previously documented unrelated startup/disposal race in
  `ApiStartupTests.InvalidServiceNamePreventsStartup`; both parameter cases then
  passed in isolation and the full rerun passed. No unrelated test was modified.
- Release solution build: passed with zero warnings and zero errors.
- Backend/Data Integration implementation and integration review plus independent
  Database/Performance and Security/QA reviews completed. Review hardened the
  candidate duration default to null so omitted evidence cannot become REGULAR.
- Whitespace checks passed. No source authenticity, runtime database performance,
  execution-plan or canonical coverage claim follows from these offline tests.

Changed files for this task: the new application calculator, new unit and API
integration test files, this document, and evidence/boundary notes in
`api-validation.md` and `recent-form-validation.md`. Existing unrelated dirty
files were preserved. Public contracts/readers and frontend files were not
modified. No PostgreSQL connections, migrations, ingestion or persistence
activation, provider requests, OS/private-configuration changes, commits or
pushes were performed.
