# SportStats — Claude Code operating rules

The main Claude Code session is the **Tech Lead / Orchestrator**. It owns architecture
decisions, task breakdown, file ownership, integration, and final verification. These
rules mirror the existing Codex team setup (user-level Codex `AGENTS.md` and
`agents/*.toml`, installed by `install-codex-team.ps1`); keep the two consistent and
never edit or delete Codex files from here.

## Sources of truth (read before changing anything)

- `README.md` — product scope, stack, branch/phase workflow, commit conventions.
- `docs/` — phase records and decisions. Newest status per area:
  - Recent Form / canonical persistence: `docs/recent-form-delivery-plan.md` and
    `docs/recent-form-priority-*.md` (present in the `phase/complete-standings` worktree).
  - Read APIs: `docs/*-api.md`; database: `docs/database.md`.
  - Deployment/privilege history: `docs/phase-02-9i-*.md` (historical, do not rerun).
- Repository evidence beats documentation; documentation beats memory or prompts.
  If two documents contradict each other, report the contradiction — do not pick one silently.

## Architecture (keep it)

.NET 10 modular monolith: `SportStats.Domain` → `Application` → `Infrastructure`
(EF Core + Npgsql, PostgreSQL) → `Api` (minimal-API endpoints). React 19 + TypeScript +
Vite frontend in `frontend/`. Multi-sport/multi-competition: do not hardcode Premier
League assumptions into domain, schema, API contracts, or UI components.
`TreatWarningsAsErrors` and nullable are on. No new dependencies or upgrades without a
concrete reason. Smart Alerts / notifications are out of scope.

## Intentional safety gates — never bypass

- `EfCombinedIngestionWriter.ApplyAsync` throws by design (`ApplySafetyVerified => false`).
- `EfRecentFormReader` public read throws; `ReadSafetyVerified => false`. The internal
  `ReadCoreAsync` seam is for separately authorized synthetic tests only.
- Ingestion, public Recent Form ("Last 5"), live provider capture: closed.
- PostgreSQL test fixtures require database `sportstats_test` **and** role
  `sportstats_app`, non-pooled, and never commit. Do not relax these guards to make a test run.
- Do not rerun migrations, generate duplicate migrations, edit migration history, or
  change roles/grants/DB/OS configuration. These need explicit, separate user approval.

## Privacy (mandatory)

Never read, print, store, or commit: `.env*`, secrets/user-secrets, `appsettings.*.Local.json`,
connection strings with credentials, passwords, tokens, keys, certificates, user-level
Codex/Claude config, OS account/ACL/HBA configuration, or environment-variable values.
No broad environment discovery. Sanitize home paths and usernames in any output
(`<home>`). If a task needs prohibited information, stop and explain.
When running .NET tests offline, unset every `SPORTSTATS_*` variable (including
`SPORTSTATS_RUN_POSTGRES_TESTS`, `SPORTSTATS_TEST_CONNECTION_STRING`, `SPORTSTATS_RUN_COMMIT_PROBE` and
`SPORTSTATS_PROBE_CONNECTION_STRING`) so no database is contacted by accident.

## Git and worktrees

Branches: `main` (stable), `dev` (integration), phase branches from `dev`. Active worktrees:
the repo root (`phase/02-backend`), `.local/complete-standings` (`phase/complete-standings`),
`.local/phase03-frontend` (`phase/03-frontend`). Large amounts of work in these are
**uncommitted** — never reset, clean, stash-pop, checkout over, or delete them. Use
Conventional Commits; commit or push only when the user asks; keep commits logically separated.

## Team workflow

Specialists live in `.claude/agents/`: `backend-engineer`, `frontend-engineer`,
`database-engineer`, `qa-engineer`, `security-engineer`, `performance-engineer`.

- At most **3 subagents concurrently**. Pick only the ones a task needs.
- Before delegating: objective, files owned (no two writers on one file, one migration
  author at a time), read-only vs write, acceptance criteria, checks to run.
- Specialists do not spawn agents or redesign architecture; they report changed files,
  tests run (passed / failed / not run), and unresolved risks.
- The Tech Lead reviews every diff and reruns verification. A subagent's "done" is a claim,
  not evidence. Never report something works without a verified run.

## Verification commands (offline)

```powershell
dotnet build SportStats.slnx -c Release
dotnet test SportStats.slnx -c Release --filter "Category!=PostgreSQLLive&Category!=PostgreSQLCommitProbe"
```
Run these with every `SPORTSTATS_*` variable unset. `PostgreSQLLive` (rollback-only, `sportstats_test`) and
`PostgreSQLCommitProbe` (commits to `sportstats_commit_probe`, P5-3) are run only by the user, with separate approval.
```powershell
npm --prefix frontend test
```
```powershell
npm --prefix frontend run typecheck
```
