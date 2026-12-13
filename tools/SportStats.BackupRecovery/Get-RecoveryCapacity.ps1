[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupDirectory,
    [Parameter(Mandatory)][long]$DatabaseBytes,
    [Parameter(Mandatory)][long]$RowCount,
    [Parameter(Mandatory)][long]$DockerAvailableMemoryBytes,
    [long]$DataTmpfsBytes=2147483648,
    [long]$RecoveryTmpfsBytes=1073741824,
    [long]$ContainerMemoryBytes=6442450944
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'RecoveryValidation.ps1')
try {
    if ($BackupDirectory -cnotmatch '^[A-Za-z]:\\' -or $BackupDirectory.Substring(2).Contains(':')) { throw 'invalid' }
    $full=[IO.Path]::GetFullPath($BackupDirectory).TrimEnd('\')
    $repository=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..')).TrimEnd('\')
    if ($full.Length -lt 4 -or $full.Equals($repository,[StringComparison]::OrdinalIgnoreCase) -or
        $full.StartsWith($repository+'\',[StringComparison]::OrdinalIgnoreCase) -or !(Test-Path -LiteralPath $full -PathType Container)) { throw 'invalid' }
    $cursor=$full
    while ($cursor) {
        if ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'invalid' }
        $parent=[IO.Directory]::GetParent($cursor)
        if ($null -eq $parent) { break }; $cursor=$parent.FullName
    }
    $drive=New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($full))
    if (!$drive.IsReady -or $drive.DriveType -ne [IO.DriveType]::Fixed) { throw 'invalid' }
    $result=Get-RecoveryCapacityAssessment -DatabaseBytes $DatabaseBytes -RowCount $RowCount -BackupFreeBytes $drive.AvailableFreeSpace -DataTmpfsBytes $DataTmpfsBytes -RecoveryTmpfsBytes $RecoveryTmpfsBytes -ContainerMemoryBytes $ContainerMemoryBytes -DockerAvailableMemoryBytes $DockerAvailableMemoryBytes
    $result | ConvertTo-Json -Compress
    exit 0
} catch { Write-Error 'RC_CAPACITY/REJECTED' -ErrorAction Continue; exit 1 }
