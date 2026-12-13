[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupDirectory,
    [Parameter(Mandatory)][string]$BackupRole,
    [Parameter(Mandatory)][string]$Image,
    [Parameter(Mandatory)][string]$RunId
)
$ErrorActionPreference = 'Stop'
# OFFLINE ONLY. Returns reviewable argument arrays; never invokes a native process,
# opens a connection, reads credentials, or writes an artifact. Not an executor.
if ($RunId -cnotmatch '^[a-f0-9]{32}$') { throw 'Invalid run identifier.' }
if ($BackupRole -cnotmatch '^[a-z][a-z0-9_]{0,62}$') { throw 'Invalid backup role.' }
if ($Image -cnotmatch '^postgres:18\.6@sha256:[a-f0-9]{64}$') { throw 'An explicitly reviewed PostgreSQL 18.6 image digest is required.' }
if ($BackupDirectory -cnotmatch '^[A-Za-z]:\\' -or $BackupDirectory -match '[\x00-\x1f"<>|]' -or $BackupDirectory.Substring(2).Contains(':')) { throw 'Use a local absolute backup directory.' }
$directory = [IO.Path]::GetFullPath($BackupDirectory).TrimEnd('\')
if ($directory.Length -lt 4) { throw 'Drive roots are not protected backup directories.' }
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..')).TrimEnd('\')
if ($directory.Equals($repository, [StringComparison]::OrdinalIgnoreCase) -or
    $directory.StartsWith($repository + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Backup artifacts must be outside the repository.' }
if (!(Test-Path -LiteralPath $directory -PathType Container)) { throw 'Backup directory must already exist with reviewed restrictive ACLs.' }
$cursor = $directory
while ($cursor) {
    if ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked backup directories are forbidden.' }
    $parent = [IO.Directory]::GetParent($cursor)
    if ($null -eq $parent) { break }
    $cursor = $parent.FullName
}
$archive = Join-Path $directory ('sportstats-' + $RunId + '.dump')
if (Test-Path -LiteralPath $archive) { throw 'Archive already exists; never overwrite evidence.' }
$name = 'sportstats-recovery-' + $RunId
$pipe = 'npipe:////./pipe/dockerDesktopLinuxEngine'
$createArguments = @(
    '--host', $pipe, 'create', '--pull=never', '--name', $name,
    '--label', ('sportstats.recovery-owner=' + $RunId),
    '--label', 'sportstats.purpose=phase29i-recovery',
    '--network', 'none', '--read-only', '--security-opt', 'no-new-privileges=true',
    '--log-driver', 'none', '--memory', '6g', '--cpus', '2', '--pids-limit', '256', '--stop-timeout', '10',
    '--tmpfs', '/var/lib/postgresql:rw,nosuid,nodev,size=2g',
    '--tmpfs', '/recovery:rw,nosuid,nodev,noexec,size=1g',
    '--tmpfs', '/var/run/postgresql:rw,nosuid,nodev,size=16m',
    '--tmpfs', '/tmp:rw,nosuid,nodev,noexec,size=64m',
    '--env', 'POSTGRES_HOST_AUTH_METHOD=trust', '--env', 'POSTGRES_DB=sportstats_restore',
    $Image, 'postgres', '-c', 'listen_addresses=',
    '-c', 'unix_socket_directories=/var/run/postgresql',
    '-c', 'statement_timeout=600000', '-c', 'lock_timeout=5000'
)
$commands = @(
    [ordered]@{ Stage='Backup'; Executable='C:\Program Files\PostgreSQL\18\bin\pg_dump.exe'; Arguments=@('--host=127.0.0.1','--port=5432','--dbname=sportstats_test',('--username=' + $BackupRole),'--password','--format=custom','--lock-wait-timeout=5s',('--file=' + $archive)); TimeoutSeconds=900; RequiresApproval='Source backup, full coverage, quiescence and protected baseline' },
    [ordered]@{ Stage='InspectArchive'; Executable='C:\Program Files\PostgreSQL\18\bin\pg_restore.exe'; Arguments=@('--list',$archive); TimeoutSeconds=60; RequiresApproval='Local archive inspection only; protect its output' },
    [ordered]@{ Stage='CreateIsolatedContainer'; Executable='docker.exe'; Arguments=$createArguments; TimeoutSeconds=60; RequiresApproval='Isolated Docker creation on verified local Linux engine; resource sizes reviewed' }
)
# Commands after create must use the exact returned container ID, after ownership and
# isolation inspection. Deliberately no executable template for rm, start or restore:
# the operator procedure gates those on observed state, archive SHA256 and prerequisites.
[ordered]@{
    Mode='OFFLINE_REVIEW_ONLY_NOT_EXECUTABLE'
    Target='127.0.0.1:5432/sportstats_test'
    ClusterIdentifier='7695811824955025708'
    RunId=$RunId
    ContainerName=$name
    Archive=$archive
    Commands=$commands
    Blockers=@('Explicit per-stage authorization','Successful pinned read-only backup privilege and prerequisite audit','Protected source data/schema/security evidence','Reviewed image metadata and local engine','Approved inventory-derived isolated prerequisite SQL','Passed capacity admission and observed artifact recheck','Reviewed exact supervisor command digests and owned container identity')
} | ConvertTo-Json -Depth 8
