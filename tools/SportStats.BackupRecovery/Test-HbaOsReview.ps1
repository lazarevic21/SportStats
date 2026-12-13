$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'HbaOsReview.ps1')
$count=0
function Check($ok) {if(!$ok){throw 'TEST_FAILED'}; $script:count++}
function Rejected([scriptblock]$action) {try {& $action | Out-Null; throw 'EXPECTED_REJECTION'} catch {Check ($_.Exception.Message -ceq 'HBA_OS_REVIEW_REJECTED')}}
$script:text='host all all 127.0.0.1/32 scram-sha-256'
$script:bytes=[Text.Encoding]::UTF8.GetBytes($text)
$script:weak=$false
$plan=[pscustomobject]@{
 Target=@{Host='127.0.0.1';Port=5432;Database='sportstats_test';Version='18.6';ClusterIdentifier='7695811824955025708';Admin='postgres';BackupRole='sportstats_backup'}
 ServiceName='fixture';ServiceSid='S-1-5-80-123';ServiceCommandSha256=('a'*64);ServiceExecutablePath='C:\fixture\svc.exe';ServiceExecutableSha256=('b'*64)
 RuntimeExecutablePath='C:\fixture\postgres.exe';RuntimeExecutableSha256=('c'*64);RuntimeCommandSha256=('d'*64)
 HbaPath='C:\fixture\pg_hba.conf';DataDirectory='C:\fixture';ConfigPaths=@();TrustedSids=@();PinnedRoots=@('C:\fixture')
 Files=@([pscustomobject]@{Path='C:\fixture\pg_hba.conf';Sha256=(Get-HbaOsBytesHash $bytes);Kind='HBA'});Directories=@()
}
$aux=@{}
foreach($item in @(@('VERSION','PG_VERSION','18'),@('CONTROL','global\pg_control','fixture'),@('PID','postmaster.pid','11'),@('OPTS','postmaster.opts','fixture'),@('CONFIG','postgresql.conf','# fixture'))) {
 $path='C:\fixture\'+$item[1];$aux[$path]=[Text.Encoding]::UTF8.GetBytes($item[2]);$plan.Files += [pscustomobject]@{Path=$path;Sha256=(Get-HbaOsBytesHash $aux[$path]);Kind=$item[0]}
}
$plan.ConfigPaths=@('C:\fixture\postgresql.conf')
$read={param($p) [pscustomobject]@{Bytes=if($aux.ContainsKey($p)){$aux[$p]}else{$script:bytes};LinkCount=1}}
$sec={param($p) [pscustomobject]@{OwnerSid='S-1-5-18';NullDacl=$false;Aces=@([pscustomobject]@{Sid=if($script:weak){'S-1-1-0'}else{'S-1-5-18'};Allow=$true;Rights=2;InheritOnly=$false;Unsupported=$false})}}
$service={param($n) [pscustomobject]@{State='Running';StartSid=$plan.ServiceSid;CommandSha256=$plan.ServiceCommandSha256;ExecutablePath=$plan.ServiceExecutablePath;ExecutableSha256=$plan.ServiceExecutableSha256;ProcessId=10}}
$runtime={ [pscustomobject]@{ProcessId=11;ParentProcessId=10;ExecutablePath=$plan.RuntimeExecutablePath;ExecutableSha256=$plan.RuntimeExecutableSha256;CommandSha256=$plan.RuntimeCommandSha256;PostmasterPid=11;ListenerOwns5432Loopback=$true}}
function Run {Invoke-HbaOsReview -Plan $plan -ReadFile $read -ReadDirectory {param($p) @{Entries=@()}} -ReadSecurity $sec -ReadService $service -ReadRuntime $runtime}
function Set-Text($value) {$script:bytes=[Text.Encoding]::UTF8.GetBytes($value);$plan.Files[0].Sha256=Get-HbaOsBytesHash $script:bytes}
$result=@(Run);Check ($result[0] -ceq 'HBA_OS_COUNTS|6|0|1|0');Check (@(ConvertFrom-HbaOsReviewProtocol ($result -join "`n")).Count -eq 6)
Set-Text 'host "sportstats_test" "sportstats_backup" 127.0.0.1/32 scram-sha-256'; Check (@(Run)[0] -ceq 'HBA_OS_COUNTS|6|0|1|0')
foreach($bad in @('garbage','host all','include absent.conf','include_if_exists absent.conf','include_dir absent','host @absent all 127.0.0.1/32 scram-sha-256','host "unterminated all 127.0.0.1/32 scram-sha-256','host all all \\host\path scram-sha-256')) {Set-Text $bad;Rejected {Run}}
Set-Text $text
$weak=$true;Rejected {Run};$weak=$false
foreach($bad in @('C:\fixture\..\escape.conf','\\server\secret','C:\fixture\file:stream','C:\fixture\NUL','C:\fixture\trailing.')) {$old=$plan.HbaPath;$plan.HbaPath=$bad;Rejected {Run};$plan.HbaPath=$old}
$old=$plan.Target.Port;$plan.Target.Port=5433;Rejected {Run};$plan.Target.Port=$old
$old=$plan.Files[0].Sha256;$plan.Files[0].Sha256='0'*64;Rejected {Run};$plan.Files[0].Sha256=$old
$old=$plan.Files[0].Kind;$plan.Files[0].Kind='CONFIG';Set-Text "include = 'secret.conf'";Rejected {Run};$plan.Files[0].Kind=$old;Set-Text $text
try {ConvertFrom-HbaOsReviewProtocol (($result -join "`n")+"`nPRIVATE") | Out-Null;throw 'EXPECTED'} catch {Check ($_.Exception.Message -ceq 'HBA_OS_PROTOCOL_REJECTED')}
# Exercise include expansion, lexical directory ordering, optional absence and name lists.
$originalRead=$read
$extra=@{}; foreach($key in $aux.Keys){$extra[$key]=$aux[$key]}
$read={param($p) if($p -eq $plan.Files[0].Path){[pscustomobject]@{Bytes=$script:bytes;LinkCount=1}}elseif($extra.ContainsKey($p)){[pscustomobject]@{Bytes=$extra[$p];LinkCount=1}}else{$null}}
$child='C:\fixture\child.conf';$extra[$child]=[Text.Encoding]::UTF8.GetBytes('host all all ::1/128 reject')
$plan.Files+= [pscustomobject]@{Path=$child;Sha256=(Get-HbaOsBytesHash $extra[$child]);Kind='HBA'}
Set-Text 'include child.conf';Check (@(Run)[0] -ceq 'HBA_OS_COUNTS|7|0|1|0')
$extra[$child]=[Text.Encoding]::UTF8.GetBytes('include pg_hba.conf');$plan.Files[-1].Sha256=Get-HbaOsBytesHash $extra[$child];Rejected {Run}
$extra[$child]=[Text.Encoding]::UTF8.GetBytes('host all all ::1/128 reject');$plan.Files[-1].Sha256=Get-HbaOsBytesHash $extra[$child]
Set-Text "host all all 127.0.0.1/32 scram-sha-256`nhost all all ::1/128 reject";Check (@(Run)[0] -ceq 'HBA_OS_COUNTS|7|0|2|0')
$plan.Files=@($plan.Files[0..5]);$read=$originalRead;Set-Text $text
$oldsec=$sec
foreach($mode in @('NULL','OWNER','UNSUPPORTED','READ')) {
 $sec={param($p) [pscustomobject]@{OwnerSid=if($mode -eq 'OWNER'){'S-1-1-0'}else{'S-1-5-18'};NullDacl=($mode -eq 'NULL');Aces=@([pscustomobject]@{Sid='S-1-1-0';Allow=$true;Rights=1;InheritOnly=$false;Unsupported=($mode -eq 'UNSUPPORTED')})}}
 Rejected {Run}
}
$sec=$oldsec
$reads=0;$read={param($p) $script:reads++;[pscustomobject]@{Bytes=$script:bytes;LinkCount=if($script:reads -gt 1){2}else{1}}};Rejected {Run};$read=$originalRead
Set-Text (('host all all 127.0.0.1/32 reject'+"`n")*257);Rejected {Run};Set-Text $text
$oldruntime=$runtime;$runtime={@{ProcessId=11;ParentProcessId=10;ExecutablePath=$plan.RuntimeExecutablePath;ExecutableSha256=$plan.RuntimeExecutableSha256;CommandSha256=$plan.RuntimeCommandSha256;PostmasterPid=11;ListenerOwns5432Loopback=$false}};Rejected {Run};$runtime=$oldruntime
Check (@(Run)[-1] -ceq 'HBA_OS_REVIEW_COMPLETE')
$old=$plan.TrustedSids
foreach($sid in @('S-1-1-0','S-1-5-11','S-1-5-32-545','S-1-5-32-546','S-1-5-7')) {$plan.TrustedSids=@($sid);Rejected {Run}}
$plan.TrustedSids=$old
$old=$plan.ConfigPaths;$plan.ConfigPaths=@();Rejected {Run};$plan.ConfigPaths=$old
$old=$plan.ServiceCommandSha256;$plan.ServiceCommandSha256='invalid';Rejected {Run};$plan.ServiceCommandSha256=$old
$old=$aux['C:\fixture\PG_VERSION'];$aux['C:\fixture\PG_VERSION']=[Text.Encoding]::UTF8.GetBytes('17');$plan.Files[1].Sha256=Get-HbaOsBytesHash $aux['C:\fixture\PG_VERSION'];Rejected {Run};$aux['C:\fixture\PG_VERSION']=$old;$plan.Files[1].Sha256=Get-HbaOsBytesHash $old
$originalsec=$sec
$sec={param($p) throw 'PRIVATE_REPARSE_DETAIL'};Rejected {Run}
$sec={param($p) [pscustomobject]@{OwnerSid='S-1-5-18';NullDacl=$false;Unsupported=$true;Aces=@()}};Rejected {Run}
$sec=$originalsec
$ticks=0
Rejected {Invoke-HbaOsReview -Plan $plan -ReadFile $read -ReadDirectory {param($p) @{Entries=@()}} -ReadSecurity $sec -ReadService $service -ReadRuntime $runtime -Clock {$script:ticks++; [DateTime]::new(2026,1,1).AddSeconds($script:ticks*31)}}
$plan.Directories=@([pscustomobject]@{Path='C:\fixture';EntriesSha256=(Get-HbaOsBytesHash ([byte[]]@()))})
$dirReads=0
Rejected {Invoke-HbaOsReview -Plan $plan -ReadFile $read -ReadDirectory {param($p) $script:dirReads++;@{Entries=if($script:dirReads -eq 1){@()}else{@('changed')}}} -ReadSecurity $sec -ReadService $service -ReadRuntime $runtime}
$plan.Directories=@()
foreach($bad in @('HBA_OS_COUNTS|0|0|1|0','HBA_OS_COUNTS|6|0|0|0','HBA_OS_COUNTS|6|0|1|1')) {
 try {ConvertFrom-HbaOsReviewProtocol (($result -join "`n") -replace '^HBA_OS_COUNTS[^\n]+',$bad) | Out-Null;throw 'EXPECTED'}catch{Check ($_.Exception.Message -ceq 'HBA_OS_PROTOCOL_REJECTED')}
}
# Parser expansion fixtures; never inspect an OS file.
$savedFiles=$plan.Files;$savedRead=$read;$savedDirs=$plan.Directories
$fixture=@{}
function Add-Fixture($path,$kind,$value) {$b=[Text.Encoding]::UTF8.GetBytes($value);$fixture[$path]=$b;$plan.Files += [pscustomobject]@{Path=$path;Kind=$kind;Sha256=(Get-HbaOsBytesHash $b)}}
$read={param($p) if($fixture.ContainsKey($p)){@{Bytes=$fixture[$p];LinkCount=1}}elseif($aux.ContainsKey($p)){@{Bytes=$aux[$p];LinkCount=1}}elseif($p -eq $plan.HbaPath){@{Bytes=$script:bytes;LinkCount=1}}else{$null}}
Add-Fixture 'C:\fixture\rules\01.conf' 'HBA' 'host all all 127.0.0.1/32 reject'
$entries=@('01.conf');$plan.Directories=@([pscustomobject]@{Path='C:\fixture\rules';EntriesSha256=(Get-HbaOsBytesHash ([Text.Encoding]::UTF8.GetBytes('01.conf')))})
Set-Text 'include_dir rules'
$r=@(Invoke-HbaOsReview -Plan $plan -ReadFile $read -ReadDirectory {param($p) @{Entries=$entries}} -ReadSecurity $sec -ReadService $service -ReadRuntime $runtime);Check ($r[0] -ceq 'HBA_OS_COUNTS|7|1|1|0')
$plan.Files=$savedFiles;$fixture=@{};$plan.Files += [pscustomobject]@{Path='C:\fixture\absent.conf';Kind='OPTIONAL_MISSING';Sha256=$null}
$plan.Directories=@([pscustomobject]@{Path='C:\fixture';EntriesSha256=(Get-HbaOsBytesHash ([byte[]]@()))})
Set-Text "include_if_exists absent.conf`nhost all all 127.0.0.1/32 reject";Check (@(Run)[0] -ceq 'HBA_OS_COUNTS|7|1|1|1')
$plan.Directories=@();Rejected {Run}
$plan.Files=$savedFiles;Add-Fixture 'C:\fixture\names' 'NAMES' 'sportstats_backup'
Set-Text 'host @names all 127.0.0.1/32 reject';Check (@(Run)[0] -ceq 'HBA_OS_COUNTS|7|0|1|0')
$fixture['C:\fixture\names']=[Text.Encoding]::UTF8.GetBytes('@nested');$plan.Files[-1].Sha256=Get-HbaOsBytesHash $fixture['C:\fixture\names'];Rejected {Run}
$plan.Files=$savedFiles;$fixture=@{}
Set-Text 'host "a""b" all 127.0.0.1/32 reject';Rejected {Run}
foreach($invalid in @([byte[]]@(239,187,191,104),[byte[]]@(255,254,104),[byte[]]@(195,40))) {$script:bytes=$invalid;$plan.Files[0].Sha256=Get-HbaOsBytesHash $invalid;Rejected {Run}}
$script:bytes=[byte[]]::new(262145);$plan.Files[0].Sha256=Get-HbaOsBytesHash $script:bytes;Rejected {Run};Set-Text $text
# Aggregate size exceeds 2MiB while each individual file remains within 256KiB.
foreach($n in 1..9){Add-Fixture ('C:\fixture\blob'+$n) 'CONTROL' ('x'*262144)}
Rejected {Run};$plan.Files=$savedFiles;$fixture=@{}
foreach($n in 1..9){$next=if($n -lt 9){'include level'+($n+1)+'.conf'}else{'host all all 127.0.0.1/32 reject'};Add-Fixture ('C:\fixture\level'+$n+'.conf') 'HBA' $next}
Set-Text 'include level1.conf';Rejected {Run}
$plan.Files=$savedFiles;$plan.Directories=$savedDirs;$read=$savedRead;Set-Text $text
# Independent finite policy truth table, NOT a PostgreSQL HBA interpreter.
# The documented seven-rule prefix permits one exact role/database/IPv4 path;
# remaining role paths reject before pre-existing broad administrator/app rules.
function Model-Policy($role,$db,$path,$replication,$prefixFirst) {
 $oldAllows=($path -in @('ipv4','ipv6','local'))
 if(!$prefixFirst -and $oldAllows){return 'OLD_ALLOW'}
 if($role -ceq 'sportstats_backup') {
  if($db -ceq 'sportstats_test' -and $path -ceq 'ipv4' -and !$replication){return 'SCRAM'}
  return 'REJECT'
 }
 if($quotedAll){return 'NO_MATCH'}
 if($oldAllows){return 'OLD_ALLOW'}
 'NO_MATCH'
}
Check ((Model-Policy 'sportstats_backup' 'sportstats_test' 'ipv4' $false $true) -ceq 'SCRAM')
foreach($scenario in @(@('other','ipv4',$false),@('sportstats_test','ipv6',$false),@('sportstats_test','local',$false),@('sportstats_test','ipv4',$true),@('sportstats_test','remote',$false))) {Check ((Model-Policy 'sportstats_backup' $scenario[0] $scenario[1] $scenario[2] $true) -ceq 'REJECT')}
foreach($role in @('postgres','application')) {foreach($path in @('ipv4','ipv6','local')){Check ((Model-Policy $role 'other' $path $false $true) -ceq 'OLD_ALLOW')}}
Check ((Model-Policy 'sportstats_backup' 'other' 'ipv6' $false $false) -ceq 'OLD_ALLOW')
function Model-NameMatch($token,[bool]$quoted,$candidate) {($token -ceq 'all' -and !$quoted) -or $token -ceq $candidate}
Check (!(Model-NameMatch 'all' $true 'sportstats_backup'))
Check (Model-NameMatch 'all' $true 'all')
Check (Model-NameMatch 'all' $false 'sportstats_backup')
Write-Output "HBA_OS_ENGINE_TEST_PASS|$count"







