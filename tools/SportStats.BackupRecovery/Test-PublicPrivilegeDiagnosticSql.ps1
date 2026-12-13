[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
# Offline source/fixture checks only: this does not parse or execute PostgreSQL SQL.
$sql=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ReadOnly-PublicPrivilegeDiagnostic.sql') -Raw
$baseline=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ReadOnly-BackupRoleEligibility.sql') -Raw
function Assert([bool]$Condition,[string]$Name) {if (!$Condition) {throw ('SQL_OFFLINE_TEST_FAILED: '+$Name)}}
function Normalize([string]$Text) {return (($Text -replace '\s+',' ').Trim())}
$blocks=[regex]::Matches($sql,'(?s)WITH conflicts AS \((.*?)\)\s*(?:SELECT count\(\*\)|, output AS)')
Assert ($blocks.Count -eq 2) 'two conflict queries'
Assert ((Normalize $blocks[0].Groups[1].Value) -ceq (Normalize $blocks[1].Groups[1].Value)) 'count/output snapshot predicate parity'
$predicates=@(
 "WHERE d.datname=current_database() AND x.grantee=0 AND x.privilege_type='CREATE'",
 "WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND x.grantee=0 AND x.privilege_type='CREATE'",
 "WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND x.grantee=0 AND (x.is_grantable OR x.privilege_type IN ('INSERT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER','MAINTAIN','USAGE'))",
 "WHERE left(n.nspname,3)<>'pg_' AND n.nspname<>'information_schema' AND x.grantee=0 AND (x.is_grantable OR x.privilege_type IN ('INSERT','UPDATE','REFERENCES'))"
)
foreach ($predicate in $predicates) {
 Assert ((Normalize $baseline).Contains($predicate)) 'baseline predicate correspondence'
 Assert ((Normalize $blocks[0].Groups[1].Value).Contains($predicate)) 'diagnostic predicate correspondence'
}
foreach ($fragment in @("aclexplode(COALESCE(d.datacl,acldefault('d',d.datdba)))","aclexplode(COALESCE(n.nspacl,acldefault('n',n.nspowner)))",'aclexplode(c.relacl)','aclexplode(a.attacl)')) {
 Assert ($baseline.Contains($fragment) -and $blocks[0].Value.Contains($fragment)) 'ACL source/default parity'
}
Assert ($sql.Contains('BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;')) 'read-only snapshot'
foreach ($pin in @("current_database()<>'sportstats_test'","current_user<>'postgres'","session_user<>'postgres'","::int<>180006","server_encoding')<>'UTF8'","'127.0.0.1'::inet",'IS DISTINCT FROM 5432',"<>'7695811824955025708'",'rolsuper')) {Assert ($sql.Contains($pin)) 'target pin'}
foreach ($limit in @("lock_timeout = '5s'","statement_timeout = '60s'","idle_in_transaction_session_timeout = '15s'",'LIMIT 1001','conflict_count>1000',"ERRCODE='P2903'")) {Assert ($sql.Contains($limit)) 'bounded execution'}
$code=$sql -replace '(?m)^--.*$',''
Assert ($code -notmatch '(?i)\b(GRANT|REVOKE|CREATE|ALTER|DROP|INSERT|UPDATE|DELETE|TRUNCATE|COPY|CALL)\s+(TABLE|ROLE|DATABASE|SCHEMA|INTO|FROM|USER)\b') 'no state mutation statements'
Assert ($sql.IndexOf('ROLLBACK;') -lt $sql.LastIndexOf("SELECT 'PUBLIC_PRIVILEGE_DIAGNOSTIC_COMPLETE';")) 'completion after rollback'
Assert ($sql -notmatch '(?i)attisdropped|attnum\s*>|relkind\s*=') 'no extra baseline filters'
# Independent truth-table fixtures model intended scope, not PostgreSQL ACL evaluation.
function Test-Fixture([string]$Category,[string]$Privilege,[bool]$Grantable=$false,[int]$Grantee=0,[string]$Schema='app') {
 if ($Grantee -ne 0) {return $false}
 if ($Category -ne 'DATABASE' -and ($Schema.StartsWith('pg_') -or $Schema -ceq 'information_schema')) {return $false}
 switch ($Category) {
  DATABASE {return $Privilege -ceq 'CREATE'}
  SCHEMA {return $Privilege -ceq 'CREATE'}
  RELATION {return $Grantable -or $Privilege -cin @('INSERT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER','MAINTAIN','USAGE')}
  COLUMN {return $Grantable -or $Privilege -cin @('INSERT','UPDATE','REFERENCES')}
 }
 return $false
}
Assert (Test-Fixture DATABASE CREATE) 'PUBLIC CREATE rejected'
Assert (!(Test-Fixture DATABASE TEMPORARY)) 'PUBLIC TEMPORARY alone accepted'
# PostgreSQL acldefault(database) grants PUBLIC CONNECT and TEMPORARY.
foreach ($p in @('CONNECT','TEMPORARY')) {Assert (!(Test-Fixture DATABASE $p)) 'NULL/default database ACL PUBLIC rights accepted'}
foreach ($case in @(@('DATABASE','CREATE'),@('SCHEMA','CREATE'),@('RELATION','UPDATE'),@('COLUMN','INSERT'))) {
 Assert ((Test-Fixture $case[0] $case[1]) -or (Test-Fixture DATABASE TEMPORARY)) 'TEMPORARY does not mask prohibited privileges'
}
Assert (!(Test-Fixture DATABASE CONNECT $true)) 'database CONNECT grant option excluded'
Assert (Test-Fixture SCHEMA CREATE) 'schema positive'
Assert (!(Test-Fixture SCHEMA USAGE $true)) 'schema USAGE grant option excluded'
foreach ($p in @('INSERT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER','MAINTAIN','USAGE')) {Assert (Test-Fixture RELATION $p) 'relation positive'}
Assert (!(Test-Fixture RELATION SELECT)) 'relation read allowed'
Assert (Test-Fixture RELATION SELECT $true) 'relation read grant option rejected'
foreach ($p in @('INSERT','UPDATE','REFERENCES')) {Assert (Test-Fixture COLUMN $p) 'column positive'}
Assert (!(Test-Fixture COLUMN SELECT)) 'column read allowed'
Assert (Test-Fixture COLUMN SELECT $true) 'column read grant option rejected'
foreach ($category in @('DATABASE','SCHEMA','RELATION','COLUMN')) {Assert (!(Test-Fixture $category CREATE $true 123)) 'non-PUBLIC excluded'}
foreach ($category in @('SCHEMA','RELATION','COLUMN')) {
 foreach ($schema in @('pg_catalog','pg_temp_1','information_schema')) {Assert (!(Test-Fixture $category UPDATE $true 0 $schema)) 'system schema excluded'}
}
# Pair accepted TEMP with every prohibited relation/column case and delegation.
foreach ($category in @('RELATION','COLUMN')) {
 $writes=if ($category -ceq 'RELATION') {@('INSERT','UPDATE','DELETE','TRUNCATE','REFERENCES','TRIGGER','MAINTAIN','USAGE')} else {@('INSERT','UPDATE','REFERENCES')}
 foreach ($p in $writes) {Assert ((Test-Fixture DATABASE TEMPORARY) -or (Test-Fixture $category $p)) 'TEMP plus write rejected'}
 Assert ((Test-Fixture DATABASE TEMPORARY) -or (Test-Fixture $category SELECT $true)) 'TEMP plus delegation rejected'
}
Write-Output 'PUBLIC_DIAGNOSTIC_SQL_OFFLINE_TESTS_PASS'
