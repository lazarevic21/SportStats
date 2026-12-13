# Phase 2.9I: Windows Private OS Discovery operator procedure

Prepared 2026-10-21. **Commands proposed for operator review; not executed by Codex. Migration remains NO-GO.** This is attended discovery, not the live HBA OS collector. The existing limited authorization permits only the bounded reads below after review of these exact commands. No SQL, PostgreSQL executable (including `postgres -C`, `pg_ctl`, `pg_controldata` or version commands), authentication, service control, edits, remediation, backups or migrations.

## Evidence and scope

The supplied target is PostgreSQL 18.6, `127.0.0.1:5432/sportstats_test`, administrator `postgres`, cluster `7695811824955025708`, proposed role `sportstats_backup`. Role absence, SQL HBA inventory and successful PlanOnly are operator-supplied historical facts, not observations made here. Existing tool ReviewId remains `58a8138d80802de8d1ff2c7ebf9e5cb80461e3629e12acca55b0fb3f129af636`. See [previous preparation](phase-02-9i-hba-os-review-preparation.md) for the eight pinned artifacts and collector limitations. Those artifacts must remain unchanged.

Discovery can associate a running listener, process, service and disk installation. It cannot independently prove the database, administrator, absent role, cluster identifier, loaded configuration or server minor version. Binary version resources are supporting metadata, not a PostgreSQL query or authenticity proof. No cluster identifier decoder is introduced. If prior private evidence cannot bridge those gaps, record UNRESOLVED and stop before constructing a collection plan.

## Private console and bounds

Use an already available, private attended Windows PowerShell 5.1 console with an authorized token. Do not elevate automatically. No screen sharing, terminal recording, transcript, verbose/debug tracing, clipboard synchronization or output capture. If organizational PowerShell logging/EDR can retain sensitive commands/output, have the operator confirm approved restricted retention first; do not disable controls. Paths are entered through `Read-Host -AsSecureString`, never echoed or pasted as command literals. Plaintext conversion remains local in memory. Do not enter passwords. Private in-memory observations include command lines, SIDs, paths, ACLs and complete source contents, potentially secrets. Never render them in the console, expand private variables interactively, or send them to Codex, ChatGPT, GitHub or any external service. No network or AI processing of observations is permitted. No redirection, Tee-Object, Export, Start-Transcript or dossier writer is proposed. This procedure writes no dossier or evidence file. Never persist private evidence inside the repository, including ignored/untracked files. Any later dossier needs separate review, an approved protected location outside the checkout and restricted retention; Git ignore rules are insufficient.

One session, 15 minutes maximum; one initial service/process/listener snapshot and one final snapshot. CIM operation timeout 5 seconds. No recursive filesystem search, registry/environment sweep, remote CIM, DNS/account translation, network request, arbitrary executable or automatic dependency traversal. Maximum 32 service candidates, 64 PostgreSQL processes, 32 listener rows, 64 unique files, 64 directory inventories, 256 entries per directory, 256 KiB per text file, 2 MiB total text, 2 executable fingerprints at 128 MiB each, 256 unique metadata/ACL paths, dependency depth 8. Repeated reads consume the same budgets. Limits reject rather than truncate. CIM result caps apply after provider retrieval; these commands have no hard timeout for a hung provider/filesystem. If an operation hangs, interrupt in the attended console and stop; do not retry or increase bounds. An administrative/configuration freeze is required; no claim of atomic snapshot or hostile-administrator resistance.

## Mandatory private human inspection gate

Before any future live use, identify an already approved, local-only, read-only mechanism to inspect the retained objects and exact source bytes without console rendering, uploads, telemetry, recording, repository files or additional unbounded reads. No such viewer is provided or launched here. Editors can write recovery files/history or telemetry and are not implicitly approved. Do not improvise with Format-List, Out-GridView, a debugger, clipboard or variable expansion. If a suitable mechanism and approved restricted OS retention cannot be established, STOP before live discovery; never print raw data or drop verification to proceed.

Human inspection remains mandatory for service/process/listener association and exact argv/forwarding; startup environment and working directory; configuration/include precedence and HBA/name-list semantics; directory membership/order and optional absence; PID/options/version corroboration and initial/final drift; every owner/ACE, ancestor/replacement right, identity/token/group trust and SCM change rights; executable provenance; and prior SQL/cluster association. HBA first-match behavior has no authentication-failure fallback. Fixed statuses and hashes prove none of these. Missing inspection means UNRESOLVED and STOP, even if every read succeeds. No private inspection or evidence transfer to this coding session is authorized.

