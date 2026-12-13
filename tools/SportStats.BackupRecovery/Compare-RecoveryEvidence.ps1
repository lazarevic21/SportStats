[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourceDirectory,
    [Parameter(Mandatory)][string]$RestoredDirectory
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'RecoveryValidation.ps1')
try {
    foreach ($kind in @('prerequisites','security','data')) {
        Compare-RecoveryJsonManifest -Source (Join-Path $SourceDirectory ($kind+'.jsonl')) -Restored (Join-Path $RestoredDirectory ($kind+'.jsonl')) -Kind $kind
    }
    'RC_COMPARE/ALL_PASS'
    exit 0
} catch { Write-Error 'RC_COMPARE/REJECTED' -ErrorAction Continue; exit 1 }
