# Package only a fresh launcher build. No copying the build directory.
param([Parameter(Mandatory)][string]$Package)
$ErrorActionPreference='Stop'
$root=(Get-Item "$PSScriptRoot/../..").FullName
. "$PSScriptRoot/Release.ps1"
. "$PSScriptRoot/Inventory.ps1"
$localRecord=Get-Content -LiteralPath "$Package/provenance.local.json" -Raw|ConvertFrom-Json
$stockPath=if(Test-Path -LiteralPath "$root/tools/g6/SourceBuild.ps1"){"$Package/stock.txt"}else{"$root/input/stock.txt"}
Assert-RecordedInventory (Get-ApprovedInventory) $localRecord $Package $stockPath
Assert-ReleaseSnapshot $localRecord.source (Get-ReleaseSnapshot $root (Get-ProductionPaths $root))
$release=Get-Content -LiteralPath "$Package/build.json" -Raw|ConvertFrom-Json
$inputs=[ordered]@{
    'ShelterVR.exe'="$Package/ShelterVR.exe"
    'ShelterVR Maintenance.exe'="$Package/ShelterVR Maintenance.exe"
    'README.txt'="$root/release/README.txt"
    'LICENSE.txt'="$root/LICENSE"
    'LICENSE-OpenVR.txt'="$Package/LICENSE-OpenVR.txt"
    'LICENSE-LLVM.txt'="$root/local/deps/llvm-mingw-20261202-ucrt-x86_64/LICENSE.TXT"
    'THIRD-PARTY-NOTICES.txt'="$root/release/THIRD-PARTY-NOTICES.txt"
}
$files=[ordered]@{}
foreach($file in $inputs.Keys){
    $files[$file]=(Get-FileHash -LiteralPath $inputs[$file]).Hash
    $bytes=[IO.File]::ReadAllBytes($inputs[$file])
    # Include unaligned UTF-16 resources and executable strings.
    $text=[Text.Encoding]::ASCII.GetString($bytes).Replace([string][char]0,'')
    if($text -match '(?i)[a-z]:[\\/](Users|SteamLibrary|Program Files)[\\/]|[\\/]Projects[\\/]ShelterVR|[\\/]local[\\/]g[1-7][\\/]'){throw "Private path in $file"}
}
if($release.cecil -cnotmatch '^[A-F0-9]{64}$' -or $release.cecil -cne $localRecord.resources.cecil -or
    $files['ShelterVR.exe'] -cne $release.sha256 -or
    $files['ShelterVR Maintenance.exe'] -cne $release.maintenance -or
    $files['LICENSE-OpenVR.txt'] -cne 'F56FF606104D4EF18E617921A75C73AD73B5A1A1D70C69590C29DE16919E04AD' -or
    $files['LICENSE-LLVM.txt'] -cne '8D85C1057D742E597985C7D4E6320B015A9139385CFF4CBAE06FFC0EBE89AFEE'){throw 'Release inputs changed'}
Write-VerifiedArchive $Package 'ShelterVR-1.0.1-windows.zip' $inputs $files $release.cecil
