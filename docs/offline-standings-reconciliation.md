# Offline PL 2026/27 standings-to-matches reconciliation

Worktree: `.local/complete-standings`. This developer-only workflow compares
versioned sanitized observations without initializing provider configuration,
credentials, HTTP services or database services. It never changes API availability
or canonical data. Recent Form remains unavailable.

## Evidence and the smallest artifact extension

The user reports HTTP 200 for standings (20 teams, complete numeric statistics)
and season-selected matches (380 fixtures: 80 FINISHED with usable full-time
scores, 300 TIMED). These are user-reported observations, not requests executed
during this change. No paired per-team captures or exact observation intervals
were supplied, so actual reconciliation has not been performed.

Existing console summaries deliberately discard individual team and match
fields. The earlier optional provider-shaped `--standings-context` input has no
paired capture-time contract. Neither is sufficient for repeatable offline
reconciliation, and aggregate counts cannot reconstruct those missing fields.

The extension is opt-in `--artifact-output` for the existing selected-season
standings and matches modes. Each mode projects its already validated in-memory
response into a minimal schema and creates one new local file. It does not save
the original JSON. Files are not produced unless explicitly requested; existing
files are never overwritten. Old summary files are not version-1 artifacts.

## Version-1 artifact contract

Both artifact kinds bind the provider `football-data.org`, competition PL/2021,
query year 2026, provider season 2502, matching season start/end dates, TOTAL /
REGULAR_SEASON / null group, schema version and artifact kind. They retain UTC
request-start and retrieval timestamps plus the optional allowlisted HTTP Date.

- A standings artifact retains exactly 20 rows: numeric team ID, official
  position, played, wins, draws, losses, goals for, goals against, goal difference
  and provider-supplied points.
- A matches artifact retains fixture ID, home/away numeric IDs, UTC kickoff,
  allowlisted status, regular-season scope, regular-duration evidence and nullable
  full-time goals, together with reported fixture and finished counts. Valid
  exports contain all 380 fixtures. Missing/null non-finished scores remain null;
  finished scores must be complete nonnegative integers. Real zeroes remain zero.
- Team names, arbitrary provider strings, URLs, authentication headers, tokens,
  raw errors and unrelated response fields are excluded. Non-finished unknown
  duration strings are reduced to null; they cannot leak into the file.

Parsing rejects duplicate or unknown JSON properties, unsupported versions,
wrong field types, absent required fields, untrusted labels and invalid identity,
scope or eligible-score metadata. Input is UTF-8, limited to 4 MiB per artifact
and JSON depth 32. Input/output paths must be local; network/device namespaces
are rejected. Export validates the complete projection before opening a
create-new destination. Cancellation or disk failure during writing can leave an
incomplete file; parsing will reject it. Use a new output filename for a later
authorized capture, without editing timestamps or filling in missing evidence.

These files are untrusted local evidence, not signed provider attestations.
Schema validity does not prove authenticity or prevent deliberate alteration.

## Observation-time policy

The fixed maximum comparison window is **300 seconds, inclusive**:

`max(standings.retrievedAtUtc, matches.retrievedAtUtc)` minus
`min(standings.requestStartedAtUtc, matches.requestStartedAtUtc)` must be at most
five minutes. This includes both request durations, not just the gap between
completion timestamps. Both start/end pairs must be ordered; every timestamp
must explicitly use UTC (`Z` or zero offset). If present, each HTTP Date must be
within five minutes of its retrieval timestamp. A FINISHED match cannot kick off
after its matches observation was retrieved.

An invalid timestamp, incompatible season interval or wider capture window
prevents safe comparison. The runner reports failure and skips statistical
reconciliation for incompatible observation windows/season dates. Historical
captures can be compared when their own intervals meet this rule; their age is
not silently treated as current freshness. File modification times are never
substituted for capture metadata.

