[CmdletBinding()]
param([switch]$PlanOnly,[string]$PrivatePlanPath,[string]$ReviewedPlanSha256,[string]$ApprovalAcknowledgment)
$ErrorActionPreference='Stop'
$reviewId='58a8138d80802de8d1ff2c7ebf9e5cb80461e3629e12acca55b0fb3f129af636'
$pins=[ordered]@{
 'HbaOsReview.ps1'='C9D2B6F828738747F65C770ADC1451589FB25EA80099A3C40EB99421163E4B84'
 'HbaOsWindows.ps1'='00962EE29DA54155E4077007CD13268417EEFCF553F0B630357CB8D7ED7331D5'
 'HbaOsProcess.ps1'='256168EB1B08DE24B6766E3743E1932716E5416FEA555959CD2C029791A412E6'
 'Collect-HbaOsReview.ps1'='2F491AEA08CB0EDB8735A8AD7346FDCABA8232325B8E151AA7CB6D2E912087A5'
}
try {
 foreach ($name in $pins.Keys) {
  $path=Join-Path $PSScriptRoot $name
  $cursor=[IO.Path]::GetFullPath($path)
  while ($cursor) {
   if ((Get-Item -LiteralPath $cursor -Force -ErrorAction Stop).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'artifact'}
   $parent=[IO.Directory]::GetParent($cursor); if ($null -eq $parent) {break}; $cursor=$parent.FullName
  }
  if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $pins[$name]) {throw 'artifact'}
 }
 if ($PlanOnly) {
  [pscustomobject]@{Mode='OFFLINE_REVIEW_ONLY';Target='127.0.0.1:5432/sportstats_test';Version='18.6';ClusterIdentifier='7695811824955025708';
   ReviewId=$reviewId;TimeoutSeconds=120;Result='OS_OBSERVATION_REQUIRES_MANUAL_TARGET_AND_CONFIG_REVIEW';ArtifactSha256=$pins}
  return
 }
 if ($ReviewedPlanSha256 -cnotmatch '^[a-f0-9]{64}$' -or $ApprovalAcknowledgment -cne ('APPROVED:HbaOsReview:'+$reviewId+':'+$ReviewedPlanSha256)) {throw 'approval'}
 . (Join-Path $PSScriptRoot 'HbaOsReview.ps1')
 . (Join-Path $PSScriptRoot 'HbaOsProcess.ps1')
 # Reparse and hash checks of the private plan happen in the bounded child.
 Invoke-HbaOsProcess -PrivatePlanPath $PrivatePlanPath -ReviewedPlanSha256 $ReviewedPlanSha256 -ApprovalAcknowledgment $ApprovalAcknowledgment
} catch {Write-Output 'HBA_OS_REVIEW_REJECTED'; exit 1}
