# Priority 5, P5-2 operator runbook

Date: 2026-12-14. Plan: `docs/recent-form-priority-5-controlled-capture-plan.md` ("P5-1 record" for the scripts
and hashes, "P5-1 addendum, 2026-12-13" for the answers this runbook implements). Status: written, not yet run.

You run every step yourself, in Windows PowerShell, one step at a time, from the worktree root
`<home>\Documents\SportStats\.local\complete-standings`. Nobody else runs anything. After each step, paste what the
step asks for and wait for the Tech Lead's go before the next step.

> **STOP RULE (applies to every step)**
>
> Stop on any of these: unexpected output, any `FAIL` or `f` in a contract, a non-zero exit code where 0 is
> expected, a hash check that is not `True` or `OK`, a password prompt you did not expect, or anything you do not
> understand.
>
> Then: **do not retry, do not run the next step, do not try to fix it.** Paste the full output (sanitized as below)
> and wait.
>
> Special cases, from the P5-1 addendum:
> - Step 0 finds no `postgres` database: P5-2 stops (O3). There is no workaround.
> - A create script (steps 1, 2) fails after `CREATE DATABASE` succeeded, or a migration (steps 3, 4) fails: stop.
>   Run nothing else on that database. Drop and recreate are separate, reviewed and approved steps (O4).
> - Any `FAIL` in contract 10 or 14 stops P5-2 (O1).

**Sanitizing what you paste.** Replace your user name and home path with `<home>` (for example in the PowerShell
prompt). Never paste a password, a connection string, an environment-variable value, an IP address or a file path
from the server. Nothing in this runbook asks you to type a password except step 8, and there only at psql's own
prompt.

## How every step connects

You connect as `sportstats_test` the way you already do, with `docker exec` and psql inside the container:

    docker exec -i sportstats-pg-test psql -U sportstats_test -d <db> -X -v ON_ERROR_STOP=1 ...

This runbook adds only `-q` (no command tags), and for read-only contracts `-t -A -F '|'`. It assumes that this
route does not ask for a password, which is how the earlier phases ran. Step 0 shows which login rule this route
uses. If psql ever asks for a password, or fails with "no password supplied" or "password authentication failed",
stop: your route differs from this runbook. Then tell me how you connect, but not the password.

psql exit codes: `0` success; `1` fatal error (for example a file not found); `2` connection failed; `3` an SQL
error stopped the script (`ON_ERROR_STOP`). Read the exit code with `$LASTEXITCODE` straight after the command.

## Procedures used by the steps

### Procedure S: check a file and copy it into the container

Each step names the values for `$f` (path on the host), `$n` (file name in the container) and `$h` (the full SHA-256
from the P5-1 record). Set them exactly as the step shows, then run:

```powershell
(Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLowerInvariant() -eq $h
docker exec sportstats-pg-test mkdir -p /tmp/p5
docker cp $f "sportstats-pg-test:/tmp/p5/$n"
docker exec sportstats-pg-test sh -c "echo '$h  /tmp/p5/$n' | sha256sum -c -"
$LASTEXITCODE
```

Expected, in this order: `True`; then `/tmp/p5/<name>: OK`; then `0`. Anything else: stop.
Notes:
- `mkdir` and `docker cp` print nothing when they succeed.
- `core.autocrlf` is `true` in this repository. If Git ever rewrote a file with CRLF line endings, the host check
  prints `False`. That is a stop, not something to fix by hand.
- The files are copied as bytes. Nothing is piped through PowerShell, so the encoding cannot change.

### Procedure C: remove the files from the container

```powershell
docker exec sportstats-pg-test sh -c "rm -f /tmp/p5/*.sql && rmdir /tmp/p5"
$LASTEXITCODE
docker exec sportstats-pg-test test -e /tmp/p5
$LASTEXITCODE
```