Five minutes is a conservative local comparison policy, not a provider guarantee.
HTTP Date is transport metadata, not a source revision. Near-simultaneous captures
can still straddle a result update, correction or delayed provider refresh. A
passing comparison does not prove atomicity, freshness or canonical ingestion.

## Reconciliation rules and output

Both observations must match the admitted competition, season and scope. Check
20 unique standings teams and positions, unique fixture IDs and unique directed
home/away pairs, valid distinct participants, 380 fixtures across those same 20
teams, and agreement between reported/observed fixture and FINISHED counts.
Duplicate matches, absent/unexpected teams, incomplete fixture collections,
unsupported statuses, missing eligible scores and invalid provenance fail safely.

Only explicit FINISHED regular-duration league matches with complete full-time
scores contribute. Known scheduled/timed, live/paused, postponed, cancelled and
suspended matches are excluded. Unknown, awarded or abandoned states are not
silently mapped to FINISHED. For each team, calculate P/W/D/L/GF/GA from its own
home/away perspective and GD as GF minus GA, using wide integer totals. Compare
all seven fields independently with that team's standings row. Also check row
arithmetic and detect duplicate ranks/teams. Positions and points are retained
unchanged; no ranking algorithm or universal `points = 3*wins + draws` rule is
imposed. Negative adjusted points are valid evidence.

Diagnostics are bounded aggregate counts per mismatch field and identity error,
with explicit comparison status. Exit 0 means these two observations reconcile;
exit 1 means invalid/incompatible input or a mismatch; exit 2 means invalid CLI
options. Ctrl+C returns 130 through the command entry point. Every result keeps
`recentForm=unavailable` and `canonicalCoverage=unverified`.

## Safe procedure

The capture commands below are for **separate live authorization** and were not
executed in this review. Use a normal PowerShell session with the existing token
already provisioned securely as `FootballData__ApiToken`. Do not print, enumerate,
copy or inspect its value. Check the account's remaining quota separately and
avoid concurrent callers sharing the account. Choose a quiet period when results
are not changing. There is no account-wide quota reservation or automatic retry.

Ordinary permission to read/execute .NET and the built tool, create/write/read
files in the local worktree, and make the two authorized HTTPS requests is enough.
Administrator privileges, OS permission changes and database access are not
needed. The output directory inherits existing filesystem permissions; this
review did not inspect private ACLs. A harmless empty-file probe below verifies
create/read/write access without printing permissions or configuration.

### Prepare before starting the observation clock

The exact destination is
`C:\Users\e21ni\Documents\SportStats\.local\complete-standings\.local\provider-observations\<run-id>\`.
Files are `standings.v1.json` and `matches.v1.json`. A fresh run directory avoids
overwriting prior evidence. `.local/` is ignored by the worktree's own
`.gitignore`; the formerly documented root `/observations/` is now ignored too.
The checks below verify both intended files are ignored and not already tracked.
Git ignore rules protect ordinary `git add`; they cannot prevent intentional
`git add -f` or copying files to an unignored location. Never stage captures.

Run this preparation block in the same session used for the next blocks:

```powershell
$ErrorActionPreference = 'Stop'
Set-Location 'C:\Users\e21ni\Documents\SportStats\.local\complete-standings'
dotnet build tools/SportStats.ProviderValidation --configuration Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Build failed; no capture is authorized by this procedure.' }

