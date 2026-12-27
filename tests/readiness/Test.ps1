# Windows PowerShell 5.1, fresh shell. Compile the real adapter but load ONLY the fake-linked fixture.
$ErrorActionPreference='Stop'
Set-StrictMode -Version 3
. "$PSScriptRoot/../../tools/g2b/Readiness.ps1"
$csc="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
$work=Join-Path ([IO.Path]::GetTempPath()) ('ready-'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($work)
$production=(Get-Item "$PSScriptRoot/../../src/g6").FullName
$policy="$production\Readiness.cs"
$observer="$production\Observer.cs"
try {
    & $csc /nologo /target:library /warnaserror+ /platform:x64 "/out:$work/Check.dll" $policy $observer
    if($LASTEXITCODE){throw 'Framework compilation failed'}
    $source=[IO.File]::ReadAllText($observer)
    $alias='using Process = System.Diagnostics.Process;'
    if(!$source.Contains($alias)){throw 'Missing process alias'}
    $fake=$source.Replace($alias,'using Process = Fixture.FakeProcess;')
    if($fake.Contains('System.Diagnostics')){throw 'Live API in fixture'}
    [IO.File]::WriteAllText("$work/Adapter.cs",$fake)
    & $csc /nologo /target:library /warnaserror+ /platform:x64 "/out:$work\Synthetic.dll" $policy "$work\Adapter.cs" "$PSScriptRoot\FakeProcess.cs"
    if($LASTEXITCODE){throw 'Synthetic compilation failed'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$work/Synthetic.dll"))
} finally {
    foreach($leaf in 'Adapter.cs','Synthetic.dll','Check.dll'){[IO.File]::Delete("$work/$leaf")}
    [IO.Directory]::Delete($work)
}

function New-Observation($Name,$Id,$Session=2,$Live=$true,$Start=639000000000000000L,$Issues=''){
    [ShelterVR.Readiness.Observation]@{Name=$Name;Id=$Id;Session=$Session;Start=$Start;Live=$Live;Issues=$Issues}
}
$normal=@((New-Observation vrserver 10),(New-Observation vrcompositor 20),(New-Observation vrmonitor 30))
$key='2 vrserver=10/639000000000000000 vrcompositor=20/639000000000000000 vrmonitor=30/639000000000000000'
$script:accepted=$script:refused=0
function Compare-Decision($Label,[object[]]$Rows,$Reason='',$Expected='',$Session=2,$Wanted=$key){
    $reference=$actual=$report=$null
    $failure=$errorText=''
    try {$reference=@(Select-ReadyIdentity $Rows $Session $Expected 6>&1)}
    catch {$failure=$_.Exception.Message}
    try {$actual=[ShelterVR.Readiness.ReadinessPolicy]::Select($Rows,$Session,$Expected,[ref]$report)}
    catch [Management.Automation.MethodInvocationException] {$errorText=$_.Exception.InnerException.Message}
    if($Reason){
        if(!$failure.Contains($Reason) -or $failure -cne $errorText -or $null -ne $actual){
            throw "$Label expected $Reason, PS [$failure], C# [$errorText]"
        }
        $script:refused++
    }else{
        if($failure -or $errorText -or $actual -cne $Wanted -or $reference.Count -ne 2 -or
           $reference[1] -cne $actual -or [string]$reference[0] -cne $report){
            throw "$Label expected $Wanted, PS [$reference $failure], C# [$report $actual $errorText]"
        }
        $script:accepted++
    }
    "PASS $Label"
}
Compare-Decision baseline $normal
Compare-Decision stable $normal '' $key
Compare-Decision reordered @($normal[2],$normal[0],$normal[1]) '' $key
Compare-Decision unrelated ($normal+(New-Observation ignored 0))
Compare-Decision empty @() 'vrserver missing'
Compare-Decision zero-session $normal 'interactive Windows session' '' 0
Compare-Decision negative-session $normal 'interactive Windows session' '' -1
Compare-Decision case-sensitive $normal 'identity changed' $key.ToUpperInvariant()
Compare-Decision changed-session @((New-Observation vrserver 10 3),(New-Observation vrcompositor 20 3),(New-Observation vrmonitor 30 3)) 'identity changed' $key 3
foreach($row in $normal){
    $name=$row.Name
    $others=@($normal|Where-Object Name -ne $name)
    Compare-Decision "$name absent" $others "$name missing"
    Compare-Decision "$name duplicate" ($normal+(New-Observation $name 90)) 'duplicate live'
    Compare-Decision "$name exited" ($others+(New-Observation $name 90 2 $false)) 'status=exited'
    Compare-Decision "$name foreign only" ($others+(New-Observation $name 90 1)) 'status=other-session'
    Compare-Decision "$name foreign denied" ($normal+(New-Observation $name 90 1 $null $null 'denied'))
    Compare-Decision "$name stale" ($normal+(New-Observation $name $null $null $false $null))
    Compare-Decision "$name replacement" ($others+(New-Observation $name 91)) 'identity changed' $key
    Compare-Decision "$name recycled PID" ($others+(New-Observation $name $row.Id 2 $true ($row.Start+1))) 'identity changed' $key
}
foreach($bad in @(
    (New-Observation vrserver $null),(New-Observation vrserver 0),(New-Observation vrserver -1),
    (New-Observation vrserver 9 $null),(New-Observation vrserver 9 2 $null),
    (New-Observation vrserver 9 2 $true $null),(New-Observation vrserver 9 2 $true 0),
    (New-Observation vrserver 9 2 $true -1))){
    Compare-Decision "invalid $($bad.Id)/$($bad.Session)/$($bad.Live)/$($bad.Start)" ($normal+$bad) 'unverified metadata'
}
Compare-Decision probe ($normal+(New-Observation ShelterVRG2B 3)) 'Another G2B'
Compare-Decision foreign-probe ($normal+(New-Observation ShelterVRG2B 3 7)) 'Another G2B'
Compare-Decision unknown-probe ($normal+(New-Observation ShelterVRG2B 3 7 $null)) 'unverified metadata'
Compare-Decision exited-probe ($normal+(New-Observation ShelterVRG2B 3 $null $false $null))
Compare-Decision multiple-errors @($normal[0],$normal[0],(New-Observation ShelterVRG2B 3)) 'Another G2B' 'old'
Compare-Decision mixed-case @((New-Observation VrSeRvEr 10),$normal[1],$normal[2])
Compare-Decision shared-pid @((New-Observation vrserver 20),$normal[1],$normal[2]) '' '' 2 ($key.Replace('server=10','server=20'))
"Selector parity: $accepted accepted, $refused refused"

$first='2 vrserver=10/639000000000000010 vrcompositor=20/639000000000000020 vrmonitor=30/639000000000000030'
$cases=[ordered]@{initial='';stable='';restart='identity changed';id='ID: denied';session='session: denied'
    start='start time: denied';exit='exit status: denied';all='ID: denied, session: denied, start time: denied, exit status: denied'
    exited='status=exited';enumerate='SteamVR process enumeration failed for vrmonitor: denied';current='outer'}
foreach($case in $cases.Keys){
    [Fixture.FakeProcess]::Reset($case)
    $expected=if($case -eq 'initial'){''}else{$first}
    $result=$report=$null
    $message=''
    try{$result=[ShelterVR.Readiness.RuntimeObserver]::Check($expected,[ref]$report)}
    catch [Management.Automation.MethodInvocationException] {$message=$_.Exception.InnerException.Message}
    $queries=switch($case){
        current {''}
        enumerate {'vrserver vrcompositor vrmonitor'}
        default {'vrserver vrcompositor vrmonitor ShelterVRG2B'}
    }
    if(([Fixture.FakeProcess]::Queries -join ' ') -cne $queries -or
       [Fixture.FakeProcess]::Created -ne [Fixture.FakeProcess]::Disposed){throw "Ownership error $case"}
    if($cases[$case]){
        if(!$message.Contains($cases[$case]) -or $null -ne $result){throw "$case unexpected error $message"}
    }elseif($message -or $result -cne $first){throw "$case failed $message $result"}
    "PASS observer $case"
}
