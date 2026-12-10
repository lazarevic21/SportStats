# Phase 1 API validation evidence

## Subsequent reconciliation evidence supplied by the user

For the offline Recent Form calculation task, the user reports that the PL
2026/27 standings-to-matches reconciliation passed: all 20 teams matched, with
zero P/W/D/L/GF/GA/GD mismatches and an observation window of approximately eight
seconds. The matched season contains 380 fixtures, including 80 FINISHED with
complete full-time scores. This supersedes the earlier reconciliation uncertainty
below for that reported observation pair only. Codex did not repeat the captures
or inspect credentials. The exact capture timestamps and underlying artifacts
are not reproduced here. Canonical ingestion completeness, current field
provenance and freshness remain unverified; successful provider reconciliation
does not authorize public Recent Form availability.

The new offline calculation component and remaining activation requirements are
documented in [Recent Form calculation](recent-form-calculation.md).

## Subsequent selected-season matches evidence supplied by the user

For the offline reconciliation task, the user reports a successful HTTP 200
season-selected PL 2026/27 matches validation: 380 fixtures, 80 FINISHED with
usable full-time scores and 300 TIMED. No duplicate fixtures, invalid participants
or inconsistent season identities were reported. This supersedes the earlier
match-field uncertainty below for that observation only. No per-team artifact,
paired standings/matches capture intervals or exact retrieval timestamps were
supplied. Cross-resource reconciliation, source freshness and complete canonical
ingestion therefore remain unverified. No new provider request was made by Codex.

The aggregate console summaries cannot recover individual team statistics or
fixture relationships after the response is discarded. The new optional
versioned sanitized export retains only the fields required to compare future
authorized captures offline; it cannot reconstruct missing historical evidence.
See [offline reconciliation](offline-standings-reconciliation.md).

## Subsequent standings evidence supplied by the user

For the complete-standings backend task, the user reports successful actual
football-data.org v4 PL validation with selected season 2026, returned season ID
2502, HTTP 200 and 20 teams. The sole supported overall table is TOTAL /
REGULAR_SEASON / ungrouped. All 20 rows have valid position, playedGames, won,
draw, lost, goalsFor, goalsAgainst, goalDifference and points, with no missing
fields, duplicate teams/positions or arithmetic failures. This supersedes the
earlier nested-standings uncertainty below only for that profile. No raw payload
or exact retrieval timestamp is supplied here; no new provider call was made.
Official adjustments, match coverage and freshness remain unverified. Other
seasons, competitions and scopes are not admitted by this backend foundation.

## Evidence source and limits

The user reports successfully executing authenticated requests manually in a Windows PowerShell session using a securely stored DPAPI-protected free API key. The key was never exposed, according to the user's report. These results are accepted as user-reported verified HTTP observations; Codex has not independently reproduced them. No raw response payloads, response headers, or execution timestamp were supplied.

Provider: football-data.org API v4. Competition tested: English Premier League (`PL`). Every request listed below returned HTTP `200` in that manual session. No additional authenticated API requests were made by Codex for this consolidation.

## Verified HTTP results (user-reported)

Paths below are relative to the provider's API base URL.

| Method and path | HTTP status | Reported observations |
| --- | --- | --- |
| `GET /v4/competitions/PL` | `200` | Competition: Premier League; code: `PL`; season: `2026-08-21` to `2027-05-30`. |
| `GET /v4/competitions/PL/teams` | `200` | Response fields: `count`, `filters`, `competition`, `season`, `teams`. Teams count: **20**. |
| `GET /v4/competitions/PL/matches` | `200` | Response fields: `filters`, `resultSet`, `competition`, `matches`. Matches count: **380**. |
| `GET /v4/competitions/PL/standings` | `200` | Response fields: `filters`, `area`, `competition`, `season`, `standings`. Standings types: `TOTAL`. |
| `GET /v4/competitions/PL/scorers` | `200` | Response fields: `count`, `filters`, `competition`, `season`, `scorers`. Scorers count: **10**. |

All five endpoints were accessible using the free key in the reported session. This establishes access to these specific requests at that time; it does not establish access to other competitions, query combinations, seasons, or subscription features. The season dates were reported for the competition endpoint and are not independently confirmed for the other responses.

## Unverified details and assumptions

The reported field lists describe top-level response fields only. Detailed nested response fields, their data types, nullability, identifiers, relationships, and completeness have **not yet been verified**. In particular, match scores, statuses, kickoff timestamps, team details, and individual standings rows cannot be treated as validated contracts from this summary.

Historical data and season-selection behavior have **not yet been verified**. The reported 380 matches do not establish historical match availability, played-result coverage, or correctness of every fixture.

Player statistics have **not yet been verified**. Access to a scorers response with 10 entries does not establish which nested player or scoring fields are available, whether the list is complete, or access to player profiles, squads, lineups, assists, or advanced statistics.

Update frequency and data delay have **not yet been verified**. This evidence contains no repeated observations, freshness comparison, or measured synchronization interval. Exact request quotas, rate-limit headers, throttling behavior, and error response contracts were also not validated.

The repository README identifies backend-only provider access, caching, background synchronization, and delayed results as the planned approach. Those are project requirements and architecture decisions, not observations established by these HTTP results. Any provider documentation claims about schemas, historical coverage, statistics, quotas, or update schedules remain documentation-based assumptions until checked against the applicable free plan and actual responses. No provider documentation was newly consulted during this consolidation.

## Future QA checklist (not executed)

Standings inspection tooling is now prepared with an explicit selected-season
mode; see [provider validation](provider-validation.md#standings-validation-one-selected-season).
This tooling and its synthetic offline tests do not add actual-response evidence.
The nested standings contract and official-points authority remain unverified
until a sanitized observation is obtained and assessed. The provider's public v4
documentation also warns that historical/filtered standings may omit deductions.

After authorization for further validation or Phase 2 work:

- Record execution time, endpoint parameters, HTTP status, and sanitized evidence without retaining credentials or authentication headers.
- Inspect representative nested payloads for all five endpoints; record observed fields, types, optional values, IDs, and collection behavior before finalizing C# contracts.
- Validate explicitly selected historical seasons and distinguish an inaccessible season from an empty successful response.
- Inspect scorer entries and separately evaluate player-related endpoints and features; keep unsupported statistics outside the guaranteed V1 scope.
- Compare repeated observations with provider timestamps and known changes to measure freshness and delay; do not infer a cadence from a single successful request.
- Confirm applicable free-plan quota documentation and observable headers. Test throttling and retry behavior through mocks before considering any authorized provider-side checks.
- During backend implementation, test deserialization of sanitized fixtures, optional or unknown fields, empty responses, cache expiration and stale responses, and handling of `401`, `403`, `429`, timeouts, and server errors.

This checklist records future work only. No backend implementation, automated API validation, or Phase 2 execution is part of this documentation change.