## Exact proposed commands

Run blocks individually, in order, only in that private console. Only predefined sanitized status strings may be displayed; private values stay assigned in memory. After any error, stop the session; do not continue dependent blocks. Catch emits fixed codes and latches the session stopped. Never display raw exceptions or inspect `$Error`; close the console after STOP. Do not enable tracing or history capture. A fresh console has no pre-existing functions/aliases overriding built-in commands. Start it via the Windows interface as `powershell.exe -NoProfile -NoLogo` (no script/target arguments). Check its privacy before entering anything below. No runtime execution of this report is proposed.

### 1. Define bounded read helpers (no observation until called)

```powershell
$ErrorActionPreference = 'Stop'
$VerbosePreference = 'SilentlyContinue'
$DebugPreference = 'SilentlyContinue'
$WarningPreference = 'SilentlyContinue'
$InformationPreference = 'SilentlyContinue'
$ProgressPreference = 'SilentlyContinue'
$discoveryStopped = $false
$privateTexts = New-Object 'Collections.Generic.List[object]'
$privateDirectories = New-Object 'Collections.Generic.List[object]'
$privateAcls = New-Object 'Collections.Generic.List[object]'
$privateBinaries = New-Object 'Collections.Generic.List[object]'
function Read-PrivatePath {
    $secretPath = Read-Host 'Approved local path (hidden)' -AsSecureString
    $buffer = [IntPtr]::Zero
    try {
        $buffer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secretPath)
        [Runtime.InteropServices.Marshal]::PtrToStringBSTR($buffer)
    } finally {
        if ($buffer -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($buffer) }
        $secretPath.Dispose()
    }
}
$discoveryStarted = [DateTime]::UtcNow
$textBytes = 0L; $fileReads = 0; $dirReads = 0; $aclReads = 0; $binaryReads = 0
function Check-Time {
    if ($script:discoveryStopped -or ([DateTime]::UtcNow - $discoveryStarted).TotalMinutes -gt 15) { throw 'stop' }
}
function Check-LocalPath([string]$p) {
    Check-Time
    if ($p -notmatch '^[A-Za-z]:\\' -or $p.Substring(2) -match '[:/*?"<>|\x00-\x1f]' -or
        $p -match '\\(\.|\.\.)(\\|$)|[ .](\\|$)|\\\\') { throw 'stop' }
    if ([IO.DriveInfo]::new($p.Substring(0,3)).DriveType -ne [IO.DriveType]::Fixed) { throw 'stop' }
    $cursor = [IO.Path]::GetFullPath($p)
    while ($cursor) {
        if (Test-Path -LiteralPath $cursor) {
            if ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'stop' }
        }
        $parent = [IO.Directory]::GetParent($cursor)
        if ($null -eq $parent) { break }; $cursor = $parent.FullName
    }
}
function Read-PrivateText([string]$p) {
    Check-LocalPath $p
    if (++$script:fileReads -gt 64) { throw 'stop' }
    $stream = [IO.File]::Open($p,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try {
        if ($stream.Length -gt 262144 -or ($script:textBytes + $stream.Length) -gt 2097152) { throw 'stop' }
        $script:textBytes += $stream.Length
        $bytes = New-Object byte[] ([int]$stream.Length)
        $offset = 0
        while ($offset -lt $bytes.Length) {
            $n = $stream.Read($bytes,$offset,$bytes.Length-$offset)
            if ($n -le 0) { throw 'stop' }; $offset += $n
        }
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $digest = ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-','') }
        finally { $sha.Dispose() }
        [pscustomobject]@{Path=$p;Sha256=$digest;Bytes=$bytes;Text=([Text.UTF8Encoding]::new($false,$true)).GetString($bytes)}
    } finally { $stream.Dispose() }
}
function Read-PrivateDirectory([string]$p) {
    Check-LocalPath $p
    if (++$script:dirReads -gt 64) { throw 'stop' }
    $entries = New-Object 'Collections.Generic.List[string]'
    foreach ($entry in [IO.Directory]::EnumerateFileSystemEntries($p)) {
        if ($entries.Count -ge 256) { throw 'stop' }; $entries.Add($entry)
    }
    $entries.ToArray()
}
function Read-PrivateAcl([string]$p) {
    Check-LocalPath $p
    if (++$script:aclReads -gt 256) { throw 'stop' }
    $item = Get-Item -LiteralPath $p -Force
    $acl = Get-Acl -LiteralPath $p
    [pscustomobject]@{Path=$p;Attributes=$item.Attributes;LastWriteTimeUtc=$item.LastWriteTimeUtc;
        OwnerSid=$acl.GetOwner([Security.Principal.SecurityIdentifier]).Value;
        Sddl=$acl.GetSecurityDescriptorSddlForm([Security.AccessControl.AccessControlSections]::Access -bor
            [Security.AccessControl.AccessControlSections]::Owner -bor [Security.AccessControl.AccessControlSections]::Group)}
}
```

