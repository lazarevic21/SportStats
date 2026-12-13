# Pure checks and private-file comparisons only. Dot-sourcing never invokes a
# native client, a database connection, Docker, or a network request.
$ErrorActionPreference = 'Stop'

function Get-RecoveryCapacityAssessment {
    param([long]$DatabaseBytes, [long]$RowCount, [long]$BackupFreeBytes,
        [long]$DataTmpfsBytes, [long]$RecoveryTmpfsBytes, [long]$ContainerMemoryBytes,
        [long]$DockerAvailableMemoryBytes, [long]$ReserveBytes = 1073741824)
    # Conservative admission estimates, not a promise about compression or WAL.
    # Recheck observed archive/manifests before copy; tmpfs/cgroup enforce hard caps.
    foreach ($value in @($DatabaseBytes,$RowCount,$BackupFreeBytes,$DataTmpfsBytes,$RecoveryTmpfsBytes,$ContainerMemoryBytes,$DockerAvailableMemoryBytes,$ReserveBytes)) {
        if ($value -lt 0 -or $value -gt 1125899906842624) { throw 'RC_CAPACITY/INVALID_FACTS' }
    }
    if ($DatabaseBytes -eq 0 -or $ReserveBytes -lt 268435456) { throw 'RC_CAPACITY/INVALID_FACTS' }
    $archive = [long][Math]::Max(([decimal]$DatabaseBytes * 2),67108864)
    $manifest = [long](([decimal]$RowCount * 256) + 16777216)
    $data = [long][Math]::Max(([decimal]$DatabaseBytes * 3),536870912)
    $recovery = [long]($archive + 2 * $manifest + 67108864)
    $hostRequired = [long](2 * $archive + 4 * $manifest + $ReserveBytes)
    $memoryRequired = [long]($DataTmpfsBytes + $RecoveryTmpfsBytes + 83886080 + $ReserveBytes)
    if ($BackupFreeBytes -lt $hostRequired) { throw 'RC_CAPACITY/BACKUP_SPACE' }
    if ($DataTmpfsBytes -lt $data) { throw 'RC_CAPACITY/DATA_TMPFS' }
    if ($RecoveryTmpfsBytes -lt $recovery) { throw 'RC_CAPACITY/RECOVERY_TMPFS' }
    if ($ContainerMemoryBytes -lt $memoryRequired) { throw 'RC_CAPACITY/CONTAINER_MEMORY' }
    if ($DockerAvailableMemoryBytes -lt ($ContainerMemoryBytes + $ReserveBytes)) { throw 'RC_CAPACITY/DOCKER_MEMORY' }
    [pscustomobject]@{ Code='RC_CAPACITY/PASS'; ArchiveBudgetBytes=$archive; ManifestBudgetBytes=$manifest;
        DataRequiredBytes=$data; RecoveryRequiredBytes=$recovery; BackupRequiredBytes=$hostRequired }
}

function Assert-RecoveryObservedArtifacts {
    param([long]$ArchiveBytes,[long]$ManifestBytes,[long]$SchemaBytes,
        [long]$RecoveryTmpfsBytes,[long]$BackupRemainingBytes,[long]$ReserveBytes=1073741824)
    foreach ($value in @($ArchiveBytes,$ManifestBytes,$SchemaBytes,$RecoveryTmpfsBytes,$BackupRemainingBytes,$ReserveBytes)) {
        if ($value -lt 0 -or $value -gt 1125899906842624) { throw 'RC_CAPACITY/INVALID_FACTS' }
    }
    if ($ArchiveBytes -eq 0 -or $ManifestBytes -eq 0 -or $SchemaBytes -eq 0 -or $ReserveBytes -lt 268435456) { throw 'RC_CAPACITY/INVALID_FACTS' }
    # Two copies of comparison evidence plus overhead; never rely solely on estimates.
    if (($ArchiveBytes + 2 * ($ManifestBytes + $SchemaBytes) + 67108864) -gt $RecoveryTmpfsBytes) { throw 'RC_CAPACITY/OBSERVED_TMPFS' }
    if (($ManifestBytes + $SchemaBytes + $ReserveBytes) -gt $BackupRemainingBytes) { throw 'RC_CAPACITY/OBSERVED_BACKUP_SPACE' }
    'RC_CAPACITY/OBSERVED_PASS'
}

