# Functions only. Dot-sourcing performs no native operation. Windows PowerShell 5.1.
# Private interactive console required: native stderr/stdin are inherited, never logged.
function ConvertTo-RecoveryNativeArgument {
    param([AllowEmptyString()][string]$Value)
    if ($Value -match '[\x00-\x1f]') { throw 'RECOVERY_ARGUMENT_REJECTED' }
    # CommandLineToArgvW / Microsoft C runtime quoting, including trailing backslashes.
    $escaped = [regex]::Replace($Value, '(\\*)"', '$1$1\"')
    $escaped = [regex]::Replace($escaped, '(\\+)$', '$1$1')
    return '"' + $escaped + '"'
}
function Get-RecoveryCommandDigest {
    param([string]$Executable, [string[]]$NativeArguments)
    if ([string]::IsNullOrEmpty($Executable) -or $Executable -match '[\x00-\x1f]' -or $NativeArguments.Count -eq 0) { throw 'RECOVERY_DIGEST_INPUT_REJECTED' }
    foreach ($argument in $NativeArguments) { if ($null -eq $argument -or $argument -match '[\x00-\x1f]') { throw 'RECOVERY_DIGEST_INPUT_REJECTED' } }
    $payload = $Executable + [char]0 + ($NativeArguments -join [char]0)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($payload)))).Replace('-','').ToLowerInvariant() }
    finally { $sha.Dispose() }
}
function Get-BackupRoleEligibilityCommand {
    # Independent semantic policy, never derived from caller-supplied argv.
    $sql=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'ReadOnly-BackupRoleEligibility.sql'))
    [pscustomobject]@{
        Executable='C:\Program Files\PostgreSQL\18\bin\psql.exe'
        NativeArguments=[string[]]@('-X','-qAt','-W','-h','127.0.0.1','-p','5432','-U','postgres','-d','sportstats_test','-v','ON_ERROR_STOP=1','-f',$sql)
    }
}
function Assert-RecoverySourceTarget {
    param([string]$Executable,[string[]]$NativeArguments)
    # No positional dbname, conninfo, duplicate/overriding target options or
    # unrecognized flags. All source clients must name the endpoint explicitly.
    $mapping=@{'-h'='host';'--host'='host';'-p'='port';'--port'='port';'-U'='role';'--username'='role'}
    if ($Executable.EndsWith('\pg_dumpall.exe',[StringComparison]::Ordinal)) { $mapping['-l']='database';$mapping['--database']='database' }
    else { $mapping['-d']='database';$mapping['--dbname']='database' }
    $fields=@{}
    $switches=@('-X','-qAt','-q','-A','-t','-W','--password','-Fc','--schema-only','--globals-only','--no-role-passwords')
    $values=@('-f','--file','-o','--output','-F','--format','--lock-wait-timeout','-Z','--compress')
    if ($Executable.EndsWith('\psql.exe',[StringComparison]::Ordinal)) { $values+=@('-v','--variable') }
    else { $switches+=@('-v','--verbose') }
    for ($i=0;$i -lt $NativeArguments.Count;$i++) {
        $token=$NativeArguments[$i];$option=$token;$inline=$false;$value=$null
        if ($token.StartsWith('--',[StringComparison]::Ordinal) -and $token.Contains('=')) {
            $at=$token.IndexOf('=');$option=$token.Substring(0,$at);$value=$token.Substring($at+1);$inline=$true
        }
        if ($mapping.ContainsKey($option) -and @($mapping.Keys) -ccontains $option) {
            if (!$inline) { $i++;if ($i -ge $NativeArguments.Count) {throw 'RECOVERY_SOURCE_TARGET_REJECTED'};$value=$NativeArguments[$i] }
            $field=$mapping[$option]
            if ($fields.ContainsKey($field)) {throw 'RECOVERY_SOURCE_TARGET_REJECTED'}
            $fields[$field]=$value
        } elseif ($option -cin $values) {
            if (!$inline) { $i++;if ($i -ge $NativeArguments.Count) {throw 'RECOVERY_SOURCE_TARGET_REJECTED'} }
        } elseif ($token -cin $switches) { continue }
        else { throw 'RECOVERY_SOURCE_TARGET_REJECTED' }
    }
    if ($fields.Count -ne 4 -or $fields['host'] -cne '127.0.0.1' -or $fields['port'] -cne '5432' -or
        $fields['database'] -cne 'sportstats_test' -or $fields['role'] -cnotmatch '^[a-z][a-z0-9_]{0,62}$') { throw 'RECOVERY_SOURCE_TARGET_REJECTED' }
}
function Invoke-RecoveryProcess {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Executable,
        [Parameter(Mandatory)][string[]]$NativeArguments,
        [Parameter(Mandatory)][ValidatePattern('^[A-Za-z][A-Za-z0-9]{0,40}$')][string]$Stage,
        [Parameter(Mandatory)][string]$ApprovalAcknowledgment,
        [ValidateRange(1,1800)][int]$TimeoutSeconds = 60,
        [scriptblock]$CancellationRequested = { $false },
        [string]$OwnedContainerId,
        [string]$RunId,
        [scriptblock]$DockerControl={param($a,$seconds) Invoke-RecoveryDockerControl -ControlArguments $a -TimeoutSeconds $seconds},
        # Test seam only. Production callers must omit this parameter.
        [scriptblock]$ProcessFactory = { param($startInfo) $p = New-Object Diagnostics.Process; $p.StartInfo = $startInfo; return $p }
    )
    # Freeze an independent argv snapshot before hashing, validation and quoting.
    $NativeArguments=[string[]]$NativeArguments.Clone()
    $allowed = @('C:\Program Files\PostgreSQL\18\bin\pg_dump.exe','C:\Program Files\PostgreSQL\18\bin\pg_dumpall.exe','C:\Program Files\PostgreSQL\18\bin\pg_restore.exe','C:\Program Files\PostgreSQL\18\bin\psql.exe','C:\Program Files\Docker\Docker\resources\bin\docker.exe')
    if ($allowed -cnotcontains $Executable) { throw 'RECOVERY_EXECUTABLE_REJECTED' }
    foreach ($arg in $NativeArguments) {
        if ($null -eq $arg -or $arg -match '[\x00-\x1f]|(?i)(postgres(?:ql)?://|password\s*=|PGPASSWORD|PGPASSFILE|--command(?:=|$)|^-c$|powershell|cmd\.exe|/bin/(?:ba)?sh)') { throw 'RECOVERY_ARGUMENT_REJECTED' }
    }
    $isDocker = $Executable.EndsWith('\docker.exe',[StringComparison]::Ordinal)
    $canonical=Get-BackupRoleEligibilityCommand
    if ($Stage -ieq 'BackupRoleEligibility' -and ($Stage -cne 'BackupRoleEligibility' -or $Executable -cne $canonical.Executable -or
        $NativeArguments.Count -ne $canonical.NativeArguments.Count -or
        ($NativeArguments -join [char]0) -cne ($canonical.NativeArguments -join [char]0))) { throw 'RECOVERY_ELIGIBILITY_VECTOR_REJECTED' }
    if (!$isDocker -and !$Executable.EndsWith('\pg_restore.exe',[StringComparison]::Ordinal)) {
        $eligibilityFile=Split-Path -Leaf $canonical.NativeArguments[-1]
        $mentionsEligibility=@($NativeArguments | Where-Object { ($_ -replace '^--file=','') -imatch ('(?:^|[\\/])'+[regex]::Escape($eligibilityFile)+'$') }).Count -gt 0
        if ($mentionsEligibility -and $Stage -cne 'BackupRoleEligibility') { throw 'RECOVERY_ELIGIBILITY_VECTOR_REJECTED' }
        Assert-RecoverySourceTarget -Executable $Executable -NativeArguments $NativeArguments
    }
    $digest = Get-RecoveryCommandDigest $Executable $NativeArguments
    if ($ApprovalAcknowledgment -cne ('APPROVED:' + $Stage + ':' + $digest)) { throw 'RECOVERY_APPROVAL_REQUIRED' }
    # This acknowledges a separately approved exact vector; it does not grant authorization.
    # Creation is deliberately unsupported: a failed create may never return a full ID.
    # Only previously inspected, explicitly approved containers can enter this runner.
    if ($isDocker) {
        if ($OwnedContainerId -cnotmatch '^[a-f0-9]{64}$' -or $RunId -cnotmatch '^[a-f0-9]{32}$') { throw 'RECOVERY_OWNERSHIP_REQUIRED' }
        if ($NativeArguments.Count -lt 4 -or $NativeArguments[0] -cne '--host' -or
            $NativeArguments[1] -cne 'npipe:////./pipe/dockerDesktopLinuxEngine') { throw 'RECOVERY_DOCKER_VECTOR_REJECTED' }
        switch -CaseSensitive ($NativeArguments[2]) {
            'exec' {
                if ($NativeArguments.Count -lt 5 -or $NativeArguments[3] -cne $OwnedContainerId) { throw 'RECOVERY_DOCKER_VECTOR_REJECTED' }
            }
            'start' {
                if ($NativeArguments.Count -ne 4 -or $NativeArguments[3] -cne $OwnedContainerId) { throw 'RECOVERY_DOCKER_VECTOR_REJECTED' }
            }
            'inspect' {
                if ($NativeArguments.Count -ne 4 -or $NativeArguments[3] -cne $OwnedContainerId) { throw 'RECOVERY_DOCKER_VECTOR_REJECTED' }
            }
            'cp' {
                if ($NativeArguments.Count -ne 5) { throw 'RECOVERY_DOCKER_VECTOR_REJECTED' }
                $prefix=$OwnedContainerId+':/recovery/'
                $containerEndpoints=@($NativeArguments[3..4] | Where-Object { $_.StartsWith($prefix,[StringComparison]::Ordinal) })
                if ($containerEndpoints.Count -ne 1) { throw 'RECOVERY_DOCKER_VECTOR_REJECTED' }
                $remote=$containerEndpoints[0].Substring($prefix.Length)
                # One flat reviewed filename only; no traversal or alternate destination.
                if ($remote -cnotmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$') { throw 'RECOVERY_DOCKER_VECTOR_REJECTED' }
                $local=@($NativeArguments[3..4] | Where-Object { $_ -cne $containerEndpoints[0] })[0]
                if ($local -cnotmatch '^[A-Za-z]:\\' -or $local -match '[<>"|?*]' -or $local.Substring(2).Contains(':')) { throw 'RECOVERY_DOCKER_VECTOR_REJECTED' }
                $full=[IO.Path]::GetFullPath($local)
                $repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..')).TrimEnd('\')
                if ($full.Equals($repo,[StringComparison]::OrdinalIgnoreCase) -or $full.StartsWith($repo+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'RECOVERY_DOCKER_VECTOR_REJECTED' }
                $cursor=$full
                while ($cursor) {
                    if ((Test-Path -LiteralPath $cursor) -and ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'RECOVERY_DOCKER_VECTOR_REJECTED' }
                    $parent=[IO.Directory]::GetParent($cursor)
                    if ($null -eq $parent) { break }
                    $cursor=$parent.FullName
                }
                # ACL/privacy and file hashes remain separately approved evidence.
            }
            default { throw 'RECOVERY_DOCKER_VECTOR_REJECTED' }
        }
    }
    foreach ($entry in Get-ChildItem Env:PG*) {
        if (($entry.Name -ceq 'PGCONNECT_TIMEOUT' -and $entry.Value -ceq '10') -or
            ($entry.Name -ceq 'PGOPTIONS' -and $entry.Value -ceq '-c statement_timeout=600000 -c lock_timeout=5000 -c default_transaction_read_only=on')) { continue }
        throw 'RECOVERY_AMBIENT_CONFIGURATION_REJECTED'
    }
    if (!$isDocker -and $Executable -notlike '*\pg_restore.exe' -and
        '-W' -cnotin $NativeArguments -and '--password' -cnotin $NativeArguments) { throw 'RECOVERY_PRIVATE_PROMPT_REQUIRED' }
    if ($isDocker -and !(Test-RecoveryContainerOwnership -ContainerId $OwnedContainerId -RunId $RunId -DockerControl $DockerControl -RequireIsolation)) { throw 'RECOVERY_OWNERSHIP_REJECTED' }
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = $Executable
    $info.Arguments = (($NativeArguments | ForEach-Object { ConvertTo-RecoveryNativeArgument $_ }) -join ' ')
    $info.UseShellExecute = $false
    $info.RedirectStandardInput = $false
    $info.RedirectStandardOutput = $false
    $info.RedirectStandardError = $false
    $process = $null; $started = $false; $completed = $false; $code = 'RECOVERY_START_FAILED'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    try {
        $process = & $ProcessFactory $info
        $started = $process.Start()
        if ($started) {
            $code = 'RECOVERY_TIMEOUT'
            while ($watch.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
                if (& $CancellationRequested) { $code = 'RECOVERY_CANCELLED'; break }
                $remaining = [Math]::Max(1,[Math]::Min(100, [int](($TimeoutSeconds - $watch.Elapsed.TotalSeconds) * 1000)))
                if ($process.WaitForExit($remaining)) {
                    if ($process.ExitCode -eq 0) { $completed = $true; $code = 'RECOVERY_OK' } else { $code = 'RECOVERY_EXIT_FAILED' }
                    break
                }
            }
        }
    } catch { $code = 'RECOVERY_PROCESS_FAILED' }
    finally {
        # PowerShell pipeline cancellation also enters finally. Never kill by name/PID search.
        if ($started -and !$completed) {
            try { if (!$process.HasExited) { $process.Kill(); if (!$process.WaitForExit(5000)) { $code = 'RECOVERY_TERMINATION_FAILED' } } }
            catch { $code = 'RECOVERY_TERMINATION_FAILED' }
        }
        if ($null -ne $process) { try { $process.Dispose() } catch { $code = 'RECOVERY_DISPOSE_FAILED'; $completed = $false } }
        if ($isDocker -and !$completed) {
            if (!(Stop-OwnedRecoveryContainer -ContainerId $OwnedContainerId -RunId $RunId -DockerControl $DockerControl)) { $code='RECOVERY_CLEANUP_FAILED' }
        }
        $watch.Stop()
    }
    [pscustomobject]@{ Success=($completed -and $code -ceq 'RECOVERY_OK'); Code=$code; Stage=$Stage; CommandDigest=$digest }
}

function Invoke-RecoveryDockerControl {
    # Internal fixed-engine metadata/control helper. Never returns stderr or exceptions.
    param([string[]]$ControlArguments, [ValidateRange(1,30)][int]$TimeoutSeconds=20)
    $p=New-Object Diagnostics.Process
    $p.StartInfo=New-Object Diagnostics.ProcessStartInfo
    $p.StartInfo.FileName='C:\Program Files\Docker\Docker\resources\bin\docker.exe'
    $p.StartInfo.Arguments=((@('--host','npipe:////./pipe/dockerDesktopLinuxEngine')+$ControlArguments | ForEach-Object { ConvertTo-RecoveryNativeArgument $_ }) -join ' ')
    $p.StartInfo.UseShellExecute=$false
    $p.StartInfo.RedirectStandardOutput=$true
    $p.StartInfo.RedirectStandardError=$true
    $p.StartInfo.RedirectStandardInput=$true
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $started=$false
    try {
        $started=$p.Start()
        if (!$started) { return [pscustomobject]@{Success=$false;Output=''} }
        $p.StandardInput.Close()
        $stdout=$p.StandardOutput.ReadToEndAsync()
        $stderr=$p.StandardError.ReadToEndAsync()
        while ($watch.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
            if ($p.WaitForExit(100) -and $stdout.IsCompleted -and $stderr.IsCompleted) {
                if ($p.ExitCode -eq 0 -and $stdout.Result.Length -le 1048576) { return [pscustomobject]@{Success=$true;Output=$stdout.Result} }
                return [pscustomobject]@{Success=$false;Output=''}
            }
        }
        return [pscustomobject]@{Success=$false;Output=''}
    } catch { return [pscustomobject]@{Success=$false;Output=''} }
    finally {
        if ($started) { try { if (!$p.HasExited) { $p.Kill(); $null=$p.WaitForExit(1000) } } catch {} }
        $p.Dispose(); $watch.Stop()
    }
}
function Stop-OwnedRecoveryContainer {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$ContainerId,
        [Parameter(Mandatory)][string]$RunId,
        # Offline fake seam. Production callers must omit.
        [scriptblock]$DockerControl={param($a,$seconds) Invoke-RecoveryDockerControl -ControlArguments $a -TimeoutSeconds $seconds}
    )
    if ($ContainerId -cnotmatch '^[a-f0-9]{64}$' -or $RunId -cnotmatch '^[a-f0-9]{32}$') { return $false }
    try {
        if (!(Test-RecoveryContainerOwnership -ContainerId $ContainerId -RunId $RunId -DockerControl $DockerControl)) { return $false }
        $stop=& $DockerControl @('container','stop','--time','10',$ContainerId) 20
        if (!$stop.Success) { return $false }
        if (!(Test-RecoveryContainerOwnership -ContainerId $ContainerId -RunId $RunId -DockerControl $DockerControl)) { return $false }
        $remove=& $DockerControl @('container','rm',$ContainerId) 20
        if (!$remove.Success) { return $false }
        # A successful daemon query, not an ambiguous failed inspect, proves absence.
        $list=& $DockerControl @('container','ls','--all','--no-trunc','--format','{{.ID}}') 20
        if (!$list.Success) { return $false }
        foreach ($line in ($list.Output -split '\r?\n')) {
            if (!$line) { continue }
            if ($line -cnotmatch '^[a-f0-9]{64}$' -or $line -ceq $ContainerId) { return $false }
        }
        return $true
    } catch { return $false }
}


