# Entry point for the standalone source tree.
param([Parameter(Mandatory)][string]$GameDirectory)
$ErrorActionPreference='Stop'
if($PSVersionTable.PSEdition -ne 'Desktop' -or ![Environment]::Is64BitProcess){throw 'Use x64 Windows PowerShell 5.1'}
$root=$PSScriptRoot
$game=(Get-Item -LiteralPath $GameDirectory).FullName
if(($root+'\').StartsWith($game+'\',[StringComparison]::OrdinalIgnoreCase) -or
   ($game+'\').StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Keep source and game separate'}
function Check($File,$Hash){
    if((Get-FileHash -LiteralPath $File).Hash -cne $Hash){throw "Unexpected input $File"}
}
. "$root/tools/g6/Release.ps1"
. "$root/tools/g6/Inventory.ps1"
$policy=Get-ApprovedInventory
Assert-PinnedFile "$root/input/stock.txt" $policy.stock
Assert-PinnedFile "$root/input/Prepare.ps1" $policy.prepare
$manifest=Get-Content -LiteralPath "$root/input/pins.json" -Raw|ConvertFrom-Json
$sdkPins=@{}
foreach($pin in $manifest.sdk.psobject.Properties){$sdkPins.Add($pin.Name,$pin.Value)}
$original=Read-Deployment "$root/input/stock.txt"
Assert-ApprovedInputs $policy $root $original "$root/input/prepared.txt" $sdkPins $manifest.cecil $policy.llvmArchive
Assert-ManagedList $manifest.sources
foreach($row in Get-Content "$root/input/stock.txt"){
    $hash,$name=$row.Split(' ',2)
    Check "$game/$name" $hash
}
$deps="$root/local/deps"
$sdk="$deps/openvr-2.5.1"
$cecil="$deps/mono.cecil-0.11.6/Mono.Cecil.dll"
Assert-PinnedFile "$deps/llvm-mingw-20261202-ucrt-x86_64.zip" $policy.llvmArchive
. "$root/tools/g2a/Toolchain.ps1"
if($archiveHash -cne $policy.llvmArchive){throw 'Toolchain pin changed'}
$sourcePaths=@(Get-ProductionPaths $root)
$snapshot=Get-ReleaseSnapshot $root $sourcePaths
$out="$root/local/release-"+[guid]::NewGuid().ToString('N')
$null=New-Item -ItemType Directory -Path $out
$legacy="$env:WINDIR/Microsoft.NET/Framework/v3.5/csc.exe"
$managed="$game/Shelter_Data/Managed"
$observer="$out/ShelterVR.G1B.dll"
$plugin="$out/ShelterVRG3.dll"
$files=@($manifest.sources|ForEach-Object {(Get-Item -LiteralPath "$root/$_").FullName})
$oldPath,$oldTmp,$oldTemp=$env:PATH,$env:TMP,$env:TEMP
try{
    $env:TEMP=$env:TMP=$out
    $env:PATH="$bin;$env:SystemRoot\System32;$env:SystemRoot"
    & "$bin/i686-w64-mingw32-clang++.exe" -std=c++17 -O2 -Wall -Wextra -Werror -fno-rtti -fno-exceptions -nostdlib++ '-Wl,--no-insert-timestamp,--dynamicbase,--nxcompat' -isystem $sdk "-I$root/src/g3" -DSHELTERVR_PLAYER -s -shared "$root/src/g3/Plugin.cpp" -luser32 -lopengl32 -o $plugin
    if($LASTEXITCODE){throw 'Native build failed'}
    $nativeHash=Get-ReleaseHash $plugin
    & $legacy /nologo /noconfig /nostdlib+ /target:library /optimize+ /warnaserror+ '/define:G1C;G3;PLAYER' "/out:$observer" "/reference:$managed/mscorlib.dll" "/reference:$managed/UnityEngine.dll" @files
    if($LASTEXITCODE){throw 'Managed build failed'}
    $managedHash=Get-ReleaseHash $observer
    $resources=@("/resource:$root/input/stock.txt,stock","/resource:$root/input/Prepare.ps1,prepare","/resource:$cecil,cecil")
    $rows=foreach($row in Get-Content "$root/input/prepared.txt"){
        $hash,$name=$row.Split(' ',2)
        $path=switch -Wildcard ($name){
            '*/ShelterVR.G1B.dll' {$observer}
            '*/ShelterVRG3.dll' {$plugin}
            'VR/openvr*' {"$sdk/"+$name.Substring(3)}
            'VR/pad-*' {"$root/tools/g3/"+$name.Substring(3)}
        }
        if($path){
            $hash=(Get-FileHash -LiteralPath $path).Hash
            $resources+="/resource:$path,$name"
        }
        "$hash $name"
    }
    if($resources.Count -ne 17 -or $rows.Count -ne 71){throw 'Unexpected resource list'}
    $rows|Set-Content "$out/prepared.txt" -Encoding ascii
    $resources+="/resource:$out/prepared.txt,prepared"
    $inventory=Get-CheckedResources $policy $root $out $resources $managedHash $nativeHash
    $automation=[System.Management.Automation.PowerShell].Assembly.Location
    & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warnaserror+ "/out:$out/ShelterVR.exe" "/reference:$automation" @resources "$root\src\g6\Portable.cs" "$root\src\g6\Launcher.cs" "$root\tools\g3\LaunchFocus.cs" "$root\src\g6\Readiness.cs" "$root\src\g6\Observer.cs"
    if($LASTEXITCODE){throw 'Launcher build failed'}
    & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warnaserror+ "/out:$out/ShelterVR Maintenance.exe" "$root\src\g6\Maintenance.cs"
    if($LASTEXITCODE){throw 'Maintenance compile failed'}
}finally{$env:PATH,$env:TMP,$env:TEMP=$oldPath,$oldTmp,$oldTemp}
Copy-Item "$sdk/LICENSE" "$out/LICENSE-OpenVR.txt"
Assert-ReleaseSnapshot $snapshot (Get-ReleaseSnapshot $root $sourcePaths)
Assert-ReleaseSnapshot $inventory (Get-ReleaseResources $resources)
@{sha256=(Get-FileHash "$out/ShelterVR.exe").Hash;maintenance=(Get-FileHash "$out/ShelterVR Maintenance.exe").Hash;cecil=$manifest.cecil}|ConvertTo-Json|Set-Content "$out/build.json"
[ordered]@{source=$snapshot;resources=$inventory;sdk=$manifest.sdk;llvmArchive=$archiveHash;cecil=$manifest.cecil
    approval=$policy.digest;managed=$managedHash;native=$nativeHash;buildRecord=Get-ReleaseHash "$out/build.json"} |
    ConvertTo-Json -Depth 12 | Set-Content -LiteralPath "$out/provenance.local.json" -Encoding UTF8
& "$root/tools/g6/Package.ps1" -Package $out
