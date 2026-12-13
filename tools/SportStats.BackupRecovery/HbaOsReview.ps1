# Pure functions only. All observations are supplied by explicitly approved adapters.
function Get-HbaOsBytesHash {
    param([byte[]]$Bytes)
    $sha=[Security.Cryptography.SHA256]::Create()
    try {([BitConverter]::ToString($sha.ComputeHash($Bytes))).Replace('-','').ToLowerInvariant()} finally {$sha.Dispose()}
}
function ConvertFrom-HbaOsReviewProtocol {
    param([string]$Output)
    if ($Output -cnotmatch '\AHBA_OS_COUNTS\|([0-9]{1,2})\|([0-9]{1,2})\|([0-9]{1,3})\|([0-9]{1,2})\r?\nHBA_OS_CONFIG_RESOLUTION_REQUIRED\r?\nHBA_OS_TARGET_ASSOCIATION_REQUIRED\r?\nHBA_OS_AUTHENTICATION_TEST_REQUIRED\r?\nHBA_OS_REVIEW_REQUIRED\r?\nHBA_OS_REVIEW_COMPLETE\r?\n?\z') {throw 'HBA_OS_PROTOCOL_REJECTED'}
    if ([int]$Matches[1] -lt 6 -or [int]$Matches[3] -lt 1 -or [int]$Matches[4] -gt ([int]$Matches[1]-6) -or [int]$Matches[1] -gt 64 -or [int]$Matches[2] -gt 64 -or [int]$Matches[3] -gt 256 -or [int]$Matches[4] -gt 64) {throw 'HBA_OS_PROTOCOL_REJECTED'}
    $Output.TrimEnd("`r","`n").Split("`n") | ForEach-Object {$_.TrimEnd("`r")}
}
function Invoke-HbaOsReview {
    param($Plan,[scriptblock]$ReadFile,[scriptblock]$ReadDirectory,[scriptblock]$ReadSecurity,[scriptblock]$ReadService,[scriptblock]$ReadRuntime,[scriptblock]$Clock={ [DateTime]::UtcNow })
    try {
        if (!$ReadFile -or !$ReadDirectory -or !$ReadSecurity -or !$ReadService -or !$ReadRuntime) {throw 'ADAPTER'}
        foreach($pin in @($Plan.ServiceCommandSha256,$Plan.ServiceExecutableSha256,$Plan.RuntimeExecutableSha256,$Plan.RuntimeCommandSha256)){if($pin -cnotmatch '^[a-f0-9]{64}$'){throw 'PIN'}}
        $started=& $Clock
        function Check-Time {if (((& $Clock)-$started).TotalSeconds -gt 30) {throw 'BOUND'}}
        if ($Plan.Target.Host -cne '127.0.0.1' -or [string]$Plan.Target.Port -cne '5432' -or $Plan.Target.Database -cne 'sportstats_test' -or $Plan.Target.Version -cne '18.6' -or [string]$Plan.Target.ClusterIdentifier -cne '7695811824955025708' -or $Plan.Target.Admin -cne 'postgres' -or $Plan.Target.BackupRole -cne 'sportstats_backup') {throw 'TARGET'}
        function Canon([string]$p) {
            if ($p -cnotmatch '^[A-Za-z]:\\[\x20-\x7e]+$' -or $p -match '[<>"|?*:/]' -and $p.Substring(2) -match '[<>"|?*:/]' -or $p -match '\\(\.|\.\.)(\\|$)' -or $p -match '[ .](\\|$)' -or $p -match '\\\\') {throw 'PATH'}
            foreach($part in $p.Substring(3).Split('\')) {if ($part -match '^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)') {throw 'PATH'}}
            $p.TrimEnd('\')
        }
        $roots=@($Plan.PinnedRoots | ForEach-Object {Canon $_})
        if (!$roots.Count -or $roots.Count -gt 16) {throw 'ROOT'}
        function Approved([string]$p) {
            $p=Canon $p; $ok=$false
            foreach($r in $roots) {if ($p.Equals($r,[StringComparison]::OrdinalIgnoreCase) -or $p.StartsWith($r+'\',[StringComparison]::OrdinalIgnoreCase)) {$ok=$true}}
            if (!$ok) {throw 'ROOT'}; $p
        }
        $trusted=@('S-1-5-18','S-1-5-32-544',$Plan.ServiceSid)+@($Plan.TrustedSids)
        if ($Plan.ServiceSid -notmatch '^S-1-[0-9-]+$') {throw 'IDENTITY'}
        foreach($sid in $trusted){if($sid -notmatch '^S-1-[0-9-]+$' -or $sid -in @('S-1-1-0','S-1-5-11','S-1-5-32-545','S-1-5-32-546','S-1-5-7')){throw 'IDENTITY'}}
        $securityPaths=@{}
        function Secure([string]$p,[bool]$confidential=$false) {
            $first=$true
            while($p.Length -ge 3) {
                if (!$securityPaths.ContainsKey($p) -or ($first -and $confidential)) {
                    Check-Time; $s=& $ReadSecurity $p
                    if (!$s -or $s.Unsupported -or $s.NullDacl -or $trusted -notcontains $s.OwnerSid) {throw 'ACL'}
                    foreach($a in @($s.Aces)) {if ($a.Unsupported -or ($a.Allow -and !$a.InheritOnly -and $trusted -notcontains $a.Sid -and ([int64]$a.Rights -band (852310 -bor $(if($first -and $confidential){1}else{0}))))) {throw 'ACL'}}
                    $securityPaths[$p]=ConvertTo-Json $s -Depth 8 -Compress
                }
                $first=$false
                $i=$p.LastIndexOf('\'); if ($i -eq 2) {$p=$p.Substring(0,3)} elseif ($i -gt 2) {$p=$p.Substring(0,$i)} else {break}
                if($securityPaths.ContainsKey($p)) {break}
            }
        }
        function Identity {
            Check-Time
            $s=& $ReadService $Plan.ServiceName; $r=& $ReadRuntime
            if ($s.State -cne 'Running' -or $s.StartSid -cne $Plan.ServiceSid -or $s.CommandSha256 -cne $Plan.ServiceCommandSha256 -or $s.ExecutablePath -cne $Plan.ServiceExecutablePath -or $s.ExecutableSha256 -cne $Plan.ServiceExecutableSha256 -or $r.ExecutablePath -cne $Plan.RuntimeExecutablePath -or $r.ExecutableSha256 -cne $Plan.RuntimeExecutableSha256 -or $r.CommandSha256 -cne $Plan.RuntimeCommandSha256 -or !$r.ListenerOwns5432Loopback -or $r.ProcessId -ne $r.PostmasterPid -or ($r.ProcessId -ne $s.ProcessId -and $r.ParentProcessId -ne $s.ProcessId)) {throw 'IDENTITY'}
            Check-Time
            (ConvertTo-Json @($s,$r) -Depth 8 -Compress)
        }
        Secure (Approved $Plan.ServiceExecutablePath)
        Secure (Approved $Plan.RuntimeExecutablePath)
        $identity=$null
        $files=@{}; $contents=@{}; $total=0; $missing=0
        if (@($Plan.Files).Count -gt 64 -or @($Plan.Directories).Count -gt 64) {throw 'BOUND'}
        foreach($f in @($Plan.Files)) {
            $p=Approved $f.Path; if ($files.ContainsKey($p) -or $f.Kind -notin @('HBA','NAMES','CONFIG','CONTROL','VERSION','PID','OPTS','OPTIONAL_MISSING')) {throw 'PLAN'}
            $files[$p]=$f; if($f.Kind -ceq 'OPTIONAL_MISSING'){Secure ($p.Substring(0,$p.LastIndexOf('\')))}else{Secure $p $true}; Check-Time; $v=& $ReadFile $p
            if ($f.Kind -ceq 'OPTIONAL_MISSING') {if ($null -ne $v -or $f.Sha256) {throw 'MISSING'}; $missing++; continue}
            if (!$v -or $v.LinkCount -ne 1 -or $v.Bytes.Length -gt 262144 -or $f.Sha256 -cnotmatch '^[a-f0-9]{64}$' -or (Get-HbaOsBytesHash $v.Bytes) -cne $f.Sha256) {throw 'FILE'}
            $total+=$v.Bytes.Length; if ($total -gt 2097152) {throw 'BOUND'}
            if ($f.Kind -in @('HBA','NAMES','CONFIG')) {
                $t=([Text.UTF8Encoding]::new($false,$true)).GetString($v.Bytes)
                if ($t -match '[^\x09\x0a\x0d\x20-\x7e]' -or $t -match '\\') {throw 'SYNTAX'}
                if ($f.Kind -ceq 'CONFIG' -and $t -match '(?im)^\s*include(_dir|_if_exists)?(?:\s|=)') {throw 'CONFIG_INCLUDE'}
                $contents[$p]=$t
            }
        }
        $dirs=@{}
        foreach($d in @($Plan.Directories)) {
            $p=Approved $d.Path; if ($dirs.ContainsKey($p)) {throw 'PLAN'}; Secure $p; Check-Time
            $entries=@((& $ReadDirectory $p).Entries)
            foreach($n in $entries) {if ($n -cnotmatch '^[A-Za-z0-9_.-]+$' -or $n -in @('.','..')) {throw 'DIRECTORY'}}
            [Array]::Sort($entries,[StringComparer]::Ordinal)
            $digest=Get-HbaOsBytesHash ([Text.Encoding]::UTF8.GetBytes(($entries -join "`n")))
            if ($digest -cne $d.EntriesSha256) {throw 'DIRECTORY'}; $dirs[$p]=$entries
        }
        $data=Approved $Plan.DataDirectory
        $required=@{VERSION=($data+'\PG_VERSION');CONTROL=($data+'\global\pg_control');PID=($data+'\postmaster.pid');OPTS=($data+'\postmaster.opts')}
        foreach($kind in $required.Keys) {if(!$files.ContainsKey($required[$kind]) -or $files[$required[$kind]].Kind -cne $kind){throw 'PLAN'}}
        $version=& $ReadFile $required.VERSION
        if(([Text.Encoding]::ASCII.GetString($version.Bytes)).TrimEnd("`r","`n") -cne '18'){throw 'VERSION'}
        if(!@($Plan.ConfigPaths).Count){throw 'CONFIG'}
        foreach($p in @($Plan.ConfigPaths)){$p=Approved $p;if(!$files.ContainsKey($p) -or $files[$p].Kind -cne 'CONFIG'){throw 'CONFIG'}}        foreach($f in $files.Values) {if($f.Kind -ceq 'OPTIONAL_MISSING' -and !$dirs.ContainsKey($f.Path.Substring(0,$f.Path.LastIndexOf('\')))) {throw 'MISSING_PARENT'}}
        function Relative([string]$base,[string]$name) {if ($name -match '^[A-Za-z]:') {Approved $name} else {Approved ($base.Substring(0,$base.LastIndexOf('\'))+'\'+$name)}}
        $state=@{Rules=0}; $stack=@{}
        function Parse-Hba([string]$p,[int]$depth) {
            if ($depth -gt 8 -or $stack.ContainsKey($p) -or !$files.ContainsKey($p) -or $files[$p].Kind -cne 'HBA') {throw 'INCLUDE'}
            $stack[$p]=$true
            foreach($line in $contents[$p].Split("`n")) {
                Check-Time; $line=$line.Trim(); if (!$line -or $line.StartsWith('#')) {continue}
                # Deliberately reject escaped/doubled/embedded quote syntax rather than approximate PostgreSQL.
                if ($line -match '""') {throw 'QUOTE'}
                $tokens=@(); $rest=$line
                while($rest.Length -and !$rest.StartsWith('#')) {
                    if ($rest -match '^"([^"\r\n]*)"(?:\s+|$|(?=#))') {$tokens+=,$Matches[1]; $rest=$rest.Substring($Matches[0].Length).TrimStart()}
                    elseif($rest -match '^([^\s"#]+)') {$tokens+=,$Matches[1]; $rest=$rest.Substring($Matches[0].Length).TrimStart()}
                    else {throw 'SYNTAX'}
                }
                if (!$tokens.Count) {continue}
                if ($tokens[0] -in @('include','include_if_exists','include_dir')) {
                    if ($tokens.Count -ne 2) {throw 'INCLUDE'}; $next=Relative $p $tokens[1]
                    if ($tokens[0] -ceq 'include_dir') {
                        if (!$dirs.ContainsKey($next)) {throw 'INCLUDE'}
                        foreach($n in $dirs[$next]) {if (!$n.StartsWith('.') -and $n.EndsWith('.conf',[StringComparison]::Ordinal)) {Parse-Hba ($next+'\'+$n) ($depth+1)}}
                    } elseif ($tokens[0] -ceq 'include_if_exists' -and $files.ContainsKey($next) -and $files[$next].Kind -ceq 'OPTIONAL_MISSING') {continue}
                    else {Parse-Hba $next ($depth+1)}
                } else {
                    if ($tokens[0] -notin @('local','host','hostssl','hostnossl','hostgssenc','hostnogssenc')) {throw 'RULE'}
                    $min=if($tokens[0] -ceq 'local'){4}else{5}; if($tokens.Count -lt $min) {throw 'RULE'}
                    foreach($tok in $tokens[1..2]) {foreach($name in $tok.Split(',')) {if ($name.StartsWith('@')) {$np=Relative $p $name.Substring(1); if (!$files.ContainsKey($np) -or $files[$np].Kind -cne 'NAMES' -or $contents[$np] -match '[@"\\]') {throw 'NAMES'}}}}
                    $state.Rules++; if($state.Rules -gt 256) {throw 'BOUND'}
                }
            }
            $stack.Remove($p)
        }
        Parse-Hba (Approved $Plan.HbaPath) 1
        $identity=Identity
        foreach($p in $files.Keys) {Check-Time; $v=& $ReadFile $p; if($files[$p].Kind -ceq 'OPTIONAL_MISSING') {if($null -ne $v){throw 'DRIFT'}} elseif(!$v -or $v.LinkCount -ne 1 -or (Get-HbaOsBytesHash $v.Bytes) -cne $files[$p].Sha256) {throw 'DRIFT'}}
        foreach($p in $dirs.Keys) {Check-Time; $entries=@((& $ReadDirectory $p).Entries); [Array]::Sort($entries,[StringComparer]::Ordinal); if(($entries -join "`n") -cne ($dirs[$p] -join "`n")){throw 'DRIFT'}}
        foreach($p in $securityPaths.Keys) {Check-Time; if((ConvertTo-Json (& $ReadSecurity $p) -Depth 8 -Compress) -cne $securityPaths[$p]){throw 'DRIFT'}}
        if ((Identity) -cne $identity) {throw 'DRIFT'}; Check-Time
        @("HBA_OS_COUNTS|$($files.Count)|$($dirs.Count)|$($state.Rules)|$missing",'HBA_OS_CONFIG_RESOLUTION_REQUIRED','HBA_OS_TARGET_ASSOCIATION_REQUIRED','HBA_OS_AUTHENTICATION_TEST_REQUIRED','HBA_OS_REVIEW_REQUIRED','HBA_OS_REVIEW_COMPLETE')
    } catch {throw 'HBA_OS_REVIEW_REJECTED'}
}