function Test-RecoveryContainerOwnership {
    param([string]$ContainerId,[string]$RunId,[scriptblock]$DockerControl,[switch]$RequireIsolation)
    if ($ContainerId -cnotmatch '^[a-f0-9]{64}$' -or $RunId -cnotmatch '^[a-f0-9]{32}$') { return $false }
    try {
        $inspect=& $DockerControl @('container','inspect','--format','{{json .}}',$ContainerId) 20
        if (!$inspect.Success -or $inspect.Output.Length -gt 1048576) { return $false }
        $metadata=$inspect.Output | ConvertFrom-Json
        if ($RequireIsolation) {
            $h=$metadata.HostConfig
            if ($h.NetworkMode -cne 'none' -or $h.LogConfig.Type -cne 'none' -or $h.Privileged -ne $false -or $h.ReadonlyRootfs -ne $true -or
                @($h.Binds | Where-Object { $null -ne $_ }).Count -ne 0 -or
                ($null -ne $h.PortBindings -and @($h.PortBindings.PSObject.Properties).Count -ne 0) -or
                @($h.CapAdd | Where-Object { $null -ne $_ }).Count -ne 0 -or
                @($h.Devices | Where-Object { $null -ne $_ }).Count -ne 0) { return $false }
            if ($h.Memory -ne 6442450944 -or $h.NanoCpus -ne 2000000000 -or $h.PidsLimit -ne 256 -or
                @($h.SecurityOpt).Count -ne 1 -or $h.SecurityOpt[0] -cnotin @('no-new-privileges=true','no-new-privileges')) { return $false }
            $expectedTmpfs=@{'/var/lib/postgresql'='rw,nosuid,nodev,size=2g';'/recovery'='rw,nosuid,nodev,noexec,size=1g';'/var/run/postgresql'='rw,nosuid,nodev,size=16m';'/tmp'='rw,nosuid,nodev,noexec,size=64m'}
            foreach ($property in $h.Tmpfs.PSObject.Properties) { if ($property.Value -cne $expectedTmpfs[$property.Name]) { return $false } }
            $expectedCmd=@('postgres','-c','listen_addresses=','-c','unix_socket_directories=/var/run/postgresql','-c','statement_timeout=600000','-c','lock_timeout=5000')
            if (($metadata.Config.Cmd -join [char]0) -cne ($expectedCmd -join [char]0)) { return $false }
            $environment=@($metadata.Config.Env)
            if (@($environment | Where-Object { $_ -ceq 'POSTGRES_HOST_AUTH_METHOD=trust' }).Count -ne 1 -or
                @($environment | Where-Object { $_ -ceq 'POSTGRES_DB=sportstats_restore' }).Count -ne 1 -or
                @($environment | Where-Object { $_ -ceq 'PGDATA=/var/lib/postgresql/18/docker' }).Count -ne 1 -or
                @($environment | Where-Object { $_ -match '^(PGHOST|PGPORT|PGDATABASE|PGUSER|PGPASSWORD|PGPASSFILE|PGSERVICE|PGSERVICEFILE|PGOPTIONS|POSTGRES_PASSWORD|POSTGRES_PASSWORD_FILE)=' }).Count -ne 0) { return $false }
            $paths=@('/var/lib/postgresql','/recovery','/var/run/postgresql','/tmp')
            $tmpfs=@($h.Tmpfs.PSObject.Properties.Name)
            if ($tmpfs.Count -ne 4) { return $false }
            foreach ($path in $tmpfs) { if ($path -cnotin $paths) { return $false } }
            foreach ($mount in $metadata.Mounts) { if ($mount.Type -cne 'tmpfs' -or $mount.Destination -cnotin $paths) { return $false } }
        }
        return ($metadata.Id -ceq $ContainerId -and $metadata.Name -ceq ('/sportstats-recovery-'+$RunId) -and
            $metadata.Config.Labels.'sportstats.recovery-owner' -ceq $RunId -and
            $metadata.Config.Labels.'sportstats.purpose' -ceq 'phase29i-recovery')
    } catch { return $false }
}