function Assert-RecoveryImageMetadata {
    param($Inspection,[string]$ReviewedImage,[ValidateSet('amd64','arm64')][string]$Architecture)
    if ($ReviewedImage -cnotmatch '^postgres:18\.6@sha256:([a-f0-9]{64})$') { throw 'RC_IMAGE/DIGEST' }
    $digest = $Matches[1]
    $images = @($Inspection)
    if ($images.Count -ne 1) { throw 'RC_IMAGE/SHAPE' }
    $item = $images[0]
    if ($item.Id -cnotmatch '^sha256:[a-f0-9]{64}$' -or $item.Os -cne 'linux' -or $item.Architecture -cne $Architecture) { throw 'RC_IMAGE/PLATFORM' }
    if (@($item.RepoDigests | Where-Object { $_ -ceq ('postgres@sha256:' + $digest) -or $_ -ceq ('docker.io/library/postgres@sha256:' + $digest) }).Count -eq 0) { throw 'RC_IMAGE/DIGEST' }
    if (@($item.Config.Entrypoint).Count -ne 1 -or $item.Config.Entrypoint[0] -cne 'docker-entrypoint.sh' -or
        @($item.Config.Cmd).Count -ne 1 -or $item.Config.Cmd[0] -cne 'postgres') { throw 'RC_IMAGE/ENTRYPOINT' }
    $volumes = @($item.Config.Volumes.PSObject.Properties.Name)
    if ($volumes.Count -ne 1 -or $volumes[0] -cne '/var/lib/postgresql') { throw 'RC_IMAGE/VOLUMES' }
    $environment = @($item.Config.Env)
    if (@($environment | Where-Object { $_ -ceq 'PGDATA=/var/lib/postgresql/18/docker' }).Count -ne 1 -or
        @($environment | Where-Object { $_ -ceq 'PG_MAJOR=18' }).Count -ne 1 -or
        @($environment | Where-Object { $_ -cmatch '^PG_VERSION=18\.6(?:-|$)' }).Count -ne 1 -or
        @($environment | Where-Object { $_ -cmatch '^(POSTGRES_|PGPASSWORD|PGPASSFILE|PGSERVICE|PGOPTIONS|PGHOST|PGPORT|PGDATABASE|PGUSER)' }).Count -gt 0) { throw 'RC_IMAGE/ENVIRONMENT' }
    'RC_IMAGE/METADATA_PASS_RUNTIME_NOT_VERIFIED'
}

function Assert-RecoveryPrivateFile {
    param([string]$Path)
    try {
        if ($Path -cnotmatch '^[A-Za-z]:\\' -or $Path.Substring(2).Contains(':')) { throw 'invalid' }
        $full = [IO.Path]::GetFullPath($Path)
        $repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..')).TrimEnd('\')
        if ($full.StartsWith($repository + '\',[StringComparison]::OrdinalIgnoreCase) -or !(Test-Path -LiteralPath $full -PathType Leaf)) { throw 'invalid' }
        $cursor = $full
        while ($cursor) {
            if ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'invalid' }
            $parent = [IO.Directory]::GetParent($cursor)
            if ($null -eq $parent) { break }
            $cursor = $parent.FullName
        }
        return $full
    } catch { throw 'RC_COMPARE/PRIVATE_PATH' }
}

function Assert-RecoveryJsonUniqueProperties {
    param([string]$Line)
    # ConvertFrom-Json validates syntax separately. Tokenize complete strings so
    # escaped quotes/braces inside values cannot masquerade as object properties.
    $tokens = [regex]::Matches($Line,'"(?:[^"\\]|\\.)*"|[{}\[\]:,]')
    $stack = New-Object 'System.Collections.Generic.Stack[object]'
    for ($i=0; $i -lt $tokens.Count; $i++) {
        $token = $tokens[$i].Value
        if ($token -eq '{') { $stack.Push([pscustomobject]@{ Type='object'; Keys=(New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)) }) }
        elseif ($token -eq '[') { $stack.Push([pscustomobject]@{ Type='array' }) }
        elseif ($token -eq '}' -or $token -eq ']') { if ($stack.Count -eq 0) { throw 'RC_COMPARE/JSON' }; $null = $stack.Pop() }
        elseif ($token.StartsWith('"') -and $i+1 -lt $tokens.Count -and $tokens[$i+1].Value -eq ':') {
            if ($stack.Count -eq 0 -or $stack.Peek().Type -ne 'object') { throw 'RC_COMPARE/JSON' }
            $key = ConvertFrom-Json -InputObject $token
            if (!$stack.Peek().Keys.Add($key)) { throw 'RC_COMPARE/DUPLICATE_PROPERTY' }
        }
    }
    if ($stack.Count -ne 0) { throw 'RC_COMPARE/JSON' }
}

