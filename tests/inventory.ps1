# Only text fixtures and reviewed source data. No compilation or runtime loading.
param([string]$ManifestRoot)
$ErrorActionPreference='Stop'
Set-StrictMode -Version 3
$repo=(Get-Item "$PSScriptRoot/..").FullName
if(!$ManifestRoot){
    $ManifestRoot=if(Test-Path "$repo/tools/g6/SourceBuild.ps1"){"$repo/../ShelterVR-Public/input"}else{"$repo/input"}
}
. "$repo/tools/g6/Release.ps1"
. "$repo/tools/g6/Inventory.ps1"
function Refuse($label,$reason,[scriptblock]$action){
    try{$null=& $action;throw "Accepted $label"}
    catch{if($_.Exception.Message -notlike "*$reason*"){throw}}
    "PASS reject $label"
}
$dir=Join-Path ([IO.Path]::GetTempPath()) ('inventory-'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($dir)
$out="$dir/out"
$stage="$dir/stage"
$deps="$dir/local/deps"
$pad="$dir/tools/g3"
$api="$deps/openvr-2.5.1"
$cecil="$deps/mono.cecil-0.11.6/Mono.Cecil.dll"
function Put($file,$text){
    $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
    [IO.File]::WriteAllText($file,$text)
}
function Check-Inputs{
    Assert-ApprovedInputs $policy $dir $stock "$dir/input/prepared.txt" $sdk $policy.cecil $policy.llvmArchive
}
function Check-Resources($list){
    Get-CheckedResources $policy $dir $out $list $managed $native
}
try{
    $real=Get-ApprovedInventory
    # Inspect compiler arguments as text. Never invoke a build from this test.
    $scripts=if(Test-Path "$repo/tools/g6/SourceBuild.ps1"){
        'tools/g6/SourceBuild.ps1','tools/g6/Build.ps1'
    }else{'build.ps1'}
    foreach($script in $scripts){
        $lines=Get-Content -LiteralPath "$repo/$script"
        $launch=@($lines|Where-Object {$_ -clike '*@resources*Portable.cs*'})
        if($launch.Count -ne 1 -or ($lines -match '/resource:.*Readiness\.ps1') -or
           $launch[0] -match 'FakeProcess|tests[\\/]'){throw "Unexpected readiness wiring in $script"}
        foreach($name in $real.readinessSources.psobject.Properties.Name){
            $arg=[regex]::Escape('"$root\src\g6\'+$name+'"')
            if([regex]::Matches($launch[0],$arg).Count -ne 1){throw "Expected one $name in $script"}
        }
    }
    'PASS compiled launcher readiness inputs'
    $stock=Read-Deployment "$ManifestRoot/stock.txt"
    $template=Read-Deployment "$ManifestRoot/prepared.txt"
    Assert-PinnedFile "$ManifestRoot/prepared.txt" $real.template
    Assert-PinnedFile "$ManifestRoot/Prepare.ps1" $real.prepare
    Assert-Deployment $real $stock $template $template[$real.managed] $template[$real.native]
    $pins=Get-Content -Raw -LiteralPath "$ManifestRoot/pins.json"|ConvertFrom-Json
    Assert-ManagedList $pins.sources
    Refuse 'substituted compiler list' 'source list' {Assert-ManagedList ($pins.sources+'extra.cs')}
    foreach($entry in $real.sdk.psobject.Properties){
        if($pins.sdk.($entry.Name) -cne $entry.Value){throw 'Wrong SDK pin'}
    }
    if($pins.cecil -cne $real.cecil){throw 'Wrong Cecil pin'}
    'PASS approved reference'
    # Prove replacing only the data cannot approve itself.
    [IO.File]::Copy("$repo/tools/g6/Inventory.ps1","$dir/Inventory.ps1")
    Put "$dir/Approved.json" '{}'
    Refuse 'automatic approval replacement' 'Unreviewed inventory revision' {
        . "$dir/Inventory.ps1"
        Get-ApprovedInventory
    }
    # Synthetic dependencies have fixed text identities, independent of the files under test.
    $policy=Get-ApprovedInventory
    $policy.cecil=Get-InventoryDigest 'cecil fixture'
    Put $cecil 'cecil fixture'
    $sdk=@{}
    foreach($entry in $policy.sdk.psobject.Properties){
        $entry.Value=Get-InventoryDigest "SDK $($entry.Name)"
        $sdk.Add($entry.Name,$entry.Value)
        Put "$api/$($entry.Name)" "SDK $($entry.Name)"
    }
    $managed=Get-InventoryDigest 'managed output'
    $native=Get-InventoryDigest 'native output'
    Put "$out/ShelterVR.G1B.dll" 'managed output'
    Put "$out/ShelterVRG3.dll" 'native output'
    foreach($sub in 'input','src/g6','tools/g2b','tools/g3'){$null=[IO.Directory]::CreateDirectory("$dir/$sub")}
    $sources=@{}
    foreach($leaf in 'Readiness.cs','Observer.cs'){
        $sources["src/g6/$leaf"]=Get-ReleaseHash "$repo/src/g6/$leaf"
        [IO.File]::Copy("$repo/src/g6/$leaf","$dir/src/g6/$leaf")
    }
    foreach($leaf in 'stock.txt','Prepare.ps1'){[IO.File]::Copy("$ManifestRoot/$leaf","$dir/input/$leaf")}
    [IO.File]::Copy("$repo/tools/g2b/Readiness.ps1","$dir/tools/g2b/Readiness.ps1")
    foreach($file in Get-ChildItem "$repo/tools/g3/pad-*.json"){[IO.File]::Copy($file.FullName,"$pad/$($file.Name)")}
    $template['VR/openvr_api.dll']=$sdk['openvr_api.dll']
    $template['VR/openvr_api.dll.sig']=$sdk['openvr_api.dll.sig']
    $template[$policy.managed]=$managed
    $template[$policy.native]=$native
    $rows=@($template.Keys|Sort-Object|ForEach-Object {"$($template[$_]) $_"})
    $content=$rows -join [Environment]::NewLine
    $policy.template=Get-InventoryDigest $content
    Put "$dir/input/prepared.txt" $content
    Put "$out/prepared.txt" $content
    Check-Inputs
    'PASS approved synthetic dependencies and profiles'
    $inputs=[ordered]@{stock="$dir/input/stock.txt";prepare="$dir/input/Prepare.ps1";cecil=$cecil
        prepared="$out/prepared.txt"}
    foreach($key in $template.Keys){
        if($stock.ContainsKey($key)){continue}
        $leaf=[IO.Path]::GetFileName($key)
        $inputs[$key]=if($key -like 'VR/pad-*'){"$pad/$leaf"}elseif($key -like 'VR/*'){"$api/$leaf"}else{"$out/$leaf"}
    }
    $list=@(foreach($key in $inputs.Keys){"/resource:$($inputs[$key]),$key"})
    $map=Check-Resources $list
    'PASS standalone resource contract'
    Put "$out/build.json" '{}'
    $localRecord=@{approval=$policy.digest;cecil=$policy.cecil;llvmArchive=$policy.llvmArchive;source=@{sources=$sources}
        resources=$map;sdk=$sdk;native=$native;managed=$managed;buildRecord=Get-InventoryDigest '{}'
    }|ConvertTo-Json -Depth 10|ConvertFrom-Json
    Assert-RecordedInventory $policy $localRecord $out "$dir/input/stock.txt"
    'PASS recorded provenance round trip'
    $localRecord.source.sources.'src/g6/Observer.cs'='0'*64
    Refuse 'observer provenance drift' 'Unapproved readiness source' {Assert-RecordedInventory $policy $localRecord $out "$dir/input/stock.txt"}
    $localRecord.source.sources.'src/g6/Observer.cs'=$sources['src/g6/Observer.cs']
    Refuse 'restored embedded readiness' 'count mismatch' {Check-Resources ($list+"/resource:$dir/tools/g2b/Readiness.ps1,readiness")}
    $streams=@(foreach($key in $inputs.Keys){
        $item=[pscustomobject]@{Name=$key;ResourceType='Embedded';Path=$inputs[$key]}
        $item|Add-Member ScriptMethod GetResourceStream { [IO.File]::OpenRead($this.Path) }
        $item
    })
    Assert-EmbeddedResources $streams $localRecord.resources
    'PASS embedded stream comparison'
    Refuse 'duplicate embedded name' 'Duplicate embedded' {Assert-EmbeddedResources ($streams+$streams[0]) $localRecord.resources}
    $streams[0].ResourceType='Linked'
    Refuse 'external resource' 'External resource' {Assert-EmbeddedResources $streams $localRecord.resources}
    $streams[0].ResourceType='Embedded'
    $streams[0].Path=$inputs.prepare
    Refuse 'wrong embedded bytes' 'Inventory mismatch' {Assert-EmbeddedResources $streams $localRecord.resources}
    $localRecord.resources.stock='0'*64
    Refuse 'altered recorded resource' 'Inventory mismatch' {Assert-RecordedInventory $policy $localRecord $out "$dir/input/stock.txt"}
    $localRecord.resources.stock=$policy.stock
    $localRecord.sdk.'openvr.h'='0'*64
    Refuse 'substituted recorded SDK' 'Inventory mismatch' {Assert-RecordedInventory $policy $localRecord $out "$dir/input/stock.txt"}
    $staged=@(foreach($key in $inputs.Keys){
        $path=switch($key){
            stock {"$out/stock.txt"}
            prepare {"$out/prepare.txt"}
            default {if($template.ContainsKey($key)){"$stage/$key"}else{$inputs[$key]}}
        }
        if($path -ne $inputs[$key]){
            $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
            [IO.File]::Copy($inputs[$key],$path)
        }
        "/resource:$path,$key"
    })
    Assert-InventoryMap $map (Get-CheckedResources $policy $dir $out $staged $managed $native $stage)
    'PASS staged resource contract'
    Refuse 'renamed' 'Inventory mismatch' {Check-Resources ($list -replace ',stock$',',other')}
    Refuse 'wrong case' 'Inventory mismatch' {Check-Resources ($list -replace ',stock$',',Stock')}
    Refuse 'missing' 'count mismatch' {Check-Resources $list[1..17]}
    Refuse 'extra' 'count mismatch' {Check-Resources ($list+"/resource:$out/new,extra")}
    Refuse 'duplicate' 'Duplicate resource' {Check-Resources ($list+$list[0])}
    $wrong=$list.Clone()
    $wrong[0]="/resource:$out/stock.txt,stock"
    Refuse 'identical bytes from wrong path' 'Inventory mismatch' {Check-Resources $wrong}
    Put "$out/ShelterVR.G1B.dll" 'swapped'
    Refuse 'substituted compiler output' 'Inventory mismatch' {Check-Resources $list}
    Put "$out/ShelterVR.G1B.dll" 'managed output'
    $changed=$template.Clone()
    $changed.Add('extra','0'*64)
    Refuse 'extra deployment row' 'count mismatch' {Assert-Deployment $policy $stock $changed $managed $native}
    foreach($key in @('Shelter_Data/level0',$policy.managed,'VR/pad-knuckles.json')+@($policy.transforms.psobject.Properties.Name)){
        Put "$out/prepared.txt" $content.Replace($template[$key],('0'*64))
        Refuse "wrong prepared hash $key" 'Inventory mismatch' {Check-Resources $list}
    }
    Put "$out/prepared.txt" $content
    $badStock=$stock.Clone()
    $badStock['Shelter.exe']='0'*64
    Refuse 'changed original game hash' 'stock inventory' {Assert-Deployment $policy $badStock $template $managed $native}
    $badPolicy=Get-ApprovedInventory
    $badPolicy.transforms.'Shelter.exe'='0'*64
    Refuse 'incorrect transform expectation' 'Inventory mismatch Shelter.exe' {Assert-Deployment $badPolicy $stock $template $managed $native}
    Put "$dir/input/prepared.txt" ($content+'changed')
    Refuse 'changed initial template' 'Unapproved file' {Check-Inputs}
    Put "$dir/input/prepared.txt" $content
    $layout="$pad/pad-knuckles.json"
    [IO.File]::Delete($layout)
    Refuse 'missing profile' 'Unapproved file' {Check-Inputs}
    [IO.File]::Copy("$pad/pad-oculus_touch.json",$layout)
    Refuse 'substituted profile' 'Unapproved file' {Check-Inputs}
    [IO.File]::Copy("$repo/tools/g3/pad-knuckles.json",$layout,$true)
    $indexType=$policy.layouts.knuckles
    $policy.layouts.knuckles=$policy.layouts.oculus_touch
    $policy.layouts.oculus_touch=$indexType
    Refuse 'incorrect handoff from manifest to layout' 'Unexpected controller type' {Check-Inputs}
    $policy.layouts.oculus_touch=$policy.layouts.knuckles
    $policy.layouts.knuckles=$indexType
    Put "$pad/pad-actions.json" '{}'
    Refuse 'wrong action manifest' 'Unapproved file' {Check-Inputs}
    [IO.File]::Copy("$repo/tools/g3/pad-actions.json","$pad/pad-actions.json",$true)
    Put $cecil 'wrong'
    Refuse 'wrong dependency content' 'Unapproved file' {Check-Inputs}
    Put $cecil 'cecil fixture'
    Refuse 'wrong toolchain' 'Dependency identity' {Assert-ApprovedInputs $policy $dir $stock "$dir/input/prepared.txt" $sdk $policy.cecil ('F'*64)}
    foreach($file in 'src/g6/Readiness.cs','src/g6/Observer.cs','tools/g2b/Readiness.ps1'){
        Put "$dir/$file" 'substitution'
        Refuse "initial $file" 'Unapproved file' {Check-Inputs}
        [IO.File]::Copy("$repo/$file","$dir/$file",$true)
    }
    Put $inputs.prepare 'reviewed replacement fixture'
    Refuse 'initial preparation resource content' 'Inventory mismatch' {Check-Resources $list}
    # Separate explicit expectation, never derived from the changed file.
    $policy.prepare=Get-InventoryDigest 'reviewed replacement fixture'
    $null=Check-Resources $list
    'PASS explicitly revised fixture inventory'
    $record=[pscustomobject]@{approval=$real.digest;source=@{state='clean';revision='a'*40;changes=@();tools=@{}}}
    foreach($key in 'legacy','launcher','native','automation'){$record.source.tools[$key]=@{sha256='A'*64}}
    Assert-ReviewedSource $real $record ('a'*40) $real.digest
    'PASS explicit review inputs'
    Refuse 'wrong revision' 'clean reviewed' {Assert-ReviewedSource $real $record ('b'*40) $real.digest}
    Refuse 'wrong approval' 'inventory digest' {Assert-ReviewedSource $real $record ('a'*40) ('0'*64)}
    $record.source.state='dirty'
    Refuse 'dirty release' 'clean reviewed' {Assert-ReviewedSource $real $record ('a'*40) $real.digest}
}finally{
    $target=(Get-Item -LiteralPath $dir).FullName
    if([IO.Path]::GetDirectoryName($target) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
       [IO.Path]::GetFileName($target) -cmatch '^inventory-[a-f0-9]{32}$'){
        [IO.Directory]::Delete($target,$true)
    }
}
