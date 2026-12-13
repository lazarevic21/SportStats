# Definitions only. No service, file, permission or network observation on load.
function Test-HbaOsFixedDrive {
    param([string]$Path)
    $drive=[IO.DriveInfo]::new($Path.Substring(0,3))
    if ($drive.DriveType -ne [IO.DriveType]::Fixed) {throw 'HBA_OS_PATH_REJECTED'}
}
function Assert-HbaOsLocalPath {
    param([string]$Path)
    if ($Path -notmatch '^[A-Za-z]:\\[^\x00-\x1f]+$' -or $Path.Substring(2) -match '[:/*?"<>|]' -or
        $Path -match '\\(\.|\.\.)(\\|$)|[ .](\\|$)|\\\\') {throw 'HBA_OS_PATH_REJECTED'}
    Test-HbaOsFixedDrive $Path
    $cursor=[IO.Path]::GetFullPath($Path)
    while ($cursor) {
        if (Test-Path -LiteralPath $cursor) {
            $item=Get-Item -LiteralPath $cursor -Force -ErrorAction Stop
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'HBA_OS_PATH_REJECTED'}
        }
        $parent=[IO.Directory]::GetParent($cursor)
        if ($null -eq $parent) {break}; $cursor=$parent.FullName
    }
}
function Initialize-HbaOsHandleType {
    if ('SportStatsHbaFileIdentity' -as [type]) {return}
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
public static class SportStatsHbaFileIdentity {
 [StructLayout(LayoutKind.Sequential)] public struct Info {
  public uint Attributes; public System.Runtime.InteropServices.ComTypes.FILETIME Creation;
  public System.Runtime.InteropServices.ComTypes.FILETIME Access; public System.Runtime.InteropServices.ComTypes.FILETIME Write;
  public uint Volume; public uint SizeHigh; public uint SizeLow; public uint Links; public uint IndexHigh; public uint IndexLow;
 }
 [DllImport("kernel32.dll", SetLastError=true)]
 public static extern bool GetFileInformationByHandle(SafeFileHandle handle, out Info info);
 [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
 public static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, System.Text.StringBuilder path, uint size, uint flags);
}
'@ -ErrorAction Stop | Out-Null
}
function Read-HbaOsBoundedFile {
    param([string]$Path,[int]$Limit=262144,[switch]$HashOnly)
    Assert-HbaOsLocalPath $Path
    if (!(Test-Path -LiteralPath $Path)) {return $null}
    Initialize-HbaOsHandleType
    $stream=[IO.File]::Open($Path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try {
        $identity=New-Object SportStatsHbaFileIdentity+Info
        if (![SportStatsHbaFileIdentity]::GetFileInformationByHandle($stream.SafeFileHandle,[ref]$identity) -or
            $identity.Links -ne 1 -or ($identity.Attributes -band 1024) -or $stream.Length -gt $Limit) {throw 'HBA_OS_FILE_REJECTED'}
        $finalPath=New-Object Text.StringBuilder 32768
        $length=[SportStatsHbaFileIdentity]::GetFinalPathNameByHandle($stream.SafeFileHandle,$finalPath,32768,0)
        if ($length -eq 0 -or $length -ge 32768 -or !$finalPath.ToString().StartsWith('\\?\') -or
            !$finalPath.ToString().Substring(4).Equals([IO.Path]::GetFullPath($Path),[StringComparison]::OrdinalIgnoreCase)) {throw 'HBA_OS_FILE_REJECTED'}
        if ($HashOnly) {
            $sha=[Security.Cryptography.SHA256]::Create()
            try {$hash=([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-','').ToLowerInvariant()} finally {$sha.Dispose()}
            return $hash
        }
        $bytes=New-Object byte[] ([int]$stream.Length)
        $offset=0
        while ($offset -lt $bytes.Length) {
            $read=$stream.Read($bytes,$offset,$bytes.Length-$offset)
            if ($read -le 0) {throw 'HBA_OS_FILE_REJECTED'}; $offset+=$read
        }
        [pscustomobject]@{Bytes=$bytes;LinkCount=[int]$identity.Links}
    } finally {$stream.Dispose()}
}
function Read-HbaOsDirectory {
    param([string]$Path)
    Assert-HbaOsLocalPath $Path
    $entries=New-Object Collections.Generic.List[string]
    foreach ($entry in [IO.Directory]::EnumerateFileSystemEntries($Path)) {
        if ($entries.Count -ge 256) {throw 'HBA_OS_DIRECTORY_REJECTED'}
        $entries.Add([IO.Path]::GetFileName($entry))
    }
    [pscustomobject]@{Entries=[string[]]$entries.ToArray()}
}
function Read-HbaOsSecurity {
    param([string]$Path)
    Assert-HbaOsLocalPath $Path
    $acl=Get-Acl -LiteralPath $Path -ErrorAction Stop
    $raw=New-Object Security.AccessControl.RawSecurityDescriptor($acl.GetSecurityDescriptorBinaryForm(),0)
    $unsupported=$false
    foreach ($ace in $raw.DiscretionaryAcl) {
        if ($ace.AceType -notin @([Security.AccessControl.AceType]::AccessAllowed,[Security.AccessControl.AceType]::AccessDenied)) {$unsupported=$true}
        if (($ace.AccessMask -band 4026531840) -ne 0) {$unsupported=$true}
    }
    $aces=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]) | ForEach-Object {
        [pscustomobject]@{Sid=$_.IdentityReference.Value;Allow=($_.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow);
            Rights=[int64]$_.FileSystemRights;InheritOnly=(($_.PropagationFlags -band [Security.AccessControl.PropagationFlags]::InheritOnly) -ne 0);Unsupported=$unsupported}
    })
    [pscustomobject]@{OwnerSid=$acl.GetOwner([Security.Principal.SecurityIdentifier]).Value;NullDacl=($null -eq $raw.DiscretionaryAcl);Aces=$aces;
        Unsupported=$unsupported;Fingerprint=(Get-HbaOsBytesHash $acl.GetSecurityDescriptorBinaryForm())}
}
function Get-HbaOsFirstExecutable {
    param([string]$CommandLine)
    if ($CommandLine -cmatch '^"([^"\r\n]+)"(?:\s|$)') {return $Matches[1]}
    if ($CommandLine -cmatch '^([^\s"\r\n]+)(?:\s|$)') {return $Matches[1]}
    throw 'HBA_OS_COMMAND_REJECTED'
}
function Assert-HbaOsPlanPath {
    param([string]$Path,$Plan)
    Assert-HbaOsLocalPath $Path
    $approved=$false
    foreach ($root in $Plan.PinnedRoots) {
        if ($root -notmatch '^[A-Za-z]:\\.+[^\\]$') {throw 'HBA_OS_PATH_REJECTED'}
        Assert-HbaOsLocalPath $root
        if ($Path.Equals($root,[StringComparison]::OrdinalIgnoreCase) -or $Path.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)) {$approved=$true}
    }
    if (!$approved) {throw 'HBA_OS_PATH_REJECTED'}
}
function Read-HbaOsService {
    param([string]$Name,$Plan)
    if ($Name -cnotmatch '^[A-Za-z0-9_.-]{1,128}$') {throw 'HBA_OS_SERVICE_REJECTED'}
    $services=@(Get-CimInstance -ClassName Win32_Service -Filter ("Name='"+$Name+"'") -OperationTimeoutSec 5 -ErrorAction Stop)
    if ($services.Count -ne 1) {throw 'HBA_OS_SERVICE_REJECTED'}
    $service=$services[0]
    $account=$service.StartName
    if ($account -ieq 'LocalSystem') {$sid='S-1-5-18'} else {
        if ($account.StartsWith('.\')) {$account=$env:COMPUTERNAME+$account.Substring(1)}
        $sid=([Security.Principal.NTAccount]::new($account)).Translate([Security.Principal.SecurityIdentifier]).Value
    }
    $exe=Get-HbaOsFirstExecutable $service.PathName
    if ($exe -cne $Plan.ServiceExecutablePath) {throw 'HBA_OS_SERVICE_REJECTED'}
    Assert-HbaOsPlanPath $exe $Plan
    [pscustomobject]@{State=[string]$service.State;StartSid=$sid;CommandSha256=(Get-HbaOsBytesHash ([Text.Encoding]::UTF8.GetBytes($service.PathName)));
        ExecutablePath=$exe;ExecutableSha256=(Read-HbaOsBoundedFile $exe 134217728 -HashOnly);ProcessId=[int]$service.ProcessId}
}
function Read-HbaOsRuntime {
    param($Plan)
    $pidFiles=@($Plan.Files | Where-Object {$_.Kind -ceq 'PID'})
    if ($pidFiles.Count -ne 1 -or $pidFiles[0].Path -cne ($Plan.DataDirectory+'\postmaster.pid')) {throw 'HBA_OS_RUNTIME_REJECTED'}
    Assert-HbaOsPlanPath $pidFiles[0].Path $Plan
    $pidBytes=Read-HbaOsBoundedFile $pidFiles[0].Path
    $text=([Text.UTF8Encoding]::new($false,$true)).GetString($pidBytes.Bytes)
    $first=($text -split '\r?\n')[0]
    if ($first -cnotmatch '^[1-9][0-9]{0,9}$' -or [uint64]$first -gt 2147483647) {throw 'HBA_OS_RUNTIME_REJECTED'}
    $runtimePid=[int]$first
    $processes=@(Get-CimInstance -ClassName Win32_Process -Filter ('ProcessId='+$runtimePid) -OperationTimeoutSec 5 -ErrorAction Stop)
    if ($processes.Count -ne 1 -or !$processes[0].CommandLine -or !$processes[0].ExecutablePath) {throw 'HBA_OS_RUNTIME_REJECTED'}
    $process=$processes[0]
    if ((Get-HbaOsFirstExecutable $process.CommandLine) -cne $process.ExecutablePath -or $process.ExecutablePath -cne $Plan.RuntimeExecutablePath) {throw 'HBA_OS_RUNTIME_REJECTED'}
    Assert-HbaOsPlanPath $process.ExecutablePath $Plan
    $listeners=@(Get-CimInstance -Namespace root/StandardCimv2 -ClassName MSFT_NetTCPConnection -Filter 'LocalPort=5432 AND State=2' -OperationTimeoutSec 5 -ErrorAction Stop)
    if ($listeners.Count -gt 32) {throw 'HBA_OS_RUNTIME_REJECTED'}
    $owns=@($listeners | Where-Object {[int]$_.OwningProcess -eq $runtimePid -and $_.LocalAddress -in @('127.0.0.1','0.0.0.0')}).Count -gt 0
    [pscustomobject]@{ProcessId=$runtimePid;PostmasterPid=$runtimePid;ParentProcessId=[int]$process.ParentProcessId;ExecutablePath=[string]$process.ExecutablePath;
        ExecutableSha256=(Read-HbaOsBoundedFile $process.ExecutablePath 134217728 -HashOnly);
        CommandSha256=(Get-HbaOsBytesHash ([Text.Encoding]::UTF8.GetBytes($process.CommandLine)));ListenerOwns5432Loopback=$owns}
}