function New-OwnedRecoveryContainer {
    # A dedicated, fixed isolated create operation; never a general Docker executor.
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$RunId,
        [Parameter(Mandatory)][string]$Image,
        [string]$ApprovalAcknowledgment,
        [switch]$PlanOnly,
        [scriptblock]$DockerControl={param($a,$seconds) Invoke-RecoveryDockerControl -ControlArguments $a -TimeoutSeconds $seconds}
    )
    if ($RunId -cnotmatch '^[a-f0-9]{32}$' -or $Image -cnotmatch '^postgres:18\.6@sha256:[a-f0-9]{64}$') { throw 'RECOVERY_CREATE_CONFIGURATION_REJECTED' }
    $name='sportstats-recovery-'+$RunId
    $vector=@('create','--pull=never','--name',$name,'--label',('sportstats.recovery-owner='+$RunId),'--label','sportstats.purpose=phase29i-recovery',
        '--network','none','--read-only','--security-opt','no-new-privileges=true','--log-driver','none','--memory','6g','--cpus','2','--pids-limit','256','--stop-timeout','10',
        '--tmpfs','/var/lib/postgresql:rw,nosuid,nodev,size=2g','--tmpfs','/recovery:rw,nosuid,nodev,noexec,size=1g',
        '--tmpfs','/var/run/postgresql:rw,nosuid,nodev,size=16m','--tmpfs','/tmp:rw,nosuid,nodev,noexec,size=64m',
        '--env','POSTGRES_HOST_AUTH_METHOD=trust','--env','POSTGRES_DB=sportstats_restore',$Image,'postgres','-c','listen_addresses=',
        '-c','unix_socket_directories=/var/run/postgresql','-c','statement_timeout=600000','-c','lock_timeout=5000')
    $exe='C:\Program Files\Docker\Docker\resources\bin\docker.exe'
    $digest=Get-RecoveryCommandDigest $exe (@('--host','npipe:////./pipe/dockerDesktopLinuxEngine')+$vector)
    if ($PlanOnly) { return [pscustomobject]@{Mode='OFFLINE_REVIEW_ONLY';Executable=$exe;NativeArguments=(@('--host','npipe:////./pipe/dockerDesktopLinuxEngine')+$vector);CommandDigest=$digest} }
    if ($ApprovalAcknowledgment -cne ('APPROVED:CreateIsolatedContainer:'+$digest)) { throw 'RECOVERY_APPROVAL_REQUIRED' }
    $id=$null; $success=$false; $code='RECOVERY_CREATE_FAILED'
    # Refuse a preexisting name without deleting it, even if labels match. A successful
    # daemon inventory is required; failed inspect cannot establish absence.
    try {
        $names=& $DockerControl @('container','ls','--all','--format','{{.Names}}') 20
        if (!$names.Success -or ($names.Output -split '\r?\n') -ccontains $name) { return [pscustomobject]@{Success=$false;Code='RECOVERY_CREATE_NAME_UNVERIFIED';ContainerId=$null;CommandDigest=$digest} }
        $created=& $DockerControl $vector 30
        if ($created.Success -and $created.Output.Trim() -cmatch '^[a-f0-9]{64}$') { $id=$created.Output.Trim() }
        if (!$id) {
            # After a timeout, never retry create. Recover only exact name AND labels
            # to full immutable ID for cleanup; uncertain daemon state is an incident.
            $found=& $DockerControl @('container','inspect','--format','{{json .}}',$name) 20
            if ($found.Success) {
                $m=$found.Output | ConvertFrom-Json
                if ($m.Id -cmatch '^[a-f0-9]{64}$' -and $m.Name -ceq ('/'+$name) -and
                    $m.Config.Labels.'sportstats.recovery-owner' -ceq $RunId -and $m.Config.Labels.'sportstats.purpose' -ceq 'phase29i-recovery') { $id=$m.Id }
            }
            $code='RECOVERY_CREATE_UNCERTAIN'
        } elseif (Test-RecoveryContainerOwnership -ContainerId $id -RunId $RunId -DockerControl $DockerControl -RequireIsolation) {
            $success=$true; $code='RECOVERY_OK'
        } else { $code='RECOVERY_ISOLATION_REJECTED' }
    } catch { $code='RECOVERY_CREATE_UNCERTAIN' }
    finally {
        if (!$success -and $id) {
            if (!(Stop-OwnedRecoveryContainer -ContainerId $id -RunId $RunId -DockerControl $DockerControl)) { $code='RECOVERY_CLEANUP_FAILED' }
        }
    }
    [pscustomobject]@{Success=$success;Code=$code;ContainerId=$(if ($success) {$id} else {$null});CommandDigest=$digest}
}





