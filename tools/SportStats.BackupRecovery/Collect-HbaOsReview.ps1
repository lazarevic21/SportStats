# Internal child only. Use the supervised Invoke-HbaOsReview.ps1 entrypoint.
[CmdletBinding()]
param([string]$PrivatePlanPath,[string]$ReviewedPlanSha256,[string]$ApprovalAcknowledgment)
$ErrorActionPreference='Stop'
$reviewId='58a8138d80802de8d1ff2c7ebf9e5cb80461e3629e12acca55b0fb3f129af636'
$pins=[ordered]@{
 'HbaOsReview.ps1'='C9D2B6F828738747F65C770ADC1451589FB25EA80099A3C40EB99421163E4B84'
 'HbaOsWindows.ps1'='00962EE29DA54155E4077007CD13268417EEFCF553F0B630357CB8D7ED7331D5'
 'HbaOsProcess.ps1'='256168EB1B08DE24B6766E3743E1932716E5416FEA555959CD2C029791A412E6'
}
try {
 if ($ReviewedPlanSha256 -cnotmatch '^[a-f0-9]{64}$' -or $ApprovalAcknowledgment -cne ('APPROVED:HbaOsReview:'+$reviewId+':'+$ReviewedPlanSha256)) {throw 'approval'}
 foreach ($name in $pins.Keys) {
  $path=Join-Path $PSScriptRoot $name
  $cursor=[IO.Path]::GetFullPath($path)
  while ($cursor) {
   if ((Get-Item -LiteralPath $cursor -Force -ErrorAction Stop).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'artifact'}
   $parent=[IO.Directory]::GetParent($cursor); if ($null -eq $parent) {break}; $cursor=$parent.FullName
  }
  if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $pins[$name]) {throw 'artifact'}
 }
 . (Join-Path $PSScriptRoot 'HbaOsReview.ps1')
 . (Join-Path $PSScriptRoot 'HbaOsWindows.ps1')
 if (@(Get-ChildItem Env:PG*).Count -ne 0) {throw 'environment'}
 $planFile=Read-HbaOsBoundedFile $PrivatePlanPath 2097152
 if (!$planFile -or (Get-HbaOsBytesHash $planFile.Bytes) -cne $ReviewedPlanSha256) {throw 'plan'}
 $plan=([Text.UTF8Encoding]::new($false,$true)).GetString($planFile.Bytes) | ConvertFrom-Json
 # The private plan contains sensitive paths and identities; apply the same
 # conservative owner/write checks, and deny public read of the plan itself.
 $trusted=@('S-1-5-18','S-1-5-32-544',$plan.ServiceSid)+@($plan.TrustedSids)
 foreach ($sid in $trusted) {
  if ($sid -notmatch '^S-1-[0-9-]+$' -or $sid -in @('S-1-1-0','S-1-5-11','S-1-5-32-545','S-1-5-32-546','S-1-5-7')) {throw 'security'}
 }
 $cursor=$PrivatePlanPath; $first=$true; $planSecurity=@{}
 while ($cursor) {
  $security=Read-HbaOsSecurity $cursor
  if ($security.NullDacl -or $security.Unsupported -or $trusted -notcontains $security.OwnerSid) {throw 'security'}
  $mask=852310; if ($first) {$mask=$mask -bor 1}
  foreach ($ace in $security.Aces) {
   if ($ace.Unsupported -or ($ace.Allow -and !$ace.InheritOnly -and $trusted -notcontains $ace.Sid -and ([int64]$ace.Rights -band $mask))) {throw 'security'}
  }
  $planSecurity[$cursor]=ConvertTo-Json $security -Depth 8 -Compress
  $parent=[IO.Directory]::GetParent($cursor); if ($null -eq $parent) {break}; $cursor=$parent.FullName; $first=$false
 }
 $result=Invoke-HbaOsReview -Plan $plan -ReadFile {param($p) Read-HbaOsBoundedFile $p} `
  -ReadDirectory {param($p) Read-HbaOsDirectory $p} -ReadSecurity {param($p) Read-HbaOsSecurity $p} `
  -ReadService {param($n) Read-HbaOsService $n $plan} -ReadRuntime {Read-HbaOsRuntime $plan}
 $after=Read-HbaOsBoundedFile $PrivatePlanPath 2097152
 if ((Get-HbaOsBytesHash $after.Bytes) -cne $ReviewedPlanSha256) {throw 'drift'}
 foreach ($path in $planSecurity.Keys) {
  if ((ConvertTo-Json (Read-HbaOsSecurity $path) -Depth 8 -Compress) -cne $planSecurity[$path]) {throw 'drift'}
 }
 ConvertFrom-HbaOsReviewProtocol ($result -join "`n")
} catch {Write-Output 'HBA_OS_REVIEW_REJECTED'; exit 1}
