[CmdletBinding()]
param([switch]$ApproveSelfValidation,[switch]$Worker)
# Execution requires separate explicit authorization; import is not approval.
$ErrorActionPreference='Stop'
$VerbosePreference='SilentlyContinue'; $DebugPreference='SilentlyContinue'
$WarningPreference='SilentlyContinue'; $InformationPreference='SilentlyContinue'; $ProgressPreference='SilentlyContinue'
$result='SELF|VALIDATION_PROTOCOL_FAILED'
try {
    if(!$ApproveSelfValidation -or [Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT){throw 'GUARD'}
    # Dot-source in this scope so the clean worker can validate its result.
    # Capture import output rather than permitting it onto the public protocol.
    $importOutput=@(. (Join-Path $PSScriptRoot 'LocalHbaSelfValidation.ps1') *>&1)
    if($importOutput.Count -ne 0){throw 'IMPORT_PROTOCOL'}
    if($Worker){
        $lines=@(& {
            . (Join-Path $PSScriptRoot 'LocalHbaWindowsVerification.ps1')
            Invoke-LocalHbaSelfValidation
        } *>&1)
        $result=ConvertFrom-LocalHbaSelfProtocol $lines
    } else {
        $info=New-Object Diagnostics.ProcessStartInfo
        $info.FileName=Join-Path $PSHOME 'powershell.exe'
        $info.Arguments='-NoProfile -NonInteractive -NoLogo -File "'+$PSCommandPath+'" -ApproveSelfValidation -Worker'
        $info.UseShellExecute=$false; $info.CreateNoWindow=$true
        $info.RedirectStandardOutput=$true; $info.RedirectStandardError=$true; $info.RedirectStandardInput=$true
        $child=New-Object Diagnostics.Process
        $child.StartInfo=$info
        $result=Receive-LocalHbaSelfWorker $child
    }
} catch {$result='SELF|VALIDATION_PROTOCOL_FAILED'}
$result
if($result -ceq 'SELF|OPEN_CLOSE_VALIDATED'){exit 0}
exit 2