### 2. Narrow local candidate inventory

```powershell
try {
    Check-Time
    $services = @(Get-CimInstance -ClassName Win32_Service -Filter "Name LIKE '%postgres%' OR DisplayName LIKE '%postgres%' OR PathName LIKE '%postgres%' OR PathName LIKE '%pg_ctl%'" -OperationTimeoutSec 5)
    $processes = @(Get-CimInstance -ClassName Win32_Process -Filter "Name='postgres.exe' OR Name='pg_ctl.exe'" -OperationTimeoutSec 5)
    $listeners = @(Get-CimInstance -Namespace root/StandardCimv2 -ClassName MSFT_NetTCPConnection -Filter 'LocalPort=5432 AND State=2' -OperationTimeoutSec 5)
    if ($services.Count -gt 32 -or $processes.Count -gt 64 -or $listeners.Count -gt 32) { throw 'stop' }
    if (-not (Get-Variable initialServices -ErrorAction SilentlyContinue)) {
        $initialServices = $services; $initialProcesses = $processes; $initialListeners = $listeners
    }
} catch { $discoveryStopped = $true; 'PRIVATE_OS_DISCOVERY_STOP'; 'MIGRATION_NO_GO' }
```

The initial snapshot is retained by the final three assignments on the first invocation; do not clear or overwrite those variables. Select exactly one service and one main PostgreSQL process manually. Require a loopback-capable IPv4 listener (`127.0.0.1` or wildcard `0.0.0.0`) owned by that process and either direct service PID equality or the observed `pg_ctl` service parent PID relationship. Reject ambiguity, missing/inaccessible properties, unknown wrappers, unrelated listener owner or missing candidate; do not broaden the query. StartName is the configured identity, not proof of actual process token or service SID. No account-to-SID translation is included; resolve identity/SID, group membership and token trust from existing approved private evidence or leave unresolved.

### 3. Read only manually identified source paths

If neither explicit `config_file` nor an unambiguous `-D` bootstrap is present, require existing private evidence of the service's startup PGDATA/environment before selecting any configuration file; otherwise STOP. Do not substitute the operator's environment or guessed defaults.

For each invocation, privately approve the exact canonical path before pressing Enter. The finite allowlist is: configuration file identified from exact runtime/service arguments; its configuration dependencies; resolved data directory's `postgresql.auto.conf`, `postmaster.opts`, `postmaster.pid`, `PG_VERSION`; resolved HBA and its include/name-list dependencies; referenced ident/map file if relevant. No logs, credential stores, tables, dump files or arbitrary source searching. Missing `include_if_exists` paths require parent inventory/ACL evidence. Missing required files stop. Do not read binary `global/pg_control` with the text helper.

```powershell
try {
    $privatePath = Read-PrivatePath
    $privateTexts.Add((Read-PrivateText $privatePath))
    'PRIVATE_OS_OBSERVATION_RETAINED'
} catch { $discoveryStopped = $true; 'PRIVATE_OS_DISCOVERY_STOP'; 'MIGRATION_NO_GO' }
```

For each explicitly referenced include directory or missing optional file's parent, use this block once (no recursion). Review membership through the approved private inspection mechanism without console rendering; include files in PostgreSQL order, not PowerShell's locale sort (configuration include_dir selects non-dot .conf files in C-locale filename order). Every selected child needs separate path review and bounded read.

