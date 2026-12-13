# Offline only: fake process objects, no PostgreSQL/Docker/native execution.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/RecoveryProcess.ps1"
$script:checks=0
function Assert-Check($condition) { if (!$condition) { throw 'OFFLINE_ASSERTION_FAILED' }; $script:checks++ }
function Assert-Reject([scriptblock]$action,[string]$expected) {
    $caught=$false
    try { & $action | Out-Null } catch { $caught=$_.Exception.Message -ceq $expected }
    Assert-Check $caught
}
function New-Fake([string]$Mode) {
    $p=[pscustomobject]@{Mode=$Mode;ExitCode=0;HasExited=$false;Killed=$false;Disposed=$false;Info=$null}
    $p | Add-Member ScriptMethod Start { if ($this.Mode -eq 'StartError') { throw 'secret must never escape' }; return $true }
    $p | Add-Member ScriptMethod WaitForExit { param($milliseconds)
        if ($this.Mode -eq 'Timeout' -and !$this.Killed) { Start-Sleep -Milliseconds 10; return $false }
        if ($this.Mode -eq 'Nonzero') { $this.ExitCode=2 }
        $this.HasExited=$true; return $true
    }
    $p | Add-Member ScriptMethod Kill { if ($this.Mode -eq 'KillError') { throw 'secret' }; $this.Killed=$true; $this.HasExited=$true }
    $p | Add-Member ScriptMethod Dispose { $this.Disposed=$true }
    return $p
}
$exe='C:\Program Files\PostgreSQL\18\bin\pg_dump.exe'
$vector=@('-W','--host=127.0.0.1','--port=5432','--username=sportstats_backup','--dbname=sportstats_test','--format=custom','--file=C:\private folder\test.dump')
$ack='APPROVED:Backup:'+(Get-RecoveryCommandDigest $exe $vector)
Assert-Check ((ConvertTo-RecoveryNativeArgument '') -ceq '""')
Assert-Check ((ConvertTo-RecoveryNativeArgument 'a b') -ceq '"a b"')
Assert-Check ((ConvertTo-RecoveryNativeArgument 'C:\space path\') -ceq '"C:\space path\\"')
Assert-Check ((ConvertTo-RecoveryNativeArgument 'a"b') -ceq '"a\"b"')
Assert-Reject { ConvertTo-RecoveryNativeArgument "a`nb" } 'RECOVERY_ARGUMENT_REJECTED'
Assert-Reject { Invoke-RecoveryProcess -Executable 'cmd.exe' -NativeArguments $vector -Stage Backup -ApprovalAcknowledgment $ack } 'RECOVERY_EXECUTABLE_REJECTED'
foreach ($bad in @('password=secret','postgresql://role:secret@host/db','--command=DROP DATABASE x','-c','PGPASSFILE=C:\private')) {
    Assert-Reject { Invoke-RecoveryProcess -Executable $exe -NativeArguments @($bad) -Stage Backup -ApprovalAcknowledgment $ack } 'RECOVERY_ARGUMENT_REJECTED'
}
Assert-Reject { Invoke-RecoveryProcess -Executable $exe -NativeArguments $vector -Stage Backup -ApprovalAcknowledgment 'APPROVED' } 'RECOVERY_APPROVAL_REQUIRED'
$before=@(Get-ChildItem Env:PG*)
if ($before.Count -gt 0) { throw 'OFFLINE_TEST_REQUIRES_CLEAN_PG_ENVIRONMENT' }
foreach ($mode in @('Success','Nonzero','StartError','Timeout','Cancel','KillError')) {
    $fake=New-Fake $mode
    if ($mode -eq 'KillError') { $fake.Mode='KillError' }
    $factory={param($info) $fake.Info=$info; return $fake}.GetNewClosure()
    $cancel={ $mode -in @('Cancel','KillError') }.GetNewClosure()
    $r=Invoke-RecoveryProcess -Executable $exe -NativeArguments $vector -Stage Backup -ApprovalAcknowledgment $ack -TimeoutSeconds 1 -ProcessFactory $factory -CancellationRequested $cancel
    $expected=@{Success='RECOVERY_OK';Nonzero='RECOVERY_EXIT_FAILED';StartError='RECOVERY_PROCESS_FAILED';Timeout='RECOVERY_TIMEOUT';Cancel='RECOVERY_CANCELLED';KillError='RECOVERY_TERMINATION_FAILED'}[$mode]
    Assert-Check ($r.Code -ceq $expected)
    Assert-Check ($r.Success -eq ($mode -eq 'Success'))
    Assert-Check $fake.Disposed
    Assert-Check (!$fake.Info.UseShellExecute -and !$fake.Info.RedirectStandardInput -and !$fake.Info.RedirectStandardError -and !$fake.Info.RedirectStandardOutput)
    Assert-Check (($r | ConvertTo-Json -Compress) -notmatch 'secret')
    if ($mode -in @('Timeout','Cancel')) { Assert-Check $fake.Killed }
}
$env:PGPASSWORD='offline-marker'
try { Assert-Reject { Invoke-RecoveryProcess -Executable $exe -NativeArguments $vector -Stage Backup -ApprovalAcknowledgment $ack } 'RECOVERY_AMBIENT_CONFIGURATION_REJECTED' }
finally { Remove-Item Env:PGPASSWORD }
$docker='C:\Program Files\Docker\Docker\resources\bin\docker.exe'
$dockerVector=@('--host','npipe:////./pipe/dockerDesktopLinuxEngine','inspect','a')
$dockerAck='APPROVED:Inspect:'+(Get-RecoveryCommandDigest $docker $dockerVector)
Assert-Reject { Invoke-RecoveryProcess -Executable $docker -NativeArguments $dockerVector -Stage Inspect -ApprovalAcknowledgment $dockerAck } 'RECOVERY_OWNERSHIP_REQUIRED'



$env:PGOPTIONS='-c default_transaction_read_only=off'
try { Assert-Reject { Invoke-RecoveryProcess -Executable $exe -NativeArguments $vector -Stage Backup -ApprovalAcknowledgment $ack } 'RECOVERY_AMBIENT_CONFIGURATION_REJECTED' }
finally { Remove-Item Env:PGOPTIONS }
$id='a'*64; $run='b'*32
$meta=@{Id=$id;Name=('/sportstats-recovery-'+$run);Config=@{Cmd=@('postgres','-c','listen_addresses=','-c','unix_socket_directories=/var/run/postgresql','-c','statement_timeout=600000','-c','lock_timeout=5000');Env=@('POSTGRES_HOST_AUTH_METHOD=trust','POSTGRES_DB=sportstats_restore','PGDATA=/var/lib/postgresql/18/docker');Labels=@{'sportstats.recovery-owner'=$run;'sportstats.purpose'='phase29i-recovery'}};HostConfig=@{Memory=6442450944;NanoCpus=2000000000;PidsLimit=256;SecurityOpt=@('no-new-privileges=true');NetworkMode='none';LogConfig=@{Type='none'};Privileged=$false;ReadonlyRootfs=$true;Binds=@();PortBindings=@{};Tmpfs=@{'/var/lib/postgresql'='rw,nosuid,nodev,size=2g';'/recovery'='rw,nosuid,nodev,noexec,size=1g';'/var/run/postgresql'='rw,nosuid,nodev,size=16m';'/tmp'='rw,nosuid,nodev,noexec,size=64m'}};Mounts=@()} | ConvertTo-Json -Depth 8 -Compress
foreach ($scenario in @('Success','InspectFail','WrongId','WrongName','WrongOwner','WrongPurpose','StopFail','RemoveFail','ListFail','StillPresent','MalformedList')) {
    $state=[pscustomobject]@{Calls=(New-Object Collections.ArrayList)}
    $control={param($a,$seconds)
        $null=$state.Calls.Add(@($a))
        Assert-Check ($seconds -le 20)
        $output=''; $ok=$true
        switch ($a[1]) {
            'inspect' {
                $output=$meta
                switch ($scenario) {
                    'InspectFail' { $ok=$false }
                    'WrongId' { $output=$output.Replace($id,('c'*64)) }
                    'WrongName' { $output=$output.Replace('/sportstats-recovery-','/unrelated-') }
                    'WrongOwner' { $m=$output | ConvertFrom-Json; $m.Config.Labels.'sportstats.recovery-owner'='c'*32; $output=$m | ConvertTo-Json -Depth 5 }
                    'WrongPurpose' { $output=$output.Replace('phase29i-recovery','unrelated') }
                }
            }
            'stop' { if ($scenario -eq 'StopFail') { $ok=$false } }
            'rm' { if ($scenario -eq 'RemoveFail') { $ok=$false } }
            'ls' { if ($scenario -eq 'ListFail') { $ok=$false }; if ($scenario -eq 'StillPresent') { $output=$id }; if ($scenario -eq 'MalformedList') { $output='unexpected' } }
        }
        return [pscustomobject]@{Success=$ok;Output=$output}
    }.GetNewClosure()
    $result=Stop-OwnedRecoveryContainer -ContainerId $id -RunId $run -DockerControl $control
    Assert-Check ($result -eq ($scenario -eq 'Success'))
    if ($scenario -in @('InspectFail','WrongId','WrongName','WrongOwner','WrongPurpose')) { Assert-Check ($state.Calls.Count -eq 1) }
    foreach ($call in $state.Calls) {
        Assert-Check ($call[1] -in @('inspect','stop','rm','ls'))
        if ($call[1] -in @('stop','rm')) { Assert-Check ($call[-1] -ceq $id) }
    }
}
Assert-Check (!(Stop-OwnedRecoveryContainer -ContainerId 'short-id' -RunId $run -DockerControl { throw 'must not execute' }))
$control={param($a,$seconds) if ($a[1] -eq 'inspect') { return [pscustomobject]@{Success=$true;Output=$meta} }; return [pscustomobject]@{Success=$false;Output=''} }.GetNewClosure()
$fake=New-Fake 'Nonzero'
$factory={param($info) $fake.Info=$info; return $fake}.GetNewClosure()
$dv=@('--host','npipe:////./pipe/dockerDesktopLinuxEngine','start',$id)
$da='APPROVED:Start:'+(Get-RecoveryCommandDigest $docker $dv)
$r=Invoke-RecoveryProcess -Executable $docker -NativeArguments $dv -Stage Start -ApprovalAcknowledgment $da -OwnedContainerId $id -RunId $run -DockerControl $control -ProcessFactory $factory
Assert-Check ($r.Code -ceq 'RECOVERY_CLEANUP_FAILED')
Assert-Check (!$r.Success)


$image='postgres:18.6@sha256:'+('c'*64)
$plan=New-OwnedRecoveryContainer -RunId $run -Image $image -PlanOnly
Assert-Check ($plan.Mode -ceq 'OFFLINE_REVIEW_ONLY')
Assert-Check ($plan.NativeArguments[0] -ceq '--host')
$createAck='APPROVED:CreateIsolatedContainer:'+$plan.CommandDigest
foreach ($scenario in @('Success','TimeoutRecovered','TimeoutUnknown','ExistingName','DaemonFailure','BadIsolation','CleanupFail')) {
    $state=[pscustomobject]@{Calls=(New-Object Collections.ArrayList)}
    $control={param($a,$seconds)
        $null=$state.Calls.Add(@($a)); Assert-Check ($seconds -le 30)
        $ok=$true; $output=''
        if ($a[0] -eq 'create') {
            $output=$id
            if ($scenario -like 'Timeout*' -or $scenario -eq 'CleanupFail') { $ok=$false; $output='' }
        } elseif ($a[1] -eq 'inspect') {
            $output=$meta
            if ($scenario -eq 'TimeoutUnknown') { $ok=$false; $output='' }
            if ($scenario -eq 'BadIsolation') { $output=$output.Replace('"NetworkMode":"none"','"NetworkMode":"host"') }
        } elseif ($a[1] -eq 'ls') {
            if ($a[-1] -eq '{{.Names}}') {
                if ($scenario -eq 'ExistingName') { $output='sportstats-recovery-'+$run }
                if ($scenario -eq 'DaemonFailure') { $ok=$false }
            }
        } elseif ($a[1] -eq 'stop' -and $scenario -eq 'CleanupFail') { $ok=$false }
        return [pscustomobject]@{Success=$ok;Output=$output}
    }.GetNewClosure()
    $r=New-OwnedRecoveryContainer -RunId $run -Image $image -ApprovalAcknowledgment $createAck -DockerControl $control
    Assert-Check ($r.Success -eq ($scenario -eq 'Success'))
    if ($scenario -in @('ExistingName','DaemonFailure')) { Assert-Check ($state.Calls.Count -eq 1) }
    if ($scenario -eq 'TimeoutRecovered') { Assert-Check (@($state.Calls | Where-Object { $_[1] -eq 'rm' }).Count -eq 1) }
    if ($scenario -eq 'TimeoutUnknown') { Assert-Check (@($state.Calls | Where-Object { $_[1] -eq 'rm' }).Count -eq 0) }
    if ($scenario -eq 'CleanupFail') { Assert-Check ($r.Code -ceq 'RECOVERY_CLEANUP_FAILED') }
    Assert-Check (@($state.Calls | Where-Object { $_[0] -eq 'create' }).Count -le 1)
}
foreach ($field in @('NetworkMode','LogConfig','Privileged','ReadonlyRootfs','Binds','PortBindings','Tmpfs','Mounts')) {
    $bad=$meta | ConvertFrom-Json
    switch ($field) {
        'NetworkMode' { $bad.HostConfig.NetworkMode='host' }
        'LogConfig' { $bad.HostConfig.LogConfig.Type='json-file' }
        'Privileged' { $bad.HostConfig.Privileged=$true }
        'ReadonlyRootfs' { $bad.HostConfig.ReadonlyRootfs=$false }
        'Binds' { $bad.HostConfig.Binds=@('C:\source:/source') }
        'PortBindings' { $bad.HostConfig.PortBindings=[pscustomobject]@{'5432/tcp'=@()} }
        'Tmpfs' { $bad.HostConfig.Tmpfs=[pscustomobject]@{'/unexpected'='rw'} }
        'Mounts' { $bad.Mounts=@([pscustomobject]@{Type='volume';Destination='/source'}) }
    }
    $badJson=$bad | ConvertTo-Json -Depth 10 -Compress
    $control={param($a,$s) return [pscustomobject]@{Success=$true;Output=$badJson}}.GetNewClosure()
    Assert-Check (!(Test-RecoveryContainerOwnership -ContainerId $id -RunId $run -DockerControl $control -RequireIsolation))
}



$other='d'*64
foreach ($tail in @(
    @('exec',$other,'echo',$id),
    @('exec','--privileged',$id,'echo'),
    @('start',$other,$id),
    @('inspect',$id,$other),
    @('cp',($other+':/recovery/archive.dump'),($id+':/recovery/archive.dump')),
    @('cp',($id+':/recovery/../archive.dump'),'C:\private\archive.dump'),
    @('cp',($id+':/recovery/archive.dump'),'C:\private\archive.dump','--follow-link'),
    @('cp',($id+':/recovery/archive.dump'),(Join-Path $PSScriptRoot 'archive.dump')),
    @('cp',($id+':/recovery/archive.dump'),'other:/archive.dump')
)) {
    $v=@('--host','npipe:////./pipe/dockerDesktopLinuxEngine')+$tail
    $a='APPROVED:WrongTarget:'+(Get-RecoveryCommandDigest $docker $v)
    Assert-Reject { Invoke-RecoveryProcess -Executable $docker -NativeArguments $v -Stage WrongTarget -ApprovalAcknowledgment $a -OwnedContainerId $id -RunId $run -ProcessFactory { throw 'must not start' } -DockerControl { throw 'must not inspect' } } 'RECOVERY_DOCKER_VECTOR_REJECTED'
}


foreach ($field in @('Memory','NanoCpus','PidsLimit','SecurityOpt','TmpfsSize','Command','CredentialEnv','PGDATA')) {
    $bad=$meta | ConvertFrom-Json
    switch ($field) {
        'Memory' { $bad.HostConfig.Memory=0 }
        'NanoCpus' { $bad.HostConfig.NanoCpus=0 }
        'PidsLimit' { $bad.HostConfig.PidsLimit=0 }
        'SecurityOpt' { $bad.HostConfig.SecurityOpt=@() }
        'TmpfsSize' { $bad.HostConfig.Tmpfs.'/recovery'='rw,size=100g' }
        'Command' { $bad.Config.Cmd=@('postgres','-c','listen_addresses=*') }
        'CredentialEnv' { $bad.Config.Env+=@('PGPASSWORD=offline-marker') }
        'PGDATA' { $bad.Config.Env=@($bad.Config.Env | Where-Object { $_ -notlike 'PGDATA=*' })+@('PGDATA=/source') }
    }
    $badJson=$bad | ConvertTo-Json -Depth 10 -Compress
    $control={param($a,$s) return [pscustomobject]@{Success=$true;Output=$badJson}}.GetNewClosure()
    Assert-Check (!(Test-RecoveryContainerOwnership -ContainerId $id -RunId $run -DockerControl $control -RequireIsolation))
}
Write-Output "$script:checks offline recovery process checks passed (fake processes only)."