Expected: `0`, then `1` (the folder no longer exists). Run it at the end of every step, **including after a stop**,
unless I ask you to keep the files for diagnosis.

### Procedure R: the read-only wrapper for contracts

Contracts run inside `BEGIN TRANSACTION READ ONLY ... ROLLBACK` in one psql session. psql runs the `-c` and `-f`
options in order, in the same session, and stops at the first error. Template (the step gives `<db>` and the file):

```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d <db> -X -q -t -A -F '|' -v ON_ERROR_STOP=1 -c 'BEGIN TRANSACTION READ ONLY' -c 'SET LOCAL search_path = pg_catalog' -c 'SET LOCAL standard_conforming_strings = on' -c "SET LOCAL lock_timeout = '5s'" -c "SET LOCAL statement_timeout = '60s'" -f /tmp/p5/<file> -c 'ROLLBACK'
$LASTEXITCODE
```

## Hashes used (full values from the P5-1 record; P4-2 and F3 values from their plans)

| File on the host | SHA-256 |
| --- | --- |
| `docs\sql\p5-trial-database-create.sql` | `8d08b24c9018f85db70eb4ec8dc0e31b25b61f95b112167c3c53ac9e9aa75ce2` |
| `docs\sql\p5-probe-database-create.sql` | `d63920b2e2a167e3f5d3a50b50712cf535f9d815651191d9df487b5780591c06` |
| `docs\sql\p5-migrate-precondition.sql` | `de1d1a15e225c9f82b3e83bc0800e498882f9adcaaf80e67226f5f67b9c52662` |
| `.local\sql-review\p5\baseline-to-20261210212551.nobom.sql` | `10080f80635bbac93d809c384edc639648356abc7f1f2d1a709e03d560144c6d` |
| `docs\sql\p5-database-catalog-contract.sql` | `65784a97aa3c2c3819f5421d4a0b91d70697c472bb36dbef9d05bb893575286a` |
| `docs\sql\p5-football-sport-seed.sql` | `1fcfeb2d71bad34d51f36adce170d943131bd4965c4bd1e4b2c2bf138fdd129e` |
| `docs\sql\p5-roles-create.sql` | `e123a18d8dcee768f18a27f7754591416672fa74ca18aa089f1291bb801fe9ea` |
| `docs\sql\p5-grants-provision.sql` | `7b5abeaefe1c2344b728a0e6cabbef00dba499fd125b78ac1230b721d34098d3` |
| `docs\sql\p5-grants-contract.sql` | `c9b37b21e66deb10cfe6c5616f1c9ff779aba54e9c9a73e033ea307631e410a1` |
| `docs\sql\p5-sportstats-test-isolation-contract.sql` | `68d0e9dab1527ae529ce52dd99b02b590cf1db9753d2761849587a1ef741c328` |
| `docs\sql\postgres-test-app-canonical-grants-contract.sql` (P4-2 contract) | `293a9363ad1f220ee53159afb98464e7cebf25e4eecfed3a0c7a03ac1e81056b` |
| `docs\sql\recent-form-f3-pg17-catalog-contract.sql` (F3 contract, head baseline) | `1c61b045a10cfd4ee32b46fe4b106dd18d12aca6072a72a29f84fa2a9bdc6445` |

The rollback and drop scripts (8, 11, 12, 13) are not part of P5-2 and are not used here.

**Revision 2026-12-14 (finding P2-F1 in the plan):** script 14 row 10 was fixed after step 7e failed on a contract bug.
Its hash changed from `5a042fce0b8ff71daa06b89f221d3f892b83a62795b87287dca63e220a2f87f2` (the version run at step 6) to
the value above. Only step 7e is rerun with the new version, then steps 8 and 9 as written.

---

## Step 0: read-only checks, before anything is created

Nothing in step 0 changes anything.

### 0.1 Worktree and container

```powershell
git status --short
git log --oneline -1
docker inspect -f '{{.State.Running}}' sportstats-pg-test
```

