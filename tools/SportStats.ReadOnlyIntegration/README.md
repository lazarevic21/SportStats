# Dedicated PostgreSQL read-only integration harness

**OFFLINE IMPLEMENTATION ONLY. Live use is not authorized. Phase 2.9I remains UNRESOLVED; migration/deployment remain NO-GO.** This harness does not resolve the [documented Windows access boundary](../../docs/phase-02-9i-target-access-boundary-finding.md).

## Isolation and default refusal

This executable and its separate `SportStats.ReadOnlyIntegration.OfflineTests` project are deliberately absent from the ordinary solution/test projects. Ordinary tests neither discover a live harness test nor opt it in. The new offline suite contains no live-test entry point: it uses fake transports and session operations, plus an in-process host whose injected fake session refuses admission. It never constructs the production database session. There is no environment-variable opt-in or inherited connection-string fallback.

With no arguments or any argument other than the single exact `--approved-readonly` flag, execution returns only `READONLY|REFUSED` and exit 2. The flag alone is insufficient. No transport, host or database session is created until approval validation succeeds. This revision did not invoke the executable's live path.

## Required evidence before any future connection

An operator must separately authorize the exact target, immutable reviewed binary bundle, execution window, limited request set and evidence record. All these prerequisites must already be independently accepted:

- Trusted nonproduction machine/service/process/cluster association, including the missing independent runtime process-image evidence or a separately reviewed equivalent approach. Neither a successful login nor this harness can substitute for it. Existing Phase 2.9I access refusal is not bypassed.
- HBA/routes, authentication/transport and file/service permissions reviewed for the exact target. No elevation, ACL/HBA edits or privilege adjustment is supplied here.
- An independently verified least-privilege login with only necessary CONNECT, schema USAGE and SELECT permissions. No ownership, privileged attributes, memberships, write/DDL/maintenance/sequence authority or TEMP/CREATE privileges. Effective PUBLIC rights count. Common PUBLIC TEMP rights can therefore cause refusal; do not change grants merely to make the tool pass.
- A verified compatible PostgreSQL **18** schema containing ordinary/partitioned `platform.sports`, `platform.competitions` and `platform.seasons` tables with the required columns/types. The endpoint queries do not require the pending external-identity migration. Views/foreign tables are not accepted as substitutes for these tables. No migration or repair runs on failure.
- Trusted schema, functions, RLS policies, partitions and extensions. Runtime catalog checks supplement the independent review; they do not prove absence of dangerous SECURITY DEFINER functions or external side effects. Database read-only transactions are not a sandbox for a hostile server.
- An approved loopback literal/port and TLS certificate chain/name valid under fixed `VerifyFull` verification. There is no plaintext, certificate-bypass, alternate-host or weaker-TLS fallback. If the existing environment cannot meet this profile, stop; any alternative needs separate review.
- A trusted runtime, restricted private input channel, reviewed immutable build/output directory and logging/retention policy. No credential, raw row, approval material or diagnostic transcript may enter public logs, source control or chat. Institutional audit/EDR/paging behavior is outside this tool's guarantees; do not disable required controls.

None of these facts is established by checking a Boolean. The approval input records trusted operator attestations to external evidence, not newly verified facts. No evidence is requested for sharing here.

## Exact approval boundary

Only after separate live authorization, provide a private UTF-8 JSON document on standard input, bounded to 16 KiB and ten seconds. No file path, connection string or credential is accepted as a command-line argument. JSON is case-sensitive; unknown or duplicate fields are refused. No protected input file is created or retained by this tool.

Fields are `Scope`, `TargetHost`, `TargetPort`, `Database`, `Role`, `Password`, `ArtifactSha256`, `ApprovalDigest`, `Nonce`, `ExpiresUtc`, `EvidenceReference`, `IndependentIdentityVerified`, `HbaAndTransportVerified`, `LeastPrivilegeVerified`, `SchemaVerified` and `PrivacyControlsAccepted`.

