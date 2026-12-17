# Recent Form Priority 5, P5-9: show the trial data locally

Date: 2026-12-16. Status 2026-12-17: **parts A and B were run once and passed; both approvals are used up.** The result is in the "P5-9 record" of the plan. The text below is
kept as it was used. Known correction for a later run: on Windows use `npm.cmd` in B4. Scripts 5 and 6 have not been run. The plan is in
`docs/recent-form-priority-5-controlled-capture-plan.md`, "P5-9 plan".

You run every step yourself. The Tech Lead connects to nothing. There is no provider request and no write to any table.

## Decisions (user, 2026-12-16)

| Decision | Answer | What it means here |
| --- | --- | --- |
| D-P5-9-1 | (a) | A new role `sportstats_trial_api`: SELECT on 7 tables of `sportstats_ingest_trial`, and no other grant |
| D-P5-9-2 | (b) | The connection is a variable that exists only in the PowerShell session that runs the API. No user secrets |
| D-P5-9-3 | (a) | No merge. API from `complete-standings`, frontend from `phase/03-frontend`, with a small committed dev proxy |

## What needs approval

The proxy change is approved and committed. Still open, each with its own approval:
1. **Part A:** creating the role, its grants and its password. These are permanent changes to the local cluster.
2. **Part B:** running the API and the frontend on the trial data.

The rollback scripts are not part of these approvals.

## The scripts

| # | File in `docs/sql` | Writes | SHA-256 |
| --- | --- | --- | --- |
| 1 | `p5-9-api-role-create.sql` | the role | `47b946f010c4e460a4b26c3390c584aea9ab9a7b1884bb5a5826a5553189fb49` |
| 2 | `p5-9-api-grants-provision.sql` | 10 grants on the trial database | `efffbcd753131273e92bd4cbcf143b10cd8361c8e2cbf6bc9d9b73eff57563a0` |
| 3 | `p5-9-api-grants-contract.sql` | nothing | `700feb422491ce96633fd0e0f9a58d4cf244979685abca4abd7808741e748ed5` |
| 4 | `p5-9-sportstats-test-isolation-contract.sql` | nothing | `ac6c04f271c1f2372649c3e4947c29524b16f709079d46b5f82a67f4311d1f57` |
| 5 | `p5-9-api-grants-rollback.sql` | removes the grants; separate approval | `5678c427189b22ea4fc386f27357aeccaf38990b981dc1388ea6ab7cf4af935e` |
| 6 | `p5-9-api-role-drop.sql` | drops the role; separate approval | `d0c04c99ac6cd17da9176f41cc9dfd787ebf670fe2d04fe8b67e93d9807af4d5` |

- **Script 4 is contract 14 for three roles, in a new file.** The plan spoke of a revised contract 14. The old file stays as it is, because the P5-2 runbook pins its
  hash, and it is the right one again once the new role is dropped. Row 10 is stricter than before: only `sportstats_ingest` may hold anything on the probe.
- Contract 10 (`p5-grants-contract.sql`) is unchanged. It looks only at the two older roles, so it must still show 60 of 60.
- **The accepted risk R9 now covers a third role.** Through PUBLIC, `sportstats_trial_api` can also connect to `sportstats_test`, `postgres` and `template1`, create
  temporary tables in `sportstats_test`, and create large objects in any database it can connect to, the trial database included. It can read no table outside its 7.
  Script 4 checks that it holds and owns nothing on `sportstats_test`.
- **R12 covers it too.** From inside the container the role can log in without a password, before and after A6. Anyone who can do that can already log in as the superuser.
  From Windows a password is required (`scram-sha-256`, recorded on 2026-12-14), so until A6 the role cannot be used from there. If the container or its login rules have
  changed since P5-2, stop and repeat step 0.5 of the P5-2 runbook before A3.
- **None of the SQL has ever been executed.** It was checked by reading only; see "Review".

## The proxy change (`phase/03-frontend`, `frontend/vite.config.ts`)

```diff
   plugins: [react()],
+  // Development only: same-origin /api requests go to the local SportStats API, so it needs no CORS.
+  server: { proxy: { '/api': 'http://127.0.0.1:5080' } },
+  // `vite preview` would inherit server.proxy; keep the proxy out of it.
+  preview: { proxy: {} },
   test: { environment: 'jsdom', setupFiles: ['./src/tests/setup.ts'], clearMocks: true },
```

