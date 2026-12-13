# Definitions only. Import performs no native calls or observations.
function ConvertFrom-LocalHbaSelfProtocol([object[]]$Lines) {
    if($Lines.Count -ne 1 -or $Lines[0] -isnot [string] -or
       $Lines[0] -cnotmatch '\ASELF\|(OPEN_CLOSE_VALIDATED|INITIALIZATION_FAILED|INVOCATION_FAILED|OPEN_ACCESS_REFUSED|OPEN_FAILED_UNCLASSIFIED|REPLY_OR_HANDLE_INVALID|CLEANUP_FAILED|VALIDATION_TIMEOUT|VALIDATION_PROTOCOL_FAILED)\z') {throw 'INVALID_PROTOCOL'}
    $Lines[0]
}
function Invoke-LocalHbaSelfValidation {
    param([scriptblock]$NativeProcess,[type]$ReplyType,[scriptblock]$OwnProcessId={$PID},[scriptblock]$Bound,[hashtable]$Diagnostic=@{})
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $state=@{TimedOut=$false}
    $deadline=$Bound
    function Bound {
        try {
            if($deadline){& $deadline | Out-Null}
            elseif($watch.ElapsedMilliseconds -ge 25000){throw 'DEADLINE'}
        } catch {$state.TimedOut=$true; throw 'DEADLINE'}
    }
    $handles=New-Object 'Collections.Generic.List[IntPtr]'
    $items=New-Object 'Collections.Generic.List[object]'
    $result='INITIALIZATION_FAILED'
    $cleanupFailed=$false
    try {
        Bound
        if(!$NativeProcess){$NativeProcess=Get-LocalHbaNativeAdapter}
        # Production supplies only this worker's own identifier; never accepts a target argument.
        $selfValue=& $OwnProcessId
        if($selfValue -isnot [int] -and $selfValue -isnot [uint32]){throw 'INVALID_SELF'}
        if($selfValue -le 0){throw 'INVALID_SELF'}
        $Diagnostic.Stage='ASSOCIATION_NATIVE_INITIALIZE'
        $invocationFailed=$false
        try {
            & $NativeProcess 'Open' ([uint32]$selfValue) *>&1 | ForEach-Object {
                $items.Add($_)
                # Retain handles immediately, even if subsequent output or validation fails.
                try {
                    $candidate=$_.Handle
                    if($candidate -is [IntPtr] -and $candidate -ne [IntPtr]::Zero -and $candidate -ne [IntPtr](-1) -and !$handles.Contains($candidate)){$handles.Add($candidate)}
                } catch { }
            }
        } catch {$invocationFailed=$true}
        if($invocationFailed){
            if($Diagnostic.Stage -ceq 'ASSOCIATION_NATIVE_INITIALIZE'){$result='INITIALIZATION_FAILED'}else{$result='INVOCATION_FAILED'}
        } else {
            $result='REPLY_OR_HANDLE_INVALID'
            if(!$ReplyType){$ReplyType='SportStatsLocalHbaNativeImage+Reply' -as [type]}
            if(@($items | Where-Object {$_ -is [string] -or $_ -is [System.Management.Automation.ErrorRecord] -or $_ -is [System.Management.Automation.InformationalRecord]}).Count){$result='VALIDATION_PROTOCOL_FAILED'}
            elseif($items.Count -eq 1 -and $null -ne $items[0] -and $ReplyType -and $items[0].GetType() -eq $ReplyType){
                $reply=$items[0]
                if($reply.Success -is [bool] -and $reply.Error -is [int] -and $reply.Handle -is [IntPtr]){
                    $valid=$reply.Handle -ne [IntPtr]::Zero -and $reply.Handle -ne [IntPtr](-1)
                    if($reply.Success -and $reply.Error -eq 0 -and $valid){$result='OPEN_CLOSE_VALIDATED'}
                    elseif(!$reply.Success -and $reply.Handle -eq [IntPtr]::Zero -and $reply.Error -gt 0){
                        if($reply.Error -eq 5){$result='OPEN_ACCESS_REFUSED'}else{$result='OPEN_FAILED_UNCLASSIFIED'}
                    }
                }
            }
        }
        Bound
    } catch {
        if($state.TimedOut){$result='VALIDATION_TIMEOUT'}
        elseif($result -ceq 'OPEN_CLOSE_VALIDATED'){$result='VALIDATION_PROTOCOL_FAILED'}
    } finally {
        if(!$ReplyType){$ReplyType='SportStatsLocalHbaNativeImage+Reply' -as [type]}
        foreach($handle in $handles){
            try {
                $closed=@(& $NativeProcess 'Close' $handle *>&1)
                if($closed.Count -ne 1 -or !$ReplyType -or $closed[0].GetType() -ne $ReplyType -or
                   $closed[0].Success -isnot [bool] -or !$closed[0].Success -or
                   $closed[0].Error -isnot [int] -or $closed[0].Error -ne 0){$cleanupFailed=$true}
            } catch {$cleanupFailed=$true}
        }
    }
    if($cleanupFailed){$result='CLEANUP_FAILED'}
    elseif($state.TimedOut){$result='VALIDATION_TIMEOUT'}
    ConvertFrom-LocalHbaSelfProtocol @('SELF|'+$result)
}
function Receive-LocalHbaSelfWorker {
    param($Process,[scriptblock]$Elapsed={param($watch)$watch.ElapsedMilliseconds})
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $started=$false; $result='SELF|VALIDATION_PROTOCOL_FAILED'
    try {
        $started=$Process.Start()
        if(!$started){throw 'PROTOCOL'}
        $Process.StandardInput.Close()
        $stdout=New-Object Text.StringBuilder
        $outBuffer=New-Object char[] 256; $errBuffer=New-Object char[] 256
        $outTask=$Process.StandardOutput.ReadAsync($outBuffer,0,256)
        $errTask=$Process.StandardError.ReadAsync($errBuffer,0,256)
        $outDone=$false; $errDone=$false
        while(!$outDone -or !$errDone -or !$Process.HasExited){
            if((& $Elapsed $watch) -ge 30000){$result='SELF|VALIDATION_TIMEOUT'; throw 'DEADLINE'}
            if(!$outDone -and $outTask.IsCompleted){
                $n=$outTask.GetAwaiter().GetResult()
                if(!$n){$outDone=$true}else{
                    if($stdout.Length+$n -gt 1024){throw 'PROTOCOL'}
                    $null=$stdout.Append($outBuffer,0,$n)
                    $outTask=$Process.StandardOutput.ReadAsync($outBuffer,0,256)
                }
            }
            if(!$errDone -and $errTask.IsCompleted){
                $n=$errTask.GetAwaiter().GetResult()
                if(!$n){$errDone=$true}else{throw 'PROTOCOL'}
            }
            Start-Sleep -Milliseconds 10
        }
        if($Process.ExitCode -notin @(0,2)){throw 'PROTOCOL'}
        # Exactly one line, with at most its single ordinary trailing newline.
        $text=$stdout.ToString()
        if($text.EndsWith("`r`n")){$text=$text.Substring(0,$text.Length-2)}
        elseif($text.EndsWith("`n")){$text=$text.Substring(0,$text.Length-1)}
        $validated=ConvertFrom-LocalHbaSelfProtocol @($text)
        if(($validated -ceq 'SELF|OPEN_CLOSE_VALIDATED') -ne ($Process.ExitCode -eq 0)){throw 'PROTOCOL'}
        $result=$validated
    } catch { }
    finally {
        try {if($started -and !$Process.HasExited){$Process.Kill();if(!$Process.WaitForExit(5000)){throw 'CLEANUP'}}}
        catch {$result='SELF|CLEANUP_FAILED'}
        finally {try {$Process.Dispose()}catch {$result='SELF|CLEANUP_FAILED'}}
    }
    $result
}
