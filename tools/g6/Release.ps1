# Build-time only. Inspect archive members as data.
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Get-ReleaseHash($Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256 -ErrorAction Stop).Hash
}
function Assert-ReleaseArchive($Path,$Approved) {
    $names=@('ShelterVR.exe','ShelterVR Maintenance.exe','README.txt','LICENSE.txt',
        'LICENSE-OpenVR.txt','LICENSE-LLVM.txt','THIRD-PARTY-NOTICES.txt')
    $all=$names+'SHA256SUMS.txt'
    $name=[IO.Path]::GetFileName($Path)
    if($name -cne $Approved.archive -or $name -cnotmatch '^ShelterVR-\d+\.\d+\.\d+-windows\.zip$' -or
       (Compare-Object $all @($Approved.files.psobject.Properties.Name) -CaseSensitive)){
        throw 'Invalid approved inventory'
    }
    $hash=Get-ReleaseHash $Path
    if($hash -cne $Approved.archiveSha256){throw 'Archive digest mismatch'}
    $newline=[Environment]::NewLine
    if([IO.File]::ReadAllText("$Path.sha256") -cne "$hash  $name$newline"){throw 'Detached checksum mismatch'}
    $zip=[IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $seen=@{}
        foreach($entry in $zip.Entries){
            $key=$entry.FullName
            if($seen.ContainsKey($key)){throw "Duplicate member $key"}
            if($all -cnotcontains $key){throw "Unexpected member $key"}
            $stream=$entry.Open()
            try {$digest=(Get-FileHash -InputStream $stream -Algorithm SHA256).Hash}
            finally {$stream.Dispose()}
            if($digest -cne $Approved.files.$key){throw "Member mismatch $key"}
            $seen[$key]=$digest
        }
        if($seen.Count -ne $all.Count){throw 'Missing member'}
        $lines=foreach($key in $names){"$($seen[$key])  $key"}
        $expected=[Text.Encoding]::ASCII.GetBytes(($lines -join $newline)+$newline)
        $sha=[Security.Cryptography.SHA256]::Create()
        try {
            if([BitConverter]::ToString($sha.ComputeHash($expected)).Replace('-','') -cne $seen['SHA256SUMS.txt']){
                throw 'Internal checksums mismatch'
            }
        } finally {$sha.Dispose()}
    } finally {$zip.Dispose()}
}

# Never export worktree data. Source ZIPs have no reliable Git identity.
function Get-ReleaseSnapshot($Root,[string[]]$Paths) {
    $revision=$null
    $state='unversioned'
    $changes=@()
    if(Test-Path -LiteralPath "$Root/.git"){
        $revision=git --no-optional-locks -C $Root rev-parse --verify HEAD
        if($LASTEXITCODE -or $revision -cnotmatch '^[a-f0-9]{40}$'){throw 'Cannot identify revision'}
        $changes=@(git --no-optional-locks -C $Root status --porcelain=v1 --untracked-files=all)
        if($LASTEXITCODE){throw 'Cannot inspect worktree'}
        $state=if($changes.Count){'dirty'}else{'clean'}
    }
    $sources=[ordered]@{}
    foreach($p in ($Paths|Sort-Object -Unique)){
        $sources[$p]=Get-ReleaseHash "$Root/$p"
    }
    $tools=[ordered]@{
        legacy="$env:WINDIR/Microsoft.NET/Framework/v3.5/csc.exe"
        launcher="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        native="$Root/local/deps/llvm-mingw-20261202-ucrt-x86_64/bin/i686-w64-mingw32-clang++.exe"
        automation=[Management.Automation.PowerShell].Assembly.Location
    }
    $identities=[ordered]@{}
    foreach($key in $tools.Keys){
        $file=Get-Item -LiteralPath $tools[$key]
        $identities[$key]=[ordered]@{name=$file.Name;version=$file.VersionInfo.FileVersion;sha256=Get-ReleaseHash $file.FullName}
    }
    [ordered]@{revision=$revision;state=$state;changes=$changes;sources=$sources;tools=$identities}
}

function Get-ReleaseResources($Arguments){
    $map=[ordered]@{}
    foreach($arg in $Arguments){
        if($arg -cnotmatch '^/resource:([^,]+),([^,]+)$'){throw 'Invalid compiler resource'}
        $map.Add($Matches[2],(Get-ReleaseHash $Matches[1]))
    }
    if($map.Count -ne 18){throw 'Unexpected resource count'}
    $map
}

function Assert-ReleaseSnapshot($Expected,$Current){
    if(($Expected|ConvertTo-Json -Depth 15 -Compress) -cne ($Current|ConvertTo-Json -Depth 15 -Compress)){
        throw 'Build inputs changed'
    }
}

function Write-VerifiedArchive($Package,$Name,$Inputs,$Files,$Cecil){
    if($Cecil -isnot [string] -or $Cecil -cnotmatch '\A[A-F0-9]{64}\z'){throw 'Invalid Cecil digest'}
    $sums=foreach($key in $files.Keys){"$($files[$key])  $key"}
    $inputs['SHA256SUMS.txt']="$Package/SHA256SUMS.txt"
    $sums|Set-Content -LiteralPath $inputs['SHA256SUMS.txt'] -Encoding ascii
    $files['SHA256SUMS.txt']=(Get-FileHash -LiteralPath $inputs['SHA256SUMS.txt']).Hash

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
    $approved=[ordered]@{archive=$name;archiveSha256=$hash;files=$files;cecil=$Cecil
        openvr='2.5.1';toolchain='llvm-mingw-20261202-ucrt-x86_64';platform='Windows x64';game=2429448
    }|ConvertTo-Json -Depth 4
    Assert-ReleaseArchive $path ($approved|ConvertFrom-Json)
    $approved|Set-Content -LiteralPath "$path.build.json" -Encoding ascii
    if([IO.File]::ReadAllText("$path.build.json") -cne ($approved+[Environment]::NewLine)){throw 'Build sidecar mismatch'}
    $path
}