The scope must be exactly `SPORTSTATS_READONLY_ENDPOINTS_V1`. The target must be one literal loopback address, explicit port, database and login/password; missing fields, control characters and ambiguous targets are refused. There are no service/passfile/integrated-login/multi-host configuration alternatives. The expiry must be UTC, in the future and at most 15 minutes away. Artifact, nonce and approval digests are 64 hexadecimal characters. Every evidence flag must be true and the evidence reference nonempty. These are necessary admission conditions, not execution authorization by themselves.

`ArtifactSha256` binds the whole output bundle: recursively ordered relative filenames, their length-prefixed UTF-8 names and SHA-256 content hashes, accumulated with SHA-256 as implemented in `HarnessEntryPoint.ArtifactHash`. This includes managed/native/apphost files and dependency/configuration manifests. Keep the bundle immutable; private approval material must remain outside it. Independently verify build provenance and source review as well. This hash is not a signature or protection against a malicious local administrator or runtime modification after hashing.

`ApprovalDigest` uses the canonical scope, forced normalized connection settings, artifact, nonce, UTC expiry, evidence reference and attestations implemented by `HarnessApproval.ComputeDigest`. Controlled offline approval preparation must use that exact reviewed serialization; this revision supplies no public approval-generation command. Treat the digest as secret because it binds password-bearing material and could assist guessing if published. It is an operator binding check, not an authenticated signature. The nonce has no persisted replay ledger: approval can be replayed within its short lease. A single approved invocation and no retries must be enforced in the operator procedure. Approval expiry is rechecked before every fresh session.

Future invocation must use the exact reviewed standalone binary with the single approved flag and private stdin supplied by an independently approved mechanism. No runnable live command or approval package is supplied here. Approval preparation, secret injection and live execution remain separate operator gates; existing approvals do not transfer.

## Read-only execution and admission

The tool hosts the API in-process using TestServer, with no HTTP network listener. It clears inherited application configuration and logging providers, rejects ordinary DbContext/provider-client resolution and installs transaction decorators around the real EF competition and season readers. It never uses the mutation-capable PostgreSQL fixtures, migrations, schema creation, seeds, importer, retry policies or external provider requests.

For each database-backed request it creates a fresh nonpooled, nonenlisted connection. Startup options request read-only operation. Before any catalog or EF query, the session starts an explicit transaction, executes fixed `SET TRANSACTION READ ONLY`, applies local deadlines and validates identity/privileges. Only after admission does it expose a context sharing that connection and transaction. The actual readers retain their bounded scalar `AsNoTracking` projection. The tool never commits: it revalidates and rolls back before returning the DTO; failures also attempt rollback and disposal. Failed cleanup prevents a successful report.

The fixed parameterized catalog query checks database/current/session identity, PostgreSQL major version, read-only state, login attributes/memberships/ownership, effective schema/table/column/sequence authority and required reads. It includes PostgreSQL 18 MAINTAIN authority. It has no user-supplied SQL. Unavailable catalogs, unsupported syntax, inadequate rights, unexpected identity, unsupported schema or any false admission condition cause refusal/failure, never a downgraded check. It does not request migration-history grants.

Read-only here means no persistent application/schema/configuration mutation by the harness. Opening connections, catalog/SELECT queries, session/transaction settings, ordinary read locks, server audit records and OS/runtime activity still occur during an authorized live run. This is not a zero-side-effect guarantee.

## Budgets and results

Fixed component limits: connection and command 5 seconds; server statement 5 seconds; lock 1 second; idle transaction 5 seconds; cancellation response 1 second; each API request 10 seconds; request response 64 KiB; execution including host startup 60 seconds; cleanup an additional 5 seconds. Standalone entry-point waiting has a 75-second cap including admission input, hashing and execution. There is no retry or automatic reconnect.

