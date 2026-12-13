# Functions only; loading this file never starts a process.
function Get-HbaOsCommand {
    param([string]$PrivatePlanPath,[string]$ReviewedPlanSha256,[string]$ApprovalAcknowledgment)
    foreach ($arg in @($PrivatePlanPath,$ReviewedPlanSha256,$ApprovalAcknowledgment)) {if (!$arg -or $arg -match '[\x00-\x1f]') {throw 'HBA_OS_ARGUMENT_REJECTED'}}
    [pscustomobject]@{Executable='C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe';NativeArguments=[string[]]@(
        '-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',
        [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'Collect-HbaOsReview.ps1')),
        '-PrivatePlanPath',$PrivatePlanPath,'-ReviewedPlanSha256',$ReviewedPlanSha256,'-ApprovalAcknowledgment',$ApprovalAcknowledgment)}
}
function Get-HbaOsCommandDigest {
    param($Command)
    $sha=[Security.Cryptography.SHA256]::Create()
    try { ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Command.Executable+[char]0+($Command.NativeArguments -join [char]0))))).Replace('-','').ToLowerInvariant() } finally {$sha.Dispose()}
}
function Assert-HbaOsToolPath {
    param([string]$Path)
    $cursor=[IO.Path]::GetFullPath($Path)
    while ($cursor) {
        if ((Get-Item -LiteralPath $cursor -Force -ErrorAction Stop).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'HBA_OS_PATH_REJECTED'}
        $parent=[IO.Directory]::GetParent($cursor)
        if ($null -eq $parent) {break}; $cursor=$parent.FullName
    }
}
function Invoke-HbaOsProcess {
    param([string]$PrivatePlanPath,[string]$ReviewedPlanSha256,[string]$ApprovalAcknowledgment,[scriptblock]$ProcessFactory={param($info) $p=New-Object Diagnostics.Process; $p.StartInfo=$info; $p},[scriptblock]$ElapsedMilliseconds={param($watch) $watch.ElapsedMilliseconds})
    if (@(Get-ChildItem Env:PG*).Count -ne 0) {throw 'HBA_OS_AMBIENT_CONFIGURATION_REJECTED'}
    $command=Get-HbaOsCommand $PrivatePlanPath $ReviewedPlanSha256 $ApprovalAcknowledgment
    Assert-HbaOsToolPath $command.Executable
    $info=New-Object Diagnostics.ProcessStartInfo
    $info.FileName=$command.Executable
    $info.Arguments=($command.NativeArguments | ForEach-Object {'"'+($_ -replace '(\\*)"','$1$1\"' -replace '(\\+)$','$1$1')+'"'}) -join ' '
    $info.UseShellExecute=$false
    $info.RedirectStandardOutput=$true
    $info.RedirectStandardError=$true
    $info.RedirectStandardInput=$true
    $info.CreateNoWindow=$true
    $process=$null
    $watch=[Diagnostics.Stopwatch]::StartNew()
    try {
        $process=& $ProcessFactory $info
        if (!$process.Start()) {throw 'HBA_OS_START_FAILED'}
        $process.StandardInput.Close()
        $stdout=New-Object Text.StringBuilder
        $outBuffer=New-Object char[] 1024; $errBuffer=New-Object char[] 1024
        $outTask=$process.StandardOutput.ReadAsync($outBuffer,0,1024)
        $errTask=$process.StandardError.ReadAsync($errBuffer,0,1024)
        $outDone=$false; $errDone=$false; $errCount=0
        while (!$outDone -or !$errDone -or !$process.HasExited) {
            if ((& $ElapsedMilliseconds $watch) -ge 120000) {throw 'HBA_OS_TIMEOUT'}
            if (!$outDone -and $outTask.IsCompleted) {
                $n=$outTask.GetAwaiter().GetResult()
                if ($n -eq 0) {$outDone=$true} else {
                    if ($stdout.Length+$n -gt 131072) {throw 'HBA_OS_OUTPUT_LIMIT'}
                    [void]$stdout.Append($outBuffer,0,$n)
                    $outTask=$process.StandardOutput.ReadAsync($outBuffer,0,1024)
                }
            }
            if (!$errDone -and $errTask.IsCompleted) {
                $n=$errTask.GetAwaiter().GetResult()
                if ($n -eq 0) {$errDone=$true} else {
                    $errCount+=$n
                    if ($errCount -gt 131072) {throw 'HBA_OS_OUTPUT_LIMIT'}
                    $errTask=$process.StandardError.ReadAsync($errBuffer,0,1024)
                }
            }
            Start-Sleep -Milliseconds 10
        }
        if ($process.ExitCode -ne 0) {throw 'HBA_OS_EXIT_FAILED'}
        $validated=ConvertFrom-HbaOsReviewProtocol $stdout.ToString()
    } finally {
        if ($null -ne $process) {
            if (!$process.HasExited) {$process.Kill(); if (!$process.WaitForExit(5000)) {throw 'HBA_OS_TERMINATION_FAILED'}}
            $process.Dispose()
        }
    }
    return $validated
}
