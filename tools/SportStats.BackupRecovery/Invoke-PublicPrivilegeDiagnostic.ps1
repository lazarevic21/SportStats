[CmdletBinding()]
param([switch]$PlanOnly,[string]$ApprovalAcknowledgment)
$ErrorActionPreference='Stop'
$pins=[ordered]@{
 'PublicPrivilegeDiagnostic.ps1'='D50ED95BE2ECBAD01CFFAD1131A63FB79D358C2F4D3C872B9F1A8846353A2486'
 'ReadOnly-PublicPrivilegeDiagnostic.sql'='05877B3844721EBDA78E527C7EB41A9A6A0FD4704C3B9F68DE777882926713E7'
 'ReadOnly-BackupRoleEligibility.sql'='F76A05DABB958B9F30EA7B0BD928D6FF4FD3F1E9DB9B33DE07AA0C2F7ECCFE51'
}
$expectedDigest='7f1920eb65f70aa8b5eda3ffa3f5cc55af3215ff6129658521a3504de3e33436'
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
 . (Join-Path $PSScriptRoot 'PublicPrivilegeDiagnostic.ps1')
 $command=Get-PublicDiagnosticCommand
 if ((Get-PublicDiagnosticDigest $command) -cne $expectedDigest) {throw 'command'}
 if ($PlanOnly) {
  [pscustomobject]@{Mode='OFFLINE_REVIEW_ONLY';Target='127.0.0.1:5432/sportstats_test';PostgreSQLMajor=18;ClusterIdentifier='7695811824955025708';Role='postgres';CommandDigest=$expectedDigest;Executable=$command.Executable;NativeArguments=$command.NativeArguments;ArtifactSha256=$pins;TimeoutSeconds=120}
  return
 }
 if ($ApprovalAcknowledgment -cne ('APPROVED:PublicPrivilegeDiagnostic:'+$expectedDigest)) {throw 'approval'}
 Invoke-PublicDiagnosticProcess
} catch {
 # Never expose native output, exception text, paths from errors, or SQL detail.
 Write-Error 'PUBLIC_DIAGNOSTIC_REJECTED' -ErrorAction Continue
 exit 1
}