Expected:
- `git status --short` prints nothing.
- `git log` shows the commit that added this runbook ("docs(recent-form): add P5-1 answers and P5-2 operator
  runbook").
- `docker inspect` prints `true`.

**Paste:** the three outputs.

### 0.2 All hashes on the host, once

```powershell
$expected = [ordered]@{
  'docs\sql\p5-trial-database-create.sql' = '8d08b24c9018f85db70eb4ec8dc0e31b25b61f95b112167c3c53ac9e9aa75ce2'
  'docs\sql\p5-probe-database-create.sql' = 'd63920b2e2a167e3f5d3a50b50712cf535f9d815651191d9df487b5780591c06'
  'docs\sql\p5-migrate-precondition.sql' = 'de1d1a15e225c9f82b3e83bc0800e498882f9adcaaf80e67226f5f67b9c52662'
  '.local\sql-review\p5\baseline-to-20261210212551.nobom.sql' = '10080f80635bbac93d809c384edc639648356abc7f1f2d1a709e03d560144c6d'
  'docs\sql\p5-database-catalog-contract.sql' = '65784a97aa3c2c3819f5421d4a0b91d70697c472bb36dbef9d05bb893575286a'
  'docs\sql\p5-football-sport-seed.sql' = '1fcfeb2d71bad34d51f36adce170d943131bd4965c4bd1e4b2c2bf138fdd129e'
  'docs\sql\p5-roles-create.sql' = 'e123a18d8dcee768f18a27f7754591416672fa74ca18aa089f1291bb801fe9ea'
  'docs\sql\p5-grants-provision.sql' = '7b5abeaefe1c2344b728a0e6cabbef00dba499fd125b78ac1230b721d34098d3'
  'docs\sql\p5-grants-contract.sql' = 'c9b37b21e66deb10cfe6c5616f1c9ff779aba54e9c9a73e033ea307631e410a1'
  'docs\sql\p5-sportstats-test-isolation-contract.sql' = '68d0e9dab1527ae529ce52dd99b02b590cf1db9753d2761849587a1ef741c328'
  'docs\sql\postgres-test-app-canonical-grants-contract.sql' = '293a9363ad1f220ee53159afb98464e7cebf25e4eecfed3a0c7a03ac1e81056b'
  'docs\sql\recent-form-f3-pg17-catalog-contract.sql' = '1c61b045a10cfd4ee32b46fe4b106dd18d12aca6072a72a29f84fa2a9bdc6445'
}
$expected.GetEnumerator() | ForEach-Object { '{0}  {1}' -f ((Get-FileHash -LiteralPath $_.Key -Algorithm SHA256).Hash.ToLowerInvariant() -eq $_.Value), $_.Key }
```

Expected: 12 lines, each starting with `True`. **Paste:** the 12 lines.

### 0.3 The `postgres` database exists; targets and roles do not (O3)

This also proves that the route to `postgres` works, which steps 1, 2, 6 and 8 use.

```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d postgres -X -q -t -A -F '|' -v ON_ERROR_STOP=1 -c 'BEGIN TRANSACTION READ ONLY' -c "SELECT 'db', datname FROM pg_catalog.pg_database WHERE datname IN ('postgres', 'template1', 'sportstats_test', 'sportstats_ingest_trial', 'sportstats_commit_probe') UNION ALL SELECT 'role', rolname FROM pg_catalog.pg_roles WHERE rolname IN ('sportstats_ingest', 'sportstats_trial_reader') ORDER BY 1, 2" -c 'ROLLBACK'
$LASTEXITCODE
```

Expected, exactly:

    db|postgres
    db|sportstats_test
    db|template1
    0

Stop if:
- psql reports that database `postgres` does not exist (exit code 2). This is the O3 stop: P5-2 ends.
- Any `sportstats_ingest_trial`, `sportstats_commit_probe` or `role|...` line appears.

**Paste:** the output.

### 0.4 Baseline on `sportstats_test`: migration head (F3 contract) and P4-2 contract

```powershell
$f = 'docs\sql\recent-form-f3-pg17-catalog-contract.sql'; $n = 'recent-form-f3-pg17-catalog-contract.sql'; $h = '1c61b045a10cfd4ee32b46fe4b106dd18d12aca6072a72a29f84fa2a9bdc6445'
```
Run Procedure S. Then:
```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d sportstats_test -X -q -t -A -F '|' -v ON_ERROR_STOP=1 -c 'BEGIN TRANSACTION READ ONLY' -c 'SET LOCAL search_path = pg_catalog' -c 'SET LOCAL standard_conforming_strings = on' -c "SET LOCAL lock_timeout = '5s'" -c "SET LOCAL statement_timeout = '60s'" -f /tmp/p5/recent-form-f3-pg17-catalog-contract.sql -c 'ROLLBACK'
$LASTEXITCODE
```
Expected:
- Rows `1|` to `21|` each have `|t|` as the status.
- Row `90|check_definition_capture||` has an empty status. Its detail continues over many lines; that is normal.
- Row `5|history_exact|t|...` is present.
- The last row is `99|OVERALL|t|...`, and the exit code is `0`.

Then the P4-2 contract:
```powershell
$f = 'docs\sql\postgres-test-app-canonical-grants-contract.sql'; $n = 'postgres-test-app-canonical-grants-contract.sql'; $h = '293a9363ad1f220ee53159afb98464e7cebf25e4eecfed3a0c7a03ac1e81056b'
```
Run Procedure S, then Procedure R with `-d sportstats_test` and `/tmp/p5/postgres-test-app-canonical-grants-contract.sql`.
Expected: rows `1|` to `14|` with `|t|`, last row `99|OVERALL|t|...`, exit code `0`.

Then Procedure C.

**Paste:**
- From the F3 contract: every line that starts with a number and `|`, except the `90|` line. That is rows 1-21 and 99.
- The 15 lines of the P4-2 contract.
- The exit codes and the output of Procedure C.

### 0.5 Login rules for the new roles (O2)

**Read the note on CLAUDE.md below before you decide what to paste.**

```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d postgres -X -q -A -F '|' -v ON_ERROR_STOP=1 -c 'BEGIN TRANSACTION READ ONLY' -c 'SELECT line_number, type, database, user_name, address, auth_method, options, error IS NOT NULL AS has_error FROM pg_catalog.pg_hba_file_rules ORDER BY line_number' -c 'ROLLBACK'
$LASTEXITCODE
```

The query reads the rules file as it is on disk. That is what the server applies after its last reload; if someone
edited the file without a reload, the live rules may differ. Nothing is changed either way.

**How to read it.** The server uses the first rule, in `line_number` order, that matches all four of these:

1. **Connection type.**
   - Route A, inside the container, the way this runbook connects (`docker exec ... psql` without `-h`): the Unix
     socket. Only `local` rules match.
   - Route B, inside the container over TCP to itself (`-h 127.0.0.1` or `-h localhost`): rules of type `host`,
     `hostnossl` (or `hostssl`, if SSL is on) whose `address` is a loopback address (`127.0.0.1`, `::1`) or
     covers it (for example `all`, `0.0.0.0/0`).
   - Route C, from Windows through the published port (how the P5-3 tests and the P5-5/P5-6 tool will connect): the
     same TCP types. The address is the Docker network's, never loopback, so it matches `all`, `0.0.0.0/0`,
     `::/0`, `samenet` or a private range such as `172.16.0.0/12`, but not `127.0.0.1/32` or `::1/128`.
2. **Database.** `{all}`, or a list that names `sportstats_ingest_trial`, `sportstats_commit_probe`,
   `sportstats_test`, `postgres` or `template1`. `{replication}`, `{sameuser}` and `{samerole}` do not match these
   roles.
3. **User.** `{all}`, or a list that names `sportstats_ingest` or `sportstats_trial_reader`. `+group` entries do not
   match, because the roles are members of nothing.
4. **Address** (TCP only), as in 1.

**Verdict for the first matching rule of each route:**

| `auth_method` | Verdict |
| --- | --- |
| `scram-sha-256`, `md5`, `password` | PASSWORD REQUIRED |
| `trust` | NO PASSWORD |
| `reject`, or no rule matches | NO LOGIN |
| `peer` or `ident` with an empty `options` column | NO LOGIN (there is no operating-system user with these role names) |
| `peer` or `ident` with any `options`, or any other method (`cert`, `gss`, `sspi`, `ldap`, `radius`, `pam`, `bsd`) | stop and report |

**What happens next:**
- Any row with `has_error` = `t`: stop.
- Route C is NO PASSWORD: stop. That is not container-local, so R12 does not cover it.
- Route A or B is NO PASSWORD (and route C is not): this is R12, accepted by your O2 answer. Continue. Both roles
  still get passwords at step 8.
- Route C is NO LOGIN: P5-2 can continue, but report it. P5-3 and later connect from Windows and would need a
  separate decision. No login configuration is changed under this plan.
- Expected on the stock image (not verified): route A `trust` (R12), route B `trust` (R12), route C `scram-sha-256`.

**Paste:** three lines, one per route, in this form, with no addresses and no file paths:

    route A: <auth_method> -> <verdict>
    route B: <auth_method> -> <verdict>
    route C: <auth_method> -> <verdict>

Add `has_error: none` or `has_error: present`.

**Note on CLAUDE.md.** CLAUDE.md says the Tech Lead must not read HBA configuration. Your task message allows pasting
the `type`, `database`, `user_name` and `auth_method` columns. The three verdict lines above are enough for me, and
they keep that rule. If you choose to paste the four columns anyway, that is your decision, and I will not ask for
more than those columns.

---

## Step 1: create `sportstats_ingest_trial`

```powershell
$f = 'docs\sql\p5-trial-database-create.sql'; $n = 'p5-trial-database-create.sql'; $h = '8d08b24c9018f85db70eb4ec8dc0e31b25b61f95b112167c3c53ac9e9aa75ce2'
```
Run Procedure S. Then:
```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d postgres -X -q -v ON_ERROR_STOP=1 -f /tmp/p5/p5-trial-database-create.sql
$LASTEXITCODE
```
Expected: no output, exit code `0`. The script's own postcondition verifies:
- the owner, encoding and locale (equal to `sportstats_test`'s);
- the P5 marker comment;
- that PUBLIC has no entry in the database's access list.
If anything was wrong, it would have raised an error.

On any error: stop. Because `-q` hides command tags, tell the cases apart by the message:
- `P5 trial-create guard failed: ...` (in step 2, `P5 probe-create guard failed: ...`): the guard refused before
  `CREATE DATABASE`, so nothing was created.
- Exit code `1` or `2` (file or connection problem): psql never reached the database, so nothing was created.
- Any other error, including `P5 trial-create postcondition failed: ...`: treat the database as half-created (O4).
  Run nothing else on it.

Then Procedure C. **Paste:** the output (expected: none), the exit code, and the Procedure S and C outputs.

## Step 2: create `sportstats_commit_probe`

```powershell
$f = 'docs\sql\p5-probe-database-create.sql'; $n = 'p5-probe-database-create.sql'; $h = 'd63920b2e2a167e3f5d3a50b50712cf535f9d815651191d9df487b5780591c06'
```
Run Procedure S. Then:
```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d postgres -X -q -v ON_ERROR_STOP=1 -f /tmp/p5/p5-probe-database-create.sql
$LASTEXITCODE
```
Expected, the stops and the paste: as step 1.

## Step 3: migrate `sportstats_ingest_trial`, then its catalog contract

Stage both files (Procedure S twice, without Procedure C in between):
```powershell
$f = 'docs\sql\p5-migrate-precondition.sql'; $n = 'p5-migrate-precondition.sql'; $h = 'de1d1a15e225c9f82b3e83bc0800e498882f9adcaaf80e67226f5f67b9c52662'
```
Run Procedure S.
```powershell
$f = '.local\sql-review\p5\baseline-to-20261210212551.nobom.sql'; $n = 'baseline-to-20261210212551.nobom.sql'; $h = '10080f80635bbac93d809c384edc639648356abc7f1f2d1a709e03d560144c6d'
```
Run Procedure S.

Run the precondition and the migration as **two `-f` files in one psql call**:
```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d sportstats_ingest_trial -X -q -v ON_ERROR_STOP=1 -f /tmp/p5/p5-migrate-precondition.sql -f /tmp/p5/baseline-to-20261210212551.nobom.sql
$LASTEXITCODE
```
**Why one call.**
- psql processes `-f` options in order. With `ON_ERROR_STOP=1` it exits with code 3 at the first error, before it
  even opens the next file. So a failed precondition blocks the migration automatically.
- Both files also run in one session, with no gap between the check (empty, marked, allowlisted database) and the
  first migration statement.
- With two calls, the block would depend on you reading the first exit code before starting the second, and another
  session could change the database in between.

Expected: no output, exit code `0`.
- Exit code `3` with a `P5 migrate precondition failed` message: nothing was migrated. Stop.
- Any other error: this is a partial migration (its first statements run outside a transaction). Stop, and run
  nothing else on this database (O4 rule).

Then the catalog contract:
```powershell
$f = 'docs\sql\p5-database-catalog-contract.sql'; $n = 'p5-database-catalog-contract.sql'; $h = '65784a97aa3c2c3819f5421d4a0b91d70697c472bb36dbef9d05bb893575286a'
```
Run Procedure S, then Procedure R with `-d sportstats_ingest_trial` and `/tmp/p5/p5-database-catalog-contract.sql`.
Expected, as in 0.4:
- rows `1|` to `21|` have `|t|`;
- row `90|` has an empty status and a long detail;
- the last row is `99|OVERALL|t|...`;
- the exit code is `0`.

Then Procedure C.

**Paste:**
- the migration output and its exit code;
- the contract lines that start with a number and `|`, except `90|`;
- the Procedure S and C outputs.

## Step 4: migrate `sportstats_commit_probe`, then its catalog contract

As step 3, with `-d sportstats_commit_probe` in both psql commands. The `$f`, `$n` and `$h` values are the same.
Expected, the stops and the paste: as step 3.

## Step 5: seed the football sport row (trial, then probe)

```powershell
$f = 'docs\sql\p5-football-sport-seed.sql'; $n = 'p5-football-sport-seed.sql'; $h = '1fcfeb2d71bad34d51f36adce170d943131bd4965c4bd1e4b2c2bf138fdd129e'
```
Run Procedure S. Then:
```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d sportstats_ingest_trial -X -q -v ON_ERROR_STOP=1 -f /tmp/p5/p5-football-sport-seed.sql
$LASTEXITCODE
```
Expected: no output, exit code `0`. Only if that is so:
```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d sportstats_commit_probe -X -q -v ON_ERROR_STOP=1 -f /tmp/p5/p5-football-sport-seed.sql
$LASTEXITCODE
```
Expected: no output, exit code `0`. A failed seed rolls itself back (one transaction).

Then Procedure C. **Paste:** both outputs and exit codes, and the Procedure S and C outputs.

## Step 6: create the two roles, then contract 14 on `sportstats_test`

```powershell
$f = 'docs\sql\p5-roles-create.sql'; $n = 'p5-roles-create.sql'; $h = 'e123a18d8dcee768f18a27f7754591416672fa74ca18aa089f1291bb801fe9ea'
```
Run Procedure S. Then:
```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d postgres -X -q -v ON_ERROR_STOP=1 -f /tmp/p5/p5-roles-create.sql
$LASTEXITCODE
```
Expected: no output, exit code `0`. The roles have no password yet (PASSWORD NULL). Do not log in as either role.

Then contract 14 (named exception E3: read-only, on `sportstats_test`):
```powershell
$f = 'docs\sql\p5-sportstats-test-isolation-contract.sql'; $n = 'p5-sportstats-test-isolation-contract.sql'; $h = '68d0e9dab1527ae529ce52dd99b02b590cf1db9753d2761849587a1ef741c328'
```
Run Procedure S, then Procedure R with `-d sportstats_test` and `/tmp/p5/p5-sportstats-test-isolation-contract.sql`.
Expected:
- rows `1|` to `10|` all `PASS`;
- row 9 (`public_residual_stated`) shows `datacl NULL` or `datacl set` in its detail (either is fine when it is PASS);
- the last row is `99|OVERALL|PASS|...`;
- the exit code is `0`.

Then Procedure C. **Paste:** the role script output and exit code, the 11 contract lines, and the Procedure S and C
outputs.

## Step 7: grants (trial, then probe), contract 10 on each, then contract 14 and the P4-2 contract again

Stage the four files (Procedure S four times):
```powershell
$f = 'docs\sql\p5-grants-provision.sql'; $n = 'p5-grants-provision.sql'; $h = '7b5abeaefe1c2344b728a0e6cabbef00dba499fd125b78ac1230b721d34098d3'
```
```powershell
$f = 'docs\sql\p5-grants-contract.sql'; $n = 'p5-grants-contract.sql'; $h = 'c9b37b21e66deb10cfe6c5616f1c9ff779aba54e9c9a73e033ea307631e410a1'
```
```powershell
$f = 'docs\sql\p5-sportstats-test-isolation-contract.sql'; $n = 'p5-sportstats-test-isolation-contract.sql'; $h = '68d0e9dab1527ae529ce52dd99b02b590cf1db9753d2761849587a1ef741c328'
```
```powershell
$f = 'docs\sql\postgres-test-app-canonical-grants-contract.sql'; $n = 'postgres-test-app-canonical-grants-contract.sql'; $h = '293a9363ad1f220ee53159afb98464e7cebf25e4eecfed3a0c7a03ac1e81056b'
```
(Run Procedure S after each of the four lines above.)

**7a. Trial grants:**
```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d sportstats_ingest_trial -X -q -v ON_ERROR_STOP=1 -f /tmp/p5/p5-grants-provision.sql
$LASTEXITCODE
```
Expected: no output, exit code `0`.

**7b. Contract 10 on the trial database:** Procedure R with `-d sportstats_ingest_trial` and
`/tmp/p5/p5-grants-contract.sql`. Expected:
- rows `1|` to `16|` all `PASS`;
- row 12 detail includes `observed=60 expected=60`;
- the last row is `99|OVERALL|PASS|...`;
- the exit code is `0`.

**7c. Probe grants:** as 7a with `-d sportstats_commit_probe`. Expected: no output, exit code `0`.

**7d. Contract 10 on the probe database:** as 7b with `-d sportstats_commit_probe`. Expected: as 7b, but row 12
shows `observed=42 expected=42`.

**7e. Contract 14 on `sportstats_test`:** Procedure R with `-d sportstats_test` and
`/tmp/p5/p5-sportstats-test-isolation-contract.sql`. Expected: rows 1-10 `PASS`, `99|OVERALL|PASS|...`, exit code `0`.

**7f. P4-2 contract on `sportstats_test`:** Procedure R with `-d sportstats_test` and
`/tmp/p5/postgres-test-app-canonical-grants-contract.sql`. Expected: rows 1-14 `|t|`, `99|OVERALL|t|...`, exit code `0`.

Do each sub-step only if the one before it gave exactly the expected result. Then Procedure C.

**Paste:**
- 7a and 7c: output and exit code.
- 7b and 7d: all 17 lines each.
- 7e: all 11 lines.
- 7f: all 15 lines.
- The Procedure S and C outputs.

## Step 8: set the two passwords (interactive, your own psql session)

Only after step 7 passed in full and you have answered O2 (step 0.5).

**8.1 Read-only pre-check.** `\password` sends the password's SCRAM verifier, not the password itself, in an
`ALTER ROLE` statement. If the server logs statements, that verifier lands in the server log.
```powershell
docker exec -i sportstats-pg-test psql -U sportstats_test -d postgres -X -q -t -A -v ON_ERROR_STOP=1 -c 'SHOW password_encryption' -c 'SHOW log_statement' -c 'SHOW log_min_duration_statement'
$LASTEXITCODE
```
Expected: `scram-sha-256`, `none`, `-1`, then `0`. If `log_statement` is `ddl`, `mod` or `all`, or
`log_min_duration_statement` is not `-1`: stop and report. Nothing is changed here.

**8.2 Set the passwords.** Open an interactive session (`-it`, because psql must prompt you):
```powershell
docker exec -it sportstats-pg-test psql -U sportstats_test -d postgres -X
```
At the `postgres=#` prompt, type these psql commands one at a time. Each asks for the new password twice at psql's
own prompt; what you type there is not shown:

    \password sportstats_ingest
    \password sportstats_trial_reader
    \q

Expected: no `ERROR` line. Rules:
- Type each password only at psql's `Enter new password` prompt.
- Never put a password on a command line, in a file, in an environment variable, in a script or in chat.
- Keep the two passwords for later phases the way you keep your other local credentials.

The psql history inside the container records only the `\password <role>` commands, not the passwords.

**Paste:** `step 8: <no errors | the error text>`. Nothing else.

## Step 9: final checks on `sportstats_test`

**9.1 Contract 14 and the P4-2 contract.** Stage both files (Procedure S twice, values as in step 7), then run
Procedure R with `-d sportstats_test` for each:
- `/tmp/p5/p5-sportstats-test-isolation-contract.sql`. Expected: rows 1-10 `PASS`, `99|OVERALL|PASS|...`, exit code `0`.
- `/tmp/p5/postgres-test-app-canonical-grants-contract.sql`. Expected: rows 1-14 `|t|`, `99|OVERALL|t|...`, exit code `0`.

Then Procedure C, and check that nothing of ours is left in the container's `/tmp`:
```powershell
docker exec sportstats-pg-test sh -c "ls -d /tmp/p5 /tmp/p5-* 2>/dev/null | wc -l"
```
Expected: `0`.

**9.2 The never-commit live suite, with your existing `sportstats_app` settings.**
- Set the two variables in this PowerShell session the way you did for P4-4.
- Do not paste their values.
- This suite connects as `sportstats_app` and never commits.

```powershell
dotnet test SportStats.slnx -c Release --filter "Category=PostgreSQLLive"
$LASTEXITCODE
```
Expected, as in P4-4:
- the integration tests report total 102, failed 0, passed 102, skipped 0;
- the unit-test project reports that no test matches the filter (expected);
- the exit code is `0`.

Afterwards, remove the two variables from the session, as you usually do.

**Paste:**
- the 11 and 15 contract lines;
- the `/tmp` count;
- the `Passed!` / `Failed!` summary lines of `dotnet test` (sanitize paths to `<home>`);
- the exit code.

---

## After P5-2

The Tech Lead records the pasted results in the plan ("P5-2 record"), including R12 if step 0.5 found it. P5-3
needs its own approval. Nothing in this runbook drops a database or a role. The rollback and drop scripts (8, 11, 12,
13) each need a separate approval.
