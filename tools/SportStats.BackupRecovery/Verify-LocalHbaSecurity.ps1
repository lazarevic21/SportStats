[CmdletBinding()]
param([switch]$ApproveLocalInspection,[switch]$Worker,[switch]$DiagnosticStages)
# No private arguments or observations leave the worker. Loading this entrypoint is not approval.
$ErrorActionPreference='Stop'
$VerbosePreference='SilentlyContinue'; $DebugPreference='SilentlyContinue'
$WarningPreference='SilentlyContinue'; $InformationPreference='SilentlyContinue'; $ProgressPreference='SilentlyContinue'
$ids=@('SERVICE_LISTENER','CONFIG_SOURCE','HBA_POLICY','FILE_PERMISSIONS','SOURCE_DRIFT','TARGET_IDENTITY','SERVICE_TRUST','OVERALL')
$diagnostic=@{Stage='ENTRY_GUARD'}
function Unresolved {
    foreach($id in $ids){'UNRESOLVED|'+$id}
    # Reflect only source-defined enum literals, never exception or provider data.
    if($DiagnosticStages){
        $stage='INTERNAL'
        if($diagnostic.Stage -cmatch '\A(ENTRY_GUARD|DEPENDENCY_IMPORT|CIM_INVENTORY|SERVICE_ASSOCIATION|ASSOCIATION_(CANDIDATES|SERVICE_STATE|SERVICE_STARTUP|SERVICE_NAME|LISTENER|PROCESS|PROCESS_MATCH|PROCESS_METADATA|PROCESS_CREATION_MISSING|PROCESS_EXECUTABLE_MISSING|PROCESS_BOTH_MISSING|PROCESS_STARTUP|RUNTIME_MATCH|PARENT|NATIVE_PREPARE|NATIVE_TIMEZONE|NATIVE_CREATION_NORMALIZE|NATIVE_PID|NATIVE_INITIALIZE|NATIVE_OPEN|NATIVE_OPEN_(INITIALIZATION_FAILED|INVOCATION_FAILED|ACCESS_REFUSED|TARGET_UNAVAILABLE_OR_INVALID|FAILED_UNCLASSIFIED|REPLY_OR_HANDLE_INVALID|CLEANUP_FAILED|TIMEOUT)|NATIVE_IMAGE_QUERY|NATIVE_PROCESS_TIMES|NATIVE_CREATION_MATCH|NATIVE_IMAGE_PATH|NATIVE_CLEANUP)|SOURCE_CHECKS|CHECKS_FINISHED|WORKER_START|WORKER_STREAM|WORKER_TIMEOUT|WORKER_OUTPUT_LIMIT|WORKER_STDERR|WORKER_EXIT|WORKER_PROTOCOL|WORKER_CLEANUP)\z'){$stage=$diagnostic.Stage}
        'UNRESOLVED|STAGE_'+$stage
    }
}
try {
    if(!$ApproveLocalInspection -or [Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT){Unresolved; exit 2}
    if($Worker){
        $diagnostic.Stage='DEPENDENCY_IMPORT'
        # Existing artifacts imported for only their bounded file/SID ACL helpers. Never call their service reader/account translation.
        $lines=@(& {
            . (Join-Path $PSScriptRoot 'HbaOsReview.ps1')
            . (Join-Path $PSScriptRoot 'HbaOsWindows.ps1')
            . (Join-Path $PSScriptRoot 'LocalHbaVerification.ps1')
            . (Join-Path $PSScriptRoot 'LocalHbaWindowsVerification.ps1')
            Invoke-LocalHbaWindowsVerification -Diagnostic $diagnostic
        } *>&1)
        if($DiagnosticStages){$lines+='UNRESOLVED|STAGE_'+$diagnostic.Stage}
    } else {
        $diagnostic.Stage='WORKER_START'
        $info=New-Object Diagnostics.ProcessStartInfo
        $info.FileName=Join-Path $PSHOME 'powershell.exe'
        $info.Arguments='-NoProfile -NonInteractive -NoLogo -File "'+$PSCommandPath+'" -ApproveLocalInspection -Worker'
        if($DiagnosticStages){$info.Arguments+=' -DiagnosticStages'}
        $info.UseShellExecute=$false; $info.CreateNoWindow=$true
        $info.RedirectStandardOutput=$true; $info.RedirectStandardError=$true; $info.RedirectStandardInput=$true
        $child=New-Object Diagnostics.Process
        $child.StartInfo=$info
        $diagnostic.Stage='DEPENDENCY_IMPORT'
        . (Join-Path $PSScriptRoot 'LocalHbaWindowsVerification.ps1')
        $lines=@(Receive-LocalHbaWorker $child -Diagnostic $diagnostic -DiagnosticStages:$DiagnosticStages)
    }
    $diagnostic.Stage='DEPENDENCY_IMPORT'
    . (Join-Path $PSScriptRoot 'LocalHbaWindowsVerification.ps1')
    $diagnostic.Stage='WORKER_PROTOCOL'
    $lines=@(ConvertFrom-LocalHbaProtocol $lines -DiagnosticStages:$DiagnosticStages)
    $lines
    if($lines -ccontains 'FAIL|OVERALL'){exit 1}
    if($lines -ccontains 'UNRESOLVED|OVERALL'){exit 2}
    exit 0
} catch {Unresolved; exit 2}