$tool = Join-Path (Get-Location).Path 'tools\SportStats.ProviderValidation\bin\Release\net10.0\SportStats.ProviderValidation.dll'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ') + '-' + [Guid]::NewGuid().ToString('N')
$captureDirectory = Join-Path (Get-Location).Path ('.local\provider-observations\' + $runId)
$null = New-Item -ItemType Directory -Path $captureDirectory
$standingsArtifact = Join-Path $captureDirectory 'standings.v1.json'
$matchesArtifact = Join-Path $captureDirectory 'matches.v1.json'
foreach ($artifactPath in @($standingsArtifact, $matchesArtifact)) {
    git check-ignore -q -- $artifactPath
    if ($LASTEXITCODE -ne 0) { throw 'Artifact path is not ignored; stop before requests.' }
}
$trackedArtifacts = @(git ls-files -- $standingsArtifact $matchesArtifact)
if ($LASTEXITCODE -ne 0 -or $trackedArtifacts.Count -ne 0) { throw 'Artifact paths must be untracked.' }

$probePath = Join-Path $captureDirectory '.permission-probe'
$probeCreated = $false
try {
    $probeStream = [IO.File]::Open($probePath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    $probeCreated = $true
    $probeStream.Dispose()
    $null = [IO.File]::ReadAllBytes($probePath)
} catch {
    throw 'Artifact directory access check failed; stop before requests.'
} finally {
    if ($probeCreated) { [IO.File]::Delete($probePath) }
}

# These non-secret process-local settings avoid inspecting existing configuration.
$env:FootballData__TimeoutSeconds = '30'
$env:FootballData__MaxResponseBytes = '4194304'
Write-Output 'Preflight passed: local artifacts are ignored, untracked and writable.'
```

No token is read by this preparation block and it sends no provider requests.
The two HTTP deadlines are now 30 seconds each, with a seven-second manual pause:
about 67 seconds of HTTP deadlines and waiting, plus startup/inspection/export
overhead. This fits the 300-second policy under ordinary conditions but is not a
wall-clock guarantee. A conservative 240-second check below leaves a minute
before starting the second process. The actual artifact intervals checked by
offline reconciliation remain authoritative. Do not pause for manual work
between captures or override timestamps to make an old pair comparable.

### Capture standings, then matches

Run only after separate authorization for the two read-only requests:

```powershell
$captureClock = [Diagnostics.Stopwatch]::StartNew()
dotnet $tool --live --standings --competition PL --season 2026 --artifact-output $standingsArtifact
if ($LASTEXITCODE -ne 0) { throw 'Standings capture failed; stop. Do not send the matches request.' }

Start-Sleep -Seconds 7
if ($captureClock.Elapsed.TotalSeconds -gt 240) { throw 'Too little observation-window headroom; stop without the second request.' }
dotnet $tool --live --matches --competition PL --season 2026 --artifact-output $matchesArtifact
if ($LASTEXITCODE -ne 0) { throw 'Matches capture failed; stop and inspect sanitized diagnostics.' }
```

Each command sends exactly one GET with `season=2026`, without preliminary
discovery, polling or automatic retries. The selected modes do not enforce
inter-process spacing themselves; do not remove the seven-second pause. Quota
may require a longer delay; if that cannot fit the observation window, stop and
arrange a later authorized capture. A 401/403/404/429, 5xx, timeout, network error,
oversized/malformed response, invalid scope or incomplete eligible observation
fails without producing a successful artifact. A 429 reports sanitized
Retry-After metadata without sleeping/retrying automatically. Do not automatically
recapture on any failure. Existing files are never overwritten; a failed write
may leave an invalid partial artifact that must not be used as evidence.

Capture success requires exit 0 and the respective allowlisted line:

```text
artifact: sanitized standings observation written to a new file; raw payload and credentials excluded.
artifact: sanitized match observation written to a new file; raw payload and credentials excluded.
```

Responses stay in memory; the only saved observations are the minimal version-1
projections. Private environment/configuration values and raw HTTP content are
never serialized. Retained football IDs/statistics/fixture times are necessary
for reconciliation; names, player details and personal local information are not.
Do not enable tracing, dump HTTP headers, redirect raw payloads or take process
memory dumps during capture. The tool disables HTTP loggers, header logging,
redirects and cookies; it cannot control external process-monitoring software.

### Reconcile offline

```powershell
dotnet $tool --reconcile --standings-artifact $standingsArtifact --matches-artifact $matchesArtifact
if ($LASTEXITCODE -ne 0) { throw 'Reconciliation failed; do not enable Recent Form.' }
```

For a later offline-only session, build the tool as above and assign
`$standingsArtifact` and `$matchesArtifact` to the existing files from the same
run directory. No token or live authorization is needed. Do not add `--live`,
`--season` or `--standings-context`; mixed modes are rejected. The legacy
`--standings-context` option expects provider-shaped JSON, not these artifacts.

Successful reconciliation requires **exit 0** plus these aggregate diagnostics:

| Diagnostic | Required value |
| --- | --- |
| observation | `comparable=True`, `seasonIdentityMatches=True`, `actualWindowSeconds <= 300` |
| identity | `standingsTeams=20`, `matchTeams=20`, every missing/unexpected/duplicate/inconsistent count zero |
| matches | `observed=380`, `reported=380`, `finished=reportedPlayed`, `fixtureShapeMatches=True` |
| statistics | all seven `*Mismatches=0` fields |
| reconciliation | `passed=True`, `comparable=True` |

The earlier 80 FINISHED / 300 TIMED split is reported evidence, not a frozen
acceptance condition: a later valid capture can have more completed matches.
Expected final status, even after a pass:

```text
reconciliation: passed=True; comparable=True; recentForm=unavailable; canonicalCoverage=unverified.
```

The actual final line also contains the limitations sentence. Never infer
success from one count or `structurallyValid=True` alone. Investigate
discrepancies; do not edit artifacts to force a pass. Even a successful actual
comparison leaves authenticity, source freshness, canonical match provenance,
durable ingestion coverage, corrections/deletions and standings-compatible read
cutoffs as separate requirements before Recent Form can be enabled. No ingestion
or persistence gate is changed by this tooling.

## Verification and reviews (2026-10-26)

- Full backend unit suite: 1,349 passed, zero failed. This includes 68 new
  reconciliation cases and 34 new command/export cases using synthetic evidence.
- Offline integration suite with `Category!=PostgreSQLLive` and process-local
  `SPORTSTATS_RUN_POSTGRES_TESTS=0`: 328 passed, zero failed.
- Release solution build: passed with zero warnings and zero errors.
- Release CLI smoke check using temporary synthetic version-1 artifacts:
  380 fixtures / 80 FINISHED / 300 TIMED reconciled with all seven mismatch counts
  zero. Moving the second capture outside the window failed before statistics
  were compared. Temporary files were removed. No provider credentials or
  network/database services were needed.
- Backend/Data Integration implementation review and independent Security,
  Performance and QA review completed without remaining material blockers.
  Hash sets and dictionaries bound work to the 380 fixtures and 20 teams; no
  database execution-plan or provider latency claims follow from these tests.
- Whitespace checks passed. Actual observations were not reconciled: paired
  detailed artifacts and capture times have not been supplied.

No provider requests, PostgreSQL access, migrations, ingestion activation,
frontend modifications, commits or pushes were performed. Existing unrelated
uncommitted changes were preserved.

### Capture-procedure review (2026-10-26)

The exact CLI/export code and all three procedure PowerShell blocks were checked
again. All blocks passed PowerShell parser validation without executing the
capture commands. The 102 focused reconciliation and command/export unit cases
passed. Git checks confirmed both recommended `.local/provider-observations/`
paths and legacy root `/observations/` paths are ignored and contain no tracked
artifacts. An empty temporary probe confirmed create/write/read access to the
recommended parent directory and was removed; no private ACL or configuration
was inspected. Independent Security and Data Integration/QA reviews found no
material corrections. Only this procedure document and `.gitignore` changed in
the procedure-review task; all other existing changes were preserved.

No actual API token value, private OS configuration, raw provider payload or
live service was inspected. Captures, reconciliation of actual observations,
database operations, migrations, ingestion, deployment, commits and pushes were
not executed. The five-minute fit remains conditional on runtime overhead and
account quota; the tool's actual capture-interval validation is authoritative.
