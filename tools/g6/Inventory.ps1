# Dot-source alongside Release.ps1. Approval is a reviewed source change.
function Get-ProductionPaths($Root){
    'LICENSE','release/README.txt','release/THIRD-PARTY-NOTICES.txt'
    $dirs=@('src','tools')
    if(!(Test-Path -LiteralPath "$Root/tools/g6/SourceBuild.ps1")){
        'build.ps1'
        $dirs+='input'
    }
    foreach($dir in $dirs){
        Get-ChildItem -LiteralPath "$Root/$dir" -Recurse -File|ForEach-Object {
            $_.FullName.Substring($Root.Length+1).Replace('\','/')
        }
    }
}

function Get-ApprovedInventory {
    $file=Join-Path $PSScriptRoot 'Approved.json'
    $text=[IO.File]::ReadAllText($file).Replace([string][char]13,'')
    $digest=Get-InventoryDigest $text
    if($digest -cne '0EDBED0A7C869207D360B8575698554D942FCA367C3CFA43467FEAE5241F3336'){
        throw 'Unreviewed inventory revision'
    }
    $policy=$text|ConvertFrom-Json
    $policy|Add-Member -NotePropertyName digest -NotePropertyValue $digest
    $policy
}
function Get-InventoryDigest([string]$Text){
    $stream=[IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes($Text))
    try{(Get-FileHash -InputStream $stream -Algorithm SHA256).Hash}finally{$stream.Dispose()}
}
function Assert-PinnedFile($Path,$Hash){
    if(!(Test-Path -LiteralPath $Path -PathType Leaf) -or (Get-ReleaseHash $Path) -cne $Hash){
        throw "Unapproved file $Path"
    }
}
function Assert-InventoryMap($Expected,$Actual){
    if($Actual.Count -ne $Expected.Count){throw 'Inventory count mismatch'}
    foreach($name in $Expected.Keys){
        if($Actual.Keys -cnotcontains $name -or $Actual[$name] -cne $Expected[$name]){
            throw "Inventory mismatch $name"
        }
    }
}
function Read-Deployment($Path){
    $table=@{}
    foreach($line in [IO.File]::ReadAllLines($Path)){
        if($line -cnotmatch '^([A-F0-9]{64}) ([^\\]+)$'){throw 'Invalid manifest row'}
        $table.Add($Matches[2],$Matches[1])
    }
    $table
}
function Get-ApprovedAdditions($Policy,$ManagedHash,$NativeHash){
    if($ManagedHash -cnotmatch '^[A-F0-9]{64}$' -or $NativeHash -cnotmatch '^[A-F0-9]{64}$'){throw 'Missing compiler output digest'}
    $items=@{
        'VR/openvr_api.dll'=$Policy.sdk.'openvr_api.dll'
        'VR/openvr_api.dll.sig'=$Policy.sdk.'openvr_api.dll.sig'
        'VR/pad-actions.json'=$Policy.actions
    }
    $items.Add($Policy.managed,$ManagedHash)
    $items.Add($Policy.native,$NativeHash)
    foreach($entry in $Policy.layouts.psobject.Properties){$items.Add("VR/"+$entry.Value[0],$entry.Value[1])}
    if($items.Count -ne 14){throw 'Expected 14 additions'}
    $items
}
function Assert-Deployment($Policy,$Original,$Prepared,$ManagedHash,$NativeHash){
    $lines=foreach($name in ($Original.Keys|Sort-Object -Culture en-US)){"$($Original[$name]) $name"}
    $canonical=($lines -join [Environment]::NewLine)+[Environment]::NewLine
    if($Original.Count -ne 57 -or (Get-InventoryDigest $canonical) -cne $Policy.stock){throw 'Unapproved stock inventory'}
    $expected=$Original.Clone()
    $count=0
    foreach($entry in $Policy.transforms.psobject.Properties){
        if($Original.Keys -cnotcontains $entry.Name -or $Original[$entry.Name] -ceq $entry.Value){throw 'Invalid transformation'}
        $expected[$entry.Name]=$entry.Value
        $count++
    }
    if($count -ne 3){throw 'Expected three transformations'}
    $extras=Get-ApprovedAdditions $Policy $ManagedHash $NativeHash
    foreach($name in $extras.Keys){$expected.Add($name,$extras[$name])}
    Assert-InventoryMap $expected $Prepared
}

function Assert-ApprovedInputs($Policy,$Root,$Original,$Template,$SdkPins,$CecilHash,$ArchiveHash){
    if($CecilHash -cne $Policy.cecil -or $ArchiveHash -cne $Policy.llvmArchive){throw 'Dependency identity mismatch'}
    $deps="$Root/local/deps"
    Assert-PinnedFile "$deps/mono.cecil-0.11.6/Mono.Cecil.dll" $Policy.cecil
    $sdk=@{}
    foreach($pin in $Policy.sdk.psobject.Properties){
        Assert-PinnedFile "$deps/openvr-2.5.1/$($pin.Name)" $pin.Value
        $sdk.Add($pin.Name,$pin.Value)
    }
    Assert-InventoryMap $sdk $SdkPins
    Assert-PinnedFile "$Root/tools/g2b/Readiness.ps1" $Policy.readinessReference
    foreach($entry in $Policy.readinessSources.psobject.Properties){
        Assert-PinnedFile "$Root/src/g6/$($entry.Name)" $entry.Value
    }
    Assert-PinnedFile $Template $Policy.template
    $reference=Read-Deployment $Template
    # Template DLL rows are historical placeholders only. Both are replaced at compile time.
    Assert-Deployment $Policy $Original $reference $reference[$Policy.managed] $reference[$Policy.native]
    $pads="$Root/tools/g3"
    Assert-PinnedFile "$pads/pad-actions.json" $Policy.actions
    $bindings=(Get-Content -Raw -LiteralPath "$pads/pad-actions.json"|ConvertFrom-Json).default_bindings
    $types=@{}
    foreach($binding in $bindings){$types.Add($binding.controller_type,$binding.binding_url)}
    $required=@{}
    foreach($layout in $Policy.layouts.psobject.Properties){
        $name,$hash=$layout.Value
        $required.Add($layout.Name,$name)
        Assert-PinnedFile "$pads/$name" $hash
        if((Get-Content -LiteralPath "$pads/$name" -Raw|ConvertFrom-Json).controller_type -cne $layout.Name){
            throw "Unexpected controller type $name"
        }
    }
    Assert-InventoryMap $required $types
}

# Compare the exact compiler arguments with independent expected paths and full hashes.
# The private build consumes the verified staging tree. Standalone uses fresh outputs.
function Get-CheckedResources($Policy,$Root,$Out,$Arguments,$ManagedHash,$NativeHash,$Stage){
    $deps="$Root/local/deps"
    $paths=@{prepared="$Out/prepared.txt"
        cecil="$deps/mono.cecil-0.11.6/Mono.Cecil.dll"}
    if($Stage){
        $paths.stock="$Out/stock.txt"
        $paths.prepare="$Out/prepare.txt"
    }else{
        $paths.stock="$Root/input/stock.txt"
        $paths.prepare="$Root/input/Prepare.ps1"
    }
    $expected=Get-ApprovedAdditions $Policy $ManagedHash $NativeHash
    foreach($key in $expected.Keys){
        $paths[$key]=if($Stage){"$Stage/$key"}
            elseif($key -ceq $Policy.managed){"$Out/ShelterVR.G1B.dll"}
            elseif($key -ceq $Policy.native){"$Out/ShelterVRG3.dll"}
            elseif($key.StartsWith('VR/pad-')){"$Root/tools/g3/"+$key.Substring(3)}
            else{"$deps/openvr-2.5.1/"+$key.Substring(3)}
    }
    $actual=@{}
    foreach($arg in $Arguments){
        if($arg -cnotmatch '^/resource:([^,]+),([^,]+)$'){throw 'Invalid compiler resource'}
        if($actual.ContainsKey($Matches[2])){throw 'Duplicate resource'}
        $actual.Add($Matches[2],[IO.Path]::GetFullPath($Matches[1]))
    }
    foreach($name in @($paths.Keys)){$paths[$name]=[IO.Path]::GetFullPath($paths[$name])}
    Assert-InventoryMap $paths $actual
    foreach($key in 'stock','prepare','cecil'){$expected.Add($key,$Policy.$key)}
    $inventory=Get-ReleaseResources $Arguments
    Assert-Deployment $Policy (Read-Deployment $paths.stock) (Read-Deployment $paths.prepared) $ManagedHash $NativeHash
    $expected.Add('prepared',(Get-ReleaseHash $paths.prepared))
    Assert-InventoryMap $expected $inventory
    $inventory
}

function Assert-ManagedList($Sources){
    # Ordered paths from the reviewed 29-source production compiler invocation.
    if((Get-InventoryDigest ($Sources -join '|')) -cne '1FDCEA73D8386FF5532E00E0B7882C6FFFB4A8404F77CBFEC52B8369EE9F1C33'){
        throw 'Unapproved managed source list'
    }
}

function Assert-RecordedInventory($Policy,$Record,$Folder,$StockPath){
    foreach($entry in $Policy.readinessSources.psobject.Properties){
        $name="src/g6/$($entry.Name)"
        if($Record.source.sources.$name -cne $entry.Value){throw "Unapproved readiness source $name"}
    }
    if($Record.approval -cne $Policy.digest -or $Record.cecil -cne $Policy.cecil -or
       $Record.llvmArchive -cne $Policy.llvmArchive){throw 'Unapproved dependency or policy record'}
    $sdk=@{}; $pins=@{}
    foreach($item in $Record.sdk.psobject.Properties){$sdk.Add($item.Name,$item.Value)}
    foreach($item in $Policy.sdk.psobject.Properties){$pins.Add($item.Name,$item.Value)}
    Assert-InventoryMap $pins $sdk
    Assert-PinnedFile "$Folder/build.json" $Record.buildRecord
    Assert-PinnedFile $StockPath $Policy.stock
    $manifest="$Folder/prepared.txt"
    Assert-Deployment $Policy (Read-Deployment $StockPath) (Read-Deployment $manifest) $Record.managed $Record.native
    $expected=Get-ApprovedAdditions $Policy $Record.managed $Record.native
    foreach($key in 'stock','prepare','cecil'){$expected.Add($key,$Policy.$key)}
    $expected.Add('prepared',(Get-ReleaseHash $manifest))
    $actual=@{}
    foreach($item in $Record.resources.psobject.Properties){$actual.Add($item.Name,$item.Value)}
    Assert-InventoryMap $expected $actual
}

function Assert-ReviewedSource($Policy,$Record,$Revision,$InventoryDigest){
    if($Revision -cnotmatch '\A[a-f0-9]{40}\z' -or $Record.source.revision -cne $Revision -or
       $Record.source.state -cne 'clean' -or $Record.source.changes.Count -ne 0){
        throw 'Expected clean reviewed revision'
    }
    if($InventoryDigest -cne $Policy.digest -or $Record.approval -cne $InventoryDigest){throw 'Expected reviewed inventory digest'}
    foreach($name in 'legacy','launcher','native','automation'){
        if($Record.source.tools.$name.sha256 -cnotmatch '^[A-F0-9]{64}$'){throw "Missing tool $name"}
    }
}

function Assert-EmbeddedResources($Resources,$Recorded){
    $expected=@{}
    foreach($item in $Recorded.psobject.Properties){$expected.Add($item.Name,$item.Value)}
    $actual=@{}
    foreach($resource in $Resources){
        if([string]$resource.ResourceType -cne 'Embedded'){throw 'External resource'}
        if($actual.ContainsKey($resource.Name)){throw 'Duplicate embedded resource'}
        $stream=$resource.GetResourceStream()
        try{$actual.Add($resource.Name,(Get-FileHash -InputStream $stream -Algorithm SHA256).Hash)}
        finally{$stream.Dispose()}
    }
    Assert-InventoryMap $expected $actual
}
