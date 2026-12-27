# Embedded by Build.ps1. Only called with a newly populated, hash-verified stage.
param([string]$folder)
$ErrorActionPreference='Stop'
$PSModuleAutoLoadingPreference='None'
$game=[IO.Path]::Combine($folder,'Shelter')
$g3=[IO.Path]::GetDirectoryName($folder)
$patchName='Shelter_Data/Managed/Assembly-CSharp.dll'
$observer="$game/Shelter_Data/Managed/ShelterVR.G1B.dll"
$accepted=$game
$patchSha='30113D7D6D9426E0AFCA1B535AF82009B7707D3C339247E8AA5F290068EEA4E9'
$boundsImage='3441ED687638E3EEAAF91D33B9CBF6197B34A94968A037FDD835FB3929BEF91A'
function Assert-Hash($path,$expected){
    $sha=[Security.Cryptography.SHA256]::Create()
    $file=[IO.File]::OpenRead($path)
    try{if([BitConverter]::ToString($sha.ComputeHash($file)).Replace('-','') -cne $expected){throw "Unexpected file $path"}}
    finally{$file.Dispose();$sha.Dispose()}
}
function Assert-Directory($path){
    if($path -cne $game -or ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected game directory'}
}

# Reproduce the windowed bootstrap from tools/g1b/Instrument.cs. LoopTrace checks
# the whole intermediate hash before applying any later hooks.
$assembly="$game/$patchName"
Assert-Hash $assembly 'A4B14D20C79B655C857E69EE0A42DA74A20198CA3F5E5E74A7BDA934B6293FE1'
$module=[Mono.Cecil.ModuleDefinition]::ReadModule($assembly)
$mod=[Mono.Cecil.ModuleDefinition]::ReadModule($observer)
$boot=[IO.MemoryStream]::new()
try{
    $start=$module.GetType('LoadMenuLevel').Methods|Where-Object Name -ceq 'Start'
    $end=$start.Body.Instructions[-1]
    $entry=[Mono.Cecil.MethodReference]::new('Initialize',$module.TypeSystem.Void,$module.ImportReference($mod.GetType('ShelterVR.G1B.Bootstrap')))
    $entry.Parameters.Add([Mono.Cecil.ParameterDefinition]::new($end.Previous.Previous.Operand.DeclaringType))
    $il=$start.Body.GetILProcessor()
    $il.InsertBefore($end,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0))
    $il.InsertBefore($end,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$entry))
    foreach($method in $start,($module.GetType('SettingsMenu').Methods|Where-Object Name -ceq 'ApplyChanges')){
        $site=$method.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -ceq 'SetResolution'}
        $apply=[Mono.Cecil.MethodReference]::new('Apply',$module.TypeSystem.Void,$module.ImportReference($mod.GetType('ShelterVR.G1B.WindowedDisplay')))
        foreach($arg in $site.Operand.Parameters){$apply.Parameters.Add([Mono.Cecil.ParameterDefinition]::new($arg.ParameterType))}
        $site.Operand=$apply
    }
    $options=[Mono.Cecil.WriterParameters]::new()
    $options.Timestamp=0
    $module.Write($boot,$options)
}finally{$module.Dispose();$mod.Dispose();$boot.Dispose()}
[IO.File]::WriteAllBytes($assembly,$boot.ToArray())

