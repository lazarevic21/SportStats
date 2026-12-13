[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
# Offline assertions and independent policy fixtures, not SQL compilation/execution.
$sql=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ReadOnly-HbaAudit.sql') -Raw
$script:checks=0
function Assert([bool]$Condition,[string]$Name) {if (!$Condition) {throw ('HBA_SQL_OFFLINE_TEST_FAILED: '+$Name)}; $script:checks++}
foreach ($pin in @("current_database()<>'sportstats_test'","current_user<>'postgres'","session_user<>'postgres'","::int<>180006","server_encoding')<>'UTF8'","'127.0.0.1'::inet",'IS DISTINCT FROM 5432',"<>'7695811824955025708'",'rolsuper',"rolname='sportstats_backup'")) {Assert ($sql.Contains($pin)) 'target and absent-role pin'}
foreach ($control in @('BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;',"search_path = pg_catalog","lock_timeout = '5s'","statement_timeout = '60s'","idle_in_transaction_session_timeout = '15s'","transaction_read_only')<>'on'","transaction_isolation')<>'repeatable read'")) {Assert ($sql.Contains($control)) 'transaction control'}
Assert ([regex]::Matches($sql,'\bFROM pg_hba_file_rules\b').Count -eq 1) 'one filesystem-backed view invocation'
foreach ($control in @('r AS MATERIALIZED','LIMIT 257','total BETWEEN 1 AND 256','valid IS TRUE','valid IS DISTINCT FROM TRUE','bool_and(COALESCE','count(DISTINCT rule_number)','min(rule_number)=1','count(*)=max(rule_number)','error IS NULL','array_position(database,NULL)','array_position(user_name,NULL)','dense_rank()','ORDER BY sort_group,rule_order')) {Assert ($sql.Contains($control)) 'bounded complete sanitized capture'}
Assert ($sql.IndexOf('ROLLBACK;') -lt $sql.LastIndexOf("SELECT 'HBA_AUDIT_COMPLETE';")) 'completion follows rollback'
$code=$sql -replace '(?m)^--.*$',''
Assert ($code -notmatch '(?i)\b(pg_read_file|pg_reload_conf|pg_write_file|dblink|COPY|GRANT|REVOKE|CREATE|ALTER|DROP|INSERT|UPDATE|DELETE|TRUNCATE)\b') 'no mutation or raw file APIs'
Assert ($sql.Contains("'HBA_INPUT_REJECTED'")) 'invalid collection rejected'
Assert ($sql.Contains("SELECT 3, 0, 'HBA_REVIEW_REQUIRED'")) 'all successful collections require review'
Assert ($sql -notmatch 'HBA_(PASS|READY|ELIGIBLE)') 'no authentication or provisioning certification'
$output=$sql.Substring($sql.IndexOf('), output AS ('))
foreach ($secret in @('file_name','options','error','database[','user_name[')) {Assert (!$output.Contains($secret)) 'no raw sensitive values in output'}
foreach ($fragment in @("database=ARRAY['sportstats_test']","user_name=ARRAY['sportstats_backup']","ARRAY['all']","'^[/+@]'","'sameuser','samerole','samegroup','replication'","address='127.0.0.1' AND netmask='255.255.255.255'","address='::1' AND netmask='ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff'","address='0.0.0.0' AND netmask='0.0.0.0'","address='::' AND netmask='::'","WHEN 'scram-sha-256' THEN 'SCRAM' WHEN 'reject' THEN 'REJECT'")) {Assert ($sql.Contains($fragment)) 'classification source guard'}
# Models express expected observations only. ALL remains ambiguous because the
# server view discards quoting; OTHER does not mean an independently proven denial.
function Classify-Names([string[]]$Names,[string]$Target,[bool]$Database) {
 if ($Names.Count -eq 1 -and $Names[0] -ceq $Target) {return 'TARGET'}
 if ($Names.Count -eq 1 -and $Names[0] -ceq 'all') {return 'ALL'}
 if ($Names.Count -eq 1 -and $Names[0] -cnotmatch '^[/+@]' -and (!$Database -or $Names[0] -cnotin @('sameuser','samerole','samegroup','replication'))) {return 'OTHER'}
 return 'COMPLEX'
}
Assert ((Classify-Names @('sportstats_test') sportstats_test $true) -ceq 'TARGET') 'exact database'
Assert ((Classify-Names @('sportstats_backup') sportstats_backup $false) -ceq 'TARGET') 'exact role'
foreach ($database in @($true,$false)) {
 Assert ((Classify-Names @('all') target $database) -ceq 'ALL') 'possible quoted or unquoted wildcard'
 Assert ((Classify-Names @('other') target $database) -ceq 'OTHER') 'other literal preserved observation'
 foreach ($name in @('/.*','+group','@file')) {Assert ((Classify-Names @($name) target $database) -ceq 'COMPLEX') 'complex matching retained'}
 Assert ((Classify-Names @('target','other') target $database) -ceq 'COMPLEX') 'lists retained'
}
foreach ($name in @('sameuser','samerole','samegroup','replication')) {Assert ((Classify-Names @($name) target $true) -ceq 'COMPLEX') 'special database ambiguity retained'}
# Independent complete-capture truth table: never drop a bad row from the result.
function Test-Capture([object[]]$Rows) {
 if ($Rows.Count -lt 1 -or $Rows.Count -gt 256) {return $false}
 $ordered=@($Rows | Sort-Object Number)
 for ($i=0;$i -lt $ordered.Count;$i++) {
  if ($ordered[$i].Number -ne $i+1 -or !$ordered[$i].Metadata -or $ordered[$i].Error) {return $false}
 }
 return $true
}
$good=@(1..256 | ForEach-Object {[pscustomobject]@{Number=$_;Metadata=$true;Error=$false}})
Assert (Test-Capture $good) '256 rules allowed'
Assert (!(Test-Capture @())) 'empty input fails closed'
Assert (!(Test-Capture ($good+@([pscustomobject]@{Number=257;Metadata=$true;Error=$false})))) 'overflow fails closed'
Assert (!(Test-Capture @([pscustomobject]@{Number=1;Metadata=$true;Error=$true}))) 'parse error fails closed'
Assert (!(Test-Capture @([pscustomobject]@{Number=1;Metadata=$false;Error=$false}))) 'missing metadata fails closed'
Assert (!(Test-Capture @($good[0],$good[0]))) 'duplicate order fails closed'
Assert (!(Test-Capture @($good[1]))) 'missing first rule fails closed'
Write-Output ('HBA_SQL_OFFLINE_TESTS_PASS|'+$script:checks)
