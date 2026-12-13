$ErrorActionPreference = 'Stop'
$generator = Join-Path $PSScriptRoot 'New-RecoveryPlan.ps1'
$testDirectory = Join-Path ([IO.Path]::GetTempPath()) ('sportstats-recovery-plan-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $testDirectory
$checks = 0
function Assert-True($value) { if (!$value) { throw "Offline recovery plan assertion failed after $script:checks checks." }; $script:checks++ }
function Must-Reject([hashtable]$parameters) {
    $rejected = $false
    try { & $generator @parameters | Out-Null } catch { $rejected = $true }
    Assert-True $rejected
}
# Native tool sentinels. Any attempted execution by the generator fails this suite.
function docker { throw 'Forbidden Docker invocation.' }
function pg_dump { throw 'Forbidden database invocation.' }
function pg_restore { throw 'Forbidden archive invocation.' }
try {
    $parameters = @{ BackupDirectory=$testDirectory; BackupRole='sportstats_backup'; Image=('postgres:18.6@sha256:' + ('a' * 64)); RunId=('b' * 32) }
    $json = & $generator @parameters
    $plan = $json | ConvertFrom-Json
    Assert-True ($plan.Mode -ceq 'OFFLINE_REVIEW_ONLY_NOT_EXECUTABLE')
    Assert-True ($plan.Target -ceq '127.0.0.1:5432/sportstats_test')
    Assert-True ($plan.Commands.Count -eq 3)
    Assert-True ((& $generator @parameters) -ceq $json)
    Assert-True (!(Test-Path -LiteralPath $plan.Archive))
    $dump = @($plan.Commands[0].Arguments)
    foreach ($required in @('--host=127.0.0.1','--port=5432','--dbname=sportstats_test','--username=sportstats_backup','--password','--format=custom','--lock-wait-timeout=5s')) { Assert-True ($dump -ccontains $required) }
    Assert-True ($plan.Commands[1].Arguments[0] -ceq '--list')
    $create = @($plan.Commands[2].Arguments)
    . (Join-Path $PSScriptRoot 'RecoveryProcess.ps1')
    $supervisedPlan=New-OwnedRecoveryContainer -RunId $parameters.RunId -Image $parameters.Image -PlanOnly
    Assert-True (($create -join [char]0) -ceq ($supervisedPlan.NativeArguments -join [char]0))
    foreach ($required in @('none','--pull=never','--read-only','--tmpfs','/var/lib/postgresql:rw,nosuid,nodev,size=2g','/recovery:rw,nosuid,nodev,noexec,size=1g',('sportstats.recovery-owner=' + ('b' * 32)),'sportstats.purpose=phase29i-recovery','listen_addresses=','unix_socket_directories=/var/run/postgresql','POSTGRES_HOST_AUTH_METHOD=trust')) { Assert-True ($create -ccontains $required) }
    foreach ($forbidden in @('--publish','-p','--volume','-v','--mount','--privileged','--network=host','--no-owner','--no-acl','--clean','--create','PGPASSWORD')) { Assert-True (!($create -ccontains $forbidden) -and !($dump -ccontains $forbidden)) }
    foreach ($command in $plan.Commands) { Assert-True ($command.TimeoutSeconds -gt 0 -and $command.TimeoutSeconds -le 900 -and $command.RequiresApproval.Length -gt 0) }
    foreach ($pair in @(@('RunId','../bad'),@('BackupRole','postgres;bad'),@('Image','postgres:18'),@('Image',('postgres:18.6@sha256:' + ('A' * 64))),@('BackupDirectory','relative'),@('BackupDirectory','\\server\share'),@('BackupDirectory','C:\'),@('BackupDirectory',(Join-Path $PSScriptRoot '../..')), @('BackupDirectory',($testDirectory + '\missing')))) {
        $bad = $parameters.Clone(); $bad[$pair[0]] = $pair[1]; Must-Reject $bad
    }
    [IO.File]::WriteAllText($plan.Archive,'synthetic offline marker, not database contents')
    Must-Reject $parameters
    Remove-Item -LiteralPath $plan.Archive
    # Audit AST command names: the generator may only use this offline allowlist.
    $parseErrors = $null; $tokens = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile($generator,[ref]$tokens,[ref]$parseErrors)
    Assert-True ($parseErrors.Count -eq 0)
    $allowed = @('Join-Path','Test-Path','Get-Item','ConvertTo-Json')
    foreach ($command in $ast.FindAll({ param($node) $node -is [Management.Automation.Language.CommandAst] },$true)) { Assert-True ($allowed -ccontains $command.GetCommandName()) }
    $manifest = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'ReadOnly-RecoveryManifest.sql'))
    foreach ($required in @('BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;',"SET LOCAL row_security = off;",'sha256(convert_to(to_jsonb(t)::text', 'ORDER BY digest COLLATE "C"', 'k.conenforced','pg_largeobject_metadata',"current_setting('server_version_num')::int <> 180006",'ROLLBACK;','sportstats-data-v2',"current_database() NOT IN ('sportstats_test','restore_verify')",'a.atttypid NOT IN',"left(nspname,3)<>'pg_'",'Recovery manifest baseline history mismatch','Recovery manifest unexpected migrated baseline','Recovery manifest duplicate identities')) { Assert-True ($manifest.Contains($required)) }
    # SQL has only catalog reads, data digests, local settings and rollback.
    Assert-True ($manifest -notmatch '(?im)^\s*(INSERT|UPDATE|DELETE|CREATE|ALTER|DROP|GRANT|REVOKE|COMMIT)\b')
    Write-Output "PASS: $checks offline recovery-plan checks; no native tools, database calls or Docker actions."
} finally {
    # Exact synthetic files only; no recursive deletion or external artifact cleanup.
    $markerPath = Join-Path $testDirectory ('sportstats-' + ('b' * 32) + '.dump')
    if (Test-Path -LiteralPath $markerPath) { Remove-Item -LiteralPath $markerPath }
    Remove-Item -LiteralPath $testDirectory
}
