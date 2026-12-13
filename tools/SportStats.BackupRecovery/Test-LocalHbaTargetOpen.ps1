param([string]$ToolRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
$WarningPreference='Continue'
# Definitions and injected synthetic observations only. Never construct a live adapter or worker.
foreach($name in @('HbaOsReview.ps1','LocalHbaVerification.ps1','LocalHbaWindowsVerification.ps1')) {
    . ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $ToolRoot $name))))
}
$script:checks=0
function Check($ok){if(!$ok){throw ('OFFLINE_TARGET_OPEN_FAILED_CHECK_'+$script:checks)};$script:checks++}
function Rejected([scriptblock]$action){$failed=$false;try{$null=& $action}catch{$failed=$true};Check $failed}
function Reset-Fixture {
    $script:mode='DENIED';$script:cleanup='OK';$script:calls=@();$script:inventoryCalls=0
    $script:creation=[DateTime]::Parse('2023-11-14T22:13:20Z').ToUniversalTime()
    $script:process=[pscustomobject]@{ProcessId=113;CreationDate=$script:creation}
    $script:zone=[TimeZoneInfo]::CreateCustomTimeZone('PRIVATE_ZONE',[TimeSpan]::Zero,'PRIVATE_ZONE','PRIVATE_ZONE')
}
$zoneProvider={$script:zone}
$native={param($operation,$value,$capacity)
    $script:calls+=($operation+':'+[string]$value)
    switch($operation){
        Open {
            Check ($value -eq 113)
            $reply=[pscustomobject]@{Success=$false;Handle=[IntPtr]::Zero;Error=5}
            switch($script:mode){
                INIT {$Diagnostic.Stage='ASSOCIATION_NATIVE_INITIALIZE';throw 'PRIVATE_INITIALIZATION_EXCEPTION'}
                THROW {throw 'PRIVATE_INVOCATION_EXCEPTION'}
                TIMEOUT {$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN_TIMEOUT';throw 'PRIVATE_TIMEOUT_EXCEPTION'}
                INVALID_TARGET {$reply.Error=87}
                OTHER {$reply.Error=123456789}
                ZERO_ERROR {$reply.Error=0}
                NEGATIVE_ERROR {$reply.Error=-1}
                ERROR_STRING {$reply.Error='PRIVATE_ERROR'}
                ERROR_LONG {$reply.Error=5L}
                SUCCESS_STRING {$reply.Success='PRIVATE_TRUE'}
                HANDLE_STRING {$reply.Handle='PRIVATE_HANDLE'}
                MISSING {$reply=[pscustomobject]@{Success=$false}}
                NULL {return}
                MULTIPLE {$reply;$reply;return}
                INVALID_HANDLE {$reply.Success=$true;$reply.Error=0;$reply.Handle=[IntPtr](-1)}
                ZERO_HANDLE {$reply.Success=$true;$reply.Error=0}
                INCONSISTENT {$reply.Handle=[IntPtr]771}
                TWO_HANDLES {$reply.Handle=[IntPtr]771;$reply;$other=$reply.PSObject.Copy();$other.Handle=[IntPtr]772;$other;return}
                DUP_HANDLE {$reply.Handle=[IntPtr]771;$reply;$reply;return}
                EMIT_THROW {$reply.Handle=[IntPtr]771;$reply;throw 'PRIVATE_AFTER_HANDLE_EXCEPTION'}
                EMIT_TIMEOUT {$reply.Handle=[IntPtr]771;$reply;$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN_TIMEOUT';throw 'PRIVATE_AFTER_HANDLE_TIMEOUT'}
                WARNING {Write-Warning 'PRIVATE_WARNING'}
                SUCCESS {$reply.Success=$true;$reply.Error=0;$reply.Handle=[IntPtr]771}
            }
            $reply
        }
        Query {[pscustomobject]@{Success=$false;Error=5;Path='C:\PRIVATE\postgres.exe';Length=23}}
        Times {throw 'PRIVATE_UNEXPECTED_TIMES'}
        Close {
            switch($script:cleanup){
                DENIED {[pscustomobject]@{Success=$false;Error=5};return}
                THROW {throw 'PRIVATE_CLEANUP_EXCEPTION'}
                MALFORMED {[pscustomobject]@{Success='PRIVATE_TRUE';Error=0};return}
                MULTIPLE {[pscustomobject]@{Success=$true;Error=0};[pscustomobject]@{Success=$true;Error=0};return}
            }
            [pscustomobject]@{Success=$true;Error=0}
        }
        default {throw 'PRIVATE_UNEXPECTED_OPERATION'}
    }
}
$inventory={
    $script:inventoryCalls++
    [pscustomobject]@{
        Services=@([pscustomobject]@{Name='PRIVATE_SERVICE';State='Running';StartName='PRIVATE_USER';ProcessId=113;PathName='"C:\PRIVATE\postgres.exe" -D "C:\PRIVATE"'})
        Processes=@([pscustomobject]@{ProcessId=113;ParentProcessId=1;CreationDate=$script:creation;ExecutablePath=$null;CommandLine='"C:\PRIVATE\postgres.exe" -D "C:\PRIVATE"'})
        Listeners=@([pscustomobject]@{LocalAddress='127.0.0.1';LocalPort=5432;OwningProcess=113;State=2})
    }
}
$unavailable={throw 'PRIVATE_UNEXPECTED_OBSERVATION'}
$ids=@('SERVICE_LISTENER','CONFIG_SOURCE','HBA_POLICY','FILE_PERMISSIONS','SOURCE_DRIFT','TARGET_IDENTITY','SERVICE_TRUST','OVERALL')
$statuses=@($ids|ForEach-Object {'UNRESOLVED|'+$_})
$cases=@(
    @('INIT','INITIALIZATION_FAILED'),@('THROW','INVOCATION_FAILED'),@('TIMEOUT','TIMEOUT'),
    @('DENIED','ACCESS_REFUSED'),@('INVALID_TARGET','TARGET_UNAVAILABLE_OR_INVALID'),@('OTHER','FAILED_UNCLASSIFIED'),
    @('ZERO_ERROR','REPLY_OR_HANDLE_INVALID'),@('NEGATIVE_ERROR','REPLY_OR_HANDLE_INVALID'),
    @('ERROR_STRING','REPLY_OR_HANDLE_INVALID'),@('ERROR_LONG','REPLY_OR_HANDLE_INVALID'),
    @('SUCCESS_STRING','REPLY_OR_HANDLE_INVALID'),@('HANDLE_STRING','REPLY_OR_HANDLE_INVALID'),
    @('MISSING','REPLY_OR_HANDLE_INVALID'),@('NULL','REPLY_OR_HANDLE_INVALID'),@('MULTIPLE','REPLY_OR_HANDLE_INVALID'),
    @('INVALID_HANDLE','REPLY_OR_HANDLE_INVALID'),@('ZERO_HANDLE','REPLY_OR_HANDLE_INVALID'),
    @('INCONSISTENT','REPLY_OR_HANDLE_INVALID'),@('TWO_HANDLES','REPLY_OR_HANDLE_INVALID'),
    @('DUP_HANDLE','REPLY_OR_HANDLE_INVALID'),@('EMIT_THROW','INVOCATION_FAILED'),@('EMIT_TIMEOUT','TIMEOUT'),@('WARNING','REPLY_OR_HANDLE_INVALID'))
foreach($case in $cases){
    Reset-Fixture;$script:mode=$case[0];$Diagnostic=@{Stage='DEPENDENCY_IMPORT'}
    $out=@(Invoke-LocalHbaChecks $inventory $unavailable $unavailable $Diagnostic $native $zoneProvider *>&1)
    Check ($Diagnostic.Stage -ceq ('ASSOCIATION_NATIVE_OPEN_'+$case[1]))
    Check (($out -join ',') -ceq ($statuses -join ','))
    Check ($script:inventoryCalls -eq 1)
    Check (@($script:calls|Where-Object {$_ -like 'Open:*'}).Count -eq 1)
    Check (@($script:calls|Where-Object {$_ -like 'Query:*' -or $_ -like 'Times:*'}).Count -eq 0)
    $expectedCloses=0
    if($script:mode -in @('INCONSISTENT','DUP_HANDLE','EMIT_THROW','EMIT_TIMEOUT')){$expectedCloses=1}
    if($script:mode -eq 'TWO_HANDLES'){$expectedCloses=2}
    Check (@($script:calls|Where-Object {$_ -like 'Close:*'}).Count -eq $expectedCloses)
    $lines=@($out)+@('UNRESOLVED|STAGE_'+$Diagnostic.Stage)
    Check (@(ConvertFrom-LocalHbaProtocol $out).Count -eq 8)
    Check (@(ConvertFrom-LocalHbaProtocol $lines -DiagnosticStages).Count -eq 9)
    Check (($lines -join '|') -notmatch 'PRIVATE|113|771|772|123456789|Exception|C:')
    Rejected {ConvertFrom-LocalHbaProtocol $lines}
}
# Retained handles must all be closed, once each, even after partial output or invocation failure.
foreach($prior in @('INCONSISTENT','TWO_HANDLES','DUP_HANDLE','EMIT_THROW','EMIT_TIMEOUT','SUCCESS')){
    foreach($fixtureCleanup in @('DENIED','THROW','MALFORMED','MULTIPLE')){
        Reset-Fixture;$script:mode=$prior;$script:cleanup=$fixtureCleanup;$Diagnostic=@{Stage='DEPENDENCY_IMPORT'}
        $out=@(Invoke-LocalHbaChecks $inventory $unavailable $unavailable $Diagnostic $native $zoneProvider *>&1)
        Check ($Diagnostic.Stage -ceq 'ASSOCIATION_NATIVE_OPEN_CLEANUP_FAILED')
        Check (($out -join ',') -ceq ($statuses -join ','))
        Check (@($script:calls|Where-Object {$_ -like 'Close:*'}).Count -eq $(if($prior -eq 'TWO_HANDLES'){2}else{1}))
    }
}
# Native success still requires independent image/time/identity/HBA checks.
Reset-Fixture;$script:mode='SUCCESS';$Diagnostic=@{Stage='DEPENDENCY_IMPORT'}
$out=@(Invoke-LocalHbaChecks $inventory $unavailable $unavailable $Diagnostic $native $zoneProvider *>&1)
Check ($Diagnostic.Stage -ceq 'ASSOCIATION_NATIVE_IMAGE_QUERY')
Check (($out -join ',') -ceq ($statuses -join ','))
Check (($script:calls -join ',') -ceq 'Open:113,Query:771,Close:771')
# Invalid metadata is rejected before any injected native operation.
foreach($badPid in @(0,-1,4294967296,'PRIVATE_PID')){
    Reset-Fixture;$script:process.ProcessId=$badPid;$Diagnostic=@{Stage='DEPENDENCY_IMPORT'}
    Rejected {Get-LocalHbaNativeImage $script:process $native $zoneProvider $null $Diagnostic}
    Check ($Diagnostic.Stage -ceq 'ASSOCIATION_NATIVE_OPEN_TARGET_UNAVAILABLE_OR_INVALID');Check ($script:calls.Count -eq 0)
}
Reset-Fixture;$script:process.CreationDate=$null;$Diagnostic=@{Stage='DEPENDENCY_IMPORT'}
Rejected {Get-LocalHbaNativeImage $script:process $native $zoneProvider $null $Diagnostic}
Check ($Diagnostic.Stage -ceq 'ASSOCIATION_NATIVE_OPEN_TARGET_UNAVAILABLE_OR_INVALID');Check ($script:calls.Count -eq 0)
foreach($suffix in @('ACCESS_REFUSED_PRIVATE','access_refused','ACCESS_REFUSED|PRIVATE',"ACCESS_REFUSED`nPRIVATE",'5','')){
    $lines=@($statuses)+@('UNRESOLVED|STAGE_ASSOCIATION_NATIVE_OPEN_'+$suffix)
    Rejected {ConvertFrom-LocalHbaProtocol $lines -DiagnosticStages}
}
'PASS|OFFLINE_TARGET_OPEN_SYNTHETIC'