Committed as `e3b5066de76b6d94cf7bd1e2e4220fb6e6031c12`. Typecheck, lint, build and 104 tests pass in that worktree. In a temporary copy with a stand-in API, `/api` was
forwarded by the dev server and not by `vite preview`, and the build output does not contain the address. With no API running, `/api` answers 500, which the app shows as an error, not as demo data.

## Stop rule

Any output that differs from the expected output means stop. Do not change or repair anything. Run the cleanup of that part (A7 or B5), then paste what you see, with your
user name and home path replaced by `<home>`. After a stop in part A, a role or grants may already exist. That is safe to leave; removing them needs its own approval.

**Never rerun A3 or A4 after `exit=0`:** the scripts refuse a second run. To go on after a stop, run A1 and A2 again, then the step that the Tech Lead names.

**Everything you paste:** replace your user name and home path with `<home>`. Build output contains them.

## Part A: the role

One normal PowerShell window, from the worktree root (`.local/complete-standings`).

### A1. Preconditions

```powershell
git rev-parse HEAD
git status --short
docker inspect -f '{{.State.Running}}' sportstats-pg-test
```

Expected: the HEAD hash that the Tech Lead gives you; nothing; `true`.

### A2. Check the hashes and copy the files

```powershell
$files = [ordered]@{
  'p5-9-api-role-create.sql' = '47b946f010c4e460a4b26c3390c584aea9ab9a7b1884bb5a5826a5553189fb49'
  'p5-9-api-grants-provision.sql' = 'efffbcd753131273e92bd4cbcf143b10cd8361c8e2cbf6bc9d9b73eff57563a0'
  'p5-9-api-grants-contract.sql' = '700feb422491ce96633fd0e0f9a58d4cf244979685abca4abd7808741e748ed5'
  'p5-9-sportstats-test-isolation-contract.sql' = 'ac6c04f271c1f2372649c3e4947c29524b16f709079d46b5f82a67f4311d1f57'
  'p5-grants-contract.sql' = 'c9b37b21e66deb10cfe6c5616f1c9ff779aba54e9c9a73e033ea307631e410a1'
  'postgres-test-app-canonical-grants-contract.sql' = '293a9363ad1f220ee53159afb98464e7cebf25e4eecfed3a0c7a03ac1e81056b'
}
docker exec sportstats-pg-test mkdir -p /tmp/p5
foreach ($n in $files.Keys) {
    $h = $files[$n]
    (Get-FileHash -LiteralPath "docs\sql\$n" -Algorithm SHA256).Hash.ToLowerInvariant() -eq $h
    docker cp "docs\sql\$n" "sportstats-pg-test:/tmp/p5/$n"
    docker exec sportstats-pg-test sh -c "echo '$h  /tmp/p5/$n' | sha256sum -c -"
}
function Invoke-P5Contract($db, $file) {
    "contract=$file db=$db" | Tee-Object -FilePath .local/p5-9-contracts.txt -Append
    docker exec -i sportstats-pg-test psql -U sportstats_test -d $db -X -q -t -A -F '|' -v ON_ERROR_STOP=1 -c 'BEGIN TRANSACTION READ ONLY' -c 'SET LOCAL search_path = pg_catalog' -c 'SET LOCAL standard_conforming_strings = on' -c "SET LOCAL lock_timeout = '5s'" -c "SET LOCAL statement_timeout = '60s'" -f "/tmp/p5/$file" -c 'ROLLBACK' | Tee-Object -FilePath .local/p5-9-contracts.txt -Append
    "exit=$LASTEXITCODE" | Tee-Object -FilePath .local/p5-9-contracts.txt -Append
}
```

Expected: six times `True` and `/tmp/p5/<name>: OK`. `docker cp` may also print a line about the copy. The last part only defines a helper and prints nothing.

### A3. Create the role (writes)

```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d postgres -X -q -v ON_ERROR_STOP=1 -f /tmp/p5/p5-9-api-role-create.sql
"exit=$LASTEXITCODE"
```

Expected: only `exit=0`. Then:

```powershell
Invoke-P5Contract sportstats_test p5-9-sportstats-test-isolation-contract.sql
```

Expected: rows `1|` to `10|` with `|PASS|`, `99|OVERALL|PASS|...`, `exit=0`.

### A4. Grant (writes)

```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d sportstats_ingest_trial -X -q -v ON_ERROR_STOP=1 -f /tmp/p5/p5-9-api-grants-provision.sql
"exit=$LASTEXITCODE"
```