```powershell
try {
    $privatePath = Read-PrivatePath
    $privateDirectories.Add([pscustomobject]@{Path=$privatePath;Entries=@(Read-PrivateDirectory $privatePath)})
    'PRIVATE_OS_OBSERVATION_RETAINED'
} catch { $discoveryStopped = $true; 'PRIVATE_OS_DISCOVERY_STOP'; 'MIGRATION_NO_GO' }
```

Resolve manually, retaining exact quoting and source order: service versus running argv; `pg_ctl -o` forwarding; PostgreSQL `-D`, `-c name=value`, long-option equivalents and explicit `config_file`; configuration includes in place, last applicable assignment; actual `data_directory`; that data directory's `postgresql.auto.conf`; startup overrides; resulting `hba_file` and `ident_file`. `config_file` is a startup choice; auto.conf overrides ordinary configuration, command-line settings override file settings. Relative include names are anchored to the including file; relative location settings require the actual server startup directory. The operator shell's current directory/environment is not the server's. Unknown working directory, missing startup environment evidence, ambiguous quoting/encoding, unsupported syntax, include cycles or depth above 8 means UNRESOLVED; do not guess. Never infer effective HBA from PGDATA or `-D` alone. Resolve HBA includes and `@` name lists separately with their own semantics, including quoted tokens and optional absence.

