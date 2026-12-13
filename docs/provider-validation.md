# Developer provider contract validation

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
2000–2100. `--season` is only accepted with `--standings`; this mode requires PL,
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