Managed cancellation/WaitAsync bounds waiting, not forcible termination of arbitrary provider or cleanup code. A canceled operation may finish cleanup late. Late host creation receives no requests; cancellation stops the request sequence. The standalone process must be externally supervised under separately approved termination/deadline controls, and no completion may be inferred from a timeout or cleanup failure. Do not embed a live run into an unrelated long-lived process. Large offsets, exhaustive paging and load tests are not part of the fixed request set.

The fixed run checks `/health`, invalid competition pagination and an invalid season identifier (no database admission), then competitions page 1 with size 2. If a competition is returned, it checks that competition's seasons page 1 with size 2. Both readers fetch at most three rows. There is no parent-existence/count query or fixture insertion. Response validation checks bounded shapes, identifiers, nullable dates and page/lookahead consistency; it does not independently compare database collation ordering. Existing disconnected reader tests cover query ordering. No random identifier is assumed absent.

Empty competitions or seasons produce PARTIAL coverage, not permission to insert data. A populated response is not proof of all ordering/lookahead/empty-path cases, HBA security or deployment readiness. The only output is one of:

```text
READONLY|REFUSED
READONLY|FAILED
READONLY|TIMED_OUT
READONLY|PARTIAL|<competition-count>|<season-count>
READONLY|PASSED|<competition-count>|<season-count>
```

Counts are bounded between zero and two. Only PASSED exits 0; every other result exits 2. PASSED means this narrow response validation completed, not that PostgreSQL security, migrations, recovery or deployment are approved. No raw values, SQL, parameters, exceptions, connection data, machine paths or account details are printed. Request/configuration objects redact their string representation. Logging suppression does not control external profilers or mandated platform logging.

## Offline verification

Run only the explicitly separate offline suite, never the executable with live arguments and never `PostgreSQLLive` tests:

```powershell
dotnet test tests/SportStats.ReadOnlyIntegration.OfflineTests/SportStats.ReadOnlyIntegration.OfflineTests.csproj --no-restore
```

Dependencies must first be available from approved local package storage. This implementation restored from the existing local package cache only; no package feed or database connection was used. Tests use only fake operations/transports, pure gate functions and the refusing fake-session host. They validate configuration/approval rejection, deadlines, admission order, rollback, malformed replies, privacy, cleanup precedence and host dependency isolation. They cannot validate actual PostgreSQL SQL/enforcement, certificates, schema, permissions or token behavior.

## Remaining approval gates

Offline verification passed **65 dedicated harness tests, 994 existing unit tests and 224 existing offline integration tests**. The existing integration run excluded `PostgreSQLLive` and disabled its opt-in. All runs used `--no-restore`; a prior build completed with zero warnings/errors. No live session was constructed by the dedicated tests.

Independent final reviews approved code and documentation without remaining blocking findings: Backend `READONLY-HARNESS-BACKEND-20261023-01`, Database `READONLY-HARNESS-DB-20261023-01`, Security `READONLY-HARNESS-SEC-20261023-01`, and QA `READONLY-HARNESS-QA-20261023-01`. Review corrected schema-prefix wildcard matching, ordinary-table admission and PostgreSQL 18 MAINTAIN privilege rejection before final acceptance. Actual SQL grammar/enforcement remains untested; offline policy assertions do not establish live behavior.

1. Accept genuinely new independent identity/security evidence or separately approve an equivalent access approach for the exact nonproduction target. Existing Phase 2.9I remains UNRESOLVED.
2. Independently accept compatible schema, least privilege, TLS, privacy and runtime/bundle prerequisites. Any provisioning, grant, schema, HBA or ACL change is a separate decision and outside this tool.
3. Review exact source/binary bundle and private approval preparation/input method; authorize one bounded standalone live run, its precise target, expiry, request set, logs and external termination controls.
4. Separately authorize any connection, metadata validation and endpoint database reads. Do not infer authorization from a digest, test pass or this document.

No live connection, SQL execution, service inspection, credential change, provisioning, migration, HBA/ACL change, backup/restore, elevation, commit or push occurred in this implementation. Backup/restore verification, deployment rehearsal and all other migration-readiness gates remain open. **Migration/deployment remain NO-GO.**