# Derive the G3 private assembly from the admitted windowed bootstrap. Only
# bracket void callbacks, keeping branches to shared returns on the exit mark.
Assert-Hash "$accepted/$patchName" $patchSha
$sourceModule=[Mono.Cecil.ModuleDefinition]::ReadModule("$accepted/$patchName")
$probeModule=[Mono.Cecil.ModuleDefinition]::ReadModule($observer)
try {
    # Inert until the two forest shapes are explicitly admitted.
    foreach($pair in @('Frog.Grab.ReleaseTrigger','LevelTrigger.LogCrash.ResumeLog')){
        $class,$entry,$callback=$pair.Split('.')
        $method=$sourceModule.GetType($class).Methods | Where-Object Name -ceq $entry
        $hook=$probeModule.GetType('ShelterVR.G1B.TreeProof').Methods | Where-Object Name -ceq $callback
        if(!$method.Body -or $method.Parameters.Count -ne 0 -or $method.IsStatic -or !$hook.IsStatic){throw "Unexpected forest gameplay site $pair"}
        $il=$method.Body.GetILProcessor()
        $first=$method.Body.Instructions[0]
        if($class -eq 'Frog'){$il.InsertBefore($first,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0))}
        $il.InsertBefore($first,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$sourceModule.ImportReference($hook)))
    }
    # Keep the original stack at the min/max join. Pass the stock visibility
    # flag to the renderer setter adapter and feed its result to the same gate.
    $flame=$sourceModule.GetType('Fire')
    $update=$flame.Methods | Where-Object Name -ceq 'Update'
    $site=$update.Body.Instructions | Where-Object Offset -eq 49
    $visible=$probeModule.GetType('ShelterVR.G1B.FireSurface').Methods|Where-Object Name -ceq 'Show'
    if(!$visible.IsStatic -or !$visible.IsPublic -or $site.OpCode.Name -cne 'callvirt' -or
       $site.Operand.FullName -cne 'System.Void UnityEngine.Renderer::set_enabled(System.Boolean)' -or
       $site.Next.Next.Operand.FullName -cne 'System.Boolean Fire::_update' -or $site.Previous.OpCode.Name -cne 'ldc.i4.1' -or
       $site.Next.Next.Next.OpCode.Name -cne 'brtrue'){throw 'Unexpected fire visibility boundary'}
    $site.OpCode=[Mono.Cecil.Cil.OpCodes]::Nop
    $site.Operand=$null
    $il=$update.Body.GetILProcessor()
    $il.InsertAfter($site.Next.Next,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$sourceModule.ImportReference($visible)))
    # Keep the authored speed write. Release any held collision clip at
    # this exact point, before time advances. No change to trigger logic.
    $resume=$probeModule.GetType('ShelterVR.G1B.FireSurface').Methods | Where-Object Name -ceq 'SetTreeSpeed'
    foreach($point in 'FireArea.Update.160','TriggeredAnimation.Trigger.32'){
        $class,$member,$offset=$point.Split('.')
        $method=$sourceModule.GetType($class).Methods | Where-Object Name -ceq $member
        $write=$method.Body.Instructions | Where-Object Offset -eq ([int]$offset)
        if(!$resume.IsPublic -or !$resume.IsStatic -or $write.OpCode.Name -cne 'callvirt' -or
           $write.Operand.FullName -cne 'System.Void UnityEngine.AnimationState::set_speed(System.Single)' -or
           $write.Previous.OpCode.Name -cne 'ldc.r4' -or $write.Previous.Operand -ne 1){throw "Unexpected animation writer $point"}
        $write.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
        $write.Operand=$sourceModule.ImportReference($resume)
    }
    # Keep every simulation call and position read. Replace just the
    # parameterless main-camera lookup in the pinned wind update.
    $wind=$sourceModule.GetType('WindAffected').Methods | Where-Object Name -ceq 'Update'
    $getter=$wind.Body.Instructions | Where-Object Offset -eq 12
    if($getter.OpCode.Name -cne 'call' -or $getter.Operand.FullName -cne 'UnityEngine.Camera UnityEngine.Camera::get_main()' -or
        $getter.Next.Operand.Name -cne 'get_transform' -or $getter.Next.Next.Operand.Name -cne 'get_position'){
        throw 'Unexpected stock wind camera lookup'
    }
    $lookup=$probeModule.GetType('ShelterVR.G1B.LoopTrace').Methods | Where-Object Name -ceq 'WindCamera'
    $getter.Operand=$sourceModule.ImportReference($lookup)
    'WindAffected.Update camera at IL_000c' | Add-Content -LiteralPath "$folder/loop-markers.txt"
    $marker=$probeModule.GetType('ShelterVR.G1B.LoopTrace').Methods | Where-Object Name -ceq 'Mark'
    $call=$sourceModule.ImportReference($marker)
    $sites=@('BaseCamera.FixedUpdate','PlayerPhysics.FixedUpdate','PlayerChild.FixedUpdate',
        'Animal.FixedUpdate','PlayerPhysics.Update','PlayerChild.Update','Player.Update',
        'AudioManager.Update','Wind.Update','MenuBase.Update','SaveManager.Update',
        'TutorialManager.Update','Animal.Update','AudioObject.Update','PauseMenu.Update',
        'PlayerPhysics.UpdateSounds','PlayerChild.UpdateSounds','GrytMovement.PlaySound','GrytMovement.PlayFootEffect')
    for($i=0;$i -lt $sites.Count;$i++){
        $class,$member=$sites[$i].Split('.')
        $method=$sourceModule.GetType($class).Methods | Where-Object Name -ceq $member
        $body=$method.Body
        if(!$body -or $method.ReturnType.FullName -cne 'System.Void' -or
            $method.Parameters.Count -ne [int]($i -ge 15) -or
            ($body.ExceptionHandlers | Where-Object {$_.HandlerType -ne 'Finally' -or !$_.HandlerEnd})){throw "Unsupported callback $class.$member"}
        $il=$body.GetILProcessor()
        $first=$body.Instructions[0]
        $returns=@($body.Instructions | Where-Object {$_.OpCode.Name -eq 'ret'})
        $il.InsertBefore($first,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldc_I4,[int]($i+1)))
        $il.InsertBefore($first,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$call))
        foreach($ret in $returns){
            $ret.OpCode=[Mono.Cecil.Cil.OpCodes]::Ldc_I4
            $ret.Operand=[int](-1-$i)
            $leave=$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$call)
            $il.InsertAfter($ret,$leave)
            $il.InsertAfter($leave,$il.Create([Mono.Cecil.Cil.OpCodes]::Ret))
        }
        # The pinned compiler may use short branches. Widen only branch
        # opcodes to keep their existing targets valid across inserted exits.
        foreach($op in $body.Instructions){
            if($op.OpCode.OperandType -eq 'ShortInlineBrTarget'){
                $longName=$op.OpCode.Code.ToString() -replace '_S$',''
                $op.OpCode=[Mono.Cecil.Cil.OpCodes].GetField($longName).GetValue($null)
            }
        }
        "$($i+1) $class.$member" | Add-Content -LiteralPath "$folder/loop-markers.txt"
    }
    # Distinguish audio-source creation, binding and playback during stock
    # Update or animation events. No changes to audio data, volume or policy.
    $sound=$sourceModule.GetType('AudioManager').Methods | Where-Object { $_.Name -ceq 'PlaySound' -and $_.Parameters.Count -eq 6 }
    $il=$sound.Body.GetILProcessor()
    if($sound.Body.ExceptionHandlers.Count -or ($sound.Body.Instructions | Where-Object { $_.OpCode.OperandType -like '*BrTarget' -and $_.Operand.Offset -in 0x0f,0x52,0x82 })){
        throw 'Unexpected sound creation path'
    }
    foreach($site in @(@(20,0x0f,'AddComponent'),@(21,0x52,'set_clip'),@(22,0x82,'Play'))){
        $op=$sound.Body.Instructions | Where-Object Offset -eq $site[1]
        if(!$op -or $op.Operand.Name -cne $site[2]){throw 'Unexpected source call'}
        $il.InsertBefore($op,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldc_I4,[int]$site[0]))
        $il.InsertBefore($op,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$call))
        $leave=$il.Create([Mono.Cecil.Cil.OpCodes]::Ldc_I4,-[int]$site[0])
        $il.InsertAfter($op,$leave)
        $il.InsertAfter($leave,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$call))
        if($site[0] -eq 22) {
            $play=$probeModule.GetType('ShelterVR.G1B.AudioTrace').Methods|Where-Object Name -ceq 'Play'
            $il.InsertBefore($op,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_1))
            $op.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
            $op.Operand=$sourceModule.ImportReference($play)
        }
        "$($site[0]) AudioManager.PlaySound.$($site[2])" | Add-Content -LiteralPath "$folder/loop-markers.txt"
    }
    # Other stock Play sites do not pass through AudioManager.PlaySound.
    # Keep the original source and the stock enable predicate. Only enable
    # transitions get timed, so range checks on every scene source stay cheap.
    $sourcePlay=$sourceModule.ImportReference(($probeModule.GetType('ShelterVR.G1B.AudioTrace').Methods|Where-Object Name -ceq 'PlaySource'))
    foreach($site in @(@('SceneAudio','LateUpdate',0x56,23),@('AudioAdditive','Update',0xa1,24),
        @('AudioManager','SetAllPlay',0x25,25),@('AudioManager','PlayMusic',0xdd,26))){
        $method=$sourceModule.GetType($site[0]).Methods|Where-Object Name -ceq $site[1]
        $op=$method.Body.Instructions|Where-Object Offset -eq $site[2]
        if(!$op -or $op.Operand.FullName -cne 'System.Void UnityEngine.AudioSource::Play()' -or
           ($method.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.Cil.Instruction] -and $_.Operand -eq $op})){
            throw "Unexpected direct audio site $($site[0])"
        }
        $il=$method.Body.GetILProcessor()
        $il.InsertBefore($op,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldc_I4,[int]$site[3]))
        $op.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
        $op.Operand=$sourcePlay
        foreach($branch in $method.Body.Instructions){
            if($branch.OpCode.OperandType -eq 'ShortInlineBrTarget'){
                $branch.OpCode=[Mono.Cecil.Cil.OpCodes].GetField(($branch.OpCode.Code.ToString() -replace '_S$','')).GetValue($null)
            }
        }
    }
    $sceneAudio=$sourceModule.GetType('SceneAudio').Methods|Where-Object Name -ceq 'LateUpdate'
    $op=$sceneAudio.Body.Instructions|Where-Object Offset -eq 0x3f
    if(!$op -or $op.Operand.FullName -cne 'System.Void UnityEngine.Behaviour::set_enabled(System.Boolean)' -or
       $sceneAudio.Body.Variables[0].VariableType.FullName -cne 'System.Boolean'){throw 'Unexpected scene audio enable'}
    $il=$sceneAudio.Body.GetILProcessor()
    $il.InsertBefore($op,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldloc_0))
    $op.OpCode=[Mono.Cecil.Cil.OpCodes]::Call
    $op.Operand=$sourceModule.ImportReference(($probeModule.GetType('ShelterVR.G1B.AudioTrace').Methods|Where-Object Name -ceq 'EnableSource'))
    # SaveManager.StartSound holds the camera and loops FadeFromWhite(7.6)
    # while audio time is below clip.length * .05. Keep both stock state
    # transitions and the audio. Only private forest placement alters the wait.
    $intro=$sourceModule.GetType('SaveManager/<StartSound>c__Iterator5').Methods | Where-Object Name -ceq 'MoveNext'
    $ops=$intro.Body.Instructions
    $mul=$ops | Where-Object Offset -eq 0x12d
    if(!$mul -or $mul.OpCode.Name -ne 'mul' -or $mul.Previous.OpCode.Name -ne 'ldc.r4' -or
        $mul.Previous.Operand -ne [single]0.05 -or $mul.Previous.Previous.Operand.Name -ne 'get_length' -or
        $mul.Next.OpCode.Name -ne 'blt' -or $mul.Next.Operand.Offset -ne 0xdc){throw 'Unexpected forest sound wait'}
    $guard=$probeModule.GetType('ShelterVR.G1B.ForestIntro').Methods | Where-Object Name -ceq 'WaitThreshold'
    $il=$intro.Body.GetILProcessor()
    $il.InsertAfter($mul,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$sourceModule.ImportReference($guard)))
    & {
# Original assembly is already pinned by LoopTrace.ps1. Replace only known
# input signatures, tutorial textures and the Nurture day banner.
$menuInput=$probeModule.GetType('ShelterVR.G1B.GamepadMenu')
function Import-MenuHook([string]$name) {
    $method=$menuInput.Methods|Where-Object Name -ceq $name
    if(!$method -or !$method.IsStatic){throw "Missing G4 hook $name"}
    $sourceModule.ImportReference($method)
}
$menu=$sourceModule.GetType('MenuBase')
$update=$menu.Methods|Where-Object Name -ceq 'Update'
$site=$update.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -ceq 'UnityEngine.Vector3 UnityEngine.Input::get_mousePosition()'}
if(@($site).Count -ne 1 -or $site.Offset -ne 0x78){throw 'Menu hit-test entry changed'}
$il=$update.Body.GetILProcessor()
$stockCall=$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$site.Operand)
$finish=$update.Body.Instructions|Where-Object {$_.OpCode.Name -eq 'ldc.i4' -and $_.Operand -eq -10}|Select-Object -Last 1
if(!$finish){throw 'Missing menu exit marker'}
$site.OpCode=[Mono.Cecil.Cil.OpCodes]::Ldarg_0
$site.Operand=$null
$call=$il.Create([Mono.Cecil.Cil.OpCodes]::Call,(Import-MenuHook 'Navigate'))
$il.InsertAfter($site,$call)
$branch=$il.Create([Mono.Cecil.Cil.OpCodes]::Brfalse,$stockCall)
$il.InsertAfter($call,$branch)
$skip=$il.Create([Mono.Cecil.Cil.OpCodes]::Br,$finish)
$il.InsertAfter($branch,$skip)
$il.InsertAfter($skip,$stockCall)

