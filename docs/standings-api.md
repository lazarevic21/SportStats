# Complete standings backend foundation

`GET /api/seasons/{seasonId}/standings` retains its route, rank/team fields,
page/pageSize validation, bounded lookahead and six-field response envelope.
New row and snapshot members are additive. Strict clients that reject additional
JSON properties must update their contracts.

## Supported evidence and selection

The user reports successful football-data.org v4 validation for PL, selected
start year 2026, returned provider season 2502, HTTP 200, 20 teams, exactly one
TOTAL / REGULAR_SEASON / ungrouped table and complete valid numeric statistics.
This is accepted user-reported evidence, not a new live request by this task.
Official adjustments, match coverage and freshness remain unverified.

The reader only admits snapshots matching provider football-data.org,
provider competition 2021, provider season 2502, query year 2026, table TOTAL,
scope/stage REGULAR_SEASON and null group, attached to a canonical football PL
season starting in 2026. It selects latest retrieval time then snapshot ID,
then pages rows by provider position and team ID. It never merges tables or
falls back to older rows when the selected snapshot is empty. Unsupported or
legacy snapshots with unknown source dimensions are excluded. Missing supported
snapshots return snapshot:null, items:[], hasNextPage:false as before.
Each response is snapshot-consistent; concurrent imports can change the snapshot
selected on a later page request. There is no snapshot-pinned pagination token.

## Statistics and availability

Rows add nullable played, wins, draws, losses, goalsFor, goalsAgainst,
goalDifference and points. Provider positions and points are preserved; no
universal ranking or points formula is applied. statisticsAvailability is
available, partial or unavailable according to field presence. Unknown is null,
never zero. Negative points and goal difference are supported.

recentForm is explicitly unavailable with reason match_coverage_unverified and
results:null. No matches are queried to fabricate form. Canonical match coverage,
provenance, score semantics, chronology and snapshot cutoff must be established
before enabling a latest-five calculation.

Snapshot metadata adds stage, group, providerCompetitionId, providerSeasonId and
queryYear. pointsAuthority, coverage and freshness are unverified;
providerUpdatedAtUtc is null. retrievedAtUtc is local retrieval evidence, not a
provider table-update timestamp or proof of freshness.

## Synthetic response example

This illustrative one-row page is not a provider observation; negative points
demonstrate preserving supplied adjustments without recomputing them.

```json
{
  "seasonId": "22222222-2222-2222-2222-222222222222",
  "snapshot": {
    "id": "11111111-1111-1111-1111-111111111111",
    "providerKey": "football-data.org",
    "retrievedAtUtc": "2026-10-25T18:00:00Z",
    "tableType": "TOTAL",
    "scope": "REGULAR_SEASON",
    "stage": "REGULAR_SEASON",
    "group": null,
    "providerCompetitionId": "2021",
    "providerSeasonId": "2502",
    "queryYear": 2026,
    "pointsAuthority": "unverified",
    "coverage": "unverified",
    "freshness": "unverified",
    "providerUpdatedAtUtc": null
  },
  "items": [{
    "position": 2,
    "team": { "id": "33333333-3333-3333-3333-333333333333", "name": "Synthetic FC" },
    "played": 4, "wins": 1, "draws": 1, "losses": 2,
    "goalsFor": 3, "goalsAgainst": 5, "goalDifference": -2, "points": -1,
    "statisticsAvailability": "available",
    "recentForm": { "availability": "unavailable", "reason": "match_coverage_unverified", "results": null }
  }],
  "page": 1,
  "pageSize": 1,
  "hasNextPage": true
}
```

## Persistence and operation boundary

Migration 20261025172836_CompleteStandingsStatistics adds eight nullable row
columns, five nullable snapshot dimensions and a snapshot/position/team index.
It has no defaults or legacy-data backfill. Designer and model snapshot are
included; the migration has not been applied. Deploying the new reader against
an unmigrated database is unsupported. Existing migration/deployment NO-GO gates
remain unchanged.

The new ingestion foundation is an explicit service seam, not an API import
endpoint, scheduled job or extension of the existing initial importer. Preparation
resolves existing canonical provider mappings and memberships before constructing
one complete snapshot. Persistence remains disabled pending guarded PostgreSQL
atomicity verification; the existing initial-import gate is untouched.

No database connections, migration execution, provider requests, frontend
changes, commits or pushes were performed. Runtime execution plans, write
atomicity and migration execution remain unverified. Offline query translation
and synthetic fixtures validate the foundation without establishing those claims.

Frontend integration should retain competition/season selection and pagination,
read nullable fields and availability explicitly, display unverified source/as-of
information appropriately, and show form unavailable until its coverage gate is
resolved. No client-side totals or demo substitutions should fill missing data.
