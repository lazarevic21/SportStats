# Recent Form Priority 3: disabled checkpoint-bound reader

This slice adds an offline-testable read path over the existing canonical
persistence model. It does not establish source authority, approve a freshness or
cutoff policy, or enable any operational or public path. Earlier uncommitted
changes are preserved.

## Query and consistency design

The proposed reader uses one parameterized EF Core/PostgreSQL statement. It first
selects the same latest supported standings snapshot as the existing standings
reader, before testing coverage. It then selects the requested standings page and
the exact current checkpoint/state/batch for that snapshot. An invalid latest
snapshot cannot cause fallback to older covered standings.

The statement validates the complete bounded checkpoint membership and joins its
exact immutable versions. A version's generation must match its membership's
VersionGeneration and must not exceed the checkpoint generation. Priority 1
explicitly permits retained older immutable versions: these are selected only
through the exact checkpoint membership, never by consulting latest match history.
MappingGeneration represents the writer's locked baseline generation, rather than
the newly published checkpoint generation.

The state baseline pointer must agree with the selected checkpoint's retained
baseline (or the checkpoint itself for bootstrap). Exact fixture identity scope
and version/checkpoint policy agreement are required. Any retained
invalidation-only batch for the selected state blocks reading: this model has no
implemented correction-closure workflow, so a later timestamp or generation does
not establish resolution.

Only eligible finished REGULAR full-time matches at the explicitly accepted
observation cutoff contribute results. Home and away projections use UNION ALL;
database-side row_number partitions by visible team and selects five matches.
Results are presented in ascending kickoff/canonical match identity order.
Verified teams with no eligible results retain an empty result collection.

The explicit canonical UUID text key with C collation avoids depending on native
PostgreSQL UUID comparison matching Guid.CompareTo. Offline tests can compare
the .NET representations and inspect generated SQL; actual PostgreSQL ordering
and collation parity remain runtime requirements.

## Performance and lifecycle boundary

The intended path uses one database round trip, no per-team queries and no
whole-history materialization. Valid supported checkpoints contain 380 fixtures;
other membership counts are rejected. At most 760 home/away perspectives feed
ranking when every team is visible. Match output is at most five per page team;
zero-result teams and an empty page can also produce nullable metadata rows.
Existing
checkpoint membership and version primary keys support the joins. No speculative
index, migration or cache is introduced. Actual planning, scans, sorting, memory,
latency and index costs require EXPLAIN (ANALYZE, BUFFERS) on an independently
authorized disposable PostgreSQL target.

This is an application materialization bound, not a claim that every physical
database scan visits at most 380 rows. Membership counts must detect excess rows;
latest snapshot selection and the adverse-evidence check can inspect retained
snapshot/batch history. Their costs and retention/cadence assumptions remain
unmeasured.

The reader remains disconnected from DI, endpoints, flags, polling and ingestion.
Its public execution gate rejects before connection access; internal seams exist
for synthetic tests and SQL construction. Policy names and stored Verified fields
are not authentication. No production policy approval producer is added. The
existing public response remains availability=unavailable,
reason=match_coverage_unverified, results=null.

The query adds no cache. Future cached results must bind snapshot, checkpoint,
generation and approved policy, expire no later than coverage, and observe adverse
evidence invalidation. A single SQL statement is the intended consistency boundary;
offline tests do not establish PostgreSQL transaction isolation or invalidation
visibility.

## Runtime requirements and exact next step

Priority 4 is the next step, only after explicit runtime access and migration
generation/application approvals. Independently establish the disposable target,
actual migration baseline/history, reviewed schema bundle and least-privilege
roles. Then verify real constraints, concurrent writers, generation fencing,
publication/invalidation visibility, rollback and uncertain commit recovery, query
execution/order/plans and cache coherence. No part of Priority 4 is performed or
authorized by this document. Live capture/manual ingestion is Priority 5; public
activation remains a later separate approval.

## Verification and independent reviews

Verification on 2026-10-28:

| Check | Result |
| --- | --- |
| `dotnet test tests/SportStats.UnitTests/SportStats.UnitTests.csproj --no-restore` | 1,753 passed; zero failed/skipped |
| `dotnet test tests/SportStats.IntegrationTests/SportStats.IntegrationTests.csproj --no-restore --filter 'Category!=PostgreSQLLive'` | 331 passed; zero failed/skipped; live classes excluded |
| `dotnet build SportStats.slnx --configuration Release --no-restore` | Succeeded; zero warnings/errors |

The 85 new unit cases exercise synthetic exact checkpoint/scope/generation and
immutable membership boundaries, retained version eligibility, malformed finished
fields, cutoff/expiry/invalidation, correction rejection, verified zero through
five results, W/D/L, deterministic ordering, bounded materialization, cancellation,
parameterization and connection-rejecting query construction. The new integration
case verifies no reader DI registration and the unchanged public response.
Existing HTTP integration tests verify the JSON contract. Existing calculator
tests cover selection from more than five candidates. Reader SQL construction
tests assert ranking and top-five placement; they do not execute ranking offline.

Backend, Database, Performance, Security and QA independently reviewed the
implementation and reported no remaining blocking finding in the disabled scope.
The Backend reviewer was separate from the implementation author. The pure
checkpoint/version helper predicates duplicate SQL guards for synthetic tests;
those tests do not execute or prove the SQL predicates. Review fixes included direct scope
checks, version policy/fixture-scope consistency, baseline pointer binding and
conservative historical adverse-evidence rejection.

Only these four new files belong to Priority 3:

- `src/SportStats.Infrastructure/Persistence/Standings/EfRecentFormReader.cs`
- `tests/SportStats.UnitTests/RecentFormReaderTests.cs`
- `tests/SportStats.IntegrationTests/RecentFormReaderBoundaryTests.cs`
- `docs/recent-form-priority-3-reader.md`

No existing tracked or untracked work was reverted. No PostgreSQL connection,
provider request, migration generation/application, ingestion/public activation,
frontend change, deployment, commit/push, private configuration/credential
inspection or OS security/permission change occurred. Priority 4 was not started.
Offline tests are not evidence of PostgreSQL execution plans, UUID ordering,
performance, isolation or durable correctness.
