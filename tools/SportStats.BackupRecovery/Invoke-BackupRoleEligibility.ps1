[CmdletBinding()]
param([switch]$PlanOnly,[string]$ApprovalAcknowledgment)
$ErrorActionPreference='Stop'
# One fixed audit, no caller-supplied connection arguments or SQL files. A fresh
# -NoProfile -File process avoids partially pasted statements/stale loaded functions.
$pins=[ordered]@{
    'RecoveryProcess.ps1'='C407A9B6B362F8CB3DD5DA0D060D1B21EF984EE2642056316DA852AEF8AA939D'
    'ReadOnly-BackupRoleEligibility.sql'='F76A05DABB958B9F30EA7B0BD928D6FF4FD3F1E9DB9B33DE07AA0C2F7ECCFE51'
    'BackupRole-Contract.sql'='D25B41B8B3EA366AC9CDBCC9F3A3818D07880CA10F80996DA93AF6A47361E335'
}
$expectedDigest='2c76c6357fa7b0adae48da3dd5d6c023ed9ceff9828e20268f07f9d407c97dd5'
try {
    foreach ($name in $pins.Keys) {
        $path=Join-Path $PSScriptRoot $name
        $cursor=[IO.Path]::GetFullPath($path)
        while ($cursor) {
            if ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'artifact'}
            $parent=[IO.Directory]::GetParent($cursor)
            if ($null -eq $parent) {break};$cursor=$parent.FullName
        }
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $pins[$name]) {throw 'artifact'}
    }
} catch { Write-Error 'ELIGIBILITY_ARTIFACT_REJECTED' -ErrorAction Continue; exit 1 }
. (Join-Path $PSScriptRoot 'RecoveryProcess.ps1')
$command=Get-BackupRoleEligibilityCommand
$digest=Get-RecoveryCommandDigest $command.Executable $command.NativeArguments
if ($digest -cne $expectedDigest) { Write-Error 'ELIGIBILITY_REVIEWED_COMMAND_REJECTED' -ErrorAction Continue; exit 1 }
if ($PlanOnly) {
    [pscustomobject]@{Mode='OFFLINE_REVIEW_ONLY';Target='127.0.0.1:5432/sportstats_test';Role='postgres';
        CommandDigest=$expectedDigest;Executable=$command.Executable;NativeArguments=$command.NativeArguments;
        ArtifactSha256=$pins;TimeoutSeconds=120}
    return
}
if ($ApprovalAcknowledgment -cne ('APPROVED:BackupRoleEligibility:'+$expectedDigest)) {
    Write-Error 'ELIGIBILITY_APPROVAL_REQUIRED' -ErrorAction Continue; exit 1
}
# Never silently consume PGDATABASE, PGSERVICE, PGHOSTADDR or provider overrides.
# These exact two nonsecret settings are the only accepted inherited values.
foreach ($entry in Get-ChildItem Env:PG*) {
    if (($entry.Name -ceq 'PGCONNECT_TIMEOUT' -and $entry.Value -ceq '10') -or
        ($entry.Name -ceq 'PGOPTIONS' -and $entry.Value -ceq '-c statement_timeout=600000 -c lock_timeout=5000 -c default_transaction_read_only=on')) {continue}
    Write-Error 'ELIGIBILITY_AMBIENT_CONFIGURATION_REJECTED' -ErrorAction Continue; exit 1
}
$env:PGCONNECT_TIMEOUT='10'
$env:PGOPTIONS='-c statement_timeout=600000 -c lock_timeout=5000 -c default_transaction_read_only=on'
try {
    $result=Invoke-RecoveryProcess -Executable $command.Executable -NativeArguments $command.NativeArguments `
        -Stage BackupRoleEligibility -TimeoutSeconds 120 -ApprovalAcknowledgment $ApprovalAcknowledgment
} catch { Write-Error 'ELIGIBILITY_EXECUTION_REJECTED' -ErrorAction Continue; exit 1 }
if (!$result.Success) { Write-Error $result.Code -ErrorAction Continue; exit 1 }
Write-Output 'RECOVERY_OK'
exit 0