This is manual source analysis, not a PostgreSQL parser. Current disk contents and postmaster.opts are corroboration, not proof of loaded startup values or complete runtime environment. Config sources may have changed since startup. Even fully understood config includes remain unsupported by the existing collector: stop before plan-bound collection and request a reviewed extension/manual-only scope; never flatten files to make it pass. Reference semantics: [file locations](https://www.postgresql.org/docs/18/runtime-config-file-locations.html), [configuration precedence/includes](https://www.postgresql.org/docs/18/config-setting.html), [HBA dependencies/quoting](https://www.postgresql.org/docs/18/auth-pg-hba-conf.html).

### 4. Ownership, DACL and executable corroboration

Repeat for each approved source, binary, include directory, missing optional file's parent, and every distinct ancestor through the volume root. DACL/owner only; SACL reading and account lookup are excluded. Inspect all ACEs privately, including inherited rights, replacement/delete-child exposure and public reads of sensitive sources. Do not infer effective access from SDDL alone or expand the trusted SID set to force acceptance.

```powershell
try {
    $privatePath = Read-PrivatePath
    $privateAcls.Add((Read-PrivateAcl $privatePath))
    'PRIVATE_OS_OBSERVATION_RETAINED'
} catch { $discoveryStopped = $true; 'PRIVATE_OS_DISCOVERY_STOP'; 'MIGRATION_NO_GO' }
```

Fingerprint at most the observed service executable and running main PostgreSQL executable. Paths must come from observed properties and be independently unambiguously parsed; do not execute either binary.

```powershell
try {
    $privatePath = Read-PrivatePath
    Check-LocalPath $privatePath
    if (++$binaryReads -gt 2) { throw 'stop' }
    $stream = [IO.File]::Open($privatePath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try {
        if ($stream.Length -gt 134217728) { throw 'stop' }
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $binaryDigest = ([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-','') }
        finally { $sha.Dispose() }
    } finally { $stream.Dispose() }
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($privatePath)
    $privateBinaries.Add([pscustomobject]@{Path=$privatePath;Sha256=$binaryDigest;FileVersion=$version.FileVersion;ProductVersion=$version.ProductVersion})
    'PRIVATE_OS_OBSERVATION_RETAINED'
} catch { $discoveryStopped = $true; 'PRIVATE_OS_DISCOVERY_STOP'; 'MIGRATION_NO_GO' }
```

### 5. Close the evidence chain and stop

Repeat block 2 once. Compare retained `$initialServices`, `$initialProcesses`, `$initialListeners` against `$services`, `$processes`, `$listeners` privately. Compare selected service identity/state/argv/PID, selected process PID/creation time/parent/argv/executable and listener ownership. Compare `postmaster.pid` main PID, data directory, startup timestamp and port with runtime evidence; `postmaster.opts` with observed argv; PG_VERSION with major 18. Re-read critical source/ACL observations only within the total budgets to identify drift. If budgets prevent necessary checks, stop incomplete. Any mismatch, disappearance, access denial, drift or unresolved association stops without retries, escalation or repair.

The operator and independent reviewers must bridge the same-machine/cluster association to the earlier private SQL evidence and cluster identifier. A port, file hash, directory name or major-version marker alone cannot prove it. Record installation/source paths as OBSERVED, effective-path resolution as MANUALLY_DERIVED with its inputs and gaps, and unproven loaded values/target claims as UNRESOLVED. No effective-path certification or security PASS is produced here.

## Public output and remaining gates

Successful file/directory/ACL/binary blocks emit only `PRIVATE_OS_OBSERVATION_RETAINED`; inventory retains objects silently. Neither is a verification PASS. Only manually transcribe these fixed, sanitized completion statuses after all private review. They are not emitted automatically by the private commands. Do not add counts, hashes of sensitive inputs, error details, machine identifiers or paths. Use STOP instead of COMPLETE if anything is incomplete; the latter means only bounded discovery finished.

```text
PRIVATE_OS_DISCOVERY_COMPLETE
PRIVATE_OS_CONFIG_REVIEW_REQUIRED
PRIVATE_OS_TARGET_ASSOCIATION_REQUIRED
PRIVATE_OS_IDENTITY_ACL_REVIEW_REQUIRED
PRIVATE_OS_PLAN_REVIEW_REQUIRED
MIGRATION_NO_GO
```

Failure public output: `PRIVATE_OS_DISCOVERY_STOP` and `MIGRATION_NO_GO` only. Raw console errors must never be displayed or exported. Close the session after review; managed memory, paging, crash dumps and OS retention are not securely erased by removing variables. No assertions of role absence, HBA isolation or authentication success are renewed.

Read-only guarantees are limited to no intentional writes to PostgreSQL, configuration, services, privileges or target files by these commands. CIM/provider operations, process launch, Windows auditing, filesystem access metadata, antivirus/EDR and paging may cause ordinary OS writes. Read handles block write/delete sharing during each text/hash read; pathname metadata/ACL/version reads are separate. No final-handle canonicalization or hard-link count check is implemented here. Fixed-drive/reparse checks are best effort and do not defeat aliases, SUBST, hard links or path races. Operator must exclude these from private path provenance; suspected aliases/links or concurrent changes stop. No automatic Windows effective-access calculation, group/privilege expansion, actual service token/SID validation, service-object DACL analysis or trusted administrator threat protection is supplied. Those are explicit manual gates before the existing collector plan can be trusted.

Next steps after operator discovery are independent private Database/Security review of source resolution, target association, service/account SID trust, SCM change rights and ACL dependencies; only then a completed private plan with exact hashes and separately authorized plan-bound collection. No collector invocation is included here. Later provisioning/authentication checks and deployment remain separately gated. No commit or push.

## Offline validation and independent reviews

This privacy revision supersedes earlier acceptance of this procedure. The eight pinned collector artifacts and tool ReviewId remain unchanged. Commands are presented for review only. Validation uses synthetic fixtures and AST parsing only; no live discovery is performed. Review results follow after validation.
- **Database Engineer: accepted this revision.** Independent read-only review retained PostgreSQL precedence, separate dependency semantics, loaded-value limitations and collector rejection gates; all six blocks parsed without errors. No live discovery.
- **Security Engineer: accepted this revision with byte-retention correction applied.** Independent read-only review confirmed hidden path input, in-memory retention, fixed output/failure handling and unchanged security bounds. All six blocks parsed without execution. No live discovery.
- **Lead offline validation:** `Test-PrivateOsDiscoveryProcedure.ps1` uses only synthetic in-memory fixtures/mocked readers for inventory, text, directory, ACL, private exception and stopped-session paths; output allowlists and retained objects passed. All six blocks parsed; binary retention checked statically only, not executed. No real OS/PostgreSQL observation or evidence used. The normal test-file invocation was blocked by local execution policy; the synthetic test source was evaluated in the existing session without changing policy. `git diff --check` passed. No pinned collector artifact changed.
- Operational limitations remain: no private viewer is implemented or approved here; actual bytes, argv, identities, ACLs, source resolution and target association remain unverified. Future live use must STOP unless the mandatory inspection/retention gate is satisfied. This revision grants no additional authorization, produces no security PASS, and leaves migration NO-GO. No commit or push.