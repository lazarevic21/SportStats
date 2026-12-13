$ErrorActionPreference='Stop'
if (@(Get-ChildItem Env:PG*).Count -ne 0) {throw 'TEST_REQUIRES_CLEAN_PG_ENVIRONMENT'}
. (Join-Path $PSScriptRoot 'HbaAudit.ps1')
$script:checks=0
function Check($Condition) {if (!$Condition) {throw 'OFFLINE_TEST_FAILED'}; $script:checks++}
function Reject([scriptblock]$Action) {$failed=$false; try {& $Action | Out-Null} catch {$failed=$true}; Check $failed}
$command=Get-HbaAuditCommand
Check ((Get-HbaAuditDigest $command) -ceq '540072850e29aaad27636380c3fa9965b2d9157c332e8a27e902e4adc9799a46')
Check ($command.Executable -ceq 'C:\Program Files\PostgreSQL\18\bin\psql.exe')
Check (($command.NativeArguments[0..12] -join '|') -ceq '-X|-qAt|-W|-h|127.0.0.1|-p|5432|-U|postgres|-d|sportstats_test|-v|ON_ERROR_STOP=1')
function Protocol([string]$Rows,[int]$Count=1) {
 return "HBA_SETTINGS|f|f|t`n$Rows`nHBA_TOTAL|$Count`nHBA_REVIEW_REQUIRED`nHBA_AUDIT_COMPLETE`n"
}
$row='HBA_RULE|1|1|8|host|TARGET|TARGET|IPV4_LOOPBACK_EXACT|SCRAM|NONE'
$complete=Protocol $row
Check (@(ConvertFrom-HbaAuditProtocol $complete).Count -eq 5)
foreach ($rule in @(
 'HBA_RULE|1|1|1|local|ALL|ALL|LOCAL|OTHER|PRESENT',
 'HBA_RULE|1|1|1|hostssl|OTHER|OTHER|IPV6_LOOPBACK_EXACT|REJECT|NONE',
 'HBA_RULE|1|1|1|hostnossl|COMPLEX|COMPLEX|COMPLEX|OTHER|PRESENT',
 'HBA_RULE|1|1|1|hostgssenc|ALL|TARGET|IPV4_ANY|REJECT|NONE',
 'HBA_RULE|1|1|1|hostnogssenc|ALL|TARGET|IPV6_ANY|REJECT|NONE',
 'HBA_RULE|1|1|1|host|OTHER|OTHER|OTHER|OTHER|NONE'
)) {Check (@(ConvertFrom-HbaAuditProtocol (Protocol $rule)).Count -eq 5)}
foreach ($bad in @('', 'HBA_AUDIT_COMPLETE', "HBA_INPUT_REJECTED`nHBA_AUDIT_COMPLETE", ($complete+'SECRET'), ($complete -replace 'REVIEW_REQUIRED','POLICY_PASS'), ($complete -replace 'HBA_TOTAL\|1','HBA_TOTAL|2'), ($complete -replace 'HBA_TOTAL\|1','HBA_TOTAL|0'), ($complete -replace 'HBA_SETTINGS\|f\|f\|t','HBA_SETTINGS|true|f|t'), ('x'*131073))) {Reject {ConvertFrom-HbaAuditProtocol $bad}}
foreach ($badRow in @(
 ($row -replace 'RULE\|1','RULE|2'), ($row -replace '\|1\|8','|2|8'),
 ($row -replace '\|8\|host','|2147483648|host'), ($row -replace '\|host\|','|local|'),
 ($row -replace 'IPV4_LOOPBACK_EXACT','LOCAL'), ($row -replace 'SCRAM','trust'),
 ($row -replace '\|NONE$','|ldapbindpasswd=SECRET'), ($row -replace '\|8\|','|C:\secret\|')
)) {Reject {ConvertFrom-HbaAuditProtocol (Protocol $badRow)}}
$rows=@(for ($i=1;$i -le 256;$i++) {"HBA_RULE|$i|1|$i|host|ALL|ALL|COMPLEX|OTHER|PRESENT"}) -join "`n"
Check (@(ConvertFrom-HbaAuditProtocol (Protocol $rows 256)).Count -eq 260)
Reject {ConvertFrom-HbaAuditProtocol (Protocol ($rows+"`nHBA_RULE|257|1|257|host|ALL|ALL|COMPLEX|OTHER|NONE") 257)}
# Mock-only execution: no native process can be created by this factory.
function Assert-HbaAuditPath {param($Path)}
function Fake($Out,$Err,$Exit) {
 $p=[pscustomobject]@{StandardOutput=(New-Object IO.StringReader($Out));StandardError=(New-Object IO.StringReader($Err));HasExited=$true;ExitCode=$Exit}
 $p | Add-Member ScriptMethod Start {return $true}
 $p | Add-Member ScriptMethod Dispose {}
 return $p
}
$script:fake=Fake $complete 'private error text' 0
$factory={param($info) Check ($info.RedirectStandardError -and !$info.RedirectStandardInput); Check ($info.EnvironmentVariables['PGOPTIONS'] -match 'transaction_timeout=90000'); Check ($info.EnvironmentVariables['PGSSLMODE'] -ceq 'disable' -and $info.EnvironmentVariables['PGGSSENCMODE'] -ceq 'disable'); return $script:fake}
Check (@(Invoke-HbaAuditProcess -ProcessFactory $factory).Count -eq 5)
$script:fake=Fake $complete 'private error text' 1
Reject {Invoke-HbaAuditProcess -ProcessFactory $factory}
$script:fake=Fake ('x'*131073) '' 0
Reject {Invoke-HbaAuditProcess -ProcessFactory $factory}
$script:fake=Fake $complete ('x'*131073) 0
Reject {Invoke-HbaAuditProcess -ProcessFactory $factory}
if (@(Get-ChildItem Env:PG*).Count -ne 0) {throw 'TEST_REQUIRES_CLEAN_PG_ENVIRONMENT'}
$env:PGSERVICE='offline-test'
try {Reject {Invoke-HbaAuditProcess -ProcessFactory {throw 'FACTORY_MUST_NOT_RUN'}}} finally {Remove-Item Env:PGSERVICE}
$script:fake=Fake $complete '' 0
$script:fake.HasExited=$false
$script:fake | Add-Member ScriptMethod Kill {$this.HasExited=$true; $script:killed=$true}
$script:fake | Add-Member ScriptMethod WaitForExit {param($ms) return $true}
$script:killed=$false
Reject {Invoke-HbaAuditProcess -ProcessFactory $factory -ElapsedMilliseconds {param($w) 120000}}
Check $script:killed
$script:fake=Fake $complete '' 0
$script:fake.HasExited=$false
$script:fake | Add-Member ScriptMethod Kill {throw 'PRIVATE_KILL_ERROR'}
Reject {Invoke-HbaAuditProcess -ProcessFactory $factory -ElapsedMilliseconds {param($w) 120000}}
# Plan and unauthorized paths are subprocess PowerShell only; wrapper gate excludes psql.
$runner=Join-Path $PSScriptRoot 'Invoke-HbaAudit.ps1'
$plan=& powershell -NoProfile -ExecutionPolicy Bypass -File $runner -PlanOnly 2>&1
Check ($LASTEXITCODE -eq 0 -and ($plan | Out-String) -match 'OFFLINE_REVIEW_ONLY')
$ErrorActionPreference='Continue'
$denied=& powershell -NoProfile -ExecutionPolicy Bypass -File $runner 2>&1
$deniedExit=$LASTEXITCODE
$ErrorActionPreference='Stop'
if (@(Get-ChildItem Env:PG*).Count -ne 0) {throw 'TEST_REQUIRES_CLEAN_PG_ENVIRONMENT'}
Check ($deniedExit -ne 0 -and ($denied | Out-String) -match 'HBA_AUDIT_REJECTED')
$ErrorActionPreference='Continue'
$wrong=& powershell -NoProfile -ExecutionPolicy Bypass -File $runner -ApprovalAcknowledgment wrong 2>&1
$wrongExit=$LASTEXITCODE
$ErrorActionPreference='Stop'
Check ($wrongExit -ne 0)
$temp=Join-Path ([IO.Path]::GetTempPath()) ('public-diag-test-'+[guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $temp)
try {
 foreach ($name in @('Invoke-HbaAudit.ps1','HbaAudit.ps1','ReadOnly-HbaAudit.sql')) {Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $temp}
 Add-Content -LiteralPath (Join-Path $temp 'HbaAudit.ps1') -Value '# tampered offline fixture'
 $ErrorActionPreference='Continue'
 $tampered=& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $temp 'Invoke-HbaAudit.ps1') -PlanOnly 2>&1
 $tamperedExit=$LASTEXITCODE
 $ErrorActionPreference='Stop'
 Check ($tamperedExit -ne 0)
} finally {
 # Delete only explicitly created fixture files, never recursive deletion.
 foreach ($name in @('Invoke-HbaAudit.ps1','HbaAudit.ps1','ReadOnly-HbaAudit.sql')) {Remove-Item -LiteralPath (Join-Path $temp $name)}
 Remove-Item -LiteralPath $temp
}
Write-Output "HBA_AUDIT_OFFLINE_TESTS_OK checks=$script:checks"
