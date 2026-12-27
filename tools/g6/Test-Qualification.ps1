# Fresh shell after NuGet verification. Review revision and policy digest independently.
param([Parameter(Mandatory)][string]$Package,
      [Parameter(Mandatory)][string]$Revision,
      [Parameter(Mandatory)][string]$InventoryDigest)
$ErrorActionPreference='Stop'
Set-StrictMode -Version 3
. "$PSScriptRoot/Release.ps1"
. "$PSScriptRoot/Inventory.ps1"
$root=(Get-Item "$PSScriptRoot/../..").FullName
$folder=(Get-Item -LiteralPath $Package).FullName
$policy=Get-ApprovedInventory
$record=Get-Content -LiteralPath "$folder/provenance.local.json" -Raw -Encoding UTF8|ConvertFrom-Json
Assert-ReviewedSource $policy $record $Revision $InventoryDigest
Assert-ReleaseSnapshot $record.source (Get-ReleaseSnapshot $root (Get-ProductionPaths $root))
$stockPath="$root/input/stock.txt"
$build=Get-Content -LiteralPath "$folder/build.json" -Raw|ConvertFrom-Json
if(Test-Path -LiteralPath "$PSScriptRoot/SourceBuild.ps1"){
    $stockPath="$folder/stock.txt"
    if($build.candidate -cnotmatch '^build-[0-9a-f]{32}$'){throw 'Missing player identity'}
    $player="$root/local/g3/$($build.candidate)"
    Assert-PinnedFile "$player/verification.json" $record.playerVerification
    $verified=Get-Content -LiteralPath "$player/verification.json" -Raw -Encoding UTF8|ConvertFrom-Json
    Assert-ReleaseSnapshot $record.source $verified.playerSource
    if(!$verified.player -or !$verified.passed -or $verified.name -cne $build.candidate -or
        $verified.observer -cne $record.managed -or $verified.plugin -cne $record.native){throw 'Player record mismatch'}
    $embedded=Get-Content -LiteralPath "$folder/embedded.json" -Raw|ConvertFrom-Json
    $actual=@{}; $expected=@{}
    foreach($item in $embedded.psobject.Properties){$actual.Add($item.Name,$item.Value)}
    foreach($item in $record.resources.psobject.Properties){$expected.Add($item.Name,$item.Value)}
    Assert-InventoryMap $expected $actual
}else{
    $player=$folder
}
Assert-RecordedInventory $policy $record $folder $stockPath
Assert-PinnedFile "$player/ShelterVR.G1B.dll" $record.managed
Assert-PinnedFile "$player/ShelterVRG3.dll" $record.native
Assert-PinnedFile "$folder/ShelterVR.exe" $build.sha256
Assert-PinnedFile "$folder/ShelterVR Maintenance.exe" $build.maintenance
$zip="$folder/ShelterVR-1.0.1-windows.zip"
$public=Get-Content -LiteralPath "$zip.build.json" -Raw|ConvertFrom-Json
if($public.files.'ShelterVR.exe' -cne $build.sha256 -or $public.files.'ShelterVR Maintenance.exe' -cne $build.maintenance -or
    $public.cecil -cne $policy.cecil -or $build.cecil -cne $policy.cecil -or $public.openvr -cne '2.5.1' -or
    $public.toolchain -cne 'llvm-mingw-20261202-ucrt-x86_64' -or $public.game -ne 2429448 -or
    $public.platform -cne 'Windows x64'){throw 'Public build record mismatch'}
if(Compare-Object @('archive','archiveSha256','files','cecil','openvr','toolchain','platform','game') @($public.psobject.Properties.Name) -CaseSensitive){
    throw 'Unexpected public fields'
}
Assert-PinnedFile "$root/release/README.txt" $public.files.'README.txt'
Assert-PinnedFile "$root/LICENSE" $public.files.'LICENSE.txt'
Assert-PinnedFile "$root/release/THIRD-PARTY-NOTICES.txt" $public.files.'THIRD-PARTY-NOTICES.txt'
if($public.files.'LICENSE-OpenVR.txt' -cne $policy.sdk.LICENSE -or
   $public.files.'LICENSE-LLVM.txt' -cne '8D85C1057D742E597985C7D4E6320B015A9139385CFF4CBAE06FFC0EBE89AFEE'){throw 'License mismatch'}
Assert-ReleaseArchive $zip $public
# Read the managed container as data. Never load the player assembly into the CLR.
$cecil="$root/local/deps/mono.cecil-0.11.6/Mono.Cecil.dll"
Assert-PinnedFile $cecil $policy.cecil
if('Mono.Cecil.ModuleDefinition' -as [type]){throw 'Use a fresh PowerShell session'}
$null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($cecil))
$module=[Mono.Cecil.ModuleDefinition]::ReadModule("$folder/ShelterVR.exe")
try{Assert-EmbeddedResources $module.Resources $record.resources}
finally{$module.Dispose()}
"PASS provenance only $Revision $InventoryDigest $($public.archiveSha256)"
