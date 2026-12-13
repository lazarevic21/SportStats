# Developer provider contract validation

For time-bounded comparison without provider access, see
[offline standings-to-matches reconciliation](offline-standings-reconciliation.md).
Selected PL 2026 standings/matches modes now support explicit `--artifact-output`
to create minimal versioned observations after validation. This is opt-in and
does not store raw responses. Aggregate console summaries and the older
provider-shaped `--standings-context` input are not substitutes for the paired
versioned artifacts and their capture intervals. `--reconcile` needs no `--live`
or credentials and initializes no HTTP services.

> **Note 2026-12-13 (clarification):** "versioned" here means the reconciliation
> artifact with schema version 1 (`standings.v1.json`, `matches.v1.json`;
> `offline-standings-reconciliation.md`). The tool writes it with
> `ReconciliationArtifactCodec` (`tools/SportStats.ProviderValidation/MatchValidationRunner.cs:58-59`).
> It is not the four-state `ObservationArtifactV2` (`provider-observation-v2.md`),
> which no runner writes today. Neither artifact contains raw provider JSON, so neither
> can feed the combined writer (`recent-form-priority-5-controlled-capture-plan.md`,
> gap G1).

This console tool is separate from the API and its startup. It reads provider
responses in memory, emits sanitized aggregate summaries, and never registers a
database context or persists raw responses. Normal build and test commands do
not make provider requests.

## Explicit live execution

Provision `FootballData__ApiToken` securely in the current process environment.
Do not paste the token into command arguments or tracked files. The tool does
not print or save it.

```powershell
dotnet run --project tools/SportStats.ProviderValidation -- --live
```

Omitting `--live` makes no requests. `PL` is the default competition. Override
the identifier with `--competition BL1`, for example. The existing observation
normalizer supports PL only; another competition is reported as unsupported for
observation normalization, rather than being assigned PL identities.

The tool derives the query year from the competition response's current season.
An explicit `--year 2026` supplies a normalization assertion; it does not request
a historical season from the provider.

```powershell
dotnet run --project tools/SportStats.ProviderValidation -- --live --competition PL --compare
```

Comparison requires a second manual confirmation in the same process. Responses
are held only in memory. EOF or declining confirmation makes no second request
round. There is no polling or automatic retry.

## Request budget and output

Each observation makes at most three sequential GET requests: competition,
teams, and matches. Requests are spaced at least seven seconds apart; use
`--spacing-seconds` to increase spacing up to 300 seconds. A failure or 429 stops
the round. Retry-After is reported without automatically retrying. This pacing
does not coordinate other applications or processes sharing the account: run
only when the account's verified budget permits the requests.

Output contains aggregate field presence, status, score and identity diagnostics,
plus safely available HTTP metadata. Unknown raw status strings and raw provider
errors are not printed. No API token, authentication headers or payload captures
are written. Cancel with Ctrl+C.

One response establishes observed behavior only. A manually compared pair can
show changes, equal timestamps or regressions for that pair; it cannot prove
that `lastUpdated` is monotonic, complete or authoritative. Local retrieval time
is separate from provider timestamps and is not a provider revision.

## Offline verification

The unit suite uses fake responses and controlled delays. No credentials or
provider access are required. Live execution is a separate developer action and
must be reported separately from offline test results.

## Standings validation (one selected season)

Provision `FootballData__ApiToken` securely in the current process environment,
using the same mechanism as the existing workflow. No token command-line option,
configuration file or credential capture is supported. Optional environment
settings are `FootballData__TimeoutSeconds` (1–300, default 30) and
`FootballData__MaxResponseBytes` (1–16777216, default 4194304).

For a season starting in 2026, execute from the repository root:

```powershell
dotnet run --project tools/SportStats.ProviderValidation -- --live --standings --competition PL --season 2026
```

This command requests exactly `GET /v4/competitions/PL/standings?season=2026`.
2026 is an explicit example, not a claim that this account can access that season.
Replace it with the start year of the season you intend to validate. A refusal,
missing season or incorrect returned season is a failed observation; the tool
does not silently fall back to the current season. Supported selection years are
2000–2100 for standings. `--season` is accepted with `--standings` or `--matches`; standings mode requires PL,
rejects `--year` and `--compare`, and performs no preliminary discovery requests.
Legacy `--year` remains a normalization assertion in the original workflow.

The standings mode records the fixed provider/competition, selected year,
request path and parameters, local response retrieval timestamp, status and
allowlisted HTTP metadata. Responses remain in memory; no raw payload, team
names, unknown provider strings, authentication headers or tokens are written.
Console output is a sanitized validation summary, suitable for saving as an
artifact with normal shell output redirection if desired. No artifact file is
created automatically.

The inspector checks competition/season identity, dates, table types, stages and
groups, and requires one nonempty `TOTAL` / `REGULAR_SEASON` / null-group table.
`TOTAL` is the provider term for overall, not `OVERALL`. It records missing,
null and unexpected-type counts for rank and every required numeric statistic,
checks team identifiers, duplicate ranks/teams and arithmetic consistency.
Negative goal difference and adjusted points are permitted; points are never
recomputed as wins times three plus draws. Unknown scope values are summarized
without printing their contents. Malformed or ambiguous observations fail.

