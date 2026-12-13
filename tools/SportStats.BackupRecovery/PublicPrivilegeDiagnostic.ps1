# Functions only; loading this file never starts a process.
function Get-PublicDiagnosticCommand {
    [pscustomobject]@{Executable='C:\Program Files\PostgreSQL\18\bin\psql.exe'; NativeArguments=[string[]]@('-X','-qAt','-W','-h','127.0.0.1','-p','5432','-U','postgres','-d','sportstats_test','-v','ON_ERROR_STOP=1','-f',[IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'ReadOnly-PublicPrivilegeDiagnostic.sql')))}
}
function Get-PublicDiagnosticDigest {
    param($Command)
    $sha=[Security.Cryptography.SHA256]::Create()
    try { ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Command.Executable+[char]0+($Command.NativeArguments -join [char]0))))).Replace('-','').ToLowerInvariant() } finally {$sha.Dispose()}
}
function Assert-PublicDiagnosticPath {
    param([string]$Path)
    $cursor=[IO.Path]::GetFullPath($Path)
    while ($cursor) {
        if ((Get-Item -LiteralPath $cursor -Force -ErrorAction Stop).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'DIAGNOSTIC_PATH_REJECTED'}
        $parent=[IO.Directory]::GetParent($cursor)
        if ($null -eq $parent) {break}; $cursor=$parent.FullName
    }
}
function ConvertFrom-PublicDiagnosticProtocol {
    param([string]$Output)
    if ($Output.Length -gt 131072 -or $Output -match '[^\x0a\x0d\x20-\x7e]') {throw 'DIAGNOSTIC_PROTOCOL_REJECTED'}
    $lines=@(($Output -replace '\r\n',"`n").TrimEnd("`n").Split("`n"))
    if ($lines.Count -lt 2 -or $lines[-1] -cne 'PUBLIC_PRIVILEGE_DIAGNOSTIC_COMPLETE' -or $lines[-2] -cnotmatch '^PUBLIC_PRIVILEGE_DIAGNOSTIC_TOTAL\|(0|[1-9][0-9]{0,3})$') {throw 'DIAGNOSTIC_PROTOCOL_REJECTED'}
    $count=[int]($lines[-2].Split('|')[-1])
    if ($count -gt 1000 -or $count -ne $lines.Count-2) {throw 'DIAGNOSTIC_PROTOCOL_REJECTED'}
    foreach ($line in $lines | Select-Object -First $count) {
        if ($line -cnotmatch '^PUBLIC_PRIVILEGE_DIAGNOSTIC_CONFLICT\|(DATABASE|SCHEMA|RELATION|COLUMN)\|[1-9][0-9]{0,9}\|(-?(?:0|[1-9][0-9]{0,4}))\|(CREATE|INSERT|UPDATE|DELETE|TRUNCATE|REFERENCES|TRIGGER|MAINTAIN|SELECT|USAGE|OTHER)\|[tf]$') {throw 'DIAGNOSTIC_PROTOCOL_REJECTED'}
        $fields=$line.Split('|'); $category=$fields[1]; $oid=[uint64]$fields[2]; $att=[int]$fields[3]; $priv=$fields[4]; $grant=$fields[5]
        if ($oid -gt 4294967295 -or $att -lt -32768 -or $att -gt 32767 -or ($category -ne 'COLUMN' -and $att -ne 0)) {throw 'DIAGNOSTIC_PROTOCOL_REJECTED'}
        if (($category -eq 'DATABASE' -and $priv -cne 'CREATE') -or ($category -eq 'SCHEMA' -and $priv -cne 'CREATE') -or ($category -eq 'RELATION' -and $grant -ceq 'f' -and $priv -cnotin @('INSERT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER','MAINTAIN','USAGE')) -or ($category -eq 'COLUMN' -and $grant -ceq 'f' -and $priv -cnotin @('INSERT','UPDATE','REFERENCES'))) {throw 'DIAGNOSTIC_PROTOCOL_REJECTED'}
    }
    return $lines
}
function Invoke-PublicDiagnosticProcess {
    param([scriptblock]$ProcessFactory={param($info) $p=New-Object Diagnostics.Process; $p.StartInfo=$info; $p},[scriptblock]$ElapsedMilliseconds={param($watch) $watch.ElapsedMilliseconds})
    if (@(Get-ChildItem Env:PG*).Count -ne 0) {throw 'DIAGNOSTIC_AMBIENT_CONFIGURATION_REJECTED'}
    $command=Get-PublicDiagnosticCommand
    Assert-PublicDiagnosticPath $command.Executable
    $info=New-Object Diagnostics.ProcessStartInfo
    $info.FileName=$command.Executable
    $info.Arguments=($command.NativeArguments | ForEach-Object {'"'+($_ -replace '(\\*)"','$1$1\"' -replace '(\\+)$','$1$1')+'"'}) -join ' '
    $info.UseShellExecute=$false
    $info.RedirectStandardOutput=$true
    $info.RedirectStandardError=$true
    $info.RedirectStandardInput=$false
    $info.CreateNoWindow=$false
    $info.EnvironmentVariables['PGCONNECT_TIMEOUT']='10'
    $info.EnvironmentVariables['PGOPTIONS']='-c search_path=pg_catalog -c default_transaction_read_only=on -c statement_timeout=60000 -c lock_timeout=5000 -c transaction_timeout=90000'
    $process=$null
    $watch=[Diagnostics.Stopwatch]::StartNew()
    try {
        $process=& $ProcessFactory $info
        if (!$process.Start()) {throw 'DIAGNOSTIC_START_FAILED'}
        $stdout=New-Object Text.StringBuilder
        $outBuffer=New-Object char[] 1024; $errBuffer=New-Object char[] 1024
        $outTask=$process.StandardOutput.ReadAsync($outBuffer,0,1024)
        $errTask=$process.StandardError.ReadAsync($errBuffer,0,1024)
        $outDone=$false; $errDone=$false; $errCount=0
        while (!$outDone -or !$errDone -or !$process.HasExited) {
            if ((& $ElapsedMilliseconds $watch) -ge 120000) {throw 'DIAGNOSTIC_TIMEOUT'}
            if (!$outDone -and $outTask.IsCompleted) {
                $n=$outTask.GetAwaiter().GetResult()
                if ($n -eq 0) {$outDone=$true} else {
                    if ($stdout.Length+$n -gt 131072) {throw 'DIAGNOSTIC_OUTPUT_LIMIT'}
                    [void]$stdout.Append($outBuffer,0,$n)
                    $outTask=$process.StandardOutput.ReadAsync($outBuffer,0,1024)
                }
            }
            if (!$errDone -and $errTask.IsCompleted) {
                $n=$errTask.GetAwaiter().GetResult()
                if ($n -eq 0) {$errDone=$true} else {
                    $errCount+=$n
                    if ($errCount -gt 131072) {throw 'DIAGNOSTIC_OUTPUT_LIMIT'}
                    $errTask=$process.StandardError.ReadAsync($errBuffer,0,1024)
                }
            }
            Start-Sleep -Milliseconds 10
        }
        if ($process.ExitCode -ne 0) {throw 'DIAGNOSTIC_EXIT_FAILED'}
        $validated=ConvertFrom-PublicDiagnosticProtocol $stdout.ToString()
    } finally {
        if ($null -ne $process) {
            if (!$process.HasExited) {$process.Kill(); if (!$process.WaitForExit(5000)) {throw 'DIAGNOSTIC_TERMINATION_FAILED'}}
            $process.Dispose()
        }
    }
    return $validated
}
