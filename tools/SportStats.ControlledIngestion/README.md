# SportStats.ControlledIngestion (P5-4)

The controlled ingestion tool for the P5 trial: one Premier League 2026 capture into `sportstats_ingest_trial`.
The plan and every decision are recorded in `docs/recent-form-priority-5-controlled-capture-plan.md`
(the "P5-4 plan" section). This tool is run by the user only, in P5-5 (dry run) and P5-6 (committed run), each
with its own approval.

## Modes

| Mode | Provider GETs | Database | Writes |
| --- | --- | --- | --- |
| `--preview` (default) | 5 | `sportstats_ingest`, read-only | none |
| `--commit` | 5 | `sportstats_ingest` | C1 bootstrap, C2 state row, C3 combined session, after `COMMIT PL 2026 TRIAL <code>` |
| `--ingest --commit` | 2 (standings, season matches) | `sportstats_ingest` | C2 if missing, C3, after `COMMIT PL 2026 TRIAL INGEST <code>` |
| `--lookup bootstrap` | 0 | `sportstats_trial_reader`, read-only | none |
| `--lookup batch --state <guid> --key <key> --fingerprint <hex>` | 0 | `sportstats_trial_reader`, read-only | none |
| `--lookup recent-form --state <guid>` | 0 | `sportstats_trial_reader`, read-only | none |

`--lookup recent-form` is P5-7 check 6. It calls the internal `ReadCoreAsync` on the trial data, which only the named exception E1 in the plan allows,
and only for P5-7. It compares the answer with `RecentFormCalculator` on the versions of the current checkpoint. Exit 0 means equal, 5 means not
equal. The public reader stays closed.

Before C1, and in the `--preview` verdict, the tool compares the bootstrap list (requests 1 to 3) with the season list
(request 5): 380 fixtures and 20 teams in each, the same provider ids, and the same teams and season per fixture. The
standings (request 4) must have the same season, and the competition must be 2021. Any difference stops with `bootstrap_list_mismatch` and prints counts only. If any fixture has another status or
score in request 3 than in request 5, the provider data changed during the capture, or one answer is old: the run stops with
`bootstrap_status_mismatch`.

`--ingest` makes no bootstrap requests, so those checks do not apply to it. Instead, before C2, it compares the capture with the
rows already in the database: the 380 fixtures and their teams, the 20 teams, the season members and dates, and the
competition and sport. Any difference stops with `database_rows_mismatch`. The old status, score and kickoff of those rows are
not compared. `--preview` on a scope that is already bootstrapped applies the database check first, then the others.

When the rehearsal is refused with `coverage_not_eligible`, four `coverage ...` lines follow: the validator's reason codes, and
counts or seconds that show which data caused them. They decide nothing and never name a team or a fixture.

Every run needs its own approval, and runs are at least 2 minutes apart (plan, "P5-5 decisions and tool fix").

The phrase ends with a code: four random digits, new for every prompt and shown only there. So text pasted before the prompt was read
can never confirm. Redirected input is refused at the prompt. No answer within 120 s writes nothing.

The first write (C1, or C2 in `--ingest` mode) starts only if the first provider request was sent at most 10 minutes
before. After C1 the tool never stops on capture age, so a committed bootstrap is not stranded by it. `--ingest` checks
the age again before C3; a stop there leaves only the reusable state row.

## Credentials

Process environment variables only, set by the runbook from `Read-Host` and removed in a `finally` block:
`FootballData__ApiToken`, `SPORTSTATS_INGEST_CONNECTION_STRING`, and, for lookups only,
`SPORTSTATS_TRIAL_READER_CONNECTION_STRING`. Values are never printed. Pooling and Enlist must be `false`.
The tool refuses to start if `PGOPTIONS` is set (`pgoptions_set`), because Npgsql would apply it to the session.

## Stops and recovery (no retry anywhere)

| Stop point | State | Recovery |
| --- | --- | --- |
| Before C1 | nothing written | new window, new approval |
| `--ingest`, before C2 | nothing written in this run | new window, new approval. After `database_rows_mismatch`: stop and report, because a retry alone may not help |
| C1 outcome unknown | unknown | `--lookup bootstrap` decides; never re-run the bootstrap before that |
| After C1 | identities, no state row | `--ingest --commit` (new capture, new approval) |
| C2 outcome unknown | identities, state row unknown | `--ingest --commit`: reads the row first, reuses it if present |
| After C2 | state row at generation 0, no batch | `--ingest --commit` reuses the row; never a second row |
| C3 published, then closing the connection failed | committed (`committed; close failed`) | none; verify in P5-7, never re-run |
| C3 `CommitUnknown` / `CleanupUnknown` | unknown | `--lookup batch` with the printed handles decides; never re-run C3 with that capture |

Exit codes: 0 success / pass / lookup committed, 1 stopped, 2 usage or not confirmed, 3 outcome unknown,
4 lookup not committed, 5 lookup conflict, 130 cancelled.