Expected: only `exit=0`.

### A5. The four contracts

```powershell
Invoke-P5Contract sportstats_ingest_trial p5-9-api-grants-contract.sql
Invoke-P5Contract sportstats_ingest_trial p5-grants-contract.sql
Invoke-P5Contract sportstats_test p5-9-sportstats-test-isolation-contract.sql
Invoke-P5Contract sportstats_test postgres-test-app-canonical-grants-contract.sql
```

Expected, each ending with `exit=0`:
1. rows 1 to 12 `PASS`, row 10 with `observed=10 missing= extra=`, `99|OVERALL|PASS`;
2. rows 1 to 16 `PASS`, row 12 with `observed=60 expected=60`, `99|OVERALL|PASS`;
3. rows 1 to 10 `PASS`, `99|OVERALL|PASS`;
4. rows 1 to 14 `t`, `99|OVERALL|t`.

### A6. Set the password

First a read-only check that the server does not log statements:

```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d postgres -X -q -t -A -v ON_ERROR_STOP=1 -c 'SHOW password_encryption' -c 'SHOW log_statement' -c 'SHOW log_min_duration_statement'
```

Expected: `scram-sha-256`, `none`, `-1`. Anything else: stop.

```powershell
docker exec -it sportstats-pg-test psql -U sportstats_test -d postgres -X -v HISTFILE=/dev/null
```

At the `postgres=#` prompt, type these one at a time. Do not paste them together:

    \password sportstats_trial_api
    \q

- Type the new password only at psql's two password prompts, never at `postgres=#`. Use plain ASCII characters and a password that you use nowhere else.
- Expected: no message at all after the second entry. **Any message, for example `Passwords didn't match.`, means that no password was set:** run the `\password` line again.

### A7. Cleanup, also after a stop

```powershell
docker exec sportstats-pg-test sh -c "rm -f /tmp/p5/*.sql && rmdir /tmp/p5"
docker exec sportstats-pg-test test -e /tmp/p5
"gone=$LASTEXITCODE"
```

Expected: `gone=1`. **Stop here and tell the Tech Lead** that `.local/p5-9-contracts.txt` is ready. Part B starts after it has been read.

## Part B: look at the data

Three PowerShell windows: 1 for the API, 2 for the checks, 3 for the frontend. The connection variable exists only in window 1, and only while the API runs.

### B1. Build and check (window 1, in `.local/complete-standings`)

The build comes first, without the variable, so that no build process that stays in the background can inherit the password.

```powershell
"leftover=$(@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG|ConnectionStrings|[A-Z]+CONNSTR_|Kestrel|URLS$|AllowedHosts)').Count)"
git rev-parse HEAD
git status --short
git -C ..\phase03-frontend rev-parse HEAD
git -C ..\phase03-frontend status --short
dotnet build src/SportStats.Api/SportStats.Api.csproj -c Release
"listening=$(@(Get-NetTCPConnection -State Listen -LocalPort 5080, 5173 -ErrorAction SilentlyContinue).Count)"
"leftover=$(@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG|ConnectionStrings|[A-Z]+CONNSTR_|Kestrel|URLS$|AllowedHosts)').Count)"
```

Expected: `leftover=0` (if not, stop before the build finishes); the HEAD hash that the Tech Lead gives you and `e3b5066de76b6d94cf7bd1e2e4220fb6e6031c12`, with nothing
after each; `Build succeeded.`, `0 Warning(s)`, `0 Error(s)`; `listening=0`; `leftover=0`.

### B2. Start the API (window 1)

```powershell
try {
    $secret = $null
    for ($i = 0; $i -lt 5 -and ($null -eq $secret -or $secret.Length -eq 0); $i++) { $secret = Read-Host -AsSecureString 'sportstats_trial_api password' }
    if ($null -eq $secret -or $secret.Length -eq 0) { throw 'Empty password: the API was not started.' }
    $plain = [System.Net.NetworkCredential]::new('', $secret).Password
    $env:ConnectionStrings__SportStats = "Host=127.0.0.1;Port=55432;Database=sportstats_ingest_trial;Username=sportstats_trial_api;Maximum Pool Size=4;Enlist=false;Password='" + ($plain -replace "'", "''") + "'"
    Remove-Variable plain, secret
    dotnet run --project src/SportStats.Api --no-build -c Release --launch-profile http | Tee-Object -FilePath .local/p5-9-api-log.txt
} finally {
    # Runs even after Ctrl+C or an error: no password stays in the session.
    Remove-Item Env:ConnectionStrings__SportStats -ErrorAction SilentlyContinue
    Remove-Variable plain, secret -ErrorAction SilentlyContinue
}
```

