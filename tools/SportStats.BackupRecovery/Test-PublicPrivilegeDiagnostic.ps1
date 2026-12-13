$ErrorActionPreference='Stop'
if (@(Get-ChildItem Env:PG*).Count -ne 0) {throw 'TEST_REQUIRES_CLEAN_PG_ENVIRONMENT'}
. (Join-Path $PSScriptRoot 'PublicPrivilegeDiagnostic.ps1')
$script:checks=0
function Check($Condition) {if (!$Condition) {throw 'OFFLINE_TEST_FAILED'}; $script:checks++}
function Reject([scriptblock]$Action) {$failed=$false; try {& $Action | Out-Null} catch {$failed=$true}; Check $failed}
$complete="PUBLIC_PRIVILEGE_DIAGNOSTIC_TOTAL|0`nPUBLIC_PRIVILEGE_DIAGNOSTIC_COMPLETE`n"
Check (@(ConvertFrom-PublicDiagnosticProtocol $complete).Count -eq 2)
foreach ($row in @('DATABASE|1|0|CREATE|f','SCHEMA|1|0|CREATE|f','RELATION|1|0|USAGE|f','RELATION|1|0|SELECT|t','COLUMN|1|-1|UPDATE|f','COLUMN|1|1|OTHER|t')) {
 Check (@(ConvertFrom-PublicDiagnosticProtocol ("PUBLIC_PRIVILEGE_DIAGNOSTIC_CONFLICT|$row`nPUBLIC_PRIVILEGE_DIAGNOSTIC_TOTAL|1`nPUBLIC_PRIVILEGE_DIAGNOSTIC_COMPLETE")).Count -eq 3)
}
foreach ($bad in @('', 'PUBLIC_PRIVILEGE_DIAGNOSTIC_COMPLETE',"$complete`nSECRET", "PUBLIC_PRIVILEGE_DIAGNOSTIC_TOTAL|1`nPUBLIC_PRIVILEGE_DIAGNOSTIC_COMPLETE",('x'*131073))) {Reject {ConvertFrom-PublicDiagnosticProtocol $bad}}
foreach ($row in @('DATABASE|16641|0|TEMPORARY|f','DATABASE|16641|0|TEMPORARY|t','RELATION|4294967296|0|UPDATE|f','COLUMN|1|-32769|UPDATE|f','DATABASE|1|1|CREATE|f','SCHEMA|1|0|SELECT|t','RELATION|1|0|SELECT|f','COLUMN|1|1|USAGE|f')) {Reject {ConvertFrom-PublicDiagnosticProtocol ("PUBLIC_PRIVILEGE_DIAGNOSTIC_CONFLICT|$row`nPUBLIC_PRIVILEGE_DIAGNOSTIC_TOTAL|1`nPUBLIC_PRIVILEGE_DIAGNOSTIC_COMPLETE")}}
# Mock-only execution: no native process can be created by this factory.
function Assert-PublicDiagnosticPath {param($Path)}
function Fake($Out,$Err,$Exit) {
 $p=[pscustomobject]@{StandardOutput=(New-Object IO.StringReader($Out));StandardError=(New-Object IO.StringReader($Err));HasExited=$true;ExitCode=$Exit}
 $p | Add-Member ScriptMethod Start {return $true}
 $p | Add-Member ScriptMethod Dispose {}
 return $p
}
$script:fake=Fake $complete 'private error text' 0
$factory={param($info) Check ($info.RedirectStandardError -and !$info.RedirectStandardInput); Check ($info.EnvironmentVariables['PGOPTIONS'] -match 'transaction_timeout=90000'); return $script:fake}
Check (@(Invoke-PublicDiagnosticProcess -ProcessFactory $factory).Count -eq 2)
$script:fake=Fake $complete 'private error text' 1
Reject {Invoke-PublicDiagnosticProcess -ProcessFactory $factory}
$script:fake=Fake ('x'*131073) '' 0
Reject {Invoke-PublicDiagnosticProcess -ProcessFactory $factory}
$script:fake=Fake $complete ('x'*131073) 0
Reject {Invoke-PublicDiagnosticProcess -ProcessFactory $factory}
if (@(Get-ChildItem Env:PG*).Count -ne 0) {throw 'TEST_REQUIRES_CLEAN_PG_ENVIRONMENT'}
$env:PGSERVICE='offline-test'
try {Reject {Invoke-PublicDiagnosticProcess -ProcessFactory {throw 'FACTORY_MUST_NOT_RUN'}}} finally {Remove-Item Env:PGSERVICE}
$script:fake=Fake $complete '' 0
$script:fake.HasExited=$false
$script:fake | Add-Member ScriptMethod Kill {$this.HasExited=$true; $script:killed=$true}
$script:fake | Add-Member ScriptMethod WaitForExit {param($ms) return $true}
$script:killed=$false
Reject {Invoke-PublicDiagnosticProcess -ProcessFactory $factory -ElapsedMilliseconds {param($w) 120000}}
Check $script:killed
$script:fake=Fake $complete '' 0
$script:fake.HasExited=$false
$script:fake | Add-Member ScriptMethod Kill {throw 'PRIVATE_KILL_ERROR'}
Reject {Invoke-PublicDiagnosticProcess -ProcessFactory $factory -ElapsedMilliseconds {param($w) 120000}}
# Plan and unauthorized paths are subprocess PowerShell only; wrapper gate excludes psql.
$runner=Join-Path $PSScriptRoot 'Invoke-PublicPrivilegeDiagnostic.ps1'
$plan=& powershell -NoProfile -ExecutionPolicy Bypass -File $runner -PlanOnly 2>&1
Check ($LASTEXITCODE -eq 0 -and ($plan | Out-String) -match 'OFFLINE_REVIEW_ONLY')
$ErrorActionPreference='Continue'
$denied=& powershell -NoProfile -ExecutionPolicy Bypass -File $runner 2>&1
$deniedExit=$LASTEXITCODE
$ErrorActionPreference='Stop'
if (@(Get-ChildItem Env:PG*).Count -ne 0) {throw 'TEST_REQUIRES_CLEAN_PG_ENVIRONMENT'}
Check ($deniedExit -ne 0 -and ($denied | Out-String) -match 'PUBLIC_DIAGNOSTIC_REJECTED')
$ErrorActionPreference='Continue'
$wrong=& powershell -NoProfile -ExecutionPolicy Bypass -File $runner -ApprovalAcknowledgment wrong 2>&1
$wrongExit=$LASTEXITCODE
$ErrorActionPreference='Stop'
Check ($wrongExit -ne 0)
$temp=Join-Path ([IO.Path]::GetTempPath()) ('public-diag-test-'+[guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $temp)
try {
 foreach ($name in @('Invoke-PublicPrivilegeDiagnostic.ps1','PublicPrivilegeDiagnostic.ps1','ReadOnly-PublicPrivilegeDiagnostic.sql','ReadOnly-BackupRoleEligibility.sql')) {Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $temp}
 Add-Content -LiteralPath (Join-Path $temp 'PublicPrivilegeDiagnostic.ps1') -Value '# tampered offline fixture'
 $ErrorActionPreference='Continue'
 $tampered=& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $temp 'Invoke-PublicPrivilegeDiagnostic.ps1') -PlanOnly 2>&1
 $tamperedExit=$LASTEXITCODE
 $ErrorActionPreference='Stop'
 Check ($tamperedExit -ne 0)
} finally {
 # Delete only explicitly created fixture files, never recursive deletion.
 foreach ($name in @('Invoke-PublicPrivilegeDiagnostic.ps1','PublicPrivilegeDiagnostic.ps1','ReadOnly-PublicPrivilegeDiagnostic.sql','ReadOnly-BackupRoleEligibility.sql')) {Remove-Item -LiteralPath (Join-Path $temp $name)}
 Remove-Item -LiteralPath $temp
}
Write-Output "PUBLIC_DIAGNOSTIC_OFFLINE_TESTS_OK checks=$script:checks"
