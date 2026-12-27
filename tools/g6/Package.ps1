# Package only a fresh launcher build. No copying the build directory.
param([Parameter(Mandatory)][string]$Package)
$ErrorActionPreference='Stop'
$root=(Get-Item "$PSScriptRoot/../..").FullName
Add-Type -AssemblyName System.IO.Compression.FileSystem
$release=Get-Content "$Package/build.json" -Raw|ConvertFrom-Json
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
if($files['ShelterVR.exe'] -cne $release.sha256 -or
    $files['ShelterVR Maintenance.exe'] -cne $release.maintenance -or
    $files['LICENSE-OpenVR.txt'] -cne 'F56FF606104D4EF18E617921A75C73AD73B5A1A1D70C69590C29DE16919E04AD' -or
    $files['LICENSE-LLVM.txt'] -cne '8D85C1057D742E597985C7D4E6320B015A9139385CFF4CBAE06FFC0EBE89AFEE'){throw 'Release inputs changed'}
$sums=foreach($key in $files.Keys){"$($files[$key])  $key"}
$inputs['SHA256SUMS.txt']="$Package/SHA256SUMS.txt"
$sums|Set-Content -LiteralPath $inputs['SHA256SUMS.txt'] -Encoding ascii
$files['SHA256SUMS.txt']=(Get-FileHash -LiteralPath $inputs['SHA256SUMS.txt']).Hash
$name='ShelterVR-1.0.0-windows.zip'
$path=Join-Path $Package $name
$zip=[IO.Compression.ZipFile]::Open($path,'Create')
try{
    foreach($key in $inputs.Keys){
        $entry=$zip.CreateEntry($key)
        $entry.LastWriteTime=[DateTimeOffset]::new(1980,1,1,0,0,0,[TimeSpan]::Zero)
        $stream=$entry.Open()
        try {
            $data=[IO.File]::ReadAllBytes($inputs[$key])
            $stream.Write($data,0,$data.Length)
        } finally { $stream.Dispose() }
    }
}finally{$zip.Dispose()}
$hash=(Get-FileHash -LiteralPath $path).Hash
"$hash  $name"|Set-Content -LiteralPath "$path.sha256" -Encoding ascii
[ordered]@{archive=$name;archiveSha256=$hash;files=$files;cecil=$release.cecil
    openvr='2.5.1';toolchain='llvm-mingw-20261202-ucrt-x86_64';platform='Windows x64';game=2429448
}|ConvertTo-Json -Depth 4|Set-Content -LiteralPath "$path.build.json" -Encoding ascii
$path