HTTP errors including 401/403/404/429 stop after one attempt without retries.
Retry-After is reported when available; execution does not reserve account quota.
Use Ctrl+C to cancel. No database services are registered or contacted.

### Documentation and authority limits

Reviewed official v4 documentation:
[Competition standings and filters](https://docs.football-data.org/general/v4/competition.html).
The documented `season` filter uses the season's start year. The provider warns
that past-season deducted points are removed and that season/matchday-filtered
tables can be compiled from matches without deductions. Do not treat a successful
historical or filtered observation as proof of official adjusted points.

Success means the observed response met this tool's structural checks. It does
not establish account-wide season availability, full competition membership,
match coverage, form chronology, freshness, ranking rules or official points
authority. Those remain separate gates before backend standings implementation.
No live standings validation was performed as part of this extension.

## Selected-season match coverage diagnostics

The new match mode is separate from the original three-request observation mode
and from standings mode. It admits only the validated PL 2026/27 profile:
competition 2021, provider season 2502, 20 teams, TOTAL regular-season ungrouped
standings context. It sends exactly one request, without preliminary discovery,
polling, retries, persistence or database services:

```powershell
Set-Location 'C:\Users\e21ni\Documents\SportStats\.local\complete-standings'
dotnet run --project tools/SportStats.ProviderValidation --configuration Release --no-restore -- --live --matches --competition PL --season 2026
```

This command is for a separately authorized execution; it has not been run.
Provision `FootballData__ApiToken` securely in the process environment beforehand,
as in the existing workflow. Never put credentials in the command or an artifact.
The request is `GET /v4/competitions/PL/matches?season=2026`; there is no status or
date filter that could hide fixtures. Timeout and maximum response bytes use the
existing bounded transport settings. A 429 reports allowlisted Retry-After
metadata and stops without retrying. Omitting `--live` makes no request.

For identity-level comparison with an already captured, validated standings
context, append:

```powershell
--standings-context 'C:\path\to\sanitized-pl-2026-standings.json'
```

The optional local file contains the provider-shaped standings object with
competition/season identities and the TOTAL/REGULAR_SEASON/null-group table:
20 rows with unique positions, team IDs and nonempty synthetic or sanitized team
names, playedGames, won, draw, lost, goalsFor, goalsAgainst, goalDifference and
points. Retain correct IDs and statistics; remove unnecessary fields, credentials
and headers. This file must already exist; the command does not fetch standings
or save raw matches. The input file is bounded to 4 MiB. Use a standings capture
with a compatible observation cutoff and record that cutoff separately.

Without this file, the tool can compare observed cardinality with the known
20-team profile but cannot verify that the identities match the earlier standings
observation. It explicitly reports that limitation. A supplied context enables
team-membership and per-team completed-statistic reconciliation; no points formula
is assumed. A mismatch fails validation and needs investigation rather than
silently dropping results.

Diagnostics validate returned competition/season and request filters, fixture
identity uniqueness, home/away relationships, UTC kickoff, regular-season scope,
status and finished full-time score usability. Real zero goals are valid;
missing/null/invalid goals are not zero. Known non-finished fixtures are excluded
from result eligibility, while unknown/unsupported states and unusable finished
results prevent a successful eligibility observation. Duplicate fixtures,
unexpected membership and partial fixture collections fail conservatively.
Output consists of allowlisted labels and bounded aggregate counts; raw strings,
team names, unknown statuses, provider errors, authentication headers and payloads
are not emitted or stored.

A successful exit means an observed response passed these structural and
reconciliation checks. Even 380 unique fixtures and matching aggregate statistics
do not certify freshness, correction/deletion handling, provider completeness,
an aligned standings cutoff or complete canonical ingestion. No coverage
checkpoint is persisted and Recent Form remains unavailable.

Public documentation reviewed for this extension:
[competition matches and season filters](https://docs.football-data.org/general/v4/competition.html#_matches)
and [match fields/status workflow](https://docs.football-data.org/general/v4/match.html).
The documented matches filter selects the season start year; resultSet count and
played describe returned matches and finished matches. These documentation facts
are separate from actual account/season observations. Only public documentation
was read; no authenticated provider request was made.

### Offline verification of match mode (2026-10-26)

- Full backend unit suite: 1,247 passed, including 73 new match inspector,
  transport, runner and option cases. Existing standings tests remain passing.
- Offline integration suite, `Category!=PostgreSQLLive` with process-local
  `SPORTSTATS_RUN_POSTGRES_TESTS=0`: 328 passed on full rerun. The initial run
  encountered the previously recorded unrelated startup/disposal race in
  `ApiStartupTests.InvalidServiceNamePreventsStartup`; both parameter cases then
  passed in isolation and the full rerun passed. No unrelated test was changed.
- Release solution build: passed with zero warnings and zero errors.
- Running the built tool with `--matches --competition PL --season 2026` and no
  `--live` refused execution before configuration or transport initialization.
- Backend/Data Integration implementation review and independent QA,
  Security/Performance review completed. Inspection uses hash sets/dictionaries,
  at most 380 matches, depth 32 and bounded input; diagnostics have a constant
  aggregate output shape. No live runtime latency or database plan is claimed.

No PostgreSQL connections, migrations, ingestion activation, frontend edits,
commits or pushes were performed. Recent Form availability is unchanged.
