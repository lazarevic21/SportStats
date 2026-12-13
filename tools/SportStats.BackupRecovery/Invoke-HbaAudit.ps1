[CmdletBinding()]
param([switch]$PlanOnly,[string]$ApprovalAcknowledgment)
$ErrorActionPreference='Stop'
$pins=[ordered]@{
 'HbaAudit.ps1'='2A3C0E5A4926939B674E406089F8E73FE415BAF6B8FF5BD39991CED99888F369'
 'ReadOnly-HbaAudit.sql'='04128D827C37EFCFB73CBAD128C0BAACAE58A79B37DA5FCEDA6FB6201F7C548E'
}
$expectedDigest='540072850e29aaad27636380c3fa9965b2d9157c332e8a27e902e4adc9799a46'
try {
 foreach ($name in $pins.Keys) {
  $path=Join-Path $PSScriptRoot $name
  $cursor=[IO.Path]::GetFullPath($path)
  while ($cursor) {
   if ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'artifact'}
   $parent=[IO.Directory]::GetParent($cursor)
   if ($null -eq $parent) {break}; $cursor=$parent.FullName
  }
  if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $pins[$name]) {throw 'artifact'}
 }
 . (Join-Path $PSScriptRoot 'HbaAudit.ps1')
 $command=Get-HbaAuditCommand
 if ((Get-HbaAuditDigest $command) -cne $expectedDigest) {throw 'command'}
 if ($PlanOnly) {
  [pscustomobject]@{Mode='OFFLINE_REVIEW_ONLY';Target='127.0.0.1:5432/sportstats_test';PostgreSQLMajor=18;ClusterIdentifier='7695811824955025708';Role='postgres';Transport='TCP_NONSSL_NONGSS_LOOPBACK_ONLY';Result='OBSERVATION_REQUIRES_OS_REVIEW';CommandDigest=$expectedDigest;Executable=$command.Executable;NativeArguments=$command.NativeArguments;ArtifactSha256=$pins;TimeoutSeconds=120}
  return
 }
 if ($ApprovalAcknowledgment -cne ('APPROVED:HbaAudit:'+$expectedDigest)) {throw 'approval'}
 Invoke-HbaAuditProcess
} catch {
 # Never expose native output, exception text, paths from errors, or SQL detail.
 Write-Error 'HBA_AUDIT_REJECTED' -ErrorAction Continue
 exit 1
}
