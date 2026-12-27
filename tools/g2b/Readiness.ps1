# Pure selection is also used by the offline fixture. Only Launch enumerates VR processes.
function Select-ReadyIdentity([object[]]$Rows,[int]$Session,[string]$Expected) {
    if($Session -le 0) { throw "An interactive Windows session is required (session=$Session)." }
    $keys=@()
    $problems=@()
    $summary=@()
    foreach($name in 'vrserver','vrcompositor','vrmonitor','ShelterVRG2B') {
        $entries=@($Rows | Where-Object Name -eq $name)
        $verified=@()
        $unknown=0
        $details=foreach($entry in $entries) {
            if($entry.Live -eq $false) { $state='exited' }
            elseif($null -ne $entry.Session -and $entry.Session -ne $Session -and $name -ne 'ShelterVRG2B') { $state='other-session' }
            elseif($null -eq $entry.Session -or $entry.Live -ne $true -or
                $entry.Id -le 0 -or $null -eq $entry.Start -or $entry.Start -le 0) {
                $state='unverified metadata'
                $unknown++
            } else {
                $state='live'
                $verified+=$entry
            }
            "pid=$($entry.Id) session=$($entry.Session) startUtcTicks=$($entry.Start) status=$state $($entry.Issues)".TrimEnd()
        }
        $summary+="$name raw=$($entries.Count) verified=$($verified.Count) unverified=$unknown [$($details -join ' | ')]"
        if($unknown) { $problems+="$name has inaccessible or invalid process metadata" }
        if($name -eq 'ShelterVRG2B') {
            if($verified.Count) { $problems+='Another G2B probe is running' }
        } elseif(!$verified.Count) {
            if(!$entries.Count) { $problems+="$name missing" }
            else { $problems+="$name has no verified live process in session $Session" }
        } elseif($verified.Count -gt 1) {
            $problems+="$name has duplicate live processes in session $Session"
        } else {
            $keys+="$name=$($verified[0].Id)/$($verified[0].Start)"
        }
    }
    $identity="$Session "+($keys -join ' ')
    if(!$problems.Count -and $Expected -and $Expected -cne $identity) {
        $problems+="SteamVR identity changed: expected [$Expected], observed [$identity]"
    }
    $report="SteamVR session=$Session. "+($summary -join '. ')
    if($problems.Count) { throw "$report. $($problems -join '. '). Launch cancelled." }
    Write-Host $report
    return $identity
}

function Read-ProcessIdentity($Process,[string]$Name) {
    $session=$live=$start=$processId=$null
    $issues=@()
    # Explicit getters report exceptions instead of silently returning null via ETS.
    try { $processId=$Process.get_Id() } catch { $issues+="ID: $($_.Exception.GetBaseException().Message)" }
    try { $session=$Process.get_SessionId() } catch { $issues+="session: $($_.Exception.GetBaseException().Message)" }
    try { $start=$Process.get_StartTime().ToUniversalTime().Ticks } catch { $issues+="start time: $($_.Exception.GetBaseException().Message)" }
    try {
        $exited=$Process.get_HasExited()
        if($exited -is [bool]) { $live=!$exited }
        else { $issues+='exit status unavailable' }
    } catch { $issues+="exit status: $($_.Exception.GetBaseException().Message)" }
    [pscustomobject]@{Name=$Name; Id=$processId; Session=$session; Start=$start; Live=$live; Issues=$issues -join ', '}
}

function Get-ReadyIdentity([string]$Expected) {
    $current=[Diagnostics.Process]::GetCurrentProcess()
    try { $session=$current.get_SessionId() } finally { $current.Dispose() }
    $rows=@(foreach($name in 'vrserver','vrcompositor','vrmonitor','ShelterVRG2B') {
        try { $processes=@([Diagnostics.Process]::GetProcessesByName($name)) }
        catch { throw "SteamVR process enumeration failed for ${name}: $($_.Exception.GetBaseException().Message)" }
        foreach($process in $processes) {
            try { Read-ProcessIdentity $process $name } finally { $process.Dispose() }
        }
    })
    Select-ReadyIdentity $rows $session $Expected
}