- Paste the whole block at once. If no password prompt appears, press Enter **once**. An empty answer only makes the block ask again, up to five times.
- **Look at the screen before you type.** Type the password only when the last line is the password prompt, never at `PS>`.
- If you did type it at `PS>`: stop, set a new password with A6 (a repeat for this reason is part of the part A approval), and remove that line from your PowerShell history
  yourself. Do not paste it anywhere.
- Expected: exactly one `Now listening on` line, with `http://localhost:5080`, and `Hosting environment: Development`. Another address means stop. The window then stays
  busy. Leave it open.
- The variable takes precedence over user secrets, so a connection stored there is not used. Other shared user secrets are still loaded, because this is Development mode;
  no API endpoint calls the provider.
- The log shows SQL text, request paths and the content root, which contains your home path. On a connection error it also shows the host and database name, but not the password. **If you ever see the password in it, stop.**

### B3. Check the API (window 2, in `.local/complete-standings`)

```powershell
& {
    $ErrorActionPreference = 'Stop'
    $api = 'http://127.0.0.1:5080'
    "health: $((Invoke-RestMethod "$api/health").status)"
    $competitions = Invoke-RestMethod "$api/api/competitions?page=1&pageSize=100"
    "competitions: $(@($competitions.items).Count), code $($competitions.items[0].code), more $($competitions.hasNextPage)"
    $seasons = Invoke-RestMethod "$api/api/competitions/$($competitions.items[0].id)/seasons?page=1&pageSize=100"
    $season = $seasons.items[0]
    "seasons: $(@($seasons.items).Count), starts $("$($season.startDate)".Substring(0, 4)), more $($seasons.hasNextPage)"
    $teams = Invoke-RestMethod "$api/api/teams?page=1&pageSize=100"
    "teams: $(@($teams.items).Count), more $($teams.hasNextPage)"
    $matches380 = @(); $page = 0
    do {
        $page++
        $part = Invoke-RestMethod "$api/api/matches?seasonId=$($season.id)&page=$page&pageSize=100"
        $matches380 += @($part.items)
    } while ($part.hasNextPage -and $page -lt 10)
    $finished = @($matches380 | Where-Object status -eq 'Finished')
    $scheduled = @($matches380 | Where-Object status -eq 'Scheduled')
    "matches: $($matches380.Count) on $page pages, distinct $(@($matches380.id | Sort-Object -Unique).Count), finished $($finished.Count), scheduled $($scheduled.Count)"
    "scores: finished without $(@($finished | Where-Object { $null -eq $_.homeGoals -or $null -eq $_.awayGoals }).Count), scheduled with $(@($scheduled | Where-Object { $null -ne $_.homeGoals -or $null -ne $_.awayGoals }).Count)"
    $table = Invoke-RestMethod "$api/api/seasons/$($season.id)/standings?page=1&pageSize=100"
    $rows = @($table.items)
    "standings: $($rows.Count) rows, statistics available $(@($rows | Where-Object statisticsAvailability -eq 'available').Count)"
    "labels: points $($table.snapshot.pointsAuthority), coverage $($table.snapshot.coverage), freshness $($table.snapshot.freshness)"
    "recent form: closed $(@($rows | Where-Object { $_.recentForm.availability -eq 'unavailable' -and $_.recentForm.reason -eq 'match_coverage_unverified' -and $null -eq $_.recentForm.results }).Count) of $($rows.Count)"
} | Tee-Object -FilePath .local/p5-9-api-check.txt
```

Expected:

```text
health: Healthy
competitions: 1, code PL, more False
seasons: 1, starts 2026, more False
teams: 20, more False
matches: 380 on 4 pages, distinct 380, finished 150, scheduled 230
scores: finished without 0, scheduled with 0
standings: 20 rows, statistics available 20
labels: points unverified, coverage unverified, freshness unverified
recent form: closed 20 of 20
```

The provider's `TIMED` is `Scheduled` in the API. `health` says only that the API runs; it does not check the database.

Then check which role the API uses:

