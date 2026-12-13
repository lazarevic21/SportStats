$ErrorActionPreference='Stop'
$checks=0
function Check($value) { if (!$value) {throw "Backup role offline check $script:checks failed"};$script:checks++ }
$proposal=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Propose-BackupRole.sql'))
$contract=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'BackupRole-Contract.sql'))
$verification=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'ReadOnly-BackupRoleState.sql'))
$eligibility=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'ReadOnly-BackupRoleEligibility.sql'))
foreach ($token in @('LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE','NOREPLICATION NOBYPASSRLS NOINHERIT CONNECTION LIMIT 1','pg_try_advisory_xact_lock(72910102918)','IF NOT EXISTS (SELECT 1 FROM pg_roles',"\set backup_role_require_reads false","\set backup_role_require_reads true",'GRANT CONNECT ON DATABASE sportstats_test TO sportstats_backup;','GRANT USAGE ON SCHEMA platform, football, public TO sportstats_backup;','GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO sportstats_backup;')) {Check $proposal.Contains($token)}
Check ([regex]::Matches($proposal,'(?m)^BEGIN;').Count -eq 1)
Check ([regex]::Matches($proposal,'(?m)^COMMIT;').Count -eq 1)
Check ($proposal.IndexOf('BackupRole-Contract.sql') -lt $proposal.IndexOf('GRANT CONNECT'))
Check ($proposal.LastIndexOf('BackupRole-Contract.sql') -gt $proposal.IndexOf('GRANT EXECUTE') -and $proposal.LastIndexOf('BackupRole-Contract.sql') -lt $proposal.IndexOf('COMMIT;'))
Check ([regex]::Matches($proposal,'(?m)^GRANT ').Count -eq 4)
$tableList=[regex]::Match($proposal,'(?s)GRANT SELECT ON TABLE (.*?) TO sportstats_backup;').Groups[1].Value
$tables=@($tableList -split ',' | ForEach-Object {$_.Trim()})
$expected=@('platform."__EFMigrationsHistory"','platform.sports','platform.competitions','platform.competition_external_ids','platform.seasons','platform.season_external_ids','football.teams','football.team_external_ids','football.season_teams','football.standing_snapshots','football.matches','football.standing_rows','football.match_external_ids')
Check ($tables.Count -eq 13)
foreach ($table in $expected) {Check ($tables -ccontains $table)}
foreach ($token in @('NOT rolsuper','NOT rolcreatedb','NOT rolcreaterole','NOT rolreplication','NOT rolbypassrls','NOT rolinherit','rolconnlimit=1','rolvaliduntil IS NULL','pg_auth_members','pg_shdepend','pg_db_role_setting',"'TEMPORARY'","'MAINTAIN'","has_any_column_privilege(subject,item.oid,'SELECT WITH GRANT OPTION')","has_any_column_privilege(subject,item.oid,'INSERT')","has_any_column_privilege(subject,item.oid,'UPDATE')","has_any_column_privilege(subject,item.oid,'REFERENCES')",'pg_default_acl','pg_parameter_acl','pg_largeobject_metadata','relrowsecurity','relforcerowsecurity',"has_sequence_privilege(subject,item.oid,'USAGE')","has_sequence_privilege(subject,item.oid,'UPDATE')",'WITH GRANT OPTION')) {Check $contract.Contains($token)}
foreach ($sql in @($proposal,$verification,$eligibility)) {
    foreach ($token in @("current_database()<>'sportstats_test'", "current_setting('server_version_num')::int<>180006", "current_setting('server_encoding')<>'UTF8'",'7695811824955025708',"inet_server_port() IS DISTINCT FROM 5432",'SET LOCAL search_path = pg_catalog;',"SET LOCAL lock_timeout = '5s';", "SET LOCAL statement_timeout = '60s';",'\set ON_ERROR_STOP on','\set VERBOSITY sqlstate','\set SHOW_CONTEXT never')) {Check $sql.Contains($token)}
}
foreach ($sql in @($contract,$verification,$eligibility)) {Check ($sql -notmatch '(?im)^\s*(CREATE|ALTER|DROP|GRANT|REVOKE|INSERT|UPDATE|DELETE|COMMIT)\b')}
foreach ($sql in @($verification,$eligibility)) {Check $sql.Contains('BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;');Check $sql.Contains('ROLLBACK;')}
$code=($proposal -split "`n" | Where-Object {$_ -notmatch '^\s*--'}) -join "`n"
Check ($code -notmatch '(?i)ALTER\s+ROLE|REVOKE|ALTER\s+DEFAULT\s+PRIVILEGES|WITH\s+GRANT\s+OPTION|\bPASSWORD\b|pg_read_all_data|pg_monitor|TO\s+PUBLIC')
Check (($contract+$verification+$eligibility) -notmatch '(?i)FROM\s+(?:pg_catalog\.)?pg_authid\b|rolpassword|subconninfo')
Check $eligibility.Contains("x.grantee=0 AND x.privilege_type='CREATE'")
Check $eligibility.Contains('BACKUP_ROLE_ELIGIBILITY_PASS_ROLE_ABSENT')
Check $verification.Contains('BACKUP_ROLE_OTHER_DATABASE_CONNECT_COUNT=')
Check $verification.Contains('BACKUP_ROLE_STATE_PASS')
# Independent policy fixtures; not a substitute for live PostgreSQL ACL evaluation.
function Test-DatabaseRights([bool]$PublicTemp,[bool]$EffectiveTemp,[string[]]$Direct=@(),[bool]$PublicCreate=$false,[bool]$EffectiveCreate=$false,[bool]$GrantOption=$false) {
 return !($PublicCreate -or $EffectiveCreate -or $GrantOption -or ($EffectiveTemp -and !$PublicTemp) -or @($Direct | Where-Object {$_ -cne 'CONNECT'}).Count)
}
Check (Test-DatabaseRights $true $true) # PUBLIC TEMP alone
Check (Test-DatabaseRights $true $true @('CONNECT')) # NULL/default ACL has PUBLIC TEMP/CONNECT
Check (Test-DatabaseRights $false $false) # Explicit ACL may revoke PUBLIC TEMP
Check (!(Test-DatabaseRights $false $true)) # Effective TEMP must have PUBLIC source
foreach ($publicTemp in @($false,$true)) {
 Check (!(Test-DatabaseRights $publicTemp $true @('TEMPORARY'))) # Direct TEMP always rejected
 Check (!(Test-DatabaseRights $publicTemp $true @('CONNECT','TEMPORARY')))
 Check (!(Test-DatabaseRights $publicTemp $true @() $true)) # PUBLIC CREATE
 Check (!(Test-DatabaseRights $publicTemp $true @() $false $true)) # Effective CREATE
 Check (!(Test-DatabaseRights $publicTemp $true @() $false $false $true)) # Delegation
}
foreach ($token in @("OR (has_database_privilege(subject,current_database(),'TEMPORARY')", "aclexplode(COALESCE(d.datacl,acldefault('d',d.datdba)))", "x.grantee=0 AND x.privilege_type='TEMPORARY' AND NOT x.is_grantable", "x.grantee=subject AND (d.datname<>current_database() OR x.privilege_type<>'CONNECT' OR x.is_grantable)")) {Check $contract.Contains($token)}
# Freeze the unrelated reviewed role/inventory and schema/relation/column/default
# assertions. Whitespace is ignored; any policy change requires explicit review.
function Get-NormalizedSha256([string]$Text) {
 $algorithm=[Security.Cryptography.SHA256]::Create()
 try {return ([BitConverter]::ToString($algorithm.ComputeHash([Text.Encoding]::UTF8.GetBytes(($Text -replace '\s+',' ').Trim())))).Replace('-','').ToLowerInvariant()}
 finally {$algorithm.Dispose()}
}
Check ((Get-NormalizedSha256 $contract.Substring(0,$contract.IndexOf(' -- PUBLIC privileges are additive.'))) -ceq '0648b5bf7136cb3b526ee8dff628cb2536127c0c8b6fd12c93281096d2d5c50b')
Check ((Get-NormalizedSha256 $contract.Substring($contract.IndexOf(' FOR item IN SELECT oid,nspname'))) -ceq '7880fb55b8b3a8e08bfd7a187395a519aded5f618e0cd4446941817c9ee9a606')
Write-Output "PASS: $checks offline backup-role preparation checks; SQL structure only, no native tools or connections."
