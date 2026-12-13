# Offline regression: fake processes only. No database/native tool is invoked.
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'RecoveryProcess.ps1')
$checks=0
function Check($condition) {if (!$condition) {throw "Eligibility integrity check $script:checks failed"};$script:checks++}
function Reject([scriptblock]$action,[string]$code) {
    $rejected=$false
    try {& $action | Out-Null} catch {$rejected=$_.Exception.Message -ceq $code}
    Check $rejected
}
if (@(Get-ChildItem Env:PG*).Count -ne 0) {throw 'OFFLINE_TEST_REQUIRES_CLEAN_PG_ENVIRONMENT'}
$command=Get-BackupRoleEligibilityCommand
$exe=$command.Executable;$vector=$command.NativeArguments
$good=Get-RecoveryCommandDigest $exe $vector
Check ($good -ceq '2c76c6357fa7b0adae48da3dd5d6c023ed9ceff9828e20268f07f9d407c97dd5')
$missing=[string[]]@($vector[0..8]+$vector[11..14])
$badHash=Get-RecoveryCommandDigest $exe $missing
Check ($badHash -ceq '0b9375806b6d1b8a92684263de32c2ce35f4a86f2c27a8ea73886ddcf4e7055c')
Check ($badHash -cne $good)
# Hash remains compatible and covers executable identity, argument values/order.
Check ((Get-RecoveryCommandDigest 'C:\Other\psql.exe' $vector) -cne $good)
Reject {Get-RecoveryCommandDigest ("x"+[char]0+"y") $vector} 'RECOVERY_DIGEST_INPUT_REJECTED'
Reject {Get-RecoveryCommandDigest $exe @("a"+[char]0+"b")} 'RECOVERY_DIGEST_INPUT_REJECTED'
$mutations=New-Object Collections.ArrayList
$null=$mutations.Add($missing)
foreach ($start in @(3,5,7)) {
    $null=$mutations.Add([string[]]@(for ($i=0;$i -lt $vector.Count;$i++) {if ($i -ne $start -and $i -ne ($start+1)) {$vector[$i]}}))
}
foreach ($pair in @(@(4,'localhost'),@(6,'5433'),@(8,'sportstats_migrator'),@(10,'postgres'),@(10,'dbname=sportstats_test host=other'),@(12,'ON_ERROR_STOP=0'),@(14,(Join-Path $PSScriptRoot 'ReadOnly-BackupRoleState.sql')))) {
    $changed=[string[]]$vector.Clone();$changed[$pair[0]]=$pair[1];$null=$mutations.Add($changed)
}
$null=$mutations.Add([string[]]@($vector[0..2]+$vector[7..8]+$vector[3..6]+$vector[9..14]))
$null=$mutations.Add([string[]]@($vector+@('-d','postgres')))
$null=$mutations.Add([string[]]@($vector+@('--dbname=sportstats_test')))
$null=$mutations.Add([string[]]@($vector+@('postgres')))
$null=$mutations.Add([string[]]@($vector+@('--hostaddr=127.0.0.2')))
$null=$mutations.Add([string[]]@($vector+@('--service=unexpected')))
foreach ($changed in $mutations) {
    Check ((Get-RecoveryCommandDigest $exe $changed) -cne $good)
    foreach ($ack in @(('APPROVED:BackupRoleEligibility:'+$good),('APPROVED:BackupRoleEligibility:'+(Get-RecoveryCommandDigest $exe $changed)))) {
        Reject {Invoke-RecoveryProcess -Executable $exe -NativeArguments $changed -Stage BackupRoleEligibility -ApprovalAcknowledgment $ack -ProcessFactory {throw 'PROCESS_MUST_NOT_BE_REACHED'}} 'RECOVERY_ELIGIBILITY_VECTOR_REJECTED'
    }
}
$ack='APPROVED:BackupRoleEligibility:'+$good
foreach ($wrongExe in @('C:\Program Files\PostgreSQL\18\bin\pg_restore.exe','C:\Program Files\PostgreSQL\18\bin\pg_dump.exe','C:\Program Files\Docker\Docker\resources\bin\docker.exe')) {
    Reject {Invoke-RecoveryProcess -Executable $wrongExe -NativeArguments $vector -Stage BackupRoleEligibility -ApprovalAcknowledgment ('APPROVED:BackupRoleEligibility:'+(Get-RecoveryCommandDigest $wrongExe $vector)) -ProcessFactory {throw 'MUST_NOT_START'}} 'RECOVERY_ELIGIBILITY_VECTOR_REJECTED'
}
Reject {Invoke-RecoveryProcess -Executable $exe -NativeArguments $vector -Stage RenamedStage -ApprovalAcknowledgment ('APPROVED:RenamedStage:'+$good) -ProcessFactory {throw 'MUST_NOT_START'}} 'RECOVERY_ELIGIBILITY_VECTOR_REJECTED'
foreach ($environment in @('PGDATABASE','PGHOSTADDR','PGSERVICE','PGSERVICEFILE')) {
    [Environment]::SetEnvironmentVariable($environment,'offline-marker','Process')
    try {Reject {Invoke-RecoveryProcess -Executable $exe -NativeArguments $vector -Stage BackupRoleEligibility -ApprovalAcknowledgment $ack -ProcessFactory {throw 'MUST_NOT_START'}} 'RECOVERY_AMBIENT_CONFIGURATION_REJECTED'}
    finally {[Environment]::SetEnvironmentVariable($environment,$null,'Process')}
}
# Semantic source target policy also applies when a caller selects another stage.
$other=[string[]]$missing.Clone();$other[-1]=Join-Path $PSScriptRoot 'ReadOnly-BackupRoleState.sql'
Reject {Invoke-RecoveryProcess -Executable $exe -NativeArguments $other -Stage OtherAudit -ApprovalAcknowledgment ('APPROVED:OtherAudit:'+(Get-RecoveryCommandDigest $exe $other)) -ProcessFactory {throw 'MUST_NOT_START'}} 'RECOVERY_SOURCE_TARGET_REJECTED'
foreach ($tail in @(@('-d','postgres'),@('--dbname=sportstats_test'),@('postgres'),@('--hostaddr=127.0.0.2'))) {
    $changed=[string[]]$vector.Clone();$changed[-1]=Join-Path $PSScriptRoot 'ReadOnly-BackupRoleState.sql';$changed+= $tail
    Reject {Invoke-RecoveryProcess -Executable $exe -NativeArguments $changed -Stage OtherAudit -ApprovalAcknowledgment ('APPROVED:OtherAudit:'+(Get-RecoveryCommandDigest $exe $changed)) -ProcessFactory {throw 'MUST_NOT_START'}} 'RECOVERY_SOURCE_TARGET_REJECTED'
}
$fake=[pscustomobject]@{ExitCode=0;HasExited=$true;Started=$false;Disposed=$false;Info=$null}
$fake | Add-Member ScriptMethod Start {$this.Started=$true;return $true}
$fake | Add-Member ScriptMethod WaitForExit {param($ms) return $true}
$fake | Add-Member ScriptMethod Dispose {$this.Disposed=$true}
$factory={param($info) $fake.Info=$info;return $fake}.GetNewClosure()
$result=Invoke-RecoveryProcess -Executable $exe -NativeArguments $vector -Stage BackupRoleEligibility -ApprovalAcknowledgment $ack -ProcessFactory $factory
Check ($result.Success -and $fake.Started -and $fake.Disposed)
Check ($fake.Info.FileName -ceq $exe)
Check ($fake.Info.Arguments -ceq (($vector | ForEach-Object {ConvertTo-RecoveryNativeArgument $_}) -join ' '))
$sql=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'ReadOnly-BackupRoleEligibility.sql'))
Check $sql.Contains("ERRCODE='P2901'")
Check $sql.Contains("ERRCODE='P2902'")
Check $sql.Contains('BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;')
Check $sql.Contains('ROLLBACK;')
$plan=& (Join-Path $PSScriptRoot 'Invoke-BackupRoleEligibility.ps1') -PlanOnly
Check ($plan.Mode -ceq 'OFFLINE_REVIEW_ONLY' -and $plan.CommandDigest -ceq $good -and $plan.TimeoutSeconds -eq 120)
Check (($plan.NativeArguments -join [char]0) -ceq ($vector -join [char]0))
Write-Output "PASS: $checks offline eligibility-integrity checks; fake processes only, no live audit."
