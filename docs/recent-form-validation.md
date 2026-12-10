# Recent Form validation boundary

Review date: 2026-10-26. Worktree: `.local/complete-standings`, branch
`phase/complete-standings`. Decision: stop before runtime implementation.

Subsequent tooling update: explicit season-selected match validation is now
prepared; see [provider validation](provider-validation.md#selected-season-match-coverage-diagnostics).
The inspection findings below describe the earlier validation boundary. The
user has since reported 380 season-selected fixtures (80 FINISHED with usable
scores), successful 20-team reconciliation with zero statistic mismatches and an
approximately eight-second observation window; see [updated evidence](api-validation.md).
The [offline reconciliation workflow](offline-standings-reconciliation.md) and
[offline Recent Form calculator](recent-form-calculation.md) are now prepared.
This supersedes earlier provider reconciliation uncertainty for that reported
pair. No canonical coverage checkpoint or freshness evidence exists, so public
Recent Form remains unavailable. The findings and checks below are a historical
record; the calculation document defines the current activation requirements.

## Feasibility and evidence

The provider has an existing matches transport and offline normalizers, so a
future implementation is technically plausible. Reliable PL 2026/27 result
coverage is not established by the available evidence. This is an evidence gap,
not a conclusion that the provider cannot supply the data.

- `api-validation.md` records user-reported HTTP 200 and 380 entries from
  `/v4/competitions/PL/matches`, without an explicit season filter, capture time,
  nested match evidence, or completeness verification. It expressly leaves
  scores, statuses, kickoff timestamps and played-result coverage unverified.
- The separately validated standings profile is competition 2021 / season 2502 /
  query year 2026 / TOTAL / REGULAR_SEASON / null group. It proves no match
  coverage, score authority or synchronization with the matches observation.
- `FootballDataClient.GetMatchesAsync` requests `/matches` without selecting a
  season. `ProviderValidationRunner` can summarize normalized status/score/time
  presence. Its `--year` is a normalization assertion, not a season request;
  `ValidationOptions` allows `--season` only in standings mode. The current tool
  cannot perform an explicitly selected-season match coverage validation.
- `FootballDataNormalizer` checks identities, season date ranges, counts and
  duplicates, and preserves missing/null/value score distinctions. The
  observation normalizer maps FINISHED to Finished and reads `score.fullTime`.
  Synthetic tests establish code behavior, not actual provider semantics or
  completeness. Stage/group and score duration are not retained in these match
  observations. Unknown raw statuses remain untrusted.
- `InitialImportValidator` separately requires raw `score.duration == REGULAR`.
  This is a useful input guard, but duration is not retained on canonical
  matches and does not establish actual provider coverage or score lineage.
- `FootballMatch` stores season, participants, nullable kickoff, status and goals.
  Season links to competition; composite foreign keys constrain participants to
  that season. Canonical matches do not retain stage/group, current score/status
  source provenance, observation cutoff or a coverage checkpoint.
- External identity mappings prove associations, not that current scores came
  from that source. `UnverifiedObservationEvidence` explicitly grants no source
  authority or ordering guarantee. No persisted coverage entity exists in the
  current context. Standings snapshot metadata cannot substitute for it.

No database access is needed to inspect and validate a sufficiently detailed
sanitized provider artifact offline. However, such an artifact is absent here,
and provider completeness alone would not prove complete canonical ingestion.
The latter needs durable coverage and provenance evidence before API availability
can change. Database contents and execution plans were not inspected.

## Exact eligibility and availability rules for a future implementation

These are acceptance rules, not newly enabled runtime behavior.

1. Select the exact requested canonical competition/season and standings profile.
   Require verified provider competition 2021, season 2502, query year 2026 and
   TOTAL regular-season ungrouped scope. Do not infer match scope solely from
   the presence of a season ID; establish it from validated source evidence.
2. Require a complete, coherent coverage observation at an explicit cutoff, tied
   to the selected standings snapshot and canonical imported records. Validate
   all relevant fixture IDs, participant mappings and result provenance, including
   corrections and deletions. A matching total count or team played count is a
   cross-check, not proof of identity-level completeness or freshness.
3. Include only an exactly verified FINISHED source status, a valid known UTC
   kickoff at or before the observation cutoff, distinct valid participants and
   both full-time goals as nonnegative integers. Zero is valid; missing/null is
   never zero. Require verified league full-time score semantics; do not infer
   them from a score field name or a normalized Finished value alone.
4. Exclude scheduled/timed, live/in-play/paused, postponed, cancelled, suspended,
   abandoned, awarded, unknown and incomplete matches. If an unknown status,
   missing score/time, provenance conflict or omitted fixture could conceal a
   relevant completed result, coverage fails: do not skip it and return an older
   five as verified. A legitimately excluded known non-finished match alone does
   not invalidate otherwise complete coverage.
5. From the team's perspective compare its goals with the opponent's: greater
   is W, equal D, lower L. Use actual kickoff rather than matchday for chronology.
6. Order eligible results descending by `(KickoffUtc, canonical MatchId)`, take
   five, then return ascending by that same tuple. This is a deterministic
   presentation tie-breaker, not proof of chronological order within equal times.
7. With proven coverage, return all zero through four eligible matches when
   fewer than five exist. A verified empty sequence is distinct from unavailable.
   Without proven coverage return the existing `unavailable`,
   `match_coverage_unverified`, `results: null`; never advertise partial evidence
   as available. Preserve all existing standings fields and JSON compatibility.

## Database and performance review

The current `EfStandingsReader` uses a bounded no-tracking single query for the
supported snapshot and paginated teams. Leave it unchanged at this boundary.
After coverage/provenance design is approved, use a set-based correlated top-five
or team-partitioned query limited to visible page teams. Filter trusted source,
season, scope and eligibility before ranking; use EXISTS for identity checks to
avoid join multiplication. Return at most five results per page team, with a
constant query count and no whole-season client materialization or per-team SQL.

Current season/kickoff and season/status/kickoff indexes do not prove efficient
team-specific top-five lookup. Assess home/away query shape and candidate team
indexes later. Verify Npgsql translation and SQL bounds offline with a
connection-rejecting interceptor; check deterministic ordering and output with
synthetic tests. Executed command counts, runtime plans and timing require
separately authorized relational execution. No migration was generated or run.

## Verification and independent reviews

Backend/Data Integration, Database/Performance and Security/QA reviewers performed
read-only independent reviews in three specialist threads. All identified the
same validation blocker and recommended preserving unavailable semantics.

Executed against the existing backend without restore or live services:

- Unit tests: 1,174 passed, zero failed.
- Integration tests with `Category!=PostgreSQLLive` and process-local
  `SPORTSTATS_RUN_POSTGRES_TESTS=0`: 328 passed, zero failed.
- Release API build: passed, zero warnings and zero errors.

These checks verify existing behavior, including unavailable Recent Form and API
compatibility. They do not validate a Recent Form implementation or live coverage.
No new runtime tests were added because implementation is blocked. Future focused
tests must cover home/away W/L, draws, real zero scores, fewer/more than five,
excluded statuses, missing scores/time, scope/season/competition isolation,
provenance, deterministic ties, incomplete coverage, query bounds and JSON
compatibility. Full requested implementation tests remain pending the evidence gate.

## Smallest safe next step

First prepare an offline-tested selected-season matches validation mode; this
must remain separate from ingestion and must not make calls without explicit
authorization. After separate authorization, obtain a bounded read-only
`/v4/competitions/PL/matches?season=2026` observation with sanitized request,
returned filters, retrieval cutoff, competition/season identities, counts,
duplicate/fixture membership diagnostics, status distribution, kickoff and
full-time score completeness, stage/group and duration diagnostics. Verify
provider documentation for the selected-season and score/completeness semantics;
do not claim these are verified by the existing transport. Reconcile per-team
finished fixtures with a compatible standings observation and investigate every
discrepancy. Keep credentials, headers and raw errors out of artifacts.

An already captured equivalent sanitized artifact can instead be assessed offline.
Only after this evidence passes should durable match provenance/coverage and the
reader implementation be designed. Persistence activation remains a separate gate.

Only this report was added during this task. Existing dirty files were preserved;
no frontend changes, PostgreSQL connections, migrations, ingestion, provider
requests, deployment, OS security changes, commits or pushes were performed.
