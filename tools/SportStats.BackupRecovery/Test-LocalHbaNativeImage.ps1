param([string]$ToolRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
# Definitions only: no production adapter, CIM, process, filesystem or ACL observation.
foreach($name in @('HbaOsReview.ps1','LocalHbaVerification.ps1','LocalHbaWindowsVerification.ps1')) {
    . ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $ToolRoot $name))))
}
$script:checks=0
function Check($ok){if(!$ok){throw 'OFFLINE_NATIVE_SYNTHETIC_FAILED'};$script:checks++}
function Reset-Fixture {
    $script:mode='OK';$script:calls=@();$script:creation=[DateTime]::Parse('2023-11-14T22:13:20Z').ToUniversalTime()
    $script:nativeTime=$script:creation.ToFileTimeUtc();$script:image='C:\fixture\postgres.exe';$script:length=$script:image.Length
    $script:inventoryMode='MISSING';$script:inventoryCalls=0;$script:readCalls=0;$script:aclCalls=0;$script:snapshots=@()
    $script:zone=[TimeZoneInfo]::CreateCustomTimeZone('PRIVATE_ZERO',[TimeSpan]::Zero,'PRIVATE_ZERO','PRIVATE_ZERO')
    $script:zoneCalls=0;$script:zoneMode='STABLE';$script:changeAt=2
}
$zoneProvider={
    $script:zoneCalls++
    if($script:zoneMode -eq 'THROW'){throw 'PRIVATE_ZONE_EXCEPTION'}
    if($script:zoneMode -eq 'NULL'){return $null}
    if($script:zoneMode -eq 'MULTIPLE'){return @($script:zone,$script:zone)}
    if($script:zoneCalls -ge $script:changeAt){
        if($script:zoneMode -eq 'THROW_LATE'){throw 'PRIVATE_LATE_ZONE_EXCEPTION'}
        if($script:zoneMode -eq 'NULL_LATE'){return $null}
        if($script:zoneMode -eq 'MULTIPLE_LATE'){return @($script:zone,$script:zone)}
    }
    if($script:zoneMode -in @('REFERENCE','RULES') -and $script:zoneCalls -ge $script:changeAt){return $script:otherZone}
    $script:zone
}
$native={param($operation,$value,$capacity)
    $script:calls+=($operation+':'+[string]$value)
    if($script:mode -eq ($operation+'Throw')){throw 'PRIVATE_NATIVE_EXCEPTION'}
    switch($operation){
        Open {Check ($value -eq 11);[pscustomobject]@{Success=($script:mode -notin @('OpenDenied','OpenInconsistent'));Handle=$(if($script:mode -eq 'OpenDenied'){[IntPtr]::Zero}else{[IntPtr]77});Error=$(if($script:mode -eq 'OpenDenied'){5}elseif($script:mode -eq 'OpenError'){123}else{0})}}
        Query {Check ($capacity -eq 32768);[pscustomobject]@{Success=($script:mode -ne 'QueryDenied');Path=$script:image;Length=$script:length;Error=$(if($script:mode -eq 'QueryDenied'){5}elseif($script:mode -eq 'QueryError'){123}else{0})}}
        Times {[pscustomobject]@{Success=($script:mode -ne 'TimesDenied');CreationFileTime=$script:nativeTime;Error=$(if($script:mode -eq 'TimesDenied'){5}else{0})}}
        Close {[pscustomobject]@{Success=($script:mode -ne 'CloseDenied');Error=$(if($script:mode -eq 'CloseDenied'){5}else{0})}}
        default {throw 'PRIVATE_UNEXPECTED_OPERATION'}
    }
}
function Process { [pscustomobject]@{ProcessId=11;CreationDate=$script:creation} }
function Get-FixtureNativeImage {Get-LocalHbaNativeImage (Process) $native $zoneProvider}
function Direct-Rejected {
    $rejected=$false;try{$null=Get-FixtureNativeImage}catch{$rejected=$true}
    Check $rejected
    if($script:mode -ne 'OpenDenied'){Check (@($script:calls|Where-Object {$_ -eq 'Close:77'}).Count -eq 1)}
}
Reset-Fixture
Check ((Get-FixtureNativeImage) -ceq $script:image)
Check (($script:calls -join ',') -ceq 'Open:11,Query:77,Times:77,Close:77')
foreach($fixtureMode in @('OpenDenied','OpenInconsistent','OpenError','QueryDenied','TimesDenied','QueryError','QueryThrow','TimesThrow','CloseDenied','CloseThrow')) {
    Reset-Fixture;$script:mode=$fixtureMode;Direct-Rejected
}
foreach($offset in @(0L,1L,9L)) {Reset-Fixture;$script:nativeTime+=$offset;Check ((Get-FixtureNativeImage) -ceq $script:image)}
foreach($offset in @(-1L,10L,10000000L)) {Reset-Fixture;$script:nativeTime+=$offset;Direct-Rejected}
foreach($date in @([DateTime]::SpecifyKind([DateTime]'2023-11-14T22:13:20',[DateTimeKind]::Unspecified),$script:creation.AddTicks(1))) {
    Reset-Fixture;$script:creation=$date;$failed=$false;try{$null=Get-FixtureNativeImage}catch{$failed=$true};Check $failed;Check ($script:calls.Count -eq 0)
}
foreach($fixtureLength in @(0,32768,32769,1)) {Reset-Fixture;$script:length=$fixtureLength;Direct-Rejected}
Reset-Fixture;$script:image='C:\'+('a'*32751)+'\postgres.exe';$script:length=$script:image.Length
Check ($script:length -eq 32767);Check ((Get-FixtureNativeImage) -ceq $script:image)
foreach($time in @(0L,-1L,[long]::MaxValue,'PRIVATE_TIME')) {Reset-Fixture;$script:nativeTime=$time;Direct-Rejected}
foreach($path in @('\\private\share\postgres.exe','C:postgres.exe','C:\fixture\..\postgres.exe','C:\fixture\postgres.exe:secret','C:\fixture\postgres.exe.','C:\fixture\NUL\postgres.exe','C:\fixture\pg_ctl.exe',('C:\fixture\postgres.exe'+[char]0))) {
    Reset-Fixture;$script:image=$path;$script:length=$path.Length;Direct-Rejected
}
# Every timezone below is synthetic; neither registry timezone lookup nor host
# timezone conversion is used to establish the expected UTC value.
function New-FixedZone([int]$minutes) {
    [TimeZoneInfo]::CreateCustomTimeZone(('PRIVATE_ZONE_'+$minutes),[TimeSpan]::FromMinutes($minutes),'PRIVATE_ZONE','PRIVATE_ZONE')
}
function Local-Wall([string]$text) {[DateTime]::SpecifyKind([DateTime]::ParseExact($text,'yyyy-MM-ddTHH:mm:ss.fffffff',[Globalization.CultureInfo]::InvariantCulture),[DateTimeKind]::Local)}
function Preopen-Rejected {
    $failed=$false;try{$null=Get-FixtureNativeImage}catch{$failed=$true}
    Check $failed;Check ($script:calls.Count -eq 0)
}
foreach($minutes in @(0,120,-300,345,-210,840,-720)) {
    foreach($wallText in @('2024-01-01T00:15:20.1234560','2024-07-01T23:45:20.6543210')) {
        foreach($tail in @(0L,9L)) {
            Reset-Fixture;$script:zone=New-FixedZone $minutes;$script:creation=Local-Wall $wallText
            $expected=[DateTime]::SpecifyKind($script:creation.AddMinutes(-$minutes),[DateTimeKind]::Utc)
            $script:nativeTime=$expected.ToFileTimeUtc()+$tail
            $original=(Process);$originalTicks=$original.CreationDate.Ticks;$originalKind=$original.CreationDate.Kind
            Check ((Get-LocalHbaNativeImage $original $native $zoneProvider) -ceq $script:image)
            Check ($original.CreationDate.Ticks -eq $originalTicks);Check ($original.CreationDate.Kind -eq $originalKind)
            Check (@($script:calls|Where-Object {$_ -eq 'Close:77'}).Count -eq 1)
            # The identical instant supplied as UTC must resolve identically.
            $script:creation=$expected;Check ((Get-FixtureNativeImage) -ceq $script:image)
        }
    }
}
$transitionStart=[TimeZoneInfo+TransitionTime]::CreateFloatingDateRule([DateTime]'0001-01-01T02:00:00',3,2,[DayOfWeek]::Sunday)
$transitionEnd=[TimeZoneInfo+TransitionTime]::CreateFloatingDateRule([DateTime]'0001-01-01T02:00:00',11,1,[DayOfWeek]::Sunday)
$rule=[TimeZoneInfo+AdjustmentRule]::CreateAdjustmentRule([DateTime]'2020-01-01',[DateTime]'2030-12-31',[TimeSpan]::FromHours(1),$transitionStart,$transitionEnd)
$dstZone=[TimeZoneInfo]::CreateCustomTimeZone('PRIVATE_DST',[TimeSpan]::FromHours(-5),'PRIVATE_DST','PRIVATE_STANDARD','PRIVATE_SUMMER',@($rule))
foreach($case in @(
    @('2024-01-15T12:00:00.1234560',-300),@('2024-07-15T12:00:00.1234560',-240),
    @('2024-03-10T01:59:59.9999990',-300),@('2024-03-10T03:00:00.0000000',-240),
    @('2024-11-03T00:59:59.9999990',-240),@('2024-11-03T02:00:00.0000000',-300))) {
    Reset-Fixture;$script:zone=$dstZone;$script:creation=Local-Wall $case[0]
    $script:nativeTime=([DateTime]::SpecifyKind($script:creation.AddMinutes(-$case[1]),[DateTimeKind]::Utc)).ToFileTimeUtc()
    Check ((Get-FixtureNativeImage) -ceq $script:image)
}
foreach($wallText in @('2024-03-10T02:00:00.0000000','2024-03-10T02:59:59.9999990','2024-11-03T01:00:00.0000000','2024-11-03T01:59:59.9999990')) {
    Reset-Fixture;$script:zone=$dstZone;$script:creation=Local-Wall $wallText;Preopen-Rejected
}
foreach($kind in @([DateTimeKind]::Utc,[DateTimeKind]::Local)) {
    Reset-Fixture;$script:creation=[DateTime]::SpecifyKind($script:creation.AddTicks(1),$kind);Preopen-Rejected
}
foreach($minutes in @(0,345,-300)) {
    Reset-Fixture;$script:zone=New-FixedZone $minutes;$script:creation=[DateTime]::SpecifyKind($script:creation,[DateTimeKind]::Unspecified);Preopen-Rejected
}
foreach($offset in @(-10L,-1L,10L)) {
    Reset-Fixture;$script:zone=New-FixedZone 345;$script:creation=Local-Wall '2024-01-01T00:15:20.1234560'
    $script:nativeTime=([DateTime]::SpecifyKind($script:creation.AddMinutes(-345),[DateTimeKind]::Utc)).ToFileTimeUtc()+$offset
    Direct-Rejected
}
foreach($case in @(@('0001-01-01T00:00:00.0000000',0),@('0001-01-01T00:00:00.0000010',840),@('9999-12-31T23:59:59.9999990',-720))) {
    Reset-Fixture;$script:zone=New-FixedZone $case[1];$script:creation=Local-Wall $case[0];Preopen-Rejected
}
foreach($fixtureZoneMode in @('THROW','NULL','MULTIPLE','REFERENCE','RULES')) {
    Reset-Fixture;$script:zoneMode=$fixtureZoneMode
    $script:otherZone=New-FixedZone $(if($fixtureZoneMode -eq 'RULES'){345}else{0})
    Preopen-Rejected
}
foreach($fixtureZoneMode in @('REFERENCE','RULES','THROW_LATE','NULL_LATE','MULTIPLE_LATE')) {
    Reset-Fixture;$script:zoneMode=$fixtureZoneMode;$script:changeAt=3
    $script:otherZone=New-FixedZone $(if($fixtureZoneMode -eq 'RULES'){345}else{0})
    Direct-Rejected
}
# Exercise otherwise unreachable conversion-failure/roundtrip guards in a
# separately named AST-derived fixture. Production functions/seams stay intact.
$conversionSource=(Get-Command ConvertTo-LocalHbaCreationUtc).ScriptBlock.Ast.Extent.Text
$conversionSource=$conversionSource.Replace('function ConvertTo-LocalHbaCreationUtc','function Convert-FixtureCreationUtc')
$toCall='[TimeZoneInfo]::ConvertTimeToUtc($wall,$Zone)'
$fromCall='[TimeZoneInfo]::ConvertTimeFromUtc($utc,$Zone)'
Check ($conversionSource.Contains($toCall));Check ($conversionSource.Contains($fromCall))
$conversionSource=$conversionSource.Replace($toCall,'(Invoke-FixtureToUtc $wall $Zone)').Replace($fromCall,'(Invoke-FixtureFromUtc $utc $Zone)')
. ([scriptblock]::Create($conversionSource))
function Invoke-FixtureToUtc($wall,$zone) {if($script:conversionMode -eq 'THROW_TO'){throw 'PRIVATE_CONVERSION_EXCEPTION'};$script:forcedUtc}
function Invoke-FixtureFromUtc($utc,$zone) {if($script:conversionMode -eq 'THROW_FROM'){throw 'PRIVATE_ROUNDTRIP_EXCEPTION'};[DateTime]::SpecifyKind($script:creation.AddTicks(10),[DateTimeKind]::Unspecified)}
foreach($conversionMode in @('THROW_TO','THROW_FROM','ROUNDTRIP','UTC_KIND','UTC_PRECISION','UTC_MIN','UTC_MAX')) {
    Reset-Fixture;$script:creation=Local-Wall '2024-01-01T00:15:20.1234560';$script:conversionMode=$conversionMode
    $script:forcedUtc=[DateTime]::SpecifyKind($script:creation,[DateTimeKind]::Utc)
    switch($conversionMode){
        UTC_KIND {$script:forcedUtc=[DateTime]::SpecifyKind($script:forcedUtc,[DateTimeKind]::Unspecified)}
        UTC_PRECISION {$script:forcedUtc=$script:forcedUtc.AddTicks(1)}
        UTC_MIN {$script:forcedUtc=[DateTime]::SpecifyKind([DateTime]::MinValue,[DateTimeKind]::Utc)}
        UTC_MAX {$script:forcedUtc=[DateTime]::SpecifyKind([DateTime]::MaxValue,[DateTimeKind]::Utc)}
    }
    $failed=$false;try{$null=Convert-FixtureCreationUtc $script:creation $script:zone}catch{$failed=$true};Check $failed
}
$policy=@'
host sportstats_test sportstats_backup 127.0.0.1/32 scram-sha-256
host all sportstats_backup 0.0.0.0/0 reject
host all sportstats_backup ::/0 reject
host replication sportstats_backup 0.0.0.0/0 reject
host replication sportstats_backup ::/0 reject
local all sportstats_backup reject
local replication sportstats_backup reject
'@
$inventory={
    $script:inventoryCalls++
    $service=[pscustomobject]@{Name='fixture';State='Running';StartName='PRIVATE_ACCOUNT';ProcessId=11;PathName='"C:\fixture\postgres.exe" -D "C:\fixture"'}
    $main=[pscustomobject]@{ProcessId=11;ParentProcessId=1;CreationDate=$script:creation;ExecutablePath=$null;CommandLine=$service.PathName}
    $listener=[pscustomobject]@{LocalAddress='127.0.0.1';LocalPort=5432;OwningProcess=11;State=2}
    if($script:inventoryMode -eq 'PRESENT'){$main.ExecutablePath='C:\fixture\postgres.exe'}
    if($script:inventoryMode -eq 'NO_CREATION'){$main.CreationDate=$null}
    if($script:inventoryMode -eq 'RUNTIME'){$main.CommandLine='"C:\private\postgres.exe" -D "C:\fixture"'}
    if($script:inventoryMode -eq 'DRIFT' -and $script:inventoryCalls -gt 1){$main.ExecutablePath='C:\fixture\postgres.exe'}
    $procs=@($main);$listeners=@($listener)
    if($script:inventoryMode -eq 'DUP_PROCESS'){$procs+= $main.PSObject.Copy()}
    if($script:inventoryMode -eq 'DUP_LISTENER'){$listeners+= $listener.PSObject.Copy()}
    $snapshot=[pscustomobject]@{Services=@($service);Processes=$procs;Listeners=$listeners}
    $script:snapshots+= $snapshot
    $snapshot
}
$read={param($path)
    $script:readCalls++
    $text=switch($path){
        'C:\fixture\postgresql.conf' {'shared_buffers = 128MB'}
        'C:\fixture\postgresql.auto.conf' {'# synthetic'}
        'C:\fixture\pg_hba.conf' {$policy}
        'C:\fixture\PG_VERSION' {'18'}
        'C:\fixture\postmaster.pid' {"11`nC:\fixture`n1700000000`n5432`n"}
        'C:\fixture\postmaster.opts' {'"C:\fixture\postgres.exe" -D "C:\fixture"'}
        default {throw 'PRIVATE_FILE_EXCEPTION'}
    }
    [pscustomobject]@{Bytes=[Text.Encoding]::UTF8.GetBytes($text);LinkCount=1}
}
$security={param($path)
    $script:aclCalls++
    [pscustomobject]@{OwnerSid='S-1-5-18';Unsupported=$false;NullDacl=$false;Aces=@([pscustomobject]@{Sid=$(if($script:inventoryMode -eq 'ACL'){'S-1-1-0'}else{'S-1-5-18'});Allow=$true;InheritOnly=$false;Unsupported=$false;Rights=2})}
}
function Run {
    $lines=@(Invoke-LocalHbaChecks $inventory $read $security $null $native $zoneProvider)
    Check (@(ConvertFrom-LocalHbaProtocol $lines).Count -eq 8)
    Check (($lines -join ',') -notmatch 'PRIVATE|fixture|77|postgres.exe|Exception|C:|S-1-')
    $lines
}
Reset-Fixture;$out=Run
foreach($id in @('SERVICE_LISTENER','CONFIG_SOURCE','HBA_POLICY','FILE_PERMISSIONS','SOURCE_DRIFT')){Check ($out -ccontains ('PASS|'+$id))}
Check ($script:inventoryCalls -eq 2);Check ($script:readCalls -ge 12);Check ($script:aclCalls -gt 2)
Check ($null -eq $script:snapshots[0].Processes[0].ExecutablePath)
foreach($fixtureMode in @('PRESENT','NO_CREATION','DUP_PROCESS','DUP_LISTENER')) {
    Reset-Fixture;$script:inventoryMode=$fixtureMode;$out=Run;Check ($script:calls.Count -eq 0)
    if($fixtureMode -ne 'PRESENT'){Check ($out -ccontains 'UNRESOLVED|SERVICE_LISTENER')}
}
Reset-Fixture;$script:inventoryMode='RUNTIME';$out=Run;Check ($out -ccontains 'UNRESOLVED|SERVICE_LISTENER')
Reset-Fixture;$script:inventoryMode='ACL';$out=Run;Check ($out -ccontains 'FAIL|FILE_PERMISSIONS')
Reset-Fixture;$script:inventoryMode='DRIFT';$out=Run;Check ($out -ccontains 'FAIL|SOURCE_DRIFT');Check ($out -ccontains 'UNRESOLVED|HBA_POLICY')
foreach($fixtureMode in @('OpenDenied','QueryDenied','TimesDenied','QueryThrow','TimesThrow','CloseThrow')) {
    Reset-Fixture;$script:mode=$fixtureMode;$out=Run;Check ($out -ccontains 'UNRESOLVED|SERVICE_LISTENER')
}
# Local CIM wall values exercise the same independent runtime/ACL/drift checks
# using the injected captured zone and the unchanged synthetic runtime epoch.
foreach($fixtureInventoryMode in @('MISSING','RUNTIME','ACL','DRIFT')) {
    Reset-Fixture;$script:zone=New-FixedZone 345;$script:inventoryMode=$fixtureInventoryMode
    $script:creation=[DateTime]::SpecifyKind($script:creation.AddMinutes(345),[DateTimeKind]::Local)
    $ticks=$script:creation.Ticks;$out=Run
    Check ($script:snapshots[0].Processes[0].CreationDate.Kind -eq [DateTimeKind]::Local)
    Check ($script:snapshots[0].Processes[0].CreationDate.Ticks -eq $ticks)
    Check ($null -eq $script:snapshots[0].Processes[0].ExecutablePath)
    Check (@($script:calls|Where-Object {$_ -eq 'Close:77'}).Count -eq 1)
    switch($fixtureInventoryMode){
        MISSING {foreach($id in @('SERVICE_LISTENER','CONFIG_SOURCE','HBA_POLICY','FILE_PERMISSIONS','SOURCE_DRIFT')){Check ($out -ccontains ('PASS|'+$id))}}
        RUNTIME {Check ($out -ccontains 'UNRESOLVED|SERVICE_LISTENER')}
        ACL {Check ($out -ccontains 'FAIL|FILE_PERMISSIONS')}
        DRIFT {Check ($out -ccontains 'FAIL|SOURCE_DRIFT');Check ($out -ccontains 'UNRESOLVED|HBA_POLICY')}
    }
}
foreach($fixtureZoneMode in @('THROW','NULL','MULTIPLE','REFERENCE','RULES','THROW_LATE','NULL_LATE','MULTIPLE_LATE')) {
    Reset-Fixture;$script:zoneMode=$fixtureZoneMode;$script:changeAt=5;$script:otherZone=New-FixedZone $(if($fixtureZoneMode -eq 'RULES'){345}else{0})
    $out=Run;Check ($out -ccontains 'UNRESOLVED|SERVICE_LISTENER')
    if($fixtureZoneMode -notin @('THROW','NULL','MULTIPLE')){
        Check ($out -ccontains 'FAIL|SOURCE_DRIFT');Check ($out -ccontains 'UNRESOLVED|CONFIG_SOURCE');Check ($out -ccontains 'UNRESOLVED|HBA_POLICY')
        Check (@($script:calls|Where-Object {$_ -eq 'Close:77'}).Count -eq 1)
    }else{Check ($script:calls.Count -eq 0)}
}
# Diagnostic labels describe the failing operation without changing decisions,
# observations or native call counts. These fixtures never use the live adapter.
$nativeStages=@('PREPARE','TIMEZONE','CREATION_NORMALIZE','PID','INITIALIZE','OPEN','IMAGE_QUERY','PROCESS_TIMES','CREATION_MATCH','IMAGE_PATH','CLEANUP')
$diagnosticCases=@(
    @('PREPARE',{$script:caseNative=$null},0),
    @('TIMEZONE',{$script:zoneMode='THROW'},0),
    @('OPEN_TARGET_UNAVAILABLE_OR_INVALID',{$script:caseProcess.CreationDate=[DateTime]::SpecifyKind($script:creation,[DateTimeKind]::Unspecified)},0),
    @('OPEN_TARGET_UNAVAILABLE_OR_INVALID',{$script:caseProcess.ProcessId=0},0),
    @('OPEN_ACCESS_REFUSED',{$script:mode='OpenDenied'},0),
    @('IMAGE_QUERY',{$script:mode='QueryDenied'},1),
    @('PROCESS_TIMES',{$script:mode='TimesDenied'},1),
    @('CREATION_MATCH',{$script:nativeTime+=10L},1),
    @('IMAGE_PATH',{$script:image='\\PRIVATE\share\postgres.exe';$script:length=$script:image.Length},1),
    @('OPEN_CLEANUP_FAILED',{$script:mode='CloseDenied'},1)
)
foreach($case in $diagnosticCases) {
    Reset-Fixture;$script:caseProcess=Process;$script:caseNative=$native;& $case[1]
    $diagnostic=@{Stage='DEPENDENCY_IMPORT'};$failed=$false
    try{$null=Get-LocalHbaNativeImage $script:caseProcess $script:caseNative $zoneProvider $null $diagnostic}catch{$failed=$true}
    Check $failed;Check ($diagnostic.Stage -ceq ('ASSOCIATION_NATIVE_'+$case[0]))
    Check (@($script:calls|Where-Object {$_ -eq 'Close:77'}).Count -eq $case[2])
    $lines=@('UNRESOLVED|SERVICE_LISTENER','UNRESOLVED|CONFIG_SOURCE','UNRESOLVED|HBA_POLICY','UNRESOLVED|FILE_PERMISSIONS','UNRESOLVED|SOURCE_DRIFT','UNRESOLVED|TARGET_IDENTITY','UNRESOLVED|SERVICE_TRUST','UNRESOLVED|OVERALL',('UNRESOLVED|STAGE_'+$diagnostic.Stage))
    Check (@(ConvertFrom-LocalHbaProtocol $lines -DiagnosticStages).Count -eq 9)
}
Reset-Fixture;$diagnostic=@{Stage='DEPENDENCY_IMPORT'}
Check ((Get-LocalHbaNativeImage (Process) $native $zoneProvider $null $diagnostic) -ceq $script:image)
Check ($diagnostic.Stage -ceq 'ASSOCIATION_NATIVE_IMAGE_PATH')
Check (($script:calls -join ',') -ceq 'Open:11,Query:77,Times:77,Close:77')
foreach($metadataCase in @(@('Open','OPEN_REPLY_OR_HANDLE_INVALID'),@('Query','IMAGE_QUERY'),@('Times','PROCESS_TIMES'),@('Close','OPEN_CLEANUP_FAILED'),@('Getter','IMAGE_QUERY'))) {
    Reset-Fixture;$script:metadataOperation=$metadataCase[0]
    $metadataAdapter={param($operation,$value,$capacity)
        $reply=& $native $operation $value $capacity
        if($operation -ceq $script:metadataOperation){$reply.Error='PRIVATE_NATIVE_ERROR_METADATA'}
        if($operation -ceq 'Query' -and $script:metadataOperation -ceq 'Getter'){
            $reply|Add-Member ScriptProperty Error {throw 'PRIVATE_NATIVE_PROPERTY_EXCEPTION'} -Force
        }
        $reply
    }
    $diagnostic=@{Stage='DEPENDENCY_IMPORT'}
    $out=@(Invoke-LocalHbaChecks $inventory $read $security $diagnostic $metadataAdapter $zoneProvider *>&1)
    Check ($diagnostic.Stage -ceq ('ASSOCIATION_NATIVE_'+$metadataCase[1]))
    Check (@(ConvertFrom-LocalHbaProtocol $out).Count -eq 8)
    Check (($out -join '|') -notmatch 'PRIVATE|Exception|C:|77')
    Check (@($script:calls|Where-Object {$_ -eq 'Close:77'}).Count -eq 1)
}
# Cleanup must supersede every preceding post-open failure only when cleanup
# itself fails. Successful cleanup must leave the earlier failure label intact.
foreach($prior in @('OPEN','IMAGE_QUERY','PROCESS_TIMES','TIMEZONE','CREATION_MATCH','IMAGE_PATH')) {
    foreach($cleanup in @('DENIED','MALFORMED','THROW')) {
        Reset-Fixture;$script:priorStage=$prior;$script:cleanupMode=$cleanup
        if($prior -eq 'OPEN'){$script:mode='OpenInconsistent'}
        if($prior -eq 'TIMEZONE'){$script:zoneMode='THROW_LATE';$script:changeAt=4}
        $cleanupAdapter={param($operation,$value,$capacity)
            if($operation -eq 'Close'){
                $script:calls+='Close:77'
                switch($script:cleanupMode){
                    DENIED {[pscustomobject]@{Success=$false;Error=5}}
                    MALFORMED {[pscustomobject]@{Success=$true;Error='PRIVATE_BAD_METADATA'}}
                    THROW {throw 'PRIVATE_CLEANUP_EXCEPTION'}
                }
                return
            }
            if($operation -eq 'Query' -and $script:priorStage -eq 'IMAGE_QUERY'){$script:mode='QueryDenied'}
            if($operation -eq 'Times' -and $script:priorStage -eq 'PROCESS_TIMES'){$script:mode='TimesDenied'}
            if($script:priorStage -eq 'CREATION_MATCH'){$script:nativeTime=$script:creation.ToFileTimeUtc()+10L}
            if($script:priorStage -eq 'IMAGE_PATH'){$script:image='C:\PRIVATE\pg_ctl.exe';$script:length=$script:image.Length}
            & $native $operation $value $capacity
        }
        $diagnostic=@{Stage='DEPENDENCY_IMPORT'}
        $out=@(Invoke-LocalHbaChecks $inventory $read $security $diagnostic $cleanupAdapter $zoneProvider *>&1)
        Check ($diagnostic.Stage -ceq 'ASSOCIATION_NATIVE_OPEN_CLEANUP_FAILED')
        Check (@(ConvertFrom-LocalHbaProtocol $out).Count -eq 8)
        Check (($out -join '|') -notmatch 'PRIVATE|Exception|C:|77')
        Check (@($script:calls|Where-Object {$_ -eq 'Close:77'}).Count -eq 1)
    }
}
Reset-Fixture;$script:zoneMode='THROW_LATE';$script:changeAt=4;$diagnostic=@{Stage='DEPENDENCY_IMPORT'}
$out=@(Invoke-LocalHbaChecks $inventory $read $security $diagnostic $native $zoneProvider *>&1)
Check ($diagnostic.Stage -ceq 'ASSOCIATION_NATIVE_TIMEZONE')
Check (($script:calls -join ',') -ceq 'Open:11,Query:77,Times:77,Close:77')
Check (@(ConvertFrom-LocalHbaProtocol $out).Count -eq 8)
Check (($out -join '|') -notmatch 'PRIVATE|Exception|C:|77')
foreach($fixtureMode in @('OK','OpenDenied','OpenInconsistent','QueryDenied','QueryError','QueryThrow','TimesDenied','TimesThrow','CloseDenied','CloseThrow')) {
    Reset-Fixture;$script:mode=$fixtureMode
    $plain=@(Invoke-LocalHbaChecks $inventory $read $security $null $native $zoneProvider *>&1)
    $plainCalls=$script:calls -join ','
    Reset-Fixture;$script:mode=$fixtureMode;$diagnostic=@{Stage='DEPENDENCY_IMPORT'}
    $out=@(Invoke-LocalHbaChecks $inventory $read $security $diagnostic $native $zoneProvider *>&1)
    Check (($out -join ',') -ceq ($plain -join ','));Check (($script:calls -join ',') -ceq $plainCalls)
    Check (@(ConvertFrom-LocalHbaProtocol $out).Count -eq 8)
    Check (($out -join '|') -notmatch 'PRIVATE|Exception|C:|77')
    if($fixtureMode -eq 'OK'){Check ($diagnostic.Stage -ceq 'CHECKS_FINISHED')}
}
# Extract the production adapter and replace *all* compilation/native operations
# in memory. Its lazy-initialization labels run; Add-Type and kernel32 never do.
$productionAst=(Get-Command Get-LocalHbaNativeAdapter).ScriptBlock.Ast
$adapterAst=$productionAst.Find({param($node) $node -is [Management.Automation.Language.ScriptBlockExpressionAst]},$true)
Check ($null -ne $adapterAst)
$adapterSource=$adapterAst.Extent.Text
$compileCommands=@($adapterAst.FindAll({param($node) $node -is [Management.Automation.Language.CommandAst] -and $node.GetCommandName() -ceq 'Add-Type'},$true))
Check ($compileCommands.Count -eq 1)
$adapterSource=$adapterSource.Replace($compileCommands[0].Extent.Text,'Invoke-FixtureNativeInitialize')
$adapterSource=$adapterSource.Replace("('SportStatsLocalHbaNativeImage' -as [type])",'$script:fixtureNativeReady')
foreach($replacement in @(
    @('[SportStatsLocalHbaNativeImage]::Open([uint32]$value)',"(& `$native 'Open' `$value)"),
    @('[SportStatsLocalHbaNativeImage]::Query([IntPtr]$value,[int]$capacity)',"(& `$native 'Query' `$value `$capacity)"),
    @('[SportStatsLocalHbaNativeImage]::Times([IntPtr]$value)',"(& `$native 'Times' `$value)"),
    @('[SportStatsLocalHbaNativeImage]::Close([IntPtr]$value)',"(& `$native 'Close' `$value)"))) {
    Check ($adapterSource.Contains($replacement[0]));$adapterSource=$adapterSource.Replace($replacement[0],$replacement[1])
}
Check ($adapterSource -notmatch 'Add-Type|SportStatsLocalHbaNativeImage|kernel32')
$fixtureAdapter=& ([scriptblock]::Create($adapterSource))
function Bound {}
function Invoke-FixtureNativeInitialize {$script:initializeCalls++;if($script:initializeThrows){throw 'PRIVATE_INITIALIZE_EXCEPTION'};$script:fixtureNativeReady=$true}
foreach($initializeThrows in @($true,$false)) {
    Reset-Fixture;$script:fixtureNativeReady=$false;$script:initializeCalls=0;$script:initializeThrows=$initializeThrows;$script:mode='OpenDenied'
    $Diagnostic=@{Stage='DEPENDENCY_IMPORT'}
    $out=@(Invoke-LocalHbaChecks $inventory $read $security $Diagnostic $fixtureAdapter $zoneProvider *>&1)
    Check ($script:initializeCalls -eq 1)
    Check ($Diagnostic.Stage -ceq $(if($initializeThrows){'ASSOCIATION_NATIVE_OPEN_INITIALIZATION_FAILED'}else{'ASSOCIATION_NATIVE_OPEN_ACCESS_REFUSED'}))
    Check ($script:calls.Count -eq $(if($initializeThrows){0}else{1}))
    Check (@(ConvertFrom-LocalHbaProtocol $out).Count -eq 8);Check (($out -join '|') -notmatch 'PRIVATE|Exception|C:')
}
foreach($initiallyCached in @($true,$false)) {
    Reset-Fixture;$script:fixtureNativeReady=$initiallyCached;$script:initializeCalls=0;$script:initializeThrows=$false
    $Diagnostic=@{Stage='DEPENDENCY_IMPORT'}
    $out=@(Invoke-LocalHbaChecks $inventory $read $security $Diagnostic $fixtureAdapter $zoneProvider *>&1)
    Check ($script:initializeCalls -eq $(if($initiallyCached){0}else{1}))
    Check ($Diagnostic.Stage -ceq 'CHECKS_FINISHED')
    Check (($script:calls -join ',') -ceq 'Open:11,Query:77,Times:77,Close:77')
    foreach($id in @('SERVICE_LISTENER','CONFIG_SOURCE','HBA_POLICY','FILE_PERMISSIONS','SOURCE_DRIFT')){Check ($out -ccontains ('PASS|'+$id))}
    Check (@(ConvertFrom-LocalHbaProtocol $out).Count -eq 8)
    Check (($out -join '|') -notmatch 'PRIVATE|Exception|C:|77')
}
# A second normalization in the caller can fail after native success/cleanup.
$callerSource=(Get-Command Invoke-LocalHbaChecks).ScriptBlock.Ast.Extent.Text
$callerNormalize='ConvertTo-LocalHbaCreationUtc $main.CreationDate $capturedLocalTimeZone'
Check ($callerSource.Contains($callerNormalize))
$callerSource=$callerSource.Replace('function Invoke-LocalHbaChecks','function Invoke-FixtureNativeChecks').Replace($callerNormalize,'Invoke-FixtureCallerNormalize')
. ([scriptblock]::Create($callerSource))
function Invoke-FixtureCallerNormalize {throw 'PRIVATE_CALLER_NORMALIZE_EXCEPTION'}
Reset-Fixture;$diagnostic=@{Stage='DEPENDENCY_IMPORT'}
$out=@(Invoke-FixtureNativeChecks $inventory $read $security $diagnostic $native $zoneProvider *>&1)
Check ($diagnostic.Stage -ceq 'ASSOCIATION_NATIVE_CREATION_NORMALIZE')
Check (@($script:calls|Where-Object {$_ -eq 'Close:77'}).Count -eq 1)
Check (@(ConvertFrom-LocalHbaProtocol $out).Count -eq 8);Check (($out -join '|') -notmatch 'PRIVATE|Exception|C:')
'PASS|OFFLINE_NATIVE_SYNTHETIC'
