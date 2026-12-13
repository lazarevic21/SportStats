param([string]$ToolRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
# Definitions and injected fixtures only: never invoke the real entrypoint,
# create a process, obtain a host PID, or compile/call a Windows native API.
. ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $ToolRoot 'LocalHbaSelfValidation.ps1'))))
$script:checks=0
function Check($ok){if(!$ok){throw 'OFFLINE_SELF_SYNTHETIC_FAILED'};$script:checks++}
class OfflineSelfReply { [bool]$Success;[IntPtr]$Handle;[int]$Error }
function Reply($success=$true,$handle=77,$errorNumber=0){$r=[OfflineSelfReply]::new();$r.Success=$success;$r.Handle=[IntPtr]([long]$handle);$r.Error=$errorNumber;$r}
function Reset-Fixture {$script:mode='OK';$script:closed=@();$script:operations=@();$script:boundCalls=0;$script:diagnostic=@{Stage=''}; $script:ownCalls=0;$script:forceCloseFailure=$false}
$native={param($operation,$value,$capacity)
    $script:operations+=$operation
    if($operation -eq 'Close'){
        $script:closed+=[long]$value
        if($script:forceCloseFailure){throw 'PRIVATE_CLOSE'}
        switch($script:mode){CloseThrow {throw 'PRIVATE_CLOSE'};CloseDenied {Reply $false 0 5};CloseMalformed {[pscustomobject]@{Success=$true;Error=0}};default {Reply $true 0 0}}
        return
    }
    Check ($operation -ceq 'Open');Check ($value -eq 42)
    switch($script:mode){
        InitializeThrow {$script:diagnostic.Stage='ASSOCIATION_NATIVE_INITIALIZE';throw 'PRIVATE_INITIALIZE'}
        InvokeThrow {$script:diagnostic.Stage='ASSOCIATION_NATIVE_OPEN';throw 'PRIVATE_INVOKE'}
        Denied {Reply $false 0 5}
        OtherFailure {Reply $false 0 87}
        Inconsistent {Reply $false 77 5}
        ErrorSuccess {Reply $true 77 5}
        Zero {Reply $true 0 0}
        MinusOne {Reply $true -1 0}
        FailedMinusOne {Reply $false -1 5}
        Null {return $null}
        Untyped {[pscustomobject]@{Success=$true;Handle=[IntPtr]77;Error=0}}
        Inject {'PRIVATE_INJECTION';Reply}
        Multiple {Reply;Reply $true 78}
        Duplicate {Reply;Reply}
        ReplyThenThrow {Reply;$script:diagnostic.Stage='ASSOCIATION_NATIVE_OPEN';throw 'PRIVATE_AFTER_HANDLE'}
        ErrorStream {Reply;Write-Error 'PRIVATE_ERROR' -ErrorAction Continue}
        default {Reply}
    }
}
function Run-Fixture {
    @(Invoke-LocalHbaSelfValidation -NativeProcess $native -ReplyType ([OfflineSelfReply]) -OwnProcessId {$script:ownCalls++;42} -Bound {$script:boundCalls++} -Diagnostic $script:diagnostic *>&1)
}
function Expect($category){$out=@(Run-Fixture);Check ($out.Count -eq 1);Check ($out[0] -ceq ('SELF|'+$category));Check (($out -join '|') -notmatch 'PRIVATE|Exception|42|77|78');Check ($script:ownCalls -eq 1);Check (@($script:operations|Where-Object {$_ -in @('Query','Times')}).Count -eq 0)}
Reset-Fixture;$script:mode='FailedMinusOne';Expect 'REPLY_OR_HANDLE_INVALID';Check ($script:closed.Count -eq 0)
foreach($case in @(@('OK','OPEN_CLOSE_VALIDATED'),@('InitializeThrow','INITIALIZATION_FAILED'),@('InvokeThrow','INVOCATION_FAILED'),@('Denied','OPEN_ACCESS_REFUSED'),@('OtherFailure','OPEN_FAILED_UNCLASSIFIED'),@('Inconsistent','REPLY_OR_HANDLE_INVALID'),@('ErrorSuccess','REPLY_OR_HANDLE_INVALID'),@('Zero','REPLY_OR_HANDLE_INVALID'),@('MinusOne','REPLY_OR_HANDLE_INVALID'),@('Null','REPLY_OR_HANDLE_INVALID'),@('Untyped','REPLY_OR_HANDLE_INVALID'),@('Inject','VALIDATION_PROTOCOL_FAILED'),@('Multiple','REPLY_OR_HANDLE_INVALID'),@('Duplicate','REPLY_OR_HANDLE_INVALID'),@('ReplyThenThrow','INVOCATION_FAILED'),@('ErrorStream','VALIDATION_PROTOCOL_FAILED'),@('CloseThrow','CLEANUP_FAILED'),@('CloseDenied','CLEANUP_FAILED'),@('CloseMalformed','CLEANUP_FAILED'))){
    Reset-Fixture;$script:mode=$case[0];Expect $case[1]
    $expected=if($script:mode -eq 'Multiple'){'77,78'}elseif($script:mode -in @('InitializeThrow','InvokeThrow','Denied','OtherFailure','Zero','MinusOne','Null')){''}else{'77'}
    Check (($script:closed -join ',') -ceq $expected)
}
foreach($mode in @('Inconsistent','ErrorSuccess','Inject','Multiple','ReplyThenThrow')){Reset-Fixture;$script:mode=$mode;$script:forceCloseFailure=$true;Expect 'CLEANUP_FAILED';Check ($script:closed.Count -ge 1)}
foreach($at in @(1,2)){
    Reset-Fixture
    $out=@(Invoke-LocalHbaSelfValidation -NativeProcess $native -ReplyType ([OfflineSelfReply]) -OwnProcessId {42} -Bound {$script:boundCalls++;if($script:boundCalls -eq $at){throw 'PRIVATE_TIMEOUT'}} -Diagnostic $script:diagnostic *>&1)
    Check ($out.Count -eq 1);Check ($out[0] -ceq 'SELF|VALIDATION_TIMEOUT');Check ($script:closed.Count -eq $(if($at -eq 1){0}else{1}))
}
function Fake-Worker($Output,$ErrorText,[bool]$Exited=$true){
    $f=[pscustomobject]@{StandardOutput=[IO.StringReader]::new($Output);StandardError=[IO.StringReader]::new($ErrorText);StandardInput=[IO.StringWriter]::new();HasExited=$Exited;ExitCode=0;Killed=$false;Disposed=$false;CanTerminate=$true;StartInfo=$null}
    $f|Add-Member ScriptMethod Start {return $true}
    $f|Add-Member ScriptMethod Kill {$this.Killed=$true;if($this.CanTerminate){$this.HasExited=$true}}
    $f|Add-Member ScriptMethod WaitForExit {param($milliseconds)return $this.HasExited}
    $f|Add-Member ScriptMethod Dispose {$this.Disposed=$true}
    $f
}
$categories=@('OPEN_CLOSE_VALIDATED','INITIALIZATION_FAILED','INVOCATION_FAILED','OPEN_ACCESS_REFUSED','OPEN_FAILED_UNCLASSIFIED','REPLY_OR_HANDLE_INVALID','CLEANUP_FAILED','VALIDATION_TIMEOUT','VALIDATION_PROTOCOL_FAILED')
foreach($category in $categories){
    $line='SELF|'+$category
    Check ((ConvertFrom-LocalHbaSelfProtocol @($line)) -ceq $line)
    $f=Fake-Worker $line '';if($category -ne 'OPEN_CLOSE_VALIDATED'){$f.ExitCode=2};Check ((Receive-LocalHbaSelfWorker -Process $f) -ceq $line);Check $f.Disposed
}
foreach($bad in @('', 'TARGET|TARGET_UNAVAILABLE_OR_INVALID','SELF|TARGET_UNAVAILABLE_OR_INVALID','SELF|open_close_validated','SELF|UNKNOWN',"SELF|OPEN_CLOSE_VALIDATED`nPRIVATE",' SELF|OPEN_CLOSE_VALIDATED','SELF|OPEN_CLOSE_VALIDATED ')){
    $rejected=$false;try{$null=ConvertFrom-LocalHbaSelfProtocol @($bad)}catch{$rejected=$true};Check $rejected
}
foreach($case in @(@('PRIVATE','','0'),@('SELF|OPEN_CLOSE_VALIDATED','PRIVATE','0'),@(('X'*4097),'','0'),@('SELF|OPEN_CLOSE_VALIDATED','','99'),@("SELF|OPEN_CLOSE_VALIDATED`nSELF|OPEN_CLOSE_VALIDATED",'','0'))){
    $f=Fake-Worker $case[0] $case[1];$f.ExitCode=[int]$case[2]
    Check ((Receive-LocalHbaSelfWorker -Process $f) -ceq 'SELF|VALIDATION_PROTOCOL_FAILED');Check $f.Disposed
}
foreach($terminate in @($true,$false)){
    $f=Fake-Worker '' '' $false;$f.CanTerminate=$terminate
    Check ((Receive-LocalHbaSelfWorker -Process $f -Elapsed {param($watch)30000}) -ceq $(if($terminate){'SELF|VALIDATION_TIMEOUT'}else{'SELF|CLEANUP_FAILED'}));Check $f.Killed;Check $f.Disposed
}
foreach($method in @('Kill','WaitForExit','Dispose')){
    $f=Fake-Worker '' '' $false
    $f|Add-Member ScriptMethod $method {throw 'PRIVATE_LIFECYCLE'} -Force
    Check ((Receive-LocalHbaSelfWorker -Process $f -Elapsed {param($watch)30000}) -ceq 'SELF|CLEANUP_FAILED')
}
foreach($startMode in @('FALSE','THROW')){
    $f=Fake-Worker 'SELF|OPEN_CLOSE_VALIDATED' ''
    if($startMode -eq 'FALSE'){$f|Add-Member ScriptMethod Start {return $false} -Force}else{$f|Add-Member ScriptMethod Start {throw 'PRIVATE_START'} -Force}
    Check ((Receive-LocalHbaSelfWorker -Process $f) -ceq 'SELF|VALIDATION_PROTOCOL_FAILED');Check $f.Disposed;Check (!$f.Killed)
}
# Entry control flow only: all imports, platform checks, child construction and
# worker validation are replaced before evaluating this source in memory.
$entry=[IO.File]::ReadAllText((Join-Path $ToolRoot 'Verify-LocalHbaSelf.ps1'))
Check ($entry -notmatch 'ExecutionPolicy|EnvironmentVariables|\.Environment\[')
$entry=$entry.Replace('[Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT','$false')
$entry=$entry.Replace("Join-Path `$PSHOME 'powershell.exe'","'SYNTHETIC_POWERSHELL'").Replace('$PSCommandPath',"'SYNTHETIC_ENTRYPOINT'")
$entry=$entry -replace '\bexit [02]\b','return'
$entry=$entry -replace "\. \(Join-Path \`$PSScriptRoot '([^']+)'\)","Invoke-FixtureImport '`$1'"
$entry=$entry -replace 'New-Object Diagnostics\.Process\b','(Get-FixtureProcess)'
$entry=$entry.Replace('Invoke-LocalHbaSelfValidation','Invoke-FixtureSelf')
function Invoke-FixtureImport {param($name)$script:imports++;if($script:importFails){throw 'PRIVATE_IMPORT'}}
function Get-FixtureProcess {$script:processRequests++;$script:entryProcess}
function Invoke-FixtureSelf {$script:workerCalls++;$script:workerResult}
function Entry($arguments){@(& ([scriptblock]::Create($entry)) @arguments *>&1)}
$script:imports=0;$script:processRequests=0;$script:workerCalls=0;$script:importFails=$false
foreach($args in @(@{},@{Worker=$true})){$out=@(Entry $args);Check ($out.Count -eq 1);Check ($out[0] -ceq 'SELF|VALIDATION_PROTOCOL_FAILED')}
Check ($script:imports -eq 0);Check ($script:processRequests -eq 0);Check ($script:workerCalls -eq 0)
$savedEntry=$entry;$entry=$entry.Replace('if(!$ApproveSelfValidation -or $false)','if(!$ApproveSelfValidation -or $true)')
$out=@(Entry @{ApproveSelfValidation=$true;Worker=$true});Check ($out.Count -eq 1);Check ($out[0] -ceq 'SELF|VALIDATION_PROTOCOL_FAILED');Check ($script:imports -eq 0)
$entry=$savedEntry
$script:workerResult='SELF|OPEN_CLOSE_VALIDATED';$out=@(Entry @{ApproveSelfValidation=$true;Worker=$true});Check ($out.Count -eq 1);Check ($out[0] -ceq $script:workerResult)
$script:workerResult=@('SELF|OPEN_CLOSE_VALIDATED','PRIVATE');$out=@(Entry @{ApproveSelfValidation=$true;Worker=$true});Check ($out.Count -eq 1);Check ($out[0] -ceq 'SELF|VALIDATION_PROTOCOL_FAILED')
$script:entryProcess=Fake-Worker 'SELF|OPEN_CLOSE_VALIDATED' ''; $out=@(Entry @{ApproveSelfValidation=$true});Check ($out.Count -eq 1);Check ($out[0] -ceq 'SELF|OPEN_CLOSE_VALIDATED');Check $script:entryProcess.Disposed
$script:importFails=$true;$out=@(Entry @{ApproveSelfValidation=$true;Worker=$true});Check ($out.Count -eq 1);Check ($out[0] -ceq 'SELF|VALIDATION_PROTOCOL_FAILED')
foreach($name in @('LocalHbaSelfValidation.ps1','Verify-LocalHbaSelf.ps1')){
    $source=[IO.File]::ReadAllText((Join-Path $ToolRoot $name));$tokens=$null;$errors=$null
    $null=[Management.Automation.Language.Parser]::ParseInput($source,[ref]$tokens,[ref]$errors);Check ($errors.Count -eq 0)
    Check ($source -notmatch 'Get-Process|Get-Cim|Get-Wmi|Read-Hba|QueryFullProcessImageName|GetProcessTimes|EnablePrivilege|TARGET\|')
}
# A fresh in-process runspace has no preloaded protocol function. Import actual
# SELF definitions in the production scope, replacing all native/child behavior.
$clean=[IO.File]::ReadAllText((Join-Path $ToolRoot 'Verify-LocalHbaSelf.ps1'))
$clean=$clean.Replace('[Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT','$false')
$clean=$clean.Replace(". (Join-Path `$PSScriptRoot 'LocalHbaSelfValidation.ps1')",'. ([scriptblock]::Create($fixtureDefinitions))')
$clean=$clean.Replace(". (Join-Path `$PSScriptRoot 'LocalHbaWindowsVerification.ps1')",'$null=$null')
$clean=$clean.Replace('Invoke-LocalHbaSelfValidation',"'SELF|OPEN_CLOSE_VALIDATED'")
$clean=$clean -replace '\bexit [02]\b','return'
Check ($clean -notmatch "\. \(Join-Path")
$definitions=[IO.File]::ReadAllText((Join-Path $ToolRoot 'LocalHbaSelfValidation.ps1'))
foreach($inject in @($false,$true)){
    $runspace=[powershell]::Create()
    try {
        $defs=$definitions;if($inject){$defs+="`n'PRIVATE_IMPORT'"}
        $null=$runspace.AddScript('param($fixtureEntry,$fixtureDefinitions) & ([scriptblock]::Create($fixtureEntry)) -ApproveSelfValidation -Worker').AddArgument($clean).AddArgument($defs)
        $out=@($runspace.Invoke());Check ($runspace.Streams.Error.Count -eq 0);Check ($out.Count -eq 1)
        Check ($out[0] -ceq $(if($inject){'SELF|VALIDATION_PROTOCOL_FAILED'}else{'SELF|OPEN_CLOSE_VALIDATED'}))
    } finally {$runspace.Dispose()}
}
# Exact shared adapter factory, rights and no-inheritance invariant.
. ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $ToolRoot 'LocalHbaWindowsVerification.ps1'))))
$factory=(Get-Command Get-LocalHbaNativeAdapter).ScriptBlock.Ast.Extent.Text
Check ($factory.Contains('OpenProcess(0x1000, false, pid)'))
$windows=(Get-Command Invoke-LocalHbaWindowsVerification).ScriptBlock.Ast.Extent.Text
Check ($windows.Contains('$native=Get-LocalHbaNativeAdapter'))
Check ($definitions.Contains('$NativeProcess=Get-LocalHbaNativeAdapter'))
Check ($definitions -notmatch "'Query'|'Times'")
'PASS|OFFLINE_SELF_SYNTHETIC|'+$script:checks