```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d postgres -X -q -t -A -F '|' -v ON_ERROR_STOP=1 -c 'BEGIN TRANSACTION READ ONLY' -c "SELECT usename, count(*) FROM pg_catalog.pg_stat_activity WHERE datname = 'sportstats_ingest_trial' AND backend_type = 'client backend' GROUP BY usename" -c 'ROLLBACK'
```

Expected: one line, `sportstats_trial_api|` and a number from 1 to 4. If it prints nothing, the pool has closed its idle connections: run B3 again, then this
line straight after it.

### B4. Start the frontend (window 3, in `.local/phase03-frontend/frontend`)

```powershell
npm run dev -- --port 5173 --strictPort
```

Open `http://127.0.0.1:5173/competitions?source=api`. Expected:
- The banner says `API` and `Saved API data · not a live feed`.
- One competition. After you choose it: one season, 20 standings rows, and matches in pages of 20.
- A saved-snapshot line with `16/12/2026` and a time at or just before `17:31`, followed by `UTC`. Points, coverage and freshness are called unverified.
- **Recent form shows a dash for every team.** That is right: the public gate is closed.

Then open `http://127.0.0.1:5173/?source=api` and pick a date with matches, for example one from the season list. Expected: the matches of that day.

Match statuses and scores are those of the capture on 16 December and never change. That is R2, not a fault.

### B5. Stop, also after a stop rule

1. Window 3: `Ctrl+C`.
2. Window 1: `Ctrl+C`. Then, as a separate paste in window 1:

```powershell
"leftover=$(@(Get-ChildItem Env: | Where-Object Name -match '^(SPORTSTATS_|FootballData|PG|ConnectionStrings|[A-Z]+CONNSTR_|Kestrel|URLS$|AllowedHosts)').Count)"
"listening=$(@(Get-NetTCPConnection -State Listen -LocalPort 5080, 5173 -ErrorAction SilentlyContinue).Count)"
```

Expected: `leftover=0` and `listening=0`. Close window 1.

If `listening` is not 0, wait 10 seconds and run the line again. If it is still not 0, close windows 1 and 3 and check once more from window 2. If that does not help,
report it; do not end other processes.

Tell the Tech Lead: the B1 output (with `<home>`), the role line of B3, what you saw in B4, and that `.local/p5-9-api-check.txt` and `.local/p5-9-api-log.txt` are ready.

Keep the pages and screenshots on this computer: they show real provider data.

## After P5-9

The Tech Lead reads the files and writes the P5-9 record for approval. The role and its grants stay until you approve their removal. Dropping the trial database is also a
separate approval.

Order of removal, each step with its own approval:
1. The API is stopped (script 5 and the database drop both refuse while it is connected).
2. Script 5, **or** the drop of the trial database. After the drop, script 5 cannot run and is not needed.
3. Script 6.
4. Only then `p5-roles-drop.sql` for the two older roles.

## Review, 2026-12-16 (asked for by the user)

Two specialists, in parallel, read-only: no database, no Docker, no file changed.

| Reviewer | Verdict |
| --- | --- |
| `database-engineer` | no blocker, no major, 6 minors. The SQL should parse and run on PostgreSQL 17; the 7 tables are exactly what the five endpoints read |
| `security-engineer` | no blocker, 1 major, 9 minors. No path found that logs the password; nothing listens beyond this computer |

**Major, fixed:** in B2 an extra Enter answered the password prompt with an empty value, the block ended, and the password could then have been typed at `PS>`, where
PowerShell stores it in a history file. The block now asks again, and the instructions are corrected. The repeated prompt was tested with a stand-in for `Read-Host`.

**Minors, corrected in this runbook:** a mistyped password in A6 and the `psql` history; R9 and R12 stated in full for the third role; `<home>` in pastes and in the log; a
wider `leftover` check, also before the build; other user secrets in Development mode; what to do if the API does not stop; the old text about the proxy and the review; the
date format in B4; the order of removal; how to go on after a stop.

**Minor, not changed (found by both):** the grants contract does not read the rights on foreign-data wrappers and foreign servers, so such a grant in the trial database would
pass. Contract 10 has the same gap. Script 2 grants nothing of the kind and refuses to run if the role already holds anything. A fix would change a reviewed file and its hash.

**Note:** Git may rewrite the files with other line endings on a new checkout. Switch no branch before the run; A2 would detect it.

**Not verified:** any execution of the SQL, the current login rules and port mapping, and the behaviour of Ctrl+C.