function ConvertTo-RecoveryCanonicalJson {
    param($Value)
    if ($null -eq $Value) { return 'null' }
    if ($Value -is [string] -or $Value -is [ValueType]) { return (ConvertTo-Json -InputObject $Value -Compress) }
    if ($Value -is [array]) {
        $parts = @($Value | ForEach-Object { ConvertTo-RecoveryCanonicalJson $_ })
        return '[' + ($parts -join ',') + ']'
    }
    $names = [string[]]@($Value.PSObject.Properties.Name)
    [Array]::Sort($names,[StringComparer]::Ordinal)
    $parts = @($names | ForEach-Object { (ConvertTo-Json -InputObject $_ -Compress) + ':' + (ConvertTo-RecoveryCanonicalJson $Value.$_) })
    return '{' + ($parts -join ',') + '}'
}

function Read-RecoveryJsonManifest {
    param([string]$Path,[ValidateSet('security','prerequisites','data')][string]$Kind)
    $full = Assert-RecoveryPrivateFile $Path
    # Data evidence can be large; bounded to 256 MiB here. Larger targets need a
    # separately reviewed streaming comparator, never silently truncated input.
    if ((Get-Item -LiteralPath $full).Length -gt 268435456) { throw 'RC_COMPARE/SIZE_LIMIT' }
    $format = if ($Kind -eq 'data') { 'sportstats-data-v2' } else { 'sportstats-' + $Kind + '-v1' }
    $expectedSections = switch ($Kind) {
        'security' { @('schemas','acl','default-acl','roles','memberships','columns','constraints','indexes','sequences','triggers') }
        'prerequisites' { @('database','capacity','extension','collation','relation') }
        'data' { @('counts','rows','columns','indexes','constraints','sequences') }
    }
    $sections = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    $records = New-Object 'System.Collections.Generic.List[string]'
    $seenKeys = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    $counts = @{}; $rows = @{}
    $lineNumber=0; $ended=$false
    $reader=[IO.StreamReader]::new($full,[Text.UTF8Encoding]::new($false,$true),$false)
    try {
    while (!$reader.EndOfStream) {
        $line=$reader.ReadLine()
        $lineNumber++
        if ($ended -or $line.Length -eq 0 -or $line.Length -gt 1048576 -or [Text.Encoding]::UTF8.GetByteCount($line) -gt 1048576) { throw 'RC_COMPARE/FRAMING' }
        try { Assert-RecoveryJsonUniqueProperties $line; $record = ConvertFrom-Json -InputObject $line } catch { throw 'RC_COMPARE/JSON' }
        if ($record -is [array] -or @($record.PSObject.Properties).Count -ne 3 -or
            @($record.PSObject.Properties.Name | Where-Object { $_ -cnotin @('kind','key','value') }).Count -gt 0 -or
            $record.kind -isnot [string] -or $record.key -isnot [string]) { throw 'RC_COMPARE/SHAPE' }
        if ($lineNumber -eq 1) {
            if ($record.kind -cne 'header' -or $record.key -cne 'format' -or $record.value -cne $format) { throw 'RC_COMPARE/HEADER' }
            continue
        }
        if ($record.kind -ceq 'end') {
            if ($record.key -cne 'format' -or $record.value -cne $format) { throw 'RC_COMPARE/END' }
            $ended=$true; continue
        }
        if ($record.kind -ceq 'section') {
            if ($record.key -cnotin $expectedSections -or $record.value -isnot [bool] -or !$record.value -or !$sections.Add($record.key)) { throw 'RC_COMPARE/SECTIONS' }
            continue
        }
        if ($record.kind -cne 'record' -or $record.key.Length -gt 4096 -or !$record.key.Contains('/')) { throw 'RC_COMPARE/RECORD' }
        $section = $record.key.Split('/')[0]
        if ($section -cnotin $expectedSections) { throw 'RC_COMPARE/RECORD' }
        $multiset = ($Kind -eq 'data' -and $section -eq 'rows') -or ($Kind -eq 'security' -and $section -eq 'triggers')
        if (!$multiset -and !$seenKeys.Add($record.key)) { throw 'RC_COMPARE/DUPLICATE_RECORD' }
        if ($Kind -eq 'data' -and $section -eq 'counts') {
            $count = 0L
            if ($record.value -isnot [string] -or ![long]::TryParse($record.value,[ref]$count) -or $count -lt 0) { throw 'RC_COMPARE/COUNT' }
            $counts[$record.key.Substring(7)]=$count
        }
        if ($Kind -eq 'data' -and $section -eq 'rows') {
            $rowKey = $record.key.Substring(5)
            $separator = $rowKey.LastIndexOf('/')
            if ($separator -lt 1) { throw 'RC_COMPARE/ROW_DIGEST' }
            $table = $rowKey.Substring(0,$separator)
            if ($record.value -isnot [bool] -or !$record.value -or $rowKey.Substring($separator+1) -cnotmatch '^[a-f0-9]{64}$') { throw 'RC_COMPARE/ROW_DIGEST' }
            if (!$rows.ContainsKey($table)) { $rows[$table]=0L }; $rows[$table]++
        }
        # Capacity is dynamic and is separately admitted by the capacity preflight.
        if (!($Kind -eq 'prerequisites' -and $section -eq 'capacity')) { $records.Add((ConvertTo-RecoveryCanonicalJson $record)) }
    }
    } finally { $reader.Dispose() }
    if (!$ended -or $sections.Count -ne $expectedSections.Count -or $records.Count -eq 0) { throw 'RC_COMPARE/INCOMPLETE' }
    if ($Kind -eq 'prerequisites') {
        foreach ($requiredKey in @('database/<database>','capacity/database-bytes','extension/plpgsql','relation/platform.__EFMigrationsHistory','relation/platform.competition_external_ids','relation/platform.season_external_ids','relation/football.team_external_ids','relation/football.match_external_ids')) {
            if (!$seenKeys.Contains($requiredKey)) { throw 'RC_COMPARE/INCOMPLETE_INVENTORY' }
        }
    }
    if ($Kind -eq 'security') {
        foreach ($requiredKey in @('schemas/platform','schemas/football','schemas/public','acl/database/<database>')) {
            if (!$seenKeys.Contains($requiredKey)) { throw 'RC_COMPARE/INCOMPLETE_INVENTORY' }
        }
        foreach ($section in @('roles','columns','constraints','indexes','triggers')) {
            if (@($seenKeys | Where-Object { $_.StartsWith($section+'/',[StringComparison]::Ordinal) }).Count -eq 0 -and $section -ne 'triggers') { throw 'RC_COMPARE/INCOMPLETE_INVENTORY' }
        }
    }
    if ($Kind -eq 'data') {
        foreach ($required in @('platform.__EFMigrationsHistory','platform.competition_external_ids','platform.season_external_ids','football.team_external_ids','football.match_external_ids')) {
            if (!$counts.ContainsKey($required)) { throw 'RC_COMPARE/TABLE_INVENTORY' }
        }
        foreach ($table in $counts.Keys) { if (($rows.ContainsKey($table) -and $rows[$table] -ne $counts[$table]) -or (!$rows.ContainsKey($table) -and $counts[$table] -ne 0)) { throw 'RC_COMPARE/ROW_COUNT' } }
        foreach ($table in $rows.Keys) { if (!$counts.ContainsKey($table)) { throw 'RC_COMPARE/TABLE_INVENTORY' } }
    }
    $records.Sort([StringComparer]::Ordinal)
    return $records.ToArray()
}

function Compare-RecoveryJsonManifest {
    param([string]$Source,[string]$Restored,[ValidateSet('security','prerequisites','data')][string]$Kind)
    try {
        $sourcePath=Assert-RecoveryPrivateFile $Source
        $restoredPath=Assert-RecoveryPrivateFile $Restored
        if ($sourcePath.Equals($restoredPath,[StringComparison]::OrdinalIgnoreCase)) { throw 'same evidence' }
        $before = @(Read-RecoveryJsonManifest $Source $Kind)
        $after = @(Read-RecoveryJsonManifest $Restored $Kind)
        if ($before.Count -ne $after.Count) { throw 'mismatch' }
        for ($i=0; $i -lt $before.Count; $i++) { if ($before[$i] -cne $after[$i]) { throw 'mismatch' } }
        return 'RC_COMPARE/' + $Kind.ToUpperInvariant() + '_PASS'
    } catch { throw ('RC_COMPARE/' + $Kind.ToUpperInvariant() + '_REJECTED') }
}