$visibility=$menu.Methods|Where-Object Name -ceq 'SetVisible'
$il=$visibility.Body.GetILProcessor()
$first=$visibility.Body.Instructions[0]
foreach($op in @($il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0),$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_1),$il.Create([Mono.Cecil.Cil.OpCodes]::Call,(Import-MenuHook 'Visibility')))){
    $il.InsertBefore($first,$op)
}

# After the bird's fade, the original queues its scripted camera and roll.
# Enter the panel on the first successful enqueue, before the sky ascent.
$bird=$sourceModule.GetType('Bird/<WaitForCreditsScene>c__Iterator0').Methods|Where-Object Name -ceq 'MoveNext'
$add=@($bird.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.DeclaringType.Name -ceq 'MouseCamera' -and $_.Operand.Name -ceq 'AddScene'})
if($add.Count -ne 1 -or $add[0].Offset -ne 0xed){throw 'Unexpected ending camera handoff'}
$il=$bird.Body.GetILProcessor()
$il.InsertAfter($add[0],$il.Create([Mono.Cecil.Cil.OpCodes]::Call,(Import-MenuHook 'BeginCredits')))
# Finished stays true during Ending. Branch to the same early return as
# an unfinished scene when a manual or natural exit already owns the fade.
$logic=$sourceModule.GetType('MouseCamera').Methods|Where-Object Name -ceq 'Logic'
$gate=$logic.Body.Instructions|Where-Object Offset -eq 0xc3
$done=$logic.Body.Instructions|Where-Object Offset -eq 0xa3
if($gate.OpCode.Name -cne 'ldarg.0' -or $gate.Next.Next.Operand.Name -cne 'Ending' -or
   $done.OpCode.Name -cne 'brfalse' -or $done.Operand.OpCode.Name -cne 'ret'){throw 'Unexpected ending fade gate'}
