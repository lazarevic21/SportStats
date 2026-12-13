$ErrorActionPreference='Stop'
if (@(Get-ChildItem Env:PG*).Count) {throw 'TEST_REQUIRES_CLEAN_PG_ENVIRONMENT'}
. (Join-Path $PSScriptRoot 'HbaOsReview.ps1')
. (Join-Path $PSScriptRoot 'HbaOsWindows.ps1')
. (Join-Path $PSScriptRoot 'HbaOsProcess.ps1')
$checks=0
function Check($value) {if (!$value) {throw 'HBA_OS_WORKFLOW_TEST_FAILED'}; $script:checks++}
function Reject([scriptblock]$action) {$failed=$false; try {& $action | Out-Null} catch {$failed=$true}; Check $failed}
$protocol="HBA_OS_COUNTS|6|0|1|0`nHBA_OS_CONFIG_RESOLUTION_REQUIRED`nHBA_OS_TARGET_ASSOCIATION_REQUIRED`nHBA_OS_AUTHENTICATION_TEST_REQUIRED`nHBA_OS_REVIEW_REQUIRED`nHBA_OS_REVIEW_COMPLETE`n"
Check (@(ConvertFrom-HbaOsReviewProtocol $protocol).Count -eq 6)
$planPath='C:\private-fixture\plan.json'; $sha='a'*64; $ack='APPROVED:fixture'
$command=Get-HbaOsCommand $planPath $sha $ack
Check ($command.Executable -ceq 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe')
Check (($command.NativeArguments[0..4] -join '|') -ceq '-NoProfile|-NonInteractive|-ExecutionPolicy|Bypass|-File')
Reject {Get-HbaOsCommand ("private`npath") $sha $ack}
Check ((Get-HbaOsFirstExecutable '"C:\Program Files\fixture\pg_ctl.exe" runservice -D "C:\fixture"') -ceq 'C:\Program Files\fixture\pg_ctl.exe')
Reject {Get-HbaOsFirstExecutable '"unterminated'}
# Fake all path observations. These helpers never inspect the actual filesystem.
function Test-HbaOsFixedDrive {param($Path)}
$script:reparse=$false
function Test-Path {param($LiteralPath) return $true}
function Get-Item {param($LiteralPath,[switch]$Force,$ErrorAction) [pscustomobject]@{Attributes=$(if($script:reparse){[IO.FileAttributes]::ReparsePoint}else{[IO.FileAttributes]::Directory})}}
Assert-HbaOsLocalPath 'C:\fixture\hba.conf'; Check $true
foreach($path in @('C:relative','\\server\share\x','\\?\C:\fixture','C:\fixture\a:stream','C:\fixture\..\x')) {Reject {Assert-HbaOsLocalPath $path}}
$script:reparse=$true; Reject {Assert-HbaOsLocalPath 'C:\fixture\hba.conf'}; $script:reparse=$false
Reject {Assert-HbaOsPlanPath 'C:\outside\hba.conf' ([pscustomobject]@{PinnedRoots=@('C:\fixture')})}
# Mock service/runtime metadata and binary hashing. Never invoke real CIM.
$script:cim=@(); $script:binaryReads=0
function Get-CimInstance {param($ClassName,$Filter,$Namespace,$OperationTimeoutSec,$ErrorAction) return $script:cim}
function Read-HbaOsBoundedFile {param($Path,$Limit,[switch]$HashOnly) $script:binaryReads++; if($HashOnly){return ('b'*64)}; [pscustomobject]@{Bytes=[Text.Encoding]::UTF8.GetBytes("22`n");LinkCount=1}}
$servicePlan=[pscustomobject]@{PinnedRoots=@('C:\fixture');ServiceExecutablePath='C:\fixture\pg_ctl.exe'}
$script:cim=@([pscustomobject]@{StartName='LocalSystem';PathName='"C:\fixture\pg_ctl.exe" runservice';State='Running';ProcessId=11})
$service=Read-HbaOsService 'fixture-service' $servicePlan
Check ($service.StartSid -ceq 'S-1-5-18' -and $service.ProcessId -eq 11 -and $script:binaryReads -eq 1)
$servicePlan.ServiceExecutablePath='C:\fixture\other.exe'; $before=$script:binaryReads
Reject {Read-HbaOsService 'fixture-service' $servicePlan}; Check ($script:binaryReads -eq $before)
Reject {Read-HbaOsService "fixture'OR'1" $servicePlan}
# Fake native supervisor. Its factory can never launch a process.
function Assert-HbaOsToolPath {param($Path)}
function Fake($Out,$Err,$Exit) {
 $p=[pscustomobject]@{StandardOutput=(New-Object IO.StringReader($Out));StandardError=(New-Object IO.StringReader($Err));StandardInput=(New-Object IO.StringWriter);HasExited=$true;ExitCode=$Exit}
 $p|Add-Member ScriptMethod Start {return $true}; $p|Add-Member ScriptMethod Dispose {}; return $p
}
$script:fake=Fake $protocol 'SECRET_NATIVE_ERROR' 0
$factory={param($info) Check ($info.RedirectStandardError -and $info.RedirectStandardInput -and $info.CreateNoWindow -and !$info.UseShellExecute); return $script:fake}
Check (@(Invoke-HbaOsProcess $planPath $sha $ack -ProcessFactory $factory).Count -eq 6)
foreach ($case in @(@($protocol,'private',1),@('invalid','',0),@(('x'*131073),'',0),@($protocol,('x'*131073),0))) {
 $script:fake=Fake $case[0] $case[1] $case[2]; Reject {Invoke-HbaOsProcess $planPath $sha $ack -ProcessFactory $factory}
}
$script:fake=Fake $protocol '' 0; $script:fake.HasExited=$false; $script:killed=$false
$script:fake|Add-Member ScriptMethod Kill {$this.HasExited=$true;$script:killed=$true}
$script:fake|Add-Member ScriptMethod WaitForExit {param($ms) return $true}
Reject {Invoke-HbaOsProcess $planPath $sha $ack -ProcessFactory $factory -ElapsedMilliseconds {param($w)120000}}; Check $script:killed
$script:fake=Fake $protocol '' 0; $script:fake.HasExited=$false
$script:fake|Add-Member ScriptMethod Kill {throw 'private-error'}
Reject {Invoke-HbaOsProcess $planPath $sha $ack -ProcessFactory $factory -ElapsedMilliseconds {param($w)120000}}
$env:PGSERVICE='fixture'; try {Reject {Invoke-HbaOsProcess $planPath $sha $ack -ProcessFactory {throw 'MUST_NOT_RUN'}}} finally {Remove-Item Env:PGSERVICE}
# Real subprocesses below are PowerShell PlanOnly/denied paths, with no OS adapter calls.
$entrypoint=Join-Path $PSScriptRoot 'Invoke-HbaOsReview.ps1'
$preview=& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $entrypoint -PlanOnly
Check ($LASTEXITCODE -eq 0 -and ($preview|Out-String) -match 'OFFLINE_REVIEW_ONLY')
foreach ($caseArgs in @(@(),@('-ReviewedPlanSha256',('a'*64),'-ApprovalAcknowledgment','wrong'))) {
 $output=& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $entrypoint @caseArgs
 Check ($LASTEXITCODE -ne 0 -and ($output|Out-String).Trim() -ceq 'HBA_OS_REVIEW_REJECTED')
}
$collector=Join-Path $PSScriptRoot 'Collect-HbaOsReview.ps1'
$output=& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $collector
Check ($LASTEXITCODE -ne 0 -and ($output|Out-String).Trim() -ceq 'HBA_OS_REVIEW_REJECTED')
$template=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'HbaOsReview.Plan.template.json')) | ConvertFrom-Json
Reject {Invoke-HbaOsReview -Plan $template -ReadFile {throw 'MUST_NOT_READ'} -ReadDirectory {throw 'MUST_NOT_READ'} -ReadSecurity {throw 'MUST_NOT_READ'} -ReadService {throw 'MUST_NOT_READ'} -ReadRuntime {throw 'MUST_NOT_READ'}}
$fixtureDir=Join-Path ([IO.Path]::GetTempPath()) ('hba-os-tamper-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($fixtureDir)
$copies=@('Invoke-HbaOsReview.ps1','Collect-HbaOsReview.ps1','HbaOsReview.ps1','HbaOsWindows.ps1','HbaOsProcess.ps1')
try {
 foreach($name in $copies){[IO.File]::Copy((Join-Path $PSScriptRoot $name),(Join-Path $fixtureDir $name))}
 [IO.File]::AppendAllText((Join-Path $fixtureDir 'HbaOsReview.ps1'),"`n# tampered synthetic fixture")
 $output=& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $fixtureDir 'Invoke-HbaOsReview.ps1') -PlanOnly
 Check ($LASTEXITCODE -ne 0 -and ($output|Out-String).Trim() -ceq 'HBA_OS_REVIEW_REJECTED')
} finally {foreach($name in $copies){[IO.File]::Delete((Join-Path $fixtureDir $name))};[IO.Directory]::Delete($fixtureDir)}
# Static safety coverage for operations deliberately not called in preparation.
$adapter=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'HbaOsWindows.ps1'))
foreach ($fragment in @('[IO.DriveType]::Fixed','GetFileInformationByHandle','GetFinalPathNameByHandle','$identity.Links -ne 1','$stream.Length -gt $Limit','EnumerateFileSystemEntries','$entries.Count -ge 256','-OperationTimeoutSec 5','0.0.0.0','GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])')) {Check $adapter.Contains($fragment)}
Check ($adapter -notmatch '(?im)^\s*(Set-Acl|Set-Content|Restart-Service|Start-Service|Stop-Service|Invoke-Sqlcmd)\b')
Write-Output ('HBA_OS_WORKFLOW_TEST_PASS|'+$script:checks)
