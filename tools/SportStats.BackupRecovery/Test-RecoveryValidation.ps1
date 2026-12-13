$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'RecoveryValidation.ps1')
$checks=0
function Check($condition) { if (!$condition) { throw "Recovery validation check $script:checks failed" }; $script:checks++ }
function Reject([scriptblock]$action) { $failed=$false; try { & $action | Out-Null } catch { $failed=$true }; Check $failed }
$temporary=Join-Path ([IO.Path]::GetTempPath()) ('sportstats-recovery-validation-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $temporary
$source=Join-Path $temporary 'source.jsonl'; $restored=Join-Path $temporary 'restored.jsonl'
function Write-Records([string]$path,$records) {
    $lines=@($records | ForEach-Object { ConvertTo-Json -InputObject $_ -Depth 30 -Compress })
    [IO.File]::WriteAllLines($path,[string[]]$lines,[Text.UTF8Encoding]::new($false))
}
function Make-Record([string]$kind,[string]$key,$value) { [pscustomobject]@{kind=$kind;key=$key;value=$value} }
try {
    $capacity=@{DatabaseBytes=67108864L;RowCount=1000L;BackupFreeBytes=17179869184L;DataTmpfsBytes=2147483648L;RecoveryTmpfsBytes=1073741824L;ContainerMemoryBytes=6442450944L;DockerAvailableMemoryBytes=8589934592L}
    Check ((Get-RecoveryCapacityAssessment @capacity).Code -ceq 'RC_CAPACITY/PASS')
    foreach ($key in @('BackupFreeBytes','DataTmpfsBytes','RecoveryTmpfsBytes','ContainerMemoryBytes','DockerAvailableMemoryBytes','DatabaseBytes')) { $bad=$capacity.Clone();$bad[$key]=0L; Reject { Get-RecoveryCapacityAssessment @bad } }
    $bad=$capacity.Clone();$bad.RowCount=-1;Reject {Get-RecoveryCapacityAssessment @bad}
    $bad=$capacity.Clone();$bad.DatabaseBytes=[long]::MaxValue;Reject {Get-RecoveryCapacityAssessment @bad}
    $bad=$capacity.Clone();$bad.ReserveBytes=1;Reject {Get-RecoveryCapacityAssessment @bad}
    Check ((Assert-RecoveryObservedArtifacts -ArchiveBytes 1000 -ManifestBytes 1000 -SchemaBytes 1000 -RecoveryTmpfsBytes 1073741824 -BackupRemainingBytes 4294967296) -ceq 'RC_CAPACITY/OBSERVED_PASS')
    Reject { Assert-RecoveryObservedArtifacts -ArchiveBytes 0 -ManifestBytes 1 -SchemaBytes 1 -RecoveryTmpfsBytes 1073741824 -BackupRemainingBytes 4294967296 }
    Reject { Assert-RecoveryObservedArtifacts -ArchiveBytes 1073741824 -ManifestBytes 1000 -SchemaBytes 1000 -RecoveryTmpfsBytes 1073741824 -BackupRemainingBytes 4294967296 }
    Reject { Assert-RecoveryObservedArtifacts -ArchiveBytes 1000 -ManifestBytes 1000 -SchemaBytes 1000 -RecoveryTmpfsBytes 1073741824 -BackupRemainingBytes 1 }
    $image=[pscustomobject]@{Id=('sha256:'+('a'*64));Os='linux';Architecture='amd64';RepoDigests=@('postgres@sha256:'+('b'*64));Config=[pscustomobject]@{Entrypoint=@('docker-entrypoint.sh');Cmd=@('postgres');Volumes=[pscustomobject]@{'/var/lib/postgresql'=[pscustomobject]@{}};Env=@('PGDATA=/var/lib/postgresql/18/docker','PG_MAJOR=18','PG_VERSION=18.6-1.pgdg13+1')}}
    $reference='postgres:18.6@sha256:'+('b'*64)
    Check ((Assert-RecoveryImageMetadata -Inspection $image -ReviewedImage $reference -Architecture amd64) -ceq 'RC_IMAGE/METADATA_PASS_RUNTIME_NOT_VERIFIED')
    foreach ($pair in @(@('Os','windows'),@('Architecture','arm64'),@('RepoDigests',@('postgres@sha256:'+('c'*64))))) {
        $bad=ConvertFrom-Json (ConvertTo-Json $image -Depth 20);$bad.($pair[0])=$pair[1]
        Reject { Assert-RecoveryImageMetadata -Inspection $bad -ReviewedImage $reference -Architecture amd64 }
    }
    $bad=ConvertFrom-Json (ConvertTo-Json $image -Depth 20);$bad.Config.Env+=@('PGOPTIONS=unsafe')
    Reject { Assert-RecoveryImageMetadata -Inspection $bad -ReviewedImage $reference -Architecture amd64 }
    $bad=ConvertFrom-Json (ConvertTo-Json $image -Depth 20);$bad.Config.Volumes=[pscustomobject]@{'/host'=[pscustomobject]@{}}
    Reject { Assert-RecoveryImageMetadata -Inspection $bad -ReviewedImage $reference -Architecture amd64 }
    $bad=ConvertFrom-Json (ConvertTo-Json $image -Depth 20);$bad.Config.Entrypoint=@('sh')
    Reject { Assert-RecoveryImageMetadata -Inspection $bad -ReviewedImage $reference -Architecture amd64 }
    Reject { Assert-RecoveryImageMetadata -Inspection $image -ReviewedImage postgres:18 -Architecture amd64 }
    Reject { Assert-RecoveryJsonUniqueProperties '{"kind":"record","\u006bind":"record"}' }
    Assert-RecoveryJsonUniqueProperties '{"key":"text with \"escaped\": braces {}","value":{"k":1},"other":{"k":2}}';$checks++
    $format='sportstats-data-v2'
    $records=@((Make-Record header format $format))
    foreach ($section in @('counts','rows','columns','indexes','constraints','sequences')) { $records+=Make-Record section $section $true }
    foreach ($table in @('platform.__EFMigrationsHistory','platform.competition_external_ids','platform.season_external_ids','football.team_external_ids','football.match_external_ids')) { $records+=Make-Record record ('counts/'+$table) '1';$records+=Make-Record record ('rows/'+$table+'/'+('a'*64)) $true }
    $records+=Make-Record record 'columns/platform.__EFMigrationsHistory/1' ([pscustomobject]@{name='MigrationId';type='varchar(150)'})
    $records+=Make-Record record 'indexes/platform.PK___EFMigrationsHistory' ([pscustomobject]@{valid=$true})
    $records+=Make-Record record 'constraints/platform.__EFMigrationsHistory/PK' ([pscustomobject]@{enforced=$true})
    $records+=Make-Record end format $format
    Write-Records $source $records;Write-Records $restored $records
    Check ((Compare-RecoveryJsonManifest $source $restored data) -ceq 'RC_COMPARE/DATA_PASS')
    Reject { Compare-RecoveryJsonManifest $source $source data }
    $changed=@($records | ForEach-Object { if ($_.key -ceq 'counts/platform.competition_external_ids') {Make-Record record $_.key '2'} else {$_} })
    Write-Records $restored $changed;Reject {Compare-RecoveryJsonManifest $source $restored data}
    Write-Records $restored @($records[0..($records.Count-2)]);Reject {Compare-RecoveryJsonManifest $source $restored data}
    $missing=@($records | Where-Object {!($_.kind -ceq 'section' -and $_.key -ceq 'indexes')});Write-Records $restored $missing;Reject {Compare-RecoveryJsonManifest $source $restored data}
    $duplicate=@($records[0..($records.Count-2)])+@((Make-Record record 'counts/platform.competition_external_ids' '1'),$records[-1]);Write-Records $restored $duplicate;Reject {Compare-RecoveryJsonManifest $source $restored data}
    $extra=@($records)+@($records[-1]);Write-Records $restored $extra;Reject {Compare-RecoveryJsonManifest $source $restored data}
    [IO.File]::WriteAllText($restored,'not-json');Reject {Compare-RecoveryJsonManifest $source $restored data}
    Write-Records $restored $records
    $text=[IO.File]::ReadAllText($restored).Replace("`r`n","`n")
    [IO.File]::WriteAllText($restored,$text,[Text.UTF8Encoding]::new($false))
    Check ((Compare-RecoveryJsonManifest $source $restored data) -ceq 'RC_COMPARE/DATA_PASS')
    Reject {Compare-RecoveryJsonManifest $source (Join-Path $PSScriptRoot 'ReadOnly-RecoveryManifest.sql') data}
    $prerequisites=@((Make-Record header format 'sportstats-prerequisites-v1'))
    foreach ($section in @('database','capacity','extension','collation','relation')) {$prerequisites+=Make-Record section $section $true}
    $prerequisites+=Make-Record record 'database/<database>' ([pscustomobject]@{owner='sportstats_owner';provider='c';collate='C'})
    $prerequisites+=Make-Record record 'capacity/database-bytes' '1000'
    $prerequisites+=Make-Record record 'extension/plpgsql' ([pscustomobject]@{version='1.0'})
    $prerequisites+=Make-Record record 'collation/pg_catalog.default' ([pscustomobject]@{provider='d'})
    foreach ($table in @('platform.__EFMigrationsHistory','platform.competition_external_ids','platform.season_external_ids','football.team_external_ids','football.match_external_ids')) {$prerequisites+=Make-Record record ('relation/'+$table) ([pscustomobject]@{owner='sportstats_owner';rls=$false})}
    $prerequisites+=Make-Record end format 'sportstats-prerequisites-v1'
    Write-Records $source $prerequisites;Write-Records $restored $prerequisites
    Check ((Compare-RecoveryJsonManifest $source $restored prerequisites) -ceq 'RC_COMPARE/PREREQUISITES_PASS')
    $changed=@($prerequisites | ForEach-Object {if ($_.key -ceq 'capacity/database-bytes') {Make-Record record $_.key '2000'} else {$_}})
    Write-Records $restored $changed;Check ((Compare-RecoveryJsonManifest $source $restored prerequisites) -ceq 'RC_COMPARE/PREREQUISITES_PASS')
    $changed=@($prerequisites | ForEach-Object {if ($_.key -ceq 'database/<database>') {Make-Record record $_.key ([pscustomobject]@{owner='sportstats_owner';provider='c';collate='other'})} else {$_}})
    Write-Records $restored $changed;Reject {Compare-RecoveryJsonManifest $source $restored prerequisites}
    $changed=@($prerequisites | Where-Object {$_.key -cne 'extension/plpgsql'});Write-Records $restored $changed;Reject {Compare-RecoveryJsonManifest $source $restored prerequisites}
    $security=@((Make-Record header format 'sportstats-security-v1'))
    foreach ($section in @('schemas','acl','default-acl','roles','memberships','columns','constraints','indexes','sequences','triggers')) {$security+=Make-Record section $section $true}
    foreach ($schema in @('platform','football','public')) {$security+=Make-Record record ('schemas/'+$schema) ([pscustomobject]@{owner='sportstats_owner'})}
    $security+=Make-Record record 'acl/database/<database>' @([pscustomobject]@{grantee='sportstats_owner';grantable=$false})
    $security+=Make-Record record 'roles/sportstats_owner' ([pscustomobject]@{superuser=$false})
    $security+=Make-Record record 'columns/platform.__EFMigrationsHistory/1' ([pscustomobject]@{name='MigrationId'})
    $security+=Make-Record record 'constraints/platform.__EFMigrationsHistory/PK' ([pscustomobject]@{enforced=$true})
    $security+=Make-Record record 'indexes/platform.PK___EFMigrationsHistory' ([pscustomobject]@{valid=$true})
    $security+=Make-Record record 'triggers/platform.example' ([pscustomobject]@{definition='internal_fk_a';enabled='O'})
    $security+=Make-Record record 'triggers/platform.example' ([pscustomobject]@{definition='internal_fk_b';enabled='O'})
    $security+=Make-Record end format 'sportstats-security-v1'
    Write-Records $source $security;Write-Records $restored $security
    Check ((Compare-RecoveryJsonManifest $source $restored security) -ceq 'RC_COMPARE/SECURITY_PASS')
    $changed=@($security | ForEach-Object {if ($_.key -ceq 'acl/database/<database>') {Make-Record record $_.key @([pscustomobject]@{grantable=$true;grantee='sportstats_owner'})} else {$_}})
    Write-Records $restored $changed;Reject {Compare-RecoveryJsonManifest $source $restored security}
    $changed=@($security | ForEach-Object {if ($_.key -ceq 'schemas/platform') {Make-Record record $_.key ([pscustomobject]@{owner='other_owner'})} else {$_}})
    Write-Records $restored $changed;Reject {Compare-RecoveryJsonManifest $source $restored security}
    Write-Records $restored @($security | Where-Object {$_.key -cne 'triggers'});Reject {Compare-RecoveryJsonManifest $source $restored security}
    Check ((ConvertTo-RecoveryCanonicalJson ([pscustomobject]@{b=2;a=1})) -ceq (ConvertTo-RecoveryCanonicalJson ([pscustomobject]@{a=1;b=2})))
    Check ((ConvertTo-RecoveryCanonicalJson ([pscustomobject]@{definition="a`r`nb"})) -cne (ConvertTo-RecoveryCanonicalJson ([pscustomobject]@{definition="a`nb"})))
    [IO.File]::WriteAllText($restored,([IO.File]::ReadAllText($source)),[Text.Encoding]::Unicode)
    Reject {Compare-RecoveryJsonManifest $source $restored security}
    [IO.File]::WriteAllBytes($restored,[byte[]]@(255,255,255))
    Reject {Compare-RecoveryJsonManifest $source $restored security}
    foreach ($file in @('ReadOnly-BackupPrivileges.sql','ReadOnly-RecoveryPrerequisites.sql','ReadOnly-RecoverySecurity.sql','ReadOnly-RecoveryManifest.sql')) {
        $sql=[IO.File]::ReadAllText((Join-Path $PSScriptRoot $file))
        foreach ($required in @('BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;','SET LOCAL search_path = pg_catalog;','\set VERBOSITY sqlstate','\set SHOW_CONTEXT never',":'expected_system_identifier'",":'expected_role'",'ROLLBACK;')) {Check $sql.Contains($required)}
        Check ($sql -notmatch '(?im)^\s*(INSERT|UPDATE|DELETE|CREATE|ALTER|DROP|GRANT|REVOKE|COMMIT)\b')
        $sqlCode=($sql -split "`n" | Where-Object {$_ -notmatch '^\s*--'}) -join "`n"
        Check ($sqlCode -notmatch '(?i)rolpassword|pg_authid|subconninfo|srvoptions|usermapping')
    }
    Write-Output "PASS: $checks offline recovery-validation checks; synthetic evidence only, no database or Docker actions."
} finally {
    foreach ($file in @($source,$restored)) { if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file } }
    Remove-Item -LiteralPath $temporary
}