$il=$logic.Body.GetILProcessor()
$il.InsertBefore($gate,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,(Import-MenuHook 'BeginFinalFade')))
$il.InsertBefore($gate,$il.Create([Mono.Cecil.Cil.OpCodes]::Brfalse,$done.Operand))
$creditKeys=0
$map=@{GetJoystickNames='Devices';GetKey='Key';GetKeyDown='KeyDown';GetKeyUp='KeyUp';GetAxis='Axis';GetAxisRaw='AxisRaw'}
$count=0
foreach($type in $sourceModule.GetTypes()){
    foreach($method in $type.Methods){
        if(!$method.HasBody){continue}
        foreach($op in $method.Body.Instructions){
            if($op.Operand -is [Mono.Cecil.MethodReference] -and
                $op.Operand.FullName -cmatch '^(System.Boolean UnityEngine.Input::GetKey(Down|Up)?\(UnityEngine.KeyCode\)|System.Single UnityEngine.Input::GetAxis(Raw)?\(System.String\)|System.String\[\] UnityEngine.Input::GetJoystickNames\(\))$'){
                $name=$map[$op.Operand.Name]
                if($type.Name -ceq 'ControlsMenu' -and $method.Name -ceq 'Update' -and $op.Previous.OpCode.Name -ceq 'ldc.i4.s' -and $op.Previous.Operand -eq 27 -and $name -ceq 'KeyDown'){$name='ControlsCancel'}
                if($type.Name -ceq 'MouseCamera' -and $method.Name -ceq 'Logic' -and $name -ceq 'KeyDown' -and $op.Offset -eq 0x18 -and $op.Previous.Operand -eq 27){
                    $name='CreditsCancel'
                    $creditKeys++
                }
                $op.Operand=Import-MenuHook $name
                $count++
            } elseif($op.Operand -is [Mono.Cecil.MethodReference] -and $op.Operand.DeclaringType.FullName -ceq 'UnityEngine.PlayerPrefs'){
                $stockMethod=$op.Operand
                $replacement=@($probeModule.GetType('ShelterVR.G1B.PrivateSettings').Methods|Where-Object {
                    $_.Name -ceq $stockMethod.Name -and ($_.Parameters.ParameterType.FullName -join ',') -ceq ($stockMethod.Parameters.ParameterType.FullName -join ',') -and
                    $_.ReturnType.FullName -ceq $stockMethod.ReturnType.FullName
                })
                if($replacement.Count -ne 1){throw "Unknown preference ABI $stockMethod"}
                $op.Operand=$sourceModule.ImportReference($replacement[0])
            }
        }
    }
}
if($creditKeys -ne 1){throw 'Unexpected credits Escape gate'}
if($count -lt 30){throw 'Unexpected stock input coverage'}
$gui=$probeModule.GetType('ShelterVR.G1B.InterfaceGui').Methods|Where-Object Name -ceq 'Draw'
$tutorial=$sourceModule.GetType('TutorialManager').Methods|Where-Object Name -ceq 'OnGUI'
$sites=@($tutorial.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -ceq 'System.Void UnityEngine.GUI::DrawTexture(UnityEngine.Rect,UnityEngine.Texture)'})
if($sites.Count -ne 2){throw 'Unexpected tutorial texture draws'}
foreach($op in $sites){$op.Operand=$sourceModule.ImportReference($gui)}
# Only the day banner. Leave the separate loading GUI and stock timer intact.
$day=$sourceModule.GetType('SaveManager').Methods|Where-Object Name -ceq 'OnGUI'
foreach($site in @(@(0x5b,'DrawTexture','Draw'),@(0x9c,'Label','DayLabel'))){
    $op=$day.Body.Instructions|Where-Object Offset -eq $site[0]
    $hook=$probeModule.GetType('ShelterVR.G1B.InterfaceGui').Methods|Where-Object Name -ceq $site[2]
    if($op.OpCode.Name -ne 'call' -or $op.Operand.DeclaringType.FullName -ne 'UnityEngine.GUI' -or
       $op.Operand.Name -cne $site[1] -or $op.Operand.MethodReturnType.ReturnType.FullName -ne 'System.Void' -or
       ($op.Operand.Parameters.ParameterType.FullName -join ',') -cne ($hook.Parameters.ParameterType.FullName -join ',')){
        throw 'Unexpected Nurture GUI signature'
    }
    $op.Operand=$sourceModule.ImportReference($hook)
}
$saveInit=$sourceModule.GetType('ShelterPlayerPrefsSaveToFile').Methods|Where-Object Name -ceq 'Initialize'
$saveSite=$saveInit.Body.Instructions|Where-Object {$_.Offset -eq 0x10}
$store=@($saveInit.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.FieldReference] -and $_.OpCode.Name -eq 'stsfld' -and $_.Operand.Name -eq 'APPDATA_LOCATION'})
if($store.Count -ne 1 -or $store[0].Previous.Operand.Name -cne 'Concat'){throw 'Unexpected original save location'}
$il=$saveInit.Body.GetILProcessor()
$il.InsertBefore($store[0],$il.Create([Mono.Cecil.Cil.OpCodes]::Call,(Import-MenuHook 'SavePath')))
"G4 input calls=$count menu paths and tutorial draws=2 save path" | Add-Content -LiteralPath "$folder/loop-markers.txt"

