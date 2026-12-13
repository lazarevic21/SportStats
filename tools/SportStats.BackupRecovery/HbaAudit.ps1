# Functions only; loading this file never starts a process.
function Get-HbaAuditCommand {
    [pscustomobject]@{Executable='C:\Program Files\PostgreSQL\18\bin\psql.exe'; NativeArguments=[string[]]@('-X','-qAt','-W','-h','127.0.0.1','-p','5432','-U','postgres','-d','sportstats_test','-v','ON_ERROR_STOP=1','-f',[IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'ReadOnly-HbaAudit.sql')))}
}
function Get-HbaAuditDigest {
    param($Command)
    $sha=[Security.Cryptography.SHA256]::Create()
    try { ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Command.Executable+[char]0+($Command.NativeArguments -join [char]0))))).Replace('-','').ToLowerInvariant() } finally {$sha.Dispose()}
}
function Assert-HbaAuditPath {
    param([string]$Path)
    $cursor=[IO.Path]::GetFullPath($Path)
    while ($cursor) {
        if ((Get-Item -LiteralPath $cursor -Force -ErrorAction Stop).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'HBA_PATH_REJECTED'}
        $parent=[IO.Directory]::GetParent($cursor)
        if ($null -eq $parent) {break}; $cursor=$parent.FullName
    }
}
function ConvertFrom-HbaAuditProtocol {
    param([string]$Output)
    if ($Output.Length -gt 131072 -or $Output -match '[^\x0a\x0d\x20-\x7e]') {throw 'HBA_PROTOCOL_REJECTED'}
    $lines=@(($Output -replace '\r\n',"`n").TrimEnd("`n").Split("`n"))
    if ($lines.Count -lt 5 -or $lines[0] -cnotmatch '^HBA_SETTINGS\|[tf]\|[tf]\|[tf]$' -or
        $lines[-1] -cne 'HBA_AUDIT_COMPLETE' -or $lines[-2] -cne 'HBA_REVIEW_REQUIRED' -or
        $lines[-3] -cnotmatch '^HBA_TOTAL\|([1-9][0-9]{0,2})$') {throw 'HBA_PROTOCOL_REJECTED'}
    $count=[int]($lines[-3].Split('|')[-1])
    if ($count -gt 256 -or $count -ne $lines.Count-4) {throw 'HBA_PROTOCOL_REJECTED'}
    $sources=@{}
    for ($i=1;$i -le $count;$i++) {
        if ($lines[$i] -cnotmatch '^HBA_RULE\|[1-9][0-9]{0,2}\|[1-9][0-9]{0,2}\|[1-9][0-9]{0,9}\|(local|host|hostssl|hostnossl|hostgssenc|hostnogssenc)\|(TARGET|ALL|OTHER|COMPLEX)\|(TARGET|ALL|OTHER|COMPLEX)\|(LOCAL|IPV4_LOOPBACK_EXACT|IPV6_LOOPBACK_EXACT|IPV4_ANY|IPV6_ANY|OTHER|COMPLEX)\|(SCRAM|REJECT|OTHER)\|(NONE|PRESENT)$') {throw 'HBA_PROTOCOL_REJECTED'}
        $fields=$lines[$i].Split('|')
        if ([int]$fields[1] -ne $i -or [int]$fields[2] -gt $count -or [uint64]$fields[3] -gt 2147483647 -or
            ($fields[4] -ceq 'local' -and $fields[7] -cne 'LOCAL') -or
            ($fields[4] -cne 'local' -and $fields[7] -ceq 'LOCAL')) {throw 'HBA_PROTOCOL_REJECTED'}
        $sources[[int]$fields[2]]=$true
    }
    for ($i=1;$i -le $sources.Count;$i++) {if (!$sources.ContainsKey($i)) {throw 'HBA_PROTOCOL_REJECTED'}}
    return $lines
}
function Invoke-HbaAuditProcess {
    param([scriptblock]$ProcessFactory={param($info) $p=New-Object Diagnostics.Process; $p.StartInfo=$info; $p},[scriptblock]$ElapsedMilliseconds={param($watch) $watch.ElapsedMilliseconds})
    if (@(Get-ChildItem Env:PG*).Count -ne 0) {throw 'HBA_AMBIENT_CONFIGURATION_REJECTED'}
    $command=Get-HbaAuditCommand
    Assert-HbaAuditPath $command.Executable
    $info=New-Object Diagnostics.ProcessStartInfo
    $info.FileName=$command.Executable
    $info.Arguments=($command.NativeArguments | ForEach-Object {'"'+($_ -replace '(\\*)"','$1$1\"' -replace '(\\+)$','$1$1')+'"'}) -join ' '
    $info.UseShellExecute=$false
    $info.RedirectStandardOutput=$true
    $info.RedirectStandardError=$true
    $info.RedirectStandardInput=$false
    $info.CreateNoWindow=$false
    $info.EnvironmentVariables['PGCONNECT_TIMEOUT']='10'
    $info.EnvironmentVariables['PGSSLMODE']='disable'
    $info.EnvironmentVariables['PGGSSENCMODE']='disable'
    $info.EnvironmentVariables['PGOPTIONS']='-c search_path=pg_catalog -c default_transaction_read_only=on -c statement_timeout=60000 -c lock_timeout=5000 -c transaction_timeout=90000'
    $process=$null
    $watch=[Diagnostics.Stopwatch]::StartNew()
    try {
        $process=& $ProcessFactory $info
        if (!$process.Start()) {throw 'HBA_START_FAILED'}
        $stdout=New-Object Text.StringBuilder
        $outBuffer=New-Object char[] 1024; $errBuffer=New-Object char[] 1024
        $outTask=$process.StandardOutput.ReadAsync($outBuffer,0,1024)
        $errTask=$process.StandardError.ReadAsync($errBuffer,0,1024)
        $outDone=$false; $errDone=$false; $errCount=0
        while (!$outDone -or !$errDone -or !$process.HasExited) {
            if ((& $ElapsedMilliseconds $watch) -ge 120000) {throw 'HBA_TIMEOUT'}
            if (!$outDone -and $outTask.IsCompleted) {
                $n=$outTask.GetAwaiter().GetResult()
                if ($n -eq 0) {$outDone=$true} else {
                    if ($stdout.Length+$n -gt 131072) {throw 'HBA_OUTPUT_LIMIT'}
                    [void]$stdout.Append($outBuffer,0,$n)
                    $outTask=$process.StandardOutput.ReadAsync($outBuffer,0,1024)
                }
            }
            if (!$errDone -and $errTask.IsCompleted) {
                $n=$errTask.GetAwaiter().GetResult()
                if ($n -eq 0) {$errDone=$true} else {
                    $errCount+=$n
                    if ($errCount -gt 131072) {throw 'HBA_OUTPUT_LIMIT'}
                    $errTask=$process.StandardError.ReadAsync($errBuffer,0,1024)
                }
            }
            Start-Sleep -Milliseconds 10
        }
        if ($process.ExitCode -ne 0) {throw 'HBA_EXIT_FAILED'}
        $validated=ConvertFrom-HbaAuditProtocol $stdout.ToString()
    } finally {
        if ($null -ne $process) {
            if (!$process.HasExited) {$process.Kill(); if (!$process.WaitForExit(5000)) {throw 'HBA_TERMINATION_FAILED'}}
            $process.Dispose()
        }
    }
    return $validated
}
