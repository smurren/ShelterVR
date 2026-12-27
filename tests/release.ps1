# Offline test. All archive entries, including names ending in .exe, contain only ASCII text.
param([string]$ManifestRoot)
$ErrorActionPreference='Stop'
if(!$ManifestRoot){
    $ManifestRoot="$PSScriptRoot/../input"
    if(!(Test-Path -LiteralPath $ManifestRoot) -and (Test-Path "$PSScriptRoot/../tools/g6/Export.ps1")){
        $ManifestRoot="$PSScriptRoot/../../ShelterVR-Public/input"
    }
}
. "$PSScriptRoot/../tools/g6/Release.ps1"
$dir=Join-Path ([IO.Path]::GetTempPath()) ('release-test-'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($dir)
$name='ShelterVR-0.0.0-windows.zip'
$names=@('ShelterVR.exe','ShelterVR Maintenance.exe','README.txt','LICENSE.txt',
    'LICENSE-OpenVR.txt','LICENSE-LLVM.txt','THIRD-PARTY-NOTICES.txt')
function Get-TextHash($Value){
    $s=[IO.MemoryStream]::new([Text.Encoding]::ASCII.GetBytes($Value))
    try{(Get-FileHash -InputStream $s).Hash}finally{$s.Dispose()}
}
$cases=[ordered]@{valid='';missing='Missing member';extra='Unexpected member';duplicate='Duplicate member'
    alias='Duplicate member';wrong='Member mismatch';badlist='Internal checksums';detached='Detached checksum'
    digest='Archive digest';inventory='Invalid approved'}
foreach($case in $cases.Keys){
    $folder=Join-Path $dir $case
    $null=[IO.Directory]::CreateDirectory($folder)
    $path=Join-Path $folder $name
    $files=[ordered]@{}
    $lines=foreach($key in $names){
        $files[$key]=Get-TextHash "fixture $key"
        "$($files[$key])  $key"
    }
    $list=($lines -join [Environment]::NewLine)+[Environment]::NewLine
    if($case -eq 'badlist'){$list+='extra'}
    $files['SHA256SUMS.txt']=Get-TextHash $list
    $keys=@($files.Keys)
    switch($case){
        missing {$keys=$keys[1..7]}
        extra {$keys+='../unapproved'}
        duplicate {$keys+=$names[0]}
        alias {$keys+='sheltervr.exe'}
    }
    $zip=[IO.Compression.ZipFile]::Open($path,'Create')
    try{
        foreach($key in $keys){
            $value=if($key -eq 'SHA256SUMS.txt'){$list}else{"fixture $key"}
            if($case -eq 'wrong' -and $key -eq 'README.txt'){$value+='changed'}
            $s=$zip.CreateEntry($key).Open()
            try{$bytes=[Text.Encoding]::ASCII.GetBytes($value);$s.Write($bytes,0,$bytes.Length)}finally{$s.Dispose()}
        }
    }finally{$zip.Dispose()}
    $hash=Get-ReleaseHash $path
    "$hash  $name"|Set-Content -LiteralPath "$path.sha256" -Encoding ascii
    if($case -eq 'detached'){'wrong'|Set-Content -LiteralPath "$path.sha256"}
    if($case -eq 'digest'){$hash='0'*64}
    if($case -eq 'inventory'){$files.Remove('README.txt')}
    $record=@{archive=$name;archiveSha256=$hash;files=$files}|ConvertTo-Json|ConvertFrom-Json
    $errorText=''
    try{Assert-ReleaseArchive $path $record}catch{$errorText=$_.Exception.Message}
    if(($case -eq 'valid' -and $errorText) -or !$errorText.StartsWith($cases[$case])){throw "$case failed $errorText"}
    "PASS $case"
    [IO.File]::Delete($path)
    [IO.File]::Delete("$path.sha256")
    [IO.Directory]::Delete($folder)
}
$resources=@(1..18|ForEach-Object {"/resource:$PSCommandPath,item$_"})
$map=Get-ReleaseResources $resources
Assert-ReleaseSnapshot $map ($map|ConvertTo-Json|ConvertFrom-Json)
$map.item1='changed'
try{Assert-ReleaseSnapshot $map (Get-ReleaseResources $resources);throw 'Accepted drift'}
catch{if($_.Exception.Message -ne 'Build inputs changed'){throw}}
'PASS resource drift'
# Keep the prior inventory as a negative control.
$stockPath="$ManifestRoot/stock.txt"
$preparedPath="$ManifestRoot/prepared.txt"
$preparedPin='E4FBB49360A6329D627D036BBA5DB8D0C1A6A27CCB17119C8CFC344409A8EFA0'
if((Get-ReleaseHash $stockPath) -cne '83518B45FC4A482633D2BC34B3D38B84BAE8690BE5B13897EDAB0E742C1D3B2E' -or
    (Get-ReleaseHash $preparedPath) -cne $preparedPin){throw 'Review changed deployment manifests'}
$stock=@(Get-Content -LiteralPath $stockPath|ForEach-Object {$_.Substring(65)})
$rows=@(Get-Content -LiteralPath $preparedPath)
$additions=@($rows|ForEach-Object {$_.Substring(65)}|Where-Object {$_ -cnotin $stock})
if($rows.Count -ne 71 -or $stock.Count -ne 57 -or $additions.Count -ne 14){throw 'Deployment mismatch'}
'PASS frozen stock and deployment'
$base=@('stock','prepared','prepare','cecil')+$additions
$profiles=[ordered]@{current=$base;legacy=$base+'readiness'}
function Assert-DriftRejected($Label,$Approved,$Changed){
    try{Assert-ReleaseSnapshot $Approved $Changed;throw "Accepted $Label"}
    catch{if($_.Exception.Message -ne 'Build inputs changed'){throw}}
    "PASS $Label"
}
$observed=@{}
foreach($profile in $profiles.Keys){
    $approved=[ordered]@{}
    $arguments=foreach($key in $profiles[$profile]){
        $file=if($key -eq 'prepared'){$preparedPath}else{$PSCommandPath}
        $approved.Add($key,(Get-ReleaseHash $file))
        "/resource:$file,$key"
    }
    if($profile -eq 'current'){
        $observed[$profile]=Get-ReleaseResources $arguments
    }else{
        try{$null=Get-ReleaseResources $arguments;throw 'Production accepted legacy inventory'}
        catch{if($_.Exception.Message -ne 'Unexpected resource count'){throw}}
        'PASS production rejects 19 resources'
        $legacy=$observed.current|ConvertTo-Json|ConvertFrom-Json
        $legacy|Add-Member -NotePropertyName readiness -NotePropertyValue (Get-ReleaseHash $PSCommandPath)
        $observed[$profile]=$legacy
    }
    Assert-ReleaseSnapshot $approved $observed[$profile]
    "PASS $profile inventory"
    foreach($case in 'rename','missing','extra','changed','case'){
        $changed=[ordered]@{}
        foreach($key in $approved.Keys){$changed.Add($key,$approved[$key])}
        switch($case){
            rename {$changed.Remove('stock');$changed.Add('other',$approved.stock)}
            missing {$changed.Remove('prepared')}
            extra {$changed.Add('other',$approved.stock)}
            changed {$changed.cecil='0'*64}
            case {$changed.Remove('cecil');$changed.Add('Cecil',$approved.cecil)}
        }
        Assert-DriftRejected "$profile $case" $approved $changed
    }
}
Assert-DriftRejected 'wrong profile' $observed.current $observed.legacy
# Change one hash without changing row count or filenames, then compare fresh capture with approval.
$edited="$dir/changed.txt"
$rows[0]=('0'*64)+$rows[0].Substring(64)
$rows|Set-Content -LiteralPath $edited -Encoding ascii
$args18=@($profiles.current|ForEach-Object {if($_ -eq 'prepared'){"/resource:$edited,$_"}else{"/resource:$PSCommandPath,$_"}})
Assert-DriftRejected 'same-size manifest edit' $observed.current (Get-ReleaseResources $args18)
[IO.File]::Delete($edited)
$inputs=[ordered]@{}
$files=[ordered]@{}
$fixture=Join-Path $dir 'fixture.txt'
[IO.File]::WriteAllText($fixture,'Only inert fixture text')
foreach($key in $names){
    $inputs[$key]=$fixture
    $files[$key]=Get-ReleaseHash $fixture
}
$path=Write-VerifiedArchive $dir $name $inputs $files ('B'*64)
$public=Get-Content -LiteralPath "$path.build.json" -Raw|ConvertFrom-Json
Assert-ReleaseArchive $path $public
if(Compare-Object @('archive','archiveSha256','files','cecil','openvr','toolchain','platform','game') @($public.psobject.Properties.Name)){
    throw 'Unexpected public fields'
}
if([IO.File]::ReadAllText("$path.build.json").Contains($dir)){throw 'Path disclosure'}
'PASS packager round trip and public fields'
foreach($p in $fixture,$path,"$path.sha256","$path.build.json","$dir/SHA256SUMS.txt"){[IO.File]::Delete($p)}
[IO.Directory]::Delete($dir)