# Preserve the actual stock load API and arguments. Notify the observer
# before Unity can enter a renderless loading interval.
$observerType=$probeModule.GetType('ShelterVR.G1B.Observer')
$depart=$sourceModule.GetType('SaveManager').Methods|Where-Object {$_.Name -ceq 'FadeToLevel' -and $_.Parameters.Count -eq 2}
if($depart.Parameters[0].ParameterType.FullName -cne 'System.String' -or $depart.Body.Instructions[0].OpCode.Name -cne 'ldarg.0'){throw 'Unexpected stock departure boundary'}
$il=$depart.Body.GetILProcessor()
$first=$depart.Body.Instructions[0]
$hook=$observerType.Methods|Where-Object Name -ceq 'BeforeFadeToLevel'
$il.InsertBefore($first,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_1))
$il.InsertBefore($first,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$sourceModule.ImportReference($hook)))
foreach($loadSite in @(
    @('SaveManager/<LoadLevelProcess>c__Iterator6','MoveNext',0x32,'UnityEngine.AsyncOperation UnityEngine.Application::LoadLevelAsync(System.String)','BeforeLevelLoad'),
    @('LoadMenuLevel/<PreloadLevel>c__Iterator2','MoveNext',0x31,'UnityEngine.AsyncOperation UnityEngine.Application::LoadLevelAsync(System.String)','BeforeLevelLoad'),
    @('SettingsMenu','ApplyChanges',0x77,'System.Void UnityEngine.Application::LoadLevel(System.Int32)','BeforeIndexedLoad'))){
    $method=$sourceModule.GetType($loadSite[0]).Methods|Where-Object Name -ceq $loadSite[1]
    $op=@($method.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -ceq $loadSite[3]})
    if($op.Count -ne 1 -or $op[0].Offset -ne $loadSite[2] -or
        ($method.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.Cil.Instruction] -and $_.Operand -eq $op[0]})){throw 'Unexpected stock load boundary'}
    $hook=$observerType.Methods|Where-Object Name -ceq $loadSite[4]
    $il=$method.Body.GetILProcessor()
    $il.InsertBefore($op[0],$il.Create([Mono.Cecil.Cil.OpCodes]::Dup))
    $il.InsertBefore($op[0],$il.Create([Mono.Cecil.Cil.OpCodes]::Call,$sourceModule.ImportReference($hook)))
    "G4 loading boundary $($loadSite[0]).$($loadSite[1])" | Add-Content -LiteralPath "$folder/loop-markers.txt"
}

}
    $sourceModule.Write("$folder/loop-managed.dll")
} finally { $sourceModule.Dispose(); $probeModule.Dispose() }
[IO.File]::Copy("$folder/loop-managed.dll","$game/$patchName",$true)

