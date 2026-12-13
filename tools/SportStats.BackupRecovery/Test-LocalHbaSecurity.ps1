param([string]$ToolRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
# Repository definitions only. All observations below are synthetic in-memory fixtures.
foreach($name in @('HbaOsReview.ps1','LocalHbaVerification.ps1','LocalHbaWindowsVerification.ps1')) {
    . ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $ToolRoot $name))))
}
$script:checks=0
function Check($ok){if(!$ok){throw 'SYNTHETIC_TEST_FAILED'};$script:checks++}
function Rejected([scriptblock]$Action){$rejected=$false;try{$null=& $Action}catch{$rejected=$true};Check $rejected}
$policy=@'
host sportstats_test sportstats_backup 127.0.0.1/32 scram-sha-256
host all sportstats_backup 0.0.0.0/0 reject
host all sportstats_backup ::/0 reject
host replication sportstats_backup 0.0.0.0/0 reject
host replication sportstats_backup ::/0 reject
local all sportstats_backup reject
local replication sportstats_backup reject
'@
Check ((Test-LocalHbaPolicy $policy) -ceq 'PASS')
Check ((Test-LocalHbaPolicy ($policy+(("`nhost all all 127.0.0.1/32 reject")*249))) -ceq 'PASS')
Check ((Test-LocalHbaPolicy ($policy+(("`nhost all all 127.0.0.1/32 reject")*250))) -ceq 'UNRESOLVED')
Check ((Test-LocalHbaPolicy ("# fixture`n"+$policy+"`nhost all all 127.0.0.1/32 scram-sha-256")) -ceq 'PASS')
# Backslash continuation applies even inside comments, before HBA tokenization.
# A continued IPv4 reject can swallow the IPv6 reject and expose a trailing allow.
foreach($newline in @("`n","`r`n")) {
    $continued=$policy.Replace('host all sportstats_backup 0.0.0.0/0 reject','host all sportstats_backup 0.0.0.0/0 reject # \')
    $continued=($continued -replace '\r?\n',$newline)+$newline+'host all all ::/0 trust'
    Check ((Test-LocalHbaPolicy $continued) -ceq 'UNRESOLVED')
    Check ((Test-LocalHbaPolicy ('# continued comment \'+$newline+($policy -replace '\r?\n',$newline))) -ceq 'UNRESOLVED')
}
# Each supported trailing transport/database path remains behind the prefix.
foreach($tail in @('host all all 0.0.0.0/0 trust','host all all ::/0 trust','local all all trust','local replication all trust','host replication all 0.0.0.0/0 trust','host replication all ::/0 trust','hostssl all all ::/0 trust','hostnogssenc all all 0.0.0.0/0 trust')) {
    Check ((Test-LocalHbaPolicy ($policy+"`n"+$tail)) -ceq 'PASS')
}
foreach($line in @('host all all 0.0.0.0/0 trust','host all all ::/0 scram-sha-256','local all all scram-sha-256','host replication all 127.0.0.1/32 trust','host sportstats_test sportstats_backup 127.0.0.1/32 trust')) {
    Check ((Test-LocalHbaPolicy ($line+"`n"+$policy)) -ceq 'FAIL')
}
foreach($text in @('', 'include private.conf','host all @private 127.0.0.1/32 reject','host "all" all 127.0.0.1/32 reject','host all all private.example reject','host all all 300.0.0.1/32 reject','host all all 127.0.0.1/33 reject',($policy+"`nhost all all 127.0.0.1/32 ldap secret=PRIVATE"),($policy -replace 'local replication sportstats_backup reject',''))) {
    Check ((Test-LocalHbaPolicy $text) -ceq 'UNRESOLVED')
}
foreach($p in @('\\private\share\x','C:relative','C:\fixture\..\x','C:\fixture\NUL','C:\fixture\x:stream','C:\fixture\x.')){Rejected {ConvertTo-LocalHbaPath $p}}
Check ((ConvertTo-LocalHbaPath 'C:/fixture/a.conf') -ceq 'C:\fixture\a.conf')
Check ((ConvertTo-LocalHbaPath 'C:\') -ceq 'C:\')
foreach($text in @("include = 'private.conf'", "include_dir = 'private'", "shared_buffers = 'unterminated", "hba_file = 'C:\private'")){Rejected {Get-LocalHbaSettings $text}}
Check ((Get-LocalHbaSettings "hba_file = 'C:/first'`nhba_file = 'C:/last' # private").hba_file -ceq 'C:/last')
Rejected {Get-LocalHbaStartup '"C:\fixture\postgres.exe" -D "C:\fixture" -c hba_file=private' Process}
Rejected {Get-LocalHbaStartup '"C:\fixture\postgres.exe"' Process}
Check ((Get-LocalHbaStartup '"C:\fixture\pg_ctl.exe" runservice -N fixture -D "C:\fixture" -w' Service).Bootstrap -ceq 'C:\fixture')
function Reset-Fixture {
    $script:config='shared_buffers = 128MB';$script:auto='# synthetic';$script:hba=$policy
    $script:files=@{};$script:inventoryCalls=0;$script:fileCalls=0;$script:aclCalls=0;$script:drift=$false
    $script:aclMode='PASS';$script:inventoryMode='OK';$script:missing=$false
}
$read={param($p)
    $script:fileCalls++
    if($script:missing -and $p.EndsWith('postgresql.auto.conf')){return $null}
    $text=switch($p){
        'C:\fixture\postgresql.conf' {$script:config}
        'C:\fixture\postgresql.auto.conf' {$script:auto}
        'C:\fixture\pg_hba.conf' {$script:hba}
        'C:\fixture\PG_VERSION' {'18'}
        'C:\fixture\postmaster.pid' {"11`nC:\fixture`n1700000000`n5432`n"}
        'C:\fixture\postmaster.opts' {'"C:\fixture\postgres.exe" -D "C:\fixture"'}
        default {if($script:files.ContainsKey($p)){$script:files[$p]}else{throw 'PRIVATE_MISSING_SECRET'}}
    }
    if($script:drift -and $script:fileCalls -gt 6 -and $p.EndsWith('pg_hba.conf')){$text+="`n# PRIVATE_DRIFT_SECRET"}
    [pscustomobject]@{Bytes=[Text.Encoding]::UTF8.GetBytes($text);LinkCount=1}
}
$inventory={
    $script:inventoryCalls++
    if($script:inventoryMode -eq 'ERROR'){throw 'PRIVATE_EXCEPTION_SECRET'}
    $service=[pscustomobject]@{Name='fixture';State='Running';StartName='PRIVATE_IDENTITY_SECRET';ProcessId=11;PathName='"C:\fixture\postgres.exe" -D "C:\fixture"'}
    $main=[pscustomobject]@{ProcessId=11;ParentProcessId=1;CreationDate=[DateTime]'2023-11-14T22:13:20Z';ExecutablePath='C:\fixture\postgres.exe';CommandLine=$service.PathName}
    $listener=[pscustomobject]@{LocalAddress='127.0.0.1';LocalPort=5432;OwningProcess=11;State=2}
    if($script:inventoryMode -eq 'OWNER'){$listener.OwningProcess=99}
    if($script:inventoryMode -eq 'METADATA'){$main.CreationDate=$null}
    if($script:inventoryMode -eq 'METADATA_EXECUTABLE'){$main.ExecutablePath=$null}
    if($script:inventoryMode -eq 'METADATA_BOTH'){$main.CreationDate=$null;$main.ExecutablePath=$null}
    if($script:inventoryMode -eq 'DRIFT' -and $script:inventoryCalls -gt 1){$main.CreationDate=$main.CreationDate.AddSeconds(1)}
    $procs=@($main)
    if($script:inventoryMode -in @('PGCTL','MISSING_PARENT')) {
        $service.ProcessId=10;$service.PathName='"C:\fixture\pg_ctl.exe" runservice -N fixture -D "C:\fixture" -w'
        $main.ParentProcessId=10
        if($script:inventoryMode -eq 'PGCTL') {
            $procs+= [pscustomobject]@{ProcessId=10;ParentProcessId=1;CreationDate=$main.CreationDate.AddSeconds(-1);ExecutablePath='C:\fixture\pg_ctl.exe';CommandLine=$service.PathName}
        }
    }
    [pscustomobject]@{Services=@($service);Processes=$procs;Listeners=@($listener)}
}
$security={param($p)
    $script:aclCalls++
    if(($script:aclMode -eq 'LATE_ERROR' -and $script:fileCalls -gt 6) -or
       ($script:aclMode -eq 'WRITE_THEN_ERROR' -and $script:aclCalls -gt 1)){throw 'PRIVATE_LATE_ACL_SECRET'}
    [pscustomobject]@{OwnerSid=$(if($script:aclMode -eq 'OWNER'){'PRIVATE_SID'}else{'S-1-5-18'});Unsupported=($script:aclMode -eq 'UNSUPPORTED');NullDacl=($script:aclMode -eq 'NULL');Aces=@([pscustomobject]@{Sid=$(if($script:aclMode -in @('WRITE','READ','WRITE_THEN_ERROR')){'S-1-1-0'}else{'S-1-5-18'});Allow=$true;InheritOnly=$false;Unsupported=$false;Rights=$(if($script:aclMode -in @('WRITE','WRITE_THEN_ERROR')){2}else{1})})}
}
function Run { @(Invoke-LocalHbaChecks $inventory $read $security) }
function Protocol($lines){Check (@(ConvertFrom-LocalHbaProtocol $lines).Count -eq 8);Check (($lines -join '|') -notmatch 'PRIVATE|C:|S-1-|postgres.exe')}
Reset-Fixture
$success=Run
Protocol $success
Check (($success -join ',') -ceq 'PASS|SERVICE_LISTENER,PASS|CONFIG_SOURCE,PASS|HBA_POLICY,PASS|FILE_PERMISSIONS,PASS|SOURCE_DRIFT,UNRESOLVED|TARGET_IDENTITY,UNRESOLVED|SERVICE_TRUST,UNRESOLVED|OVERALL')
Reset-Fixture;$script:hba='host all all 0.0.0.0/0 trust';$out=Run;Protocol $out;Check ($out -ccontains 'FAIL|HBA_POLICY');Check ($out -ccontains 'FAIL|OVERALL')
foreach($mode in @('WRITE','READ','NULL','OWNER','UNSUPPORTED')) {
    Reset-Fixture;$script:aclMode=$mode;$out=Run;Protocol $out
    $expected=if($mode -in @('WRITE','READ','NULL')){'FAIL'}else{'UNRESOLVED'}
    Check ($out -ccontains ($expected+'|FILE_PERMISSIONS'))
}
foreach($mode in @('ERROR','OWNER')) {Reset-Fixture;$script:inventoryMode=$mode;$out=Run;Protocol $out;Check ($out -ccontains 'UNRESOLVED|SERVICE_LISTENER')}
Reset-Fixture;$script:inventoryMode='PGCTL';$out=Run;Protocol $out;Check ($out -ccontains 'PASS|SERVICE_LISTENER');Check ($out -ccontains 'PASS|HBA_POLICY')
Reset-Fixture;$script:inventoryMode='MISSING_PARENT';$out=Run;Protocol $out;Check ($out -ccontains 'UNRESOLVED|SERVICE_LISTENER')
foreach($mode in @('FILE','RUNTIME')) {
    Reset-Fixture
    if($mode -eq 'FILE'){$script:drift=$true}else{$script:inventoryMode='DRIFT'}
    $out=Run;Protocol $out;Check ($out -ccontains 'FAIL|SOURCE_DRIFT');Check ($out -ccontains 'UNRESOLVED|HBA_POLICY')
}
Reset-Fixture;$script:drift=$true;$script:aclMode='LATE_ERROR';$out=Run;Protocol $out
Check ($out -ccontains 'FAIL|SOURCE_DRIFT');Check ($out -ccontains 'UNRESOLVED|CONFIG_SOURCE');Check ($out -ccontains 'UNRESOLVED|HBA_POLICY');Check ($out -ccontains 'FAIL|OVERALL')
Reset-Fixture;$script:aclMode='WRITE_THEN_ERROR';$out=Run;Protocol $out
Check ($out -ccontains 'FAIL|FILE_PERMISSIONS');Check ($out -ccontains 'UNRESOLVED|SOURCE_DRIFT');Check ($out -ccontains 'FAIL|OVERALL')
Reset-Fixture;$script:config="include = 'PRIVATE'";$out=Run;Protocol $out;Check ($out -ccontains 'UNRESOLVED|CONFIG_SOURCE')
Reset-Fixture;$script:missing=$true;$out=Run;Protocol $out;Check ($out -ccontains 'UNRESOLVED|CONFIG_SOURCE')
Reset-Fixture;$script:config="hba_file = 'C:/unused/PRIVATE'";$script:auto="hba_file = 'C:/selected/hba.conf'";$script:files['C:\selected\hba.conf']=$policy
$out=Run;Protocol $out;Check ($out -ccontains 'PASS|HBA_POLICY')
Reset-Fixture;$script:auto="data_directory = 'C:/elsewhere'";$out=Run;Protocol $out;Check ($out -ccontains 'UNRESOLVED|CONFIG_SOURCE')
# Relocating storage does not relocate the default HBA from the -D config directory.
Reset-Fixture;$script:config="data_directory = 'C:/storage'"
$script:files['C:\storage\postgresql.auto.conf']='# synthetic'
$script:files['C:\storage\PG_VERSION']='18'
$script:files['C:\storage\postmaster.pid']="11`nC:\storage`n1700000000`n5432`n"
$script:files['C:\storage\postmaster.opts']='"C:\fixture\postgres.exe" -D "C:\fixture"'
$out=Run;Protocol $out;Check ($out -ccontains 'PASS|CONFIG_SOURCE');Check ($out -ccontains 'PASS|HBA_POLICY')
foreach($bad in @(@('PRIVATE_EXCEPTION'),@($success+@('PRIVATE_EXTRA')), @($success[1..7]), @($success -replace 'UNRESOLVED\|OVERALL','PASS|OVERALL'), @($success -replace 'UNRESOLVED\|TARGET_IDENTITY','PASS|TARGET_IDENTITY'))) {Rejected {ConvertFrom-LocalHbaProtocol $bad}}
# Process supervisor is exercised only with in-memory streams and fake methods.
function Fake-Worker($Output,$ErrorText,[bool]$Exited=$true) {
    $fake=[pscustomobject]@{StandardOutput=(New-Object IO.StringReader($Output));StandardError=(New-Object IO.StringReader($ErrorText));StandardInput=(New-Object IO.StringWriter);HasExited=$Exited;ExitCode=2;Killed=$false;Disposed=$false;CanTerminate=$true;StartInfo=$null}
    $fake|Add-Member ScriptMethod Start {return $true}
    $fake|Add-Member ScriptMethod Kill {$this.Killed=$true;if($this.CanTerminate){$this.HasExited=$true}}
    $fake|Add-Member ScriptMethod WaitForExit {param($milliseconds)return $this.HasExited}
    $fake|Add-Member ScriptMethod Dispose {$this.Disposed=$true}
    $fake
}
$fake=Fake-Worker ($success -join "`n") ''
Check ((@(Receive-LocalHbaWorker $fake) -join '|') -ceq ($success -join '|'));Check $fake.Disposed
foreach($case in @(@(('PRIVATE_OUTPUT_SECRET'*100),''),@(($success -join "`n"),'PRIVATE_STDERR_SECRET'),@('PRIVATE_PROTOCOL_SECRET',''))) {
    $fake=Fake-Worker $case[0] $case[1];Rejected {Receive-LocalHbaWorker $fake};Check $fake.Disposed
}
$fake=Fake-Worker '' '' $false;Rejected {Receive-LocalHbaWorker $fake {param($watch)30000}};Check $fake.Killed;Check $fake.Disposed
$fake=Fake-Worker '' '' $false;$fake.CanTerminate=$false;Rejected {Receive-LocalHbaWorker $fake {param($watch)30000}};Check $fake.Killed;Check $fake.Disposed
foreach($method in @('Start','Kill','WaitForExit','Dispose')) {
    $fake=Fake-Worker '' '' $false
    if($method -eq 'WaitForExit'){$fake.CanTerminate=$false}
    $fake|Add-Member ScriptMethod $method {throw 'PRIVATE_PROCESS_EXCEPTION_SECRET'} -Force
    Rejected {Receive-LocalHbaWorker $fake {param($watch)30000}}
    if($method -ne 'Dispose'){Check $fake.Disposed}
}
# A dedicated service account is never implicitly added to the trusted SID set.
$dedicated=[pscustomobject]@{OwnerSid='S-1-5-18';Unsupported=$false;NullDacl=$false;Aces=@([pscustomobject]@{Sid='S-1-5-21-100-200-300-1001';Allow=$true;InheritOnly=$false;Rights=2})}
Check ((Test-LocalHbaAcl $dedicated $true) -ceq 'FAIL')
$dedicated.OwnerSid='S-1-5-21-100-200-300-1001'
Check ((Test-LocalHbaAcl $dedicated $true) -ceq 'UNRESOLVED')
# A deny does not offset an untrusted allow, while an inherit-only ACE does not
# grant access to the inspected object itself.
$dedicated.OwnerSid='S-1-5-18'
$dedicated.Aces+= [pscustomobject]@{Sid='S-1-5-21-100-200-300-1001';Allow=$false;InheritOnly=$false;Rights=2}
Check ((Test-LocalHbaAcl $dedicated $true) -ceq 'FAIL')
$dedicated.Aces[0].InheritOnly=$true
Check ((Test-LocalHbaAcl $dedicated $true) -ceq 'PASS')
# Opt-in stage diagnostics never change the eight security check lines.
Reset-Fixture;$script:inventoryMode='ERROR';$diagnostic=@{Stage='DEPENDENCY_IMPORT'}
$out=@(Invoke-LocalHbaChecks $inventory $read $security $diagnostic)
Check ($diagnostic.Stage -ceq 'CIM_INVENTORY');Protocol $out
Check (@($out|Where-Object {$_ -clike 'UNRESOLVED|*'}).Count -eq 8)
Reset-Fixture;$script:inventoryMode='OWNER';$diagnostic=@{Stage='DEPENDENCY_IMPORT'}
$out=@(Invoke-LocalHbaChecks $inventory $read $security $diagnostic)
Check ($diagnostic.Stage -ceq 'ASSOCIATION_PROCESS_MATCH');Protocol $out
Reset-Fixture;$script:config="include = 'PRIVATE'";$diagnostic=@{Stage='DEPENDENCY_IMPORT'}
$out=@(Invoke-LocalHbaChecks $inventory $read $security $diagnostic)
Check ($diagnostic.Stage -ceq 'SOURCE_CHECKS');Check ($out -ccontains 'PASS|SERVICE_LISTENER')
# Mutate only synthetic snapshots to isolate each association guard. No discovery
# selection, startup support or trust check is changed to make these cases pass.
$baseAssociationInventory=$inventory
$associationInventory={
    $snapshot=& $baseAssociationInventory
    $service=$snapshot.Services[0];$main=$snapshot.Processes[0]
    switch($script:associationCase) {
        'NO_SERVICE' {$snapshot.Services=@()}
        'MULTIPLE_SERVICES' {$snapshot.Services=@($service,$service)}
        'STOPPED' {$service.State='Stopped'}
        'SERVICE_PID' {$service.ProcessId=0}
        'SERVICE_IDENTITY' {$service.StartName=$null}
        'SERVICE_ARGV' {$service.PathName+=' -c hba_file=PRIVATE'}
        'SERVICE_RELATIVE' {$service.PathName='"C:\fixture\postgres.exe" -D relative'}
        'SERVICE_WRAPPER' {$service.PathName='"C:\fixture\wrapper.exe" -D "C:\fixture"'}
        'SERVICE_REORDER' {$service.PathName='"C:\fixture\pg_ctl.exe" runservice -D "C:\fixture" -N fixture -w'}
        'SERVICE_NAME' {$service.Name='other-fixture'}
        'NO_LISTENER' {$snapshot.Listeners=@()}
        'MULTIPLE_LISTENERS' {$snapshot.Listeners=@($snapshot.Listeners[0],$snapshot.Listeners[0])}
        'IPV6_ONLY' {$snapshot.Listeners[0].LocalAddress='::1'}
        'LISTENER_OWNER' {$snapshot.Listeners[0].OwningProcess=99}
        'MAIN_CREATION' {$main.CreationDate=$null}
        'MAIN_EXECUTABLE' {$main.ExecutablePath=$null}
        'MAIN_BOTH_METADATA' {$main.CreationDate=$null;$main.ExecutablePath=$null}
        'MAIN_DUPLICATE' {$snapshot.Processes+= $main}
        'PROCESS_ARGV' {$main.CommandLine+=' -c hba_file=PRIVATE'}
        'RUNTIME_EXECUTABLE' {$main.ExecutablePath='C:\fixture\other.exe'}
        'RUNTIME_BOOTSTRAP' {$main.CommandLine='"C:\fixture\postgres.exe" -D "C:\elsewhere"'}
        'DIRECT_PID' {$service.ProcessId=99}
        'PARENT_PID' {$main.ParentProcessId=99}
        'PARENT_MISSING' {$snapshot.Processes=@($main)}
        'PARENT_CREATION' {$snapshot.Processes[1].CreationDate=$null}
        'PARENT_EXECUTABLE' {$snapshot.Processes[1].ExecutablePath='C:\fixture\other.exe'}
        'PARENT_EQUIVALENT_ARGV' {$snapshot.Processes[1].CommandLine='"C:\fixture\pg_ctl.exe" runservice  -N "fixture" -D "C:\fixture" -w'}
    }
    $snapshot
}
$associationCases=@(
    @('NO_SERVICE','CANDIDATES'),@('MULTIPLE_SERVICES','CANDIDATES'),
    @('STOPPED','SERVICE_STATE'),@('SERVICE_PID','SERVICE_STATE'),@('SERVICE_IDENTITY','SERVICE_STATE'),
    @('SERVICE_ARGV','SERVICE_STARTUP'),@('SERVICE_RELATIVE','SERVICE_STARTUP'),@('SERVICE_WRAPPER','SERVICE_STARTUP'),@('SERVICE_REORDER','SERVICE_STARTUP'),
    @('SERVICE_NAME','SERVICE_NAME'),@('NO_LISTENER','LISTENER'),@('MULTIPLE_LISTENERS','LISTENER'),@('IPV6_ONLY','LISTENER'),
    @('LISTENER_OWNER','PROCESS_MATCH'),@('MAIN_CREATION','PROCESS_CREATION_MISSING'),@('MAIN_EXECUTABLE','NATIVE_PREPARE'),@('MAIN_BOTH_METADATA','PROCESS_BOTH_MISSING'),@('MAIN_DUPLICATE','PROCESS_MATCH'),
    @('PROCESS_ARGV','PROCESS_STARTUP'),@('RUNTIME_EXECUTABLE','RUNTIME_MATCH'),@('RUNTIME_BOOTSTRAP','RUNTIME_MATCH'),@('DIRECT_PID','RUNTIME_MATCH'),@('PARENT_PID','RUNTIME_MATCH'),
    @('PARENT_MISSING','PARENT'),@('PARENT_CREATION','PARENT'),@('PARENT_EXECUTABLE','PARENT'),@('PARENT_EQUIVALENT_ARGV','PARENT')
)
foreach($case in $associationCases) {
    Reset-Fixture;$script:associationCase=$case[0]
    if($case[0] -in @('SERVICE_REORDER','SERVICE_NAME') -or $case[0].StartsWith('PARENT_')){$script:inventoryMode='PGCTL'}
    $diagnostic=@{Stage='DEPENDENCY_IMPORT'}
    $out=@(Invoke-LocalHbaChecks $associationInventory $read $security $diagnostic)
    Check ($diagnostic.Stage -ceq ('ASSOCIATION_'+$case[1]))
    Protocol $out;Check (@($out|Where-Object {$_ -clike 'UNRESOLVED|*'}).Count -eq 8)
    Check ($script:fileCalls -eq 0);Check ($script:aclCalls -eq 0)
    # New stages are accepted only as the ninth diagnostic line, never as checks.
    $lines=@($out)+@('UNRESOLVED|STAGE_'+$diagnostic.Stage)
    Check (@(ConvertFrom-LocalHbaProtocol $lines -DiagnosticStages).Count -eq 9)
    Rejected {ConvertFrom-LocalHbaProtocol $lines}
}
$canonical=Get-LocalHbaStartup '"C:\fixture\pg_ctl.exe" runservice -N fixture -D "C:\fixture" -w' Service
$equivalent=Get-LocalHbaStartup '"C:\fixture\pg_ctl.exe" runservice  -N "fixture" -D "C:\fixture" -w' Service
Check ((ConvertTo-Json $canonical -Compress) -ceq (ConvertTo-Json $equivalent -Compress))
Reset-Fixture;$script:inventoryMode='PGCTL';$diagnostic=@{Stage='DEPENDENCY_IMPORT'}
$out=@(Invoke-LocalHbaChecks $inventory $read $security $diagnostic)
Check ($out -ccontains 'PASS|SERVICE_LISTENER');Check ($diagnostic.Stage -ceq 'CHECKS_FINISHED')
$diagLines=@($success)+@('UNRESOLVED|STAGE_CHECKS_FINISHED')
Check (@(ConvertFrom-LocalHbaProtocol $diagLines -DiagnosticStages).Count -eq 9)
Rejected {ConvertFrom-LocalHbaProtocol $diagLines}
Rejected {ConvertFrom-LocalHbaProtocol $success -DiagnosticStages}
foreach($stage in @('UNRESOLVED|STAGE_PRIVATE_SECRET','UNRESOLVED|STAGE_ASSOCIATION_PROCESS_METADATA_PRIVATE','PRIVATE_EXCEPTION_SECRET','PASS|STAGE_CHECKS_FINISHED',"UNRESOLVED|STAGE_CIM_INVENTORY`nPRIVATE")) {
    Rejected {ConvertFrom-LocalHbaProtocol (@($success)+@($stage)) -DiagnosticStages}
}
foreach($suffix in @('CREATION_MISSING','EXECUTABLE_MISSING','BOTH_MISSING')) {
    $badStage='UNRESOLVED|STAGE_ASSOCIATION_PROCESS_'+$suffix+'_PRIVATE'
    Rejected {ConvertFrom-LocalHbaProtocol (@($success)+@($badStage)) -DiagnosticStages}
}
foreach($case in @(@(('PRIVATE_OUTPUT_SECRET'*100),'','WORKER_OUTPUT_LIMIT'),@(($success -join "`n"),'PRIVATE_POLICY_OR_OTHER_STDERR','WORKER_STDERR'),@('PRIVATE_BAD_PROTOCOL','','WORKER_PROTOCOL'))) {
    $diagnostic=@{Stage='DEPENDENCY_IMPORT'};$fake=Fake-Worker $case[0] $case[1]
    Rejected {Receive-LocalHbaWorker $fake -Diagnostic $diagnostic -DiagnosticStages}
    Check ($diagnostic.Stage -ceq $case[2])
}
$diagnostic=@{Stage='DEPENDENCY_IMPORT'};$fake=Fake-Worker '' '';$fake.ExitCode=99
Rejected {Receive-LocalHbaWorker $fake -Diagnostic $diagnostic -DiagnosticStages};Check ($diagnostic.Stage -ceq 'WORKER_EXIT')
$diagnostic=@{Stage='DEPENDENCY_IMPORT'};$fake=Fake-Worker ($diagLines -join "`n") ''
Check (@(Receive-LocalHbaWorker $fake -Diagnostic $diagnostic -DiagnosticStages).Count -eq 9)
foreach($canTerminate in @($true,$false)) {
    $diagnostic=@{Stage='DEPENDENCY_IMPORT'};$fake=Fake-Worker '' '' $false;$fake.CanTerminate=$canTerminate
    Rejected {Receive-LocalHbaWorker $fake {param($watch)30000} -Diagnostic $diagnostic -DiagnosticStages}
    $expectedStage=if($canTerminate){'WORKER_TIMEOUT'}else{'WORKER_CLEANUP'}
    Check ($diagnostic.Stage -ceq $expectedStage)
}
# An unstarted real Process cannot answer HasExited. Never attempt termination
# queries after Start returned false/threw; retain START unless disposal fails.
foreach($throws in @($false,$true)) {
    $diagnostic=@{Stage='DEPENDENCY_IMPORT'};$fake=Fake-Worker '' ''
    $fake|Add-Member ScriptProperty HasExited {throw 'PRIVATE_UNSTARTED_PROCESS_SECRET'} -Force
    if($throws){$fake|Add-Member ScriptMethod Start {throw 'PRIVATE_START_SECRET'} -Force}
    else{$fake|Add-Member ScriptMethod Start {return $false} -Force}
    Rejected {Receive-LocalHbaWorker $fake -Diagnostic $diagnostic}
    Check ($diagnostic.Stage -ceq 'WORKER_START');Check $fake.Disposed;Check (!$fake.Killed)
}
foreach($method in @('Start','Kill','WaitForExit','Dispose')) {
    $diagnostic=@{Stage='DEPENDENCY_IMPORT'};$fake=Fake-Worker '' '' $false
    if($method -eq 'WaitForExit'){$fake.CanTerminate=$false}
    $fake|Add-Member ScriptMethod $method {throw 'PRIVATE_LIFECYCLE_SECRET'} -Force
    Rejected {Receive-LocalHbaWorker $fake {param($watch)30000} -Diagnostic $diagnostic -DiagnosticStages}
    $expectedStage=if($method -eq 'Start'){'WORKER_START'}else{'WORKER_CLEANUP'}
    Check ($diagnostic.Stage -ceq $expectedStage)
}
# Evaluate entrypoint control flow with repository imports, platform checks,
# process construction and live adapter replaced by synthetic seams. Never run
# its actual Windows guard, child process or observation adapters.
$entrySource=[IO.File]::ReadAllText((Join-Path $ToolRoot 'Verify-LocalHbaSecurity.ps1'))
Check ($entrySource -notmatch 'ExecutionPolicy|EnvironmentVariables|\.Environment\[')
$entrySource=$entrySource.Replace('[Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT','$false')
$entrySource=$entrySource.Replace("Join-Path `$PSHOME 'powershell.exe'","'SYNTHETIC_POWERSHELL'")
$entrySource=$entrySource.Replace('$PSCommandPath',"'SYNTHETIC_ENTRYPOINT'")
$entrySource=$entrySource -replace '\bexit [012]\b','return'
$entrySource=$entrySource -replace "\. \(Join-Path \`$PSScriptRoot '([^']+)'\)","Invoke-FixtureImport '`$1'"
$entrySource=$entrySource -replace 'New-Object Diagnostics\.Process\b','(Get-FixtureProcess)'
function Invoke-FixtureImport {param($Name) if($script:importError){throw 'PRIVATE_IMPORT_SECRET'}}
function Get-FixtureProcess {$script:entryProcess}
function Invoke-LocalHbaWindowsVerification {param($Diagnostic) Invoke-LocalHbaChecks $inventory $read $security $Diagnostic}
function Entry($Arguments){@(& ([scriptblock]::Create($entrySource)) @Arguments *>&1)}
Reset-Fixture;$script:importError=$false;$script:inventoryMode='ERROR'
$out=Entry @{ApproveLocalInspection=$true;Worker=$true;DiagnosticStages=$true}
Check ($out.Count -eq 9);Check ($out[8] -ceq 'UNRESOLVED|STAGE_CIM_INVENTORY')
$script:inventoryMode='OWNER';$out=Entry @{ApproveLocalInspection=$true;Worker=$true;DiagnosticStages=$true}
Check ($out[8] -ceq 'UNRESOLVED|STAGE_ASSOCIATION_PROCESS_MATCH')
foreach($case in @(@('METADATA','PROCESS_CREATION_MISSING'),@('METADATA_EXECUTABLE','NATIVE_PREPARE'),@('METADATA_BOTH','PROCESS_BOTH_MISSING'))) {
    $script:inventoryMode=$case[0];$out=Entry @{ApproveLocalInspection=$true;Worker=$true;DiagnosticStages=$true}
    Check ($out.Count -eq 9);Check ($out[8] -ceq ('UNRESOLVED|STAGE_ASSOCIATION_'+$case[1]))
    Protocol @($out[0..7]);Check (($out -join '|') -notmatch 'PRIVATE|C:|S-1-|postgres.exe')
}
$out=Entry @{ApproveLocalInspection=$true;Worker=$true};Check ($out.Count -eq 8);Protocol $out
$script:importError=$true;$out=Entry @{ApproveLocalInspection=$true;Worker=$true;DiagnosticStages=$true}
Check ($out.Count -eq 9);Check ($out[8] -ceq 'UNRESOLVED|STAGE_DEPENDENCY_IMPORT')
$script:importError=$false;$out=Entry @{DiagnosticStages=$true}
Check ($out.Count -eq 9);Check ($out[8] -ceq 'UNRESOLVED|STAGE_ENTRY_GUARD')
foreach($case in @(@(($diagLines -join "`n"),'','UNRESOLVED|STAGE_CHECKS_FINISHED'),@('PRIVATE_PROTOCOL_SECRET','','UNRESOLVED|STAGE_WORKER_PROTOCOL'),@('','PRIVATE_POLICY_OR_OTHER_STDERR','UNRESOLVED|STAGE_WORKER_STDERR'))) {
    $script:entryProcess=Fake-Worker $case[0] $case[1]
    $out=Entry @{ApproveLocalInspection=$true;DiagnosticStages=$true}
    Check ($out.Count -eq 9);Check ($out[8] -ceq $case[2]);Check (($out -join '|') -notmatch 'PRIVATE|SYNTHETIC|C:')
}
foreach($name in @('LocalHbaVerification.ps1','LocalHbaWindowsVerification.ps1','Verify-LocalHbaSecurity.ps1')) {
    $tokens=$null;$errors=$null;$source=[IO.File]::ReadAllText((Join-Path $ToolRoot $name))
    $null=[Management.Automation.Language.Parser]::ParseInput($source,[ref]$tokens,[ref]$errors);Check ($errors.Count -eq 0)
    Check ($source -notmatch 'Invoke-WebRequest|Invoke-RestMethod|Start-Transcript|Out-File|Set-Content|Export-|NTAccount|\.Translate\(|psql|Npgsql|Restart-Service|Set-Acl')
}
# Both independent strict allowlists admit exactly the native diagnostic enums.
# The entrypoint catch path is evaluated from its already transformed source;
# no child process, imports, native adapter or local observation is performed.
$nativeStageNames=@('PREPARE','TIMEZONE','CREATION_NORMALIZE','PID','INITIALIZE','OPEN','IMAGE_QUERY','PROCESS_TIMES','CREATION_MATCH','IMAGE_PATH','CLEANUP')
function Invoke-LocalHbaWindowsVerification {
    param($Diagnostic)
    $Diagnostic.Stage=$script:forcedEntryStage
    throw 'PRIVATE_NATIVE_WORKER_EXCEPTION'
}
foreach($nativeStageName in $nativeStageNames) {
    $stageName='ASSOCIATION_NATIVE_'+$nativeStageName
    $lines=@($success)+@('UNRESOLVED|STAGE_'+$stageName)
    Check (@(ConvertFrom-LocalHbaProtocol $lines -DiagnosticStages).Count -eq 9)
    Rejected {ConvertFrom-LocalHbaProtocol $lines}
    $script:forcedEntryStage=$stageName
    $out=Entry @{ApproveLocalInspection=$true;Worker=$true;DiagnosticStages=$true}
    Check ($out.Count -eq 9);Check ($out[8] -ceq ('UNRESOLVED|STAGE_'+$stageName))
    Protocol @($out[0..7]);Check (($out -join '|') -notmatch 'PRIVATE|Exception|C:|postgres.exe')
    $out=Entry @{ApproveLocalInspection=$true;Worker=$true}
    Check ($out.Count -eq 8);Protocol $out
    $fake=Fake-Worker ($lines -join "`n") ''
    Check (@(Receive-LocalHbaWorker $fake -DiagnosticStages).Count -eq 9);Check $fake.Disposed
    foreach($suffix in @('_PRIVATE',"`nPRIVATE",'|PRIVATE')) {
        $badStageName=$stageName+$suffix
        Rejected {ConvertFrom-LocalHbaProtocol (@($success)+@('UNRESOLVED|STAGE_'+$badStageName)) -DiagnosticStages}
        $script:forcedEntryStage=$badStageName
        $out=Entry @{ApproveLocalInspection=$true;Worker=$true;DiagnosticStages=$true}
        Check ($out.Count -eq 9);Check ($out[8] -ceq 'UNRESOLVED|STAGE_INTERNAL')
        Protocol @($out[0..7]);Check (($out -join '|') -notmatch 'PRIVATE|Exception|C:')
    }
}
foreach($badStageName in @('ASSOCIATION_NATIVE_UNKNOWN','association_native_open','PRIVATE_NATIVE_EXCEPTION',[Exception]::new('PRIVATE_EXCEPTION_STAGE'))) {
    Rejected {ConvertFrom-LocalHbaProtocol (@($success)+@('UNRESOLVED|STAGE_'+$badStageName)) -DiagnosticStages}
    $script:forcedEntryStage=$badStageName
    $out=Entry @{ApproveLocalInspection=$true;Worker=$true;DiagnosticStages=$true}
    Check ($out.Count -eq 9);Check ($out[8] -ceq 'UNRESOLVED|STAGE_INTERNAL')
    Check (($out -join '|') -notmatch 'PRIVATE|Exception|C:')
}
foreach($case in @(
    @(('PRIVATE_NATIVE_OVERFLOW'*100),'','WORKER_OUTPUT_LIMIT'),
    @(($lines -join "`n"),'PRIVATE_NATIVE_STDERR','WORKER_STDERR'),
    @((($success+@('UNRESOLVED|STAGE_ASSOCIATION_NATIVE_OPEN_PRIVATE')) -join "`n"),'','WORKER_PROTOCOL'))) {
    $diagnostic=@{Stage='DEPENDENCY_IMPORT'};$fake=Fake-Worker $case[0] $case[1]
    Rejected {Receive-LocalHbaWorker $fake -Diagnostic $diagnostic -DiagnosticStages}
    Check ($diagnostic.Stage -ceq $case[2]);Check $fake.Disposed
    $script:entryProcess=Fake-Worker $case[0] $case[1]
    $out=Entry @{ApproveLocalInspection=$true;DiagnosticStages=$true}
    Check ($out.Count -eq 9);Check ($out[8] -ceq ('UNRESOLVED|STAGE_'+$case[2]))
    Check (($out -join '|') -notmatch 'PRIVATE|Exception|C:')
}
'PASS|OFFLINE_SYNTHETIC'
