# Fresh x64 Windows PowerShell. Compile only source fragments and inert dependencies.
$ErrorActionPreference='Stop'
Set-StrictMode -Version 3
$root=(Get-Item "$PSScriptRoot/../..").FullName
$src="$root\src\g6\Launcher.cs"
if((Get-FileHash -LiteralPath $src).Hash -cne 'EF7F035DFC6D174DC6F85E4F9929B578317C044736897B3EC7714DB3D047BE83'){
    throw 'Review launcher changes and fixture isolation before updating the pin'
}
$text=[IO.File]::ReadAllText($src)
function Get-Fragment($From,$To){
    $start=$text.IndexOf($From,[StringComparison]::Ordinal)
    $end=$text.IndexOf($To,$start,[StringComparison]::Ordinal)
    if($start -lt 0 -or $end -le $start){throw "Missing fragment $From"}
    $text.Substring($start,$end-$start)
}
$code='using System; using System.IO; using System.Linq; using System.Text.RegularExpressions;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;
using AbandonedMutexException = System.Threading.AbandonedMutexException;
public static partial class Lifecycle {
'
$code+=Get-Fragment 'internal static string[] Libraries' 'internal static string Profile'
$code+=Get-Fragment 'internal static ProcessStartInfo StartInfo' 'static void Report'
$code+=Get-Fragment 'static string Ready' 'static string Browse'
$code+=Get-Fragment 'static ProcessStartInfo PrepareStart' 'static void Manage'
$code+='static void Manage() {
    var form=new Widget();
    var info=new Widget();
    var path=new Widget { Text=Discover() };
    var remove=new Widget();
    const string notice="fixture";
'
$code+=Get-Fragment 'EventHandler run=' 'repair.Click+=run'
$code+='    run(scenario=="repair" || scenario=="fail-install" ? new Widget() : remove, EventArgs.Empty);
}
'
$code+=$text.Substring($text.IndexOf('enum Mode'))
$portable="$root\src\g6\Portable.cs"
if((Get-FileHash -LiteralPath $portable).Hash -cne 'A9574D8128F869765FF330127CC46F6061909B9883E5B60E1F07B9199A4C8A6E'){
    throw 'Review the production readiness boundary before updating the Portable pin'
}
$text=[IO.File]::ReadAllText($portable)
$code+='static class Production {'
$code+=Get-Fragment 'internal static string CheckRuntime' 'internal static void Plain'
$code+='}'
$ready="$root\src\g6"
$adapter=[IO.File]::ReadAllText("$ready\Observer.cs").Replace('using Process = System.Diagnostics.Process;','using Process = Fixture.FakeProcess;')
if($adapter.Contains('System.Diagnostics') -or !$adapter.Contains('using Process = Fixture.FakeProcess;')){throw 'Observer isolation failed'}
$work=Join-Path ([IO.Path]::GetTempPath()) ('lifecycle-'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($work)
try{
    [IO.File]::WriteAllText("$work\Sequence.cs",$code)
    [IO.File]::WriteAllText("$work\Adapter.cs",$adapter)
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:library /warnaserror+ /platform:x64 "/out:$work\Fixture.dll" "$work\Sequence.cs" "$work\Adapter.cs" "$PSScriptRoot\Fixture.cs" "$root\tests\readiness\FakeProcess.cs" "$ready\Readiness.cs"
    if($LASTEXITCODE){throw 'Fixture compilation failed'}
    $null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$work\Fixture.dll"))
}finally{
    foreach($leaf in 'Sequence.cs','Adapter.cs','Fixture.dll'){[IO.File]::Delete("$work/$leaf")}
    [IO.Directory]::Delete($work)
}
function Assert-Calls($Name,$Expected,$Cause='',[string[]]$Arguments=@()){
    $actual=[Lifecycle]::Run($Name,$Arguments)
    if($actual -cne $Expected -or ![Lifecycle]::Error.Contains($Cause) -or (!$Cause -and [Lifecycle]::Error)){
        throw "$Name expected [$Expected] observed [$actual] $([Lifecycle]::Error)"
    }
    "PASS $Name $Arguments"
}
$lock='root mutex lock'
$check="$lock closed discover source capture ready"
$prepared="$check install profile session closed"
$start="$prepared recheck start"
$exit="$start grant handoff wait exit dispose unlock"
Assert-Calls stable "0 $exit"
Assert-Calls select ("0 "+$exit.Replace('discover source','discover browse'))
Assert-Calls cancel "0 $lock closed discover browse unlock"
Assert-Calls duplicate "1 $lock unlock error" 'already running'
Assert-Calls abandoned "0 $exit"
Assert-Calls busy "1 $lock closed release release unlock error" 'Close Shelter'
Assert-Calls initial "1 $check unlock warning" 'enumeration failed for vrmonitor'
Assert-Calls denied "1 $check unlock warning" 'start time: denied'
Assert-Calls recheck-denied "1 $prepared recheck unlock warning" 'session: denied'
Assert-Calls recheck-enumeration "1 $prepared recheck unlock warning" 'enumeration failed for vrmonitor'
Assert-Calls fail-install "1 $check install unlock error" 'install'
Assert-Calls fail-profile "1 $check install profile unlock error" 'profile'
Assert-Calls fail-session "1 $check install profile session unlock error" 'session'
Assert-Calls race "1 $prepared release release unlock error" 'Close Shelter'
Assert-Calls empty "1 $prepared unlock warning" 'identity changed during preparation'
Assert-Calls restart "1 $prepared recheck unlock warning" 'SteamVR identity changed:'
Assert-Calls lost "1 $prepared recheck unlock warning" 'no verified live process'
Assert-Calls mismatch "1 $prepared recheck unlock warning" 'identity changed during preparation'
Assert-Calls fail-start "1 $start unlock error" 'start'
Assert-Calls early "0 $exit"
Assert-Calls fail-wait "1 $start grant handoff wait dispose unlock error" 'wait'
Assert-Calls nonzero "1 $exit error" 'Shelter closed unexpectedly. See the Session folder.'
Assert-Calls install "0 $lock closed install unlock" '' @('--install','X:\Stock')
Assert-Calls uninstall "0 $lock closed remove unlock" '' @('--uninstall')
Assert-Calls invalid '1 stderr' 'Expected --manage' @('--install')
$ui="$lock discover source"
Assert-Calls repair "0 $ui refresh closed install close unlock" '' @('--manage')
Assert-Calls remove "0 $ui confirm refresh closed remove close unlock" '' @('--manage')
Assert-Calls decline "0 $ui confirm unlock" '' @('--manage')
Assert-Calls fail-install "0 $ui refresh closed install error unlock" 'install' @('--manage')
