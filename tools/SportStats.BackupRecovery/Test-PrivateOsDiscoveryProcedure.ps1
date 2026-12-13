# Offline-only: parse procedure, execute helpers and synthetic mocked read blocks.
$ErrorActionPreference = 'Stop'
$docPath = Join-Path $PSScriptRoot '../../docs/phase-02-9i-windows-private-os-discovery.md'
$doc = [IO.File]::ReadAllText($docPath)
$blocks = @([regex]::Matches($doc, '(?s)```powershell\s*\r?\n(.*?)```') | ForEach-Object { $_.Groups[1].Value })
if ($blocks.Count -ne 6) { throw 'Unexpected block count' }
foreach ($block in $blocks) {
    $tokens=$null; $errors=$null
    $null = [Management.Automation.Language.Parser]::ParseInput($block,[ref]$tokens,[ref]$errors)
    if ($errors.Count) { throw 'Parse failed' }
    if ($block -match 'Format-List|Format-Table|Write-Host|Out-File|Set-Content|Export-') { throw 'Output sink found' }
}
# Definitions only: no OS readers invoked. Every invoked reader below is replaced.
. ([scriptblock]::Create($blocks[0]))
function Read-PrivatePath { 'SYNTHETIC_PATH_SECRET' }
function Read-PrivateText { param($p) Check-Time; [pscustomobject]@{Path=$p;Text='SYNTHETIC_CONFIG_SECRET';Sha256='SYNTHETIC_HASH_SECRET'} }
function Read-PrivateDirectory { param($p) Check-Time; 'SYNTHETIC_CHILD_SECRET' }
function Read-PrivateAcl { param($p) Check-Time; [pscustomobject]@{Path=$p;Sddl='SYNTHETIC_ACL_SECRET';OwnerSid='SYNTHETIC_ID_SECRET'} }
function Get-CimInstance { [pscustomobject]@{CommandLine='SYNTHETIC_ARGV_SECRET';PathName='SYNTHETIC_PATH_SECRET';StartName='SYNTHETIC_ID_SECRET'} }
foreach ($index in @(1,2,3,4)) {
    $output = @(. ([scriptblock]::Create($blocks[$index])) *>&1)
    if ($index -eq 1) { if($output.Count -ne 0){throw 'Inventory leaked output'} }
    elseif (($output -join '|') -cne 'PRIVATE_OS_OBSERVATION_RETAINED') { throw 'Read output failed allowlist' }
}
if ($privateTexts.Count -ne 1 -or $privateDirectories.Count -ne 1 -or $privateAcls.Count -ne 1) { throw 'Retention failed' }
function Read-PrivateText { throw 'SYNTHETIC_EXCEPTION_SECRET' }
$output = @(. ([scriptblock]::Create($blocks[2])) *>&1)
if (($output -join '|') -cne 'PRIVATE_OS_DISCOVERY_STOP|MIGRATION_NO_GO' -or -not $discoveryStopped) { throw 'Failure output failed allowlist' }
$output = @(. ([scriptblock]::Create($blocks[1])) *>&1)
if (($output -join '|') -cne 'PRIVATE_OS_DISCOVERY_STOP|MIGRATION_NO_GO') { throw 'Stop latch failed' }
# The binary block contains static .NET calls: inspect AST, never open a live binary.
if ($blocks[5] -notmatch '\$binaryDigest = ' -or $blocks[5] -notmatch '\$privateBinaries.Add\(') { throw 'Binary retention missing' }
'PRIVATE_OS_SYNTHETIC_VALIDATION_PASS'