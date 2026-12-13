# Definitions only. Narrow supported subset; no observation on import.
function ConvertTo-LocalHbaPath([string]$Path) {
    $p=$Path.Replace('/','\')
    if($p -cmatch '^[A-Za-z]:\\$'){return $p}
    if ($p -cnotmatch '^[A-Za-z]:\\[\x20-\x7e]+$' -or $p.Substring(2) -match '[:*?"<>|]' -or
        $p -match '\\(\.|\.\.)(\\|$)|[ .](\\|$)|\\\\') { throw 'UNRESOLVED' }
    foreach($part in $p.Substring(3).Split('\')) {
        if ($part -match '^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)') { throw 'UNRESOLVED' }
    }
    $p.TrimEnd('\')
}
function Get-LocalHbaSettings([string]$Text) {
    if ($Text.Length -gt 262144 -or $Text -match '[^\x09\x0a\x0d\x20-\x7e]') {throw 'UNRESOLVED'}
    $settings=@{}
    foreach($line in $Text.Split("`n")) {
        if ($line -match '^\s*(#.*)?$') {continue}
        # No escapes, multiline values, include directives or token interpolation.
        if ($line -cmatch "^\s*([a-z_][a-z_0-9]*)\s*=\s*(?:'([^'\\]*)'|([A-Za-z0-9_.,:/+-]+))\s*(?:#.*)?$") {
            $name=$Matches[1]; $value=$Matches[2]; if(!$value){$value=$Matches[3]}
            if ($name -in @('include','include_dir','include_if_exists','config_file')) {throw 'UNRESOLVED'}
            $settings[$name]=$value
        } else {throw 'UNRESOLVED'}
    }
    return ,$settings
}
function Get-LocalHbaStartup([string]$Command,[string]$Kind) {
    # Windows quoting is intentionally supported only for ordinary quoted tokens with no backslash before quotes.
    if ($Command.Length -gt 8192 -or $Command -match '[^\x20-\x7e]|\\"') {throw 'UNRESOLVED'}
    $tokens=New-Object 'Collections.Generic.List[string]'
    $rest=$Command.Trim()
    while($rest) {
        if ($rest -cmatch '^"([^"\r\n]+)"(?:\s+|$)') {$tokens.Add($Matches[1])}
        elseif($rest -cmatch '^([^\s"]+)(?:\s+|$)') {$tokens.Add($Matches[1])}
        else {throw 'UNRESOLVED'}
        $rest=$rest.Substring($Matches[0].Length)
    }
    $exe=ConvertTo-LocalHbaPath $tokens[0]
    $name=[IO.Path]::GetFileName($exe)
    if($Kind -eq 'Process' -or $name -ieq 'postgres.exe') {
        if($name -ine 'postgres.exe' -or $tokens.Count -ne 3 -or $tokens[1] -cne '-D'){throw 'UNRESOLVED'}
        $data=ConvertTo-LocalHbaPath $tokens[2]
    } else {
        if($name -ine 'pg_ctl.exe' -or $tokens.Count -notin @(6,7) -or $tokens[1] -cne 'runservice' -or
           $tokens[2] -cne '-N' -or $tokens[3] -cnotmatch '^[A-Za-z0-9_.-]{1,128}$' -or $tokens[4] -cne '-D' -or
           ($tokens.Count -eq 7 -and $tokens[6] -cne '-w')){throw 'UNRESOLVED'}
        $data=ConvertTo-LocalHbaPath $tokens[5]
    }
    [pscustomobject]@{Executable=$exe;Bootstrap=$data;Name=$name;ServiceName=$(if($name -ieq 'pg_ctl.exe'){$tokens[3]}else{''})}
}
function Test-LocalHbaAcl($Security,[bool]$Sensitive=$false) {
    if (!$Security -or $Security.Unsupported) {return 'UNRESOLVED'}
    if ($Security.NullDacl) {return 'FAIL'}
    $trusted=@('S-1-5-18','S-1-5-32-544')
    if ($Security.OwnerSid -notin $trusted) {return 'UNRESOLVED'}
    foreach($ace in @($Security.Aces)) {
        if ($ace.Unsupported) {return 'UNRESOLVED'}
        # Conservative allow analysis: never offset an allow with a deny. Includes delete-child on ancestors.
        $mask=852310; if($Sensitive){$mask=$mask -bor 1}
        if ($ace.Allow -and !$ace.InheritOnly -and $ace.Sid -notin $trusted -and ([int64]$ace.Rights -band $mask)) {return 'FAIL'}
    }
    'PASS'
}
function Assert-LocalHbaTimeZone([TimeZoneInfo]$Captured,[scriptblock]$Provider) {
    $current=& $Provider
    if ($current -isnot [TimeZoneInfo] -or !$Captured -or
        ![object]::ReferenceEquals($Captured,$current) -or !$Captured.HasSameRules($current)) {throw 'UNRESOLVED'}
}
function ConvertTo-LocalHbaCreationUtc($Creation,[TimeZoneInfo]$Zone) {
    # CIM has microsecond precision. Preserve UTC exactly; normalize explicit
    # Local values only through a captured zone, without consulting DateTime's
    # implicit local conversion or accepting an unspecified source kind.
    if ($Creation -isnot [DateTime] -or ($Creation.Ticks % 10) -ne 0 -or
        $Creation.Ticks -le [DateTime]::MinValue.Ticks -or $Creation.Ticks -ge [DateTime]::MaxValue.Ticks) {throw 'UNRESOLVED'}
    if ($Creation.Kind -eq [DateTimeKind]::Utc) {return $Creation}
    if ($Creation.Kind -ne [DateTimeKind]::Local -or !$Zone) {throw 'UNRESOLVED'}
    $wall=[DateTime]::SpecifyKind($Creation,[DateTimeKind]::Unspecified)
    if ($Zone.IsInvalidTime($wall) -or $Zone.IsAmbiguousTime($wall)) {throw 'UNRESOLVED'}
    $utc=[TimeZoneInfo]::ConvertTimeToUtc($wall,$Zone)
    if ($utc.Kind -ne [DateTimeKind]::Utc -or ($utc.Ticks % 10) -ne 0 -or
        $utc.Ticks -le [DateTime]::MinValue.Ticks -or $utc.Ticks -ge [DateTime]::MaxValue.Ticks -or
        [TimeZoneInfo]::ConvertTimeFromUtc($utc,$Zone).Ticks -ne $wall.Ticks) {throw 'UNRESOLVED'}
    $utc
}
function Get-LocalHbaNativeImage($Process,[scriptblock]$NativeProcess,[scriptblock]$LocalTimeZone = {[TimeZoneInfo]::Local},[TimeZoneInfo]$CapturedLocalTimeZone = $null,[hashtable]$Diagnostic) {
    if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_PREPARE'}
    if (!$NativeProcess) {throw 'UNRESOLVED'}
    if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_TIMEZONE'}
    if (!$CapturedLocalTimeZone) {$CapturedLocalTimeZone=& $LocalTimeZone}
    Assert-LocalHbaTimeZone $CapturedLocalTimeZone $LocalTimeZone
    if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_CREATION_NORMALIZE'}
    try {$creationUtc=ConvertTo-LocalHbaCreationUtc $Process.CreationDate $CapturedLocalTimeZone}
    catch {if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN_TARGET_UNAVAILABLE_OR_INVALID'};throw 'UNRESOLVED'}
    if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_PID'}
    $pidValue=0L
    if (![long]::TryParse([string]$Process.ProcessId,[ref]$pidValue) -or $pidValue -lt 1 -or $pidValue -gt [uint32]::MaxValue) {if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN_TARGET_UNAVAILABLE_OR_INVALID'};throw 'UNRESOLVED'}
    $handle=[IntPtr]::Zero
    $handles=New-Object 'Collections.Generic.List[IntPtr]'
    try {
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN'}
        $items=New-Object 'Collections.Generic.List[object]'
        try {
            & $NativeProcess 'Open' ([uint32]$pidValue) *>&1 | ForEach-Object {
                $items.Add($_)
                $candidate=$_.Handle
                if($candidate -is [IntPtr] -and $candidate -ne [IntPtr]::Zero -and $candidate -ne [IntPtr](-1) -and !$handles.Contains($candidate)){$handles.Add($candidate)}
            }
        } catch {
            if($Diagnostic){
                if($Diagnostic.Stage -ceq 'ASSOCIATION_NATIVE_INITIALIZE'){$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN_INITIALIZATION_FAILED'}
                elseif($Diagnostic.Stage -cne 'ASSOCIATION_NATIVE_OPEN_TIMEOUT'){$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN_INVOCATION_FAILED'}
            }
            throw 'UNRESOLVED'
        }
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN_REPLY_OR_HANDLE_INVALID'}
        if($items.Count -ne 1){throw 'UNRESOLVED'}
        $opened=$items[0]
        if($opened.Success -isnot [bool] -or $opened.Error -isnot [int] -or $opened.Handle -isnot [IntPtr]){throw 'UNRESOLVED'}
        $handle=$opened.Handle
        if(!$opened.Success -and $handle -eq [IntPtr]::Zero -and $opened.Error -gt 0){
            if($Diagnostic){
                $Diagnostic.Stage=switch($opened.Error){5 {'ASSOCIATION_NATIVE_OPEN_ACCESS_REFUSED'} 87 {'ASSOCIATION_NATIVE_OPEN_TARGET_UNAVAILABLE_OR_INVALID'} default {'ASSOCIATION_NATIVE_OPEN_FAILED_UNCLASSIFIED'}}
            }
            throw 'UNRESOLVED'
        }
        if (!$opened.Success -or $opened.Error -ne 0 -or $handle -eq [IntPtr]::Zero -or $handle -eq [IntPtr](-1)) {throw 'UNRESOLVED'}
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_IMAGE_QUERY'}
        $image=& $NativeProcess 'Query' $handle 32768
        if (!$image.Success -or $image.Error -ne 0 -or $image.Path -isnot [string] -or
            $image.Length -lt 1 -or $image.Length -ge 32768 -or $image.Length -ne $image.Path.Length) {throw 'UNRESOLVED'}
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_PROCESS_TIMES'}
        $times=& $NativeProcess 'Times' $handle
        if (!$times.Success -or $times.Error -ne 0 -or $times.CreationFileTime -isnot [long] -or $times.CreationFileTime -le 0) {throw 'UNRESOLVED'}
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_TIMEZONE'}
        Assert-LocalHbaTimeZone $CapturedLocalTimeZone $LocalTimeZone
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_CREATION_MATCH'}
        $nativeUtc=[DateTime]::FromFileTimeUtc($times.CreationFileTime)
        # FILETIME has 100 ns precision: truncate its sub-microsecond digit using
        # integer arithmetic; never round or introduce a tolerance window.
        if (($nativeUtc.Ticks - ($nativeUtc.Ticks % 10)) -ne $creationUtc.Ticks) {throw 'UNRESOLVED'}
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_IMAGE_PATH'}
        $path=ConvertTo-LocalHbaPath $image.Path
        if ([IO.Path]::GetFileName($path) -ine 'postgres.exe') {throw 'UNRESOLVED'}
        $path
    } finally {
        $cleanupFailed=$false
        foreach($retainedHandle in $handles) {
            $stageBeforeCleanup=$null
            if($Diagnostic){$stageBeforeCleanup=$Diagnostic.Stage}
            try {
                $closed=@(& $NativeProcess 'Close' $retainedHandle *>&1)
                if ($closed.Count -ne 1 -or $closed[0].Success -isnot [bool] -or !$closed[0].Success -or $closed[0].Error -isnot [int] -or $closed[0].Error -ne 0) {throw 'UNRESOLVED'}
                if($Diagnostic){$Diagnostic.Stage=$stageBeforeCleanup}
            } catch {
                $cleanupFailed=$true
            }
        }
        if($cleanupFailed){if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN_CLEANUP_FAILED'};throw 'UNRESOLVED'}
    }
}
function Invoke-LocalHbaChecks {
    param([scriptblock]$Inventory,[scriptblock]$ReadFile,[scriptblock]$ReadSecurity,[hashtable]$Diagnostic,[scriptblock]$NativeProcess,[scriptblock]$LocalTimeZone = {[TimeZoneInfo]::Local})
    $result=[ordered]@{SERVICE_LISTENER='UNRESOLVED';CONFIG_SOURCE='UNRESOLVED';HBA_POLICY='UNRESOLVED';FILE_PERMISSIONS='UNRESOLVED';SOURCE_DRIFT='UNRESOLVED';TARGET_IDENTITY='UNRESOLVED';SERVICE_TRUST='UNRESOLVED';OVERALL='UNRESOLVED'}
    $drift=$false
    try {
        if($Diagnostic){$Diagnostic.Stage='CIM_INVENTORY'}
        $capturedLocalTimeZone=$null
        if($NativeProcess){$capturedLocalTimeZone=& $LocalTimeZone; Assert-LocalHbaTimeZone $capturedLocalTimeZone $LocalTimeZone}
        $first=& $Inventory
        if($Diagnostic){$Diagnostic.Stage='SERVICE_ASSOCIATION'}
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_CANDIDATES'}
        $services=@($first.Services); $processes=@($first.Processes); $listeners=@($first.Listeners)
        if ($services.Count -ne 1 -or $processes.Count -gt 64 -or $listeners.Count -gt 32) {throw 'UNRESOLVED'}
        $service=$services[0]
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_SERVICE_STATE'}
        if ($service.State -cne 'Running' -or !$service.ProcessId -or !$service.StartName) {throw 'UNRESOLVED'}
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_SERVICE_STARTUP'}
        $startup=Get-LocalHbaStartup $service.PathName Service
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_SERVICE_NAME'}
        if ($startup.ServiceName -and $startup.ServiceName -cne $service.Name) {throw 'UNRESOLVED'}
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_LISTENER'}
        $owners=@($listeners | Where-Object {$_.LocalAddress -in @('127.0.0.1','0.0.0.0')})
        if($owners.Count -ne 1){throw 'UNRESOLVED'}
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_PROCESS_MATCH'}
        $main=@($processes | Where-Object {$_.ProcessId -eq $owners[0].OwningProcess})
        if($main.Count -ne 1){throw 'UNRESOLVED'}
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_PROCESS_METADATA'}
        $missingCreation=!$main[0].CreationDate
        $missingExecutable=!$main[0].ExecutablePath
        if($missingCreation -or $missingExecutable){
            if($Diagnostic){
                if($missingCreation -and $missingExecutable){$Diagnostic.Stage='ASSOCIATION_PROCESS_BOTH_MISSING'}
                elseif($missingCreation){$Diagnostic.Stage='ASSOCIATION_PROCESS_CREATION_MISSING'}
                else{$Diagnostic.Stage='ASSOCIATION_NATIVE_PREPARE'}
            }
            if($missingCreation -or !$NativeProcess){throw 'UNRESOLVED'}
        }
        $main=$main[0]
        # Resolve into a separate local; the captured inventory remains unchanged
        # and is compared verbatim against the independent final CIM snapshot.
        $mainExecutable=$main.ExecutablePath
        $fallbackCreationUtc=$null
        if($missingExecutable){
            $mainExecutable=Get-LocalHbaNativeImage $main $NativeProcess $LocalTimeZone $capturedLocalTimeZone $Diagnostic
            if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_CREATION_NORMALIZE'}
            $fallbackCreationUtc=ConvertTo-LocalHbaCreationUtc $main.CreationDate $capturedLocalTimeZone
        }
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_PROCESS_STARTUP'}
        $runtime=Get-LocalHbaStartup $main.CommandLine Process
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_RUNTIME_MATCH'}
        if ($runtime.Executable -ine $mainExecutable -or $runtime.Bootstrap -ine $startup.Bootstrap -or
            ($startup.Name -ieq 'postgres.exe' -and $service.ProcessId -ne $main.ProcessId) -or
            ($startup.Name -ieq 'pg_ctl.exe' -and $main.ParentProcessId -ne $service.ProcessId)){throw 'UNRESOLVED'}
        if($startup.Name -ieq 'pg_ctl.exe') {
            if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_PARENT'}
            $parent=@($processes | Where-Object {$_.ProcessId -eq $service.ProcessId})
            if($parent.Count -ne 1 -or !$parent[0].CreationDate -or $parent[0].ExecutablePath -ine $startup.Executable -or
               $parent[0].CommandLine -cne $service.PathName){throw 'UNRESOLVED'}
        }
        # Both executable paths are included in ownership/ancestor checks below. No execution/version probing.
        $result.SERVICE_LISTENER='PASS'
        if($Diagnostic){$Diagnostic.Stage='SOURCE_CHECKS'}
        $files=@{}; $security=@{}
        function Text([string]$p) {
            $p=ConvertTo-LocalHbaPath $p
            $v=& $ReadFile $p
            if(!$v -or $v.LinkCount -ne 1 -or $v.Bytes.Length -gt 262144){throw 'UNRESOLVED'}
            $files[$p]=$v.Bytes
            ([Text.UTF8Encoding]::new($false,$true)).GetString($v.Bytes)
        }
        $config=$startup.Bootstrap+'\postgresql.conf'
        $settings=Get-LocalHbaSettings (Text $config)
        $data=$startup.Bootstrap
        if($settings.ContainsKey('data_directory')){$data=ConvertTo-LocalHbaPath $settings.data_directory}
        # auto.conf is read from resolved data_directory, not blindly from -D.
        $auto=Get-LocalHbaSettings (Text ($data+'\postgresql.auto.conf'))
        if($auto.ContainsKey('data_directory') -or $auto.ContainsKey('config_file')){throw 'UNRESOLVED'}
        $hba=$startup.Bootstrap+'\pg_hba.conf'
        if($settings.ContainsKey('hba_file')){$hba=ConvertTo-LocalHbaPath $settings.hba_file}
        if($auto.ContainsKey('hba_file')){$hba=ConvertTo-LocalHbaPath $auto.hba_file}
        $hbaText=Text $hba
        if((Text ($data+'\PG_VERSION')).Trim() -cne '18'){throw 'UNRESOLVED'}
        $pidLines=(Text ($data+'\postmaster.pid')) -split '\r?\n'
        if($pidLines.Count -lt 4 -or $pidLines[0] -cne [string]$main.ProcessId -or
            (ConvertTo-LocalHbaPath $pidLines[1]) -ine $data -or $pidLines[3] -cne '5432'){throw 'UNRESOLVED'}
        $epoch=0L
        $creationForEpoch=if($missingExecutable){$fallbackCreationUtc}else{([DateTime]$main.CreationDate).ToUniversalTime()}
        if(![long]::TryParse($pidLines[2],[ref]$epoch) -or [Math]::Abs(($creationForEpoch-[DateTime]::SpecifyKind([DateTime]'1970-01-01',[DateTimeKind]::Utc)).TotalSeconds-$epoch) -gt 5){throw 'UNRESOLVED'}
        $opts=Get-LocalHbaStartup ((Text ($data+'\postmaster.opts')).TrimEnd("`r","`n")) Process
        if($opts.Executable -ine $runtime.Executable -or $opts.Bootstrap -ine $runtime.Bootstrap){throw 'UNRESOLVED'}
        $result.CONFIG_SOURCE='PASS'
        $result.HBA_POLICY=Test-LocalHbaPolicy $hbaText
        $aclResult='PASS'
        foreach($p0 in @($files.Keys)+@($startup.Executable,$runtime.Executable)) {
            $p=$p0
            while($p) {
                if(!$security.ContainsKey($p)) {
                    $s=& $ReadSecurity $p; $security[$p]=$s
                    $state=Test-LocalHbaAcl $s ($files.ContainsKey($p))
                    if($state -eq 'FAIL'){$aclResult='FAIL';$result.FILE_PERMISSIONS='FAIL'}elseif($state -eq 'UNRESOLVED' -and $aclResult -ne 'FAIL'){$aclResult='UNRESOLVED'}
                }
                $parent=[IO.Directory]::GetParent($p); if(!$parent){break}; $p=$parent.FullName
            }
        }
        $result.FILE_PERMISSIONS=$aclResult
        foreach($p in @($files.Keys)) {
            $v=& $ReadFile $p
            if(!$v -or $v.LinkCount -ne 1 -or (Get-HbaOsBytesHash $v.Bytes) -cne (Get-HbaOsBytesHash $files[$p])){$drift=$true}
        }
        foreach($p in @($security.Keys)) {
            $s=& $ReadSecurity $p
            if((ConvertTo-Json $s -Depth 8 -Compress) -cne (ConvertTo-Json $security[$p] -Depth 8 -Compress)){$drift=$true}
        }
        $last=& $Inventory
        if($missingExecutable){
            try {Assert-LocalHbaTimeZone $capturedLocalTimeZone $LocalTimeZone}
            catch {$drift=$true; $result.SERVICE_LISTENER='UNRESOLVED'; throw}
        }
        if((ConvertTo-Json $first -Depth 8 -Compress) -cne (ConvertTo-Json $last -Depth 8 -Compress)){$drift=$true}
        $result.SOURCE_DRIFT=$(if($drift){'FAIL'}else{'PASS'})
        if($Diagnostic){$Diagnostic.Stage='CHECKS_FINISHED'}
    } catch { # Private exception retained only in process memory; never format or rethrow.
    }
    # Preserve positive failure evidence even if a later refresh throws. Missing
    # later observations remain unresolved; they cannot erase a detected mismatch.
    if($drift){$result.SOURCE_DRIFT='FAIL';$result.CONFIG_SOURCE='UNRESOLVED';$result.HBA_POLICY='UNRESOLVED'}
    if(@($result.Values) -contains 'FAIL'){$result.OVERALL='FAIL'}
    foreach($id in $result.Keys){$result[$id]+'|'+$id}
}
function Get-LocalHbaNativeAdapter {
    return {param($operation,$value,$capacity)
        $stageBeforeNative=$null
        if($Diagnostic){$stageBeforeNative=$Diagnostic.Stage}
        if($operation -cne 'Close'){
            try {Bound} catch {if($Diagnostic -and $operation -ceq 'Open'){$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN_TIMEOUT'};throw 'UNRESOLVED'}
        }
        if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_INITIALIZE'}
        if (-not ('SportStatsLocalHbaNativeImage' -as [type])) {
            Add-Type -ErrorAction Stop -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class SportStatsLocalHbaNativeImage {
    public sealed class Reply {
        public bool Success; public int Error; public IntPtr Handle;
        public string Path; public int Length; public long CreationFileTime;
    }
    [StructLayout(LayoutKind.Sequential)] struct FileTime { public uint Low; public uint High; }
    [DllImport("kernel32.dll", SetLastError=true, ExactSpelling=true)]
    static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true, ExactSpelling=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder path, ref uint size);
    [DllImport("kernel32.dll", SetLastError=true, ExactSpelling=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetProcessTimes(IntPtr process, out FileTime creation, out FileTime exit, out FileTime kernel, out FileTime user);
    [DllImport("kernel32.dll", SetLastError=true, ExactSpelling=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CloseHandle(IntPtr handle);
    public static Reply Open(uint pid) {
        var r=new Reply(); r.Handle=OpenProcess(0x1000, false, pid);
        r.Success=r.Handle!=IntPtr.Zero; r.Error=r.Success?0:Marshal.GetLastWin32Error(); return r;
    }
    public static Reply Query(IntPtr handle, int capacity) {
        if(capacity!=32768) throw new InvalidOperationException();
        var r=new Reply(); var buffer=new StringBuilder(capacity); uint size=(uint)capacity;
        r.Success=QueryFullProcessImageNameW(handle,0,buffer,ref size);
        r.Error=r.Success?0:Marshal.GetLastWin32Error();
        if(r.Success) { r.Path=buffer.ToString(); r.Length=checked((int)size); } return r;
    }
    public static Reply Times(IntPtr handle) {
        var r=new Reply(); FileTime c,e,k,u; r.Success=GetProcessTimes(handle,out c,out e,out k,out u);
        r.Error=r.Success?0:Marshal.GetLastWin32Error();
        if(r.Success) r.CreationFileTime=checked((long)(((ulong)c.High<<32)|c.Low)); return r;
    }
    public static Reply Close(IntPtr handle) {
        var r=new Reply(); r.Success=CloseHandle(handle); r.Error=r.Success?0:Marshal.GetLastWin32Error(); return r;
    }
}
'@
        }
        switch -CaseSensitive ($operation) {
            'Open' {
                if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN'}
                [SportStatsLocalHbaNativeImage]::Open([uint32]$value)
                # Emit the reply first so the caller retains its handle even
                # when this single native attempt exhausts the worker budget.
                try {Bound} catch {if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_OPEN_TIMEOUT'};throw 'UNRESOLVED'}
            }
            'Query' {if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_IMAGE_QUERY'}; [SportStatsLocalHbaNativeImage]::Query([IntPtr]$value,[int]$capacity)}
            'Times' {if($Diagnostic){$Diagnostic.Stage='ASSOCIATION_NATIVE_PROCESS_TIMES'}; [SportStatsLocalHbaNativeImage]::Times([IntPtr]$value)}
            'Close' {if($Diagnostic){$Diagnostic.Stage=$stageBeforeNative}; [SportStatsLocalHbaNativeImage]::Close([IntPtr]$value)}
            default {throw 'UNRESOLVED'}
        }
    }
}
function Invoke-LocalHbaWindowsVerification {
    param([hashtable]$Diagnostic)
    $started=[DateTime]::UtcNow
    function Bound {
        if(([DateTime]::UtcNow-$started).TotalSeconds -gt 25){throw 'UNRESOLVED'}
    }
    # Compiled only on first fallback inside the isolated worker. No native
    # observation occurs on import, and no privileges or discovery are requested.
    $native=Get-LocalHbaNativeAdapter
    $inventory={
        Bound
        $services=@(Get-CimInstance -ClassName Win32_Service -Filter "Name LIKE '%postgres%' OR DisplayName LIKE '%postgres%' OR PathName LIKE '%postgres%' OR PathName LIKE '%pg_ctl%'" -OperationTimeoutSec 5 -ErrorAction Stop | Select-Object Name,State,StartName,ProcessId,PathName)
        $processes=@(Get-CimInstance -ClassName Win32_Process -Filter "Name='postgres.exe' OR Name='pg_ctl.exe'" -OperationTimeoutSec 5 -ErrorAction Stop | Select-Object ProcessId,ParentProcessId,CreationDate,ExecutablePath,CommandLine)
        $listeners=@(Get-CimInstance -Namespace root/StandardCimv2 -ClassName MSFT_NetTCPConnection -Filter 'LocalPort=5432 AND State=2' -OperationTimeoutSec 5 -ErrorAction Stop | Select-Object LocalAddress,LocalPort,OwningProcess,State)
        if($services.Count -gt 32 -or $processes.Count -gt 64 -or $listeners.Count -gt 32){throw 'UNRESOLVED'}
        # Stable ordering for repeat comparison, with no output of these objects.
        [pscustomobject]@{Services=@($services|Sort-Object Name);Processes=@($processes|Sort-Object ProcessId);Listeners=@($listeners|Sort-Object LocalAddress,OwningProcess)}
    }
    $read={param($p)
        Bound; $p=ConvertTo-LocalHbaPath $p
        if(++$script:localHbaReads -gt 16){throw 'UNRESOLVED'}
        $v=Read-HbaOsBoundedFile $p
        if($v){$script:localHbaBytes+=$v.Bytes.Length}
        if($script:localHbaBytes -gt 2097152){throw 'UNRESOLVED'}
        $v
    }
    $security={param($p)
        Bound; $null=ConvertTo-LocalHbaPath $p
        if(++$script:localHbaAcls -gt 256){throw 'UNRESOLVED'}
        if($p -match '^[A-Za-z]:\\$') {
            Test-HbaOsFixedDrive $p
            if((Get-Item -LiteralPath $p -Force -ErrorAction Stop).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'UNRESOLVED'}
            $acl=Get-Acl -LiteralPath $p -ErrorAction Stop
            $raw=New-Object Security.AccessControl.RawSecurityDescriptor($acl.GetSecurityDescriptorBinaryForm(),0)
            $unsupported=$false
            foreach($ace in $raw.DiscretionaryAcl){
                if($ace.AceType -notin @([Security.AccessControl.AceType]::AccessAllowed,[Security.AccessControl.AceType]::AccessDenied) -or ($ace.AccessMask -band 4026531840)){$unsupported=$true}
            }
            $aces=@($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])|ForEach-Object {
                [pscustomobject]@{Sid=$_.IdentityReference.Value;Allow=($_.AccessControlType -eq 'Allow');Rights=[int64]$_.FileSystemRights;InheritOnly=(($_.PropagationFlags -band 2) -ne 0);Unsupported=$unsupported}
            })
            [pscustomobject]@{OwnerSid=$acl.GetOwner([Security.Principal.SecurityIdentifier]).Value;NullDacl=($null -eq $raw.DiscretionaryAcl);Aces=$aces;Unsupported=$unsupported;Fingerprint=(Get-HbaOsBytesHash $acl.GetSecurityDescriptorBinaryForm())}
        } else {Read-HbaOsSecurity $p}
    }
    $script:localHbaReads=0; $script:localHbaBytes=0L; $script:localHbaAcls=0
    Invoke-LocalHbaChecks $inventory $read $security $Diagnostic $native
}

function ConvertFrom-LocalHbaProtocol([object[]]$Lines,[switch]$DiagnosticStages) {
    $ids=@('SERVICE_LISTENER','CONFIG_SOURCE','HBA_POLICY','FILE_PERMISSIONS','SOURCE_DRIFT','TARGET_IDENTITY','SERVICE_TRUST','OVERALL')
    $expectedCount=$ids.Count; if($DiagnosticStages){$expectedCount++}
    if($Lines.Count -ne $expectedCount){throw 'UNRESOLVED'}
    for($i=0;$i -lt $ids.Count;$i++) {
        if($Lines[$i] -isnot [string] -or $Lines[$i] -cnotmatch ('\A(PASS|FAIL|UNRESOLVED)\|'+$ids[$i]+'\z')){throw 'UNRESOLVED'}
    }
    if($Lines[5] -cne 'UNRESOLVED|TARGET_IDENTITY' -or $Lines[6] -cne 'UNRESOLVED|SERVICE_TRUST'){throw 'UNRESOLVED'}
    $expected='UNRESOLVED|OVERALL'
    if(@($Lines[0..6] | Where-Object {$_ -clike 'FAIL|*'}).Count){$expected='FAIL|OVERALL'}
    if($Lines[7] -cne $expected){throw 'UNRESOLVED'}
    if($DiagnosticStages -and ($Lines[8] -isnot [string] -or $Lines[8] -cnotmatch '\AUNRESOLVED\|STAGE_(DEPENDENCY_IMPORT|CIM_INVENTORY|SERVICE_ASSOCIATION|ASSOCIATION_(CANDIDATES|SERVICE_STATE|SERVICE_STARTUP|SERVICE_NAME|LISTENER|PROCESS|PROCESS_MATCH|PROCESS_METADATA|PROCESS_CREATION_MISSING|PROCESS_EXECUTABLE_MISSING|PROCESS_BOTH_MISSING|PROCESS_STARTUP|RUNTIME_MATCH|PARENT|NATIVE_PREPARE|NATIVE_TIMEZONE|NATIVE_CREATION_NORMALIZE|NATIVE_PID|NATIVE_INITIALIZE|NATIVE_OPEN|NATIVE_OPEN_(INITIALIZATION_FAILED|INVOCATION_FAILED|ACCESS_REFUSED|TARGET_UNAVAILABLE_OR_INVALID|FAILED_UNCLASSIFIED|REPLY_OR_HANDLE_INVALID|CLEANUP_FAILED|TIMEOUT)|NATIVE_IMAGE_QUERY|NATIVE_PROCESS_TIMES|NATIVE_CREATION_MATCH|NATIVE_IMAGE_PATH|NATIVE_CLEANUP)|SOURCE_CHECKS|CHECKS_FINISHED)\z')){throw 'UNRESOLVED'}
    $Lines
}
function Receive-LocalHbaWorker {
    param($Process,[scriptblock]$Elapsed={param($watch)$watch.ElapsedMilliseconds},[hashtable]$Diagnostic,[switch]$DiagnosticStages)
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $processStarted=$false
    try {
        if($Diagnostic){$Diagnostic.Stage='WORKER_START'}
        $processStarted=$Process.Start()
        if(!$processStarted){throw 'UNRESOLVED'}
        if($Diagnostic){$Diagnostic.Stage='WORKER_STREAM'}
        $Process.StandardInput.Close()
        $stdout=New-Object Text.StringBuilder
        $outBuffer=New-Object char[] 256; $errBuffer=New-Object char[] 256
        $outTask=$Process.StandardOutput.ReadAsync($outBuffer,0,256)
        $errTask=$Process.StandardError.ReadAsync($errBuffer,0,256)
        $outDone=$false;$errDone=$false
        while(!$outDone -or !$errDone -or !$Process.HasExited) {
            if((& $Elapsed $watch) -ge 30000){if($Diagnostic){$Diagnostic.Stage='WORKER_TIMEOUT'};throw 'UNRESOLVED'}
            if(!$outDone -and $outTask.IsCompleted) {
                $n=$outTask.GetAwaiter().GetResult()
                if(!$n){$outDone=$true}else{
                    if($stdout.Length+$n -gt 1024){if($Diagnostic){$Diagnostic.Stage='WORKER_OUTPUT_LIMIT'};throw 'UNRESOLVED'}
                    $null=$stdout.Append($outBuffer,0,$n)
                    $outTask=$Process.StandardOutput.ReadAsync($outBuffer,0,256)
                }
            }
            if(!$errDone -and $errTask.IsCompleted) {
                $n=$errTask.GetAwaiter().GetResult()
                if(!$n){$errDone=$true}else{if($Diagnostic){$Diagnostic.Stage='WORKER_STDERR'};throw 'UNRESOLVED'}
            }
            Start-Sleep -Milliseconds 10
        }
        if($Diagnostic){$Diagnostic.Stage='WORKER_EXIT'}
        if($Process.ExitCode -notin @(0,1,2)){throw 'UNRESOLVED'}
        if($Diagnostic){$Diagnostic.Stage='WORKER_PROTOCOL'}
        @(ConvertFrom-LocalHbaProtocol @($stdout.ToString().TrimEnd("`r","`n") -split '\r?\n') -DiagnosticStages:$DiagnosticStages)
    } finally {
        try {
            if($processStarted -and !$Process.HasExited){$Process.Kill();if(!$Process.WaitForExit(5000)){throw 'UNRESOLVED'}}
        } catch {if($Diagnostic){$Diagnostic.Stage='WORKER_CLEANUP'};throw}
        finally {
            try {$Process.Dispose()}catch{if($Diagnostic){$Diagnostic.Stage='WORKER_CLEANUP'};throw}
        }
    }
}