function Set-G3BoundsDispatch([string]$Game,[switch]$Isolated) {
    if(![Environment]::Is64BitOperatingSystem -or [Environment]::GetEnvironmentVariable('PROCESSOR_ARCHITECTURE') -ne 'AMD64'){
        throw 'This pinned player specialization requires x64 Windows PowerShell'
    }
    Assert-Directory $Game
    $parent=Split-Path $Game -Parent
    $pattern=if($Isolated){'^auto-[0-9]{8}-[0-9]{6}-[0-9]{7}$'}else{'^build-[a-f0-9]{32}$'}
    if((Split-Path $Game -Leaf) -cne 'Shelter' -or (Split-Path $parent -Leaf) -cnotmatch $pattern -or
       [IO.Path]::GetFullPath((Split-Path $parent -Parent)) -ne [IO.Path]::GetFullPath($g3)){
        throw 'Expected a fresh private G3 deployment'
    }
    $inputHash='EB02A29CF1BAC706626906FD01A8943238ECDAB63F0A59FA39A18C6288DFCEA0'
    $outputHash=$boundsImage
    if($Isolated){
        $inputHash='F9159B3BF7C92D5317A7B3ADF3DD2F89FB89E0724529FB53CB3829A5FDF22A27'
        $outputHash='C720EF525A3D4789F49FC1D2A5E414AB4BAC66FB173FB61F7CAB286A4FAE2BED'
    }
    $path=Join-Path $Game 'Shelter.exe'
    Assert-Hash $path $inputHash
    $image=[IO.File]::ReadAllBytes($path)
    if([BitConverter]::ToString($image,0x78ee2,5) -cne 'E8-B9-22-1B-00'){throw 'Unexpected bounds dispatch'}
    [BitConverter]::GetBytes([int](0x6406c0-0x479ae7)).CopyTo($image,0x78ee3)
    [IO.File]::WriteAllBytes($path,$image)
    Assert-Hash $path $outputHash
}
# Convert only the verified effects and loops from streaming to
# Unity's existing resident representation. Keep the original encoded audio
# bytes and every unrelated serialized object. This operates on private copies.
$g3AudioAsset='Shelter_Data/sharedassets1.assets'
$g3ResidentAudioLength=68735000
$g3ResidentAudioHash='1A15E17A54EE533439D036538F34E5DC47A662C9867D577C93F2774FABDD37D1'
function Set-G3ResidentAudio([string]$Game) {
    Assert-Directory $Game
    $parent=Split-Path $Game -Parent
    if((Split-Path $Game -Leaf) -cne 'Shelter' -or
       (Split-Path $parent -Leaf) -cnotmatch '^(build-[a-f0-9]{32}|auto-[0-9]{8}-[0-9]{6}-[0-9]{7})$' -or
       [IO.Path]::GetFullPath((Split-Path $parent -Parent)) -ne [IO.Path]::GetFullPath($g3)){
        throw 'Expected a fresh private G3 deployment'
    }
    $path=Join-Path $Game $g3AudioAsset
    Assert-Hash $path '31628C11DE1640BC3794F1EAC40C62CB2CF2C54DD213C2834B70C660B88881E3'
    Assert-Hash "$path.resS" '771F943B77961556445392F5E2A6B930F4E30CD289B9A1761C4D71CF6E45FBD5'
    $bytes=[IO.File]::ReadAllBytes($path)
    $audio=[IO.File]::ReadAllBytes("$path.resS")
    $start=13072
    # Only streams implicated by playback or the isolated late-loop reversal.
    # Keep the exact list and output hash paired with the verified stock input.
    $ids=@(
        407,409,410,414,419,420,421,423,426,429,433,434,
        436,443,444,451,452,453,454,457,461,463,465,466,
        474,478,480,481,487,491,496,497,500,501,505,508,
        509,512,514,517,518,526,527,528,529,533,534,544,
        548
    )
    $objects=@(for($i=0;$i -lt 646;$i++){
        $slot=44+20*$i
        [pscustomobject]@{slot=$slot;id=[BitConverter]::ToInt32($bytes,$slot);
            offset=[BitConverter]::ToInt32($bytes,$slot+4);size=[BitConverter]::ToInt32($bytes,$slot+8);
            kind=[BitConverter]::ToUInt16($bytes,$slot+16)}
    })
    if([BitConverter]::ToInt32($bytes,40) -ne $objects.Count){throw 'Unexpected serialized object table'}
    $meta=[byte[]]::new($start)
    [Array]::Copy($bytes,$meta,$start)
    $out=[IO.MemoryStream]::new($g3ResidentAudioLength)
    $changed=0
    $cursor=0
    $shift=0
    try {
        $out.Write($meta,0,$start)
        foreach($item in ($objects|Sort-Object offset)){
            $p=$start+$item.offset
            if($item.offset -lt $cursor -or $p+$item.size -gt $bytes.Length){throw 'Invalid object range'}
            $out.Write($bytes,$start+$cursor,$item.offset-$cursor)
            [BitConverter]::GetBytes([int]($item.offset+$shift)).CopyTo($meta,$item.slot+4)
            if($item.id -in $ids){
                $nameSize=[BitConverter]::ToInt32($bytes,$p)
                $q=$p+4+(($nameSize+3) -band -4)
                $type=[BitConverter]::ToInt32($bytes,$q+4)
                $size=[BitConverter]::ToInt32($bytes,$q+16)
                $offset=[BitConverter]::ToInt32($bytes,$q+20)
                if($item.kind -ne 83 -or $nameSize -le 0 -or $nameSize -gt 128 -or
                   $q+24 -ne $p+$item.size -or [BitConverter]::ToInt32($bytes,$q+12) -ne 2 -or
                   $size -lt 12 -or $offset -lt 0 -or $offset+$size -gt $audio.Length){
                    throw "Unexpected streamed sound object $($item.id)"
                }
                $signature=[Text.Encoding]::ASCII.GetString($audio,$offset,4)
                # Existing stock resident Vorbis uses mode 0, PCM WAV mode 1.
                if($type -eq 14 -and $signature -ceq 'OggS'){$mode=0}
                elseif($type -eq 20 -and $signature -ceq 'RIFF' -and
                       [Text.Encoding]::ASCII.GetString($audio,$offset+8,4) -ceq 'WAVE'){$mode=1}
                else {
                    throw "Unexpected streamed sound object $($item.id)"
                }
                $out.Write($bytes,$p,$q+12-$p)
                $out.Write([BitConverter]::GetBytes([int]$mode),0,4)
                $out.Write($bytes,$q+16,4)
                $out.Write($audio,$offset,$size)
                $newSize=($q+20-$p+$size+3) -band -4
                $padding=$newSize-($q+20-$p+$size)
                $alignment=(-($newSize-$item.size)) -band 7
                $out.Write([byte[]]::new($padding+$alignment),0,$padding+$alignment)
                [BitConverter]::GetBytes([int]$newSize).CopyTo($meta,$item.slot+8)
                $shift+=$newSize+$alignment-$item.size
                $changed++
            } else {
                $out.Write($bytes,$p,$item.size)
            }
            $cursor=$item.offset+$item.size
        }
        $out.Write($bytes,$start+$cursor,$bytes.Length-$start-$cursor)
        if($changed -ne $ids.Count -or $out.Length -ne $g3ResidentAudioLength -or $out.Length -ne $bytes.Length+$shift){throw 'Resident audio size or coverage mismatch'}
        $length=[BitConverter]::GetBytes([int]$out.Length)
        [Array]::Reverse($length)
        $length.CopyTo($meta,4)
        $out.Position=0
        $out.Write($meta,0,$start)
        $result=$out.ToArray()
        $sha=[Security.Cryptography.SHA256]::Create()
        try {
            $actual=[BitConverter]::ToString($sha.ComputeHash($result)).Replace('-','')
        } finally {$sha.Dispose()}
        if($actual -cne $g3ResidentAudioHash){throw "Unexpected resident audio fingerprint $actual"}
        [IO.File]::WriteAllBytes($path,$result)
        Assert-Hash $path $g3ResidentAudioHash
        Write-Host "Resident audio qualified: $changed original encoded effects, added $shift bytes"
    } finally {$out.Dispose()}
}

Set-G3BoundsDispatch $game
Set-G3ResidentAudio $game

