# Checks one thing on real hardware, with the LOTUS that is installed: a device
# that shows up while the screen is locked is held, and stays held after the
# screen is unlocked. Needs an elevated prompt and takes about two minutes.
#
# THE SCRIPT LOCKS THE SCREEN. About half a minute later it beeps three times.
# Unlock the screen then. It waits up to five minutes for that.
#
# -Target  a USB device that may be switched off for a moment. It must not be
#          on the trusted list, because trusted devices are never held.
#
# The policy that was in force is put back at the end.

param(
    [string]$Target = '',
    [string]$Log = ''
)

$ErrorActionPreference = 'Continue'
if (-not $Target) { Write-Host 'Pass -Target with the instance ID of a USB device that may be switched off briefly.'; exit 1 }
if (-not $Log) { $Log = Join-Path $env:TEMP 'lotus-probe-hold.log' }
$Target = $Target.ToUpperInvariant()
$installDir = Join-Path $env:ProgramFiles 'LOTUS'
$guard = Join-Path $installDir 'LotusGuard.exe'
$eventsFile = Join-Path (Join-Path $env:ProgramData 'LOTUS') 'events.jsonl'
$script:passed = 0
$script:failed = 0
Set-Content -Path $Log -Value "LOTUS hold probe $(Get-Date -Format s)" -Encoding utf8

function Say($text) { Add-Content -Path $Log -Value $text -Encoding utf8 }
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { $script:passed++; Say "PASS  $name" } else { $script:failed++; Say "FAIL  $name  $detail" }
}
function Wait-Until([scriptblock]$condition, [int]$seconds = 15) {
    $end = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $end) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 300 }
    return [bool](& $condition)
}

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { Say 'RESULT: not elevated, nothing was tested'; exit 1 }
if (-not (Test-Path $guard)) { Say 'RESULT: LOTUS is not installed, nothing was tested'; exit 1 }
# The copy of the library that belongs to the installed service, loaded from a
# copy of the file so that the installed one is not held open.
$coreCopy = Join-Path $env:TEMP ("lotus-probe-core-" + [Guid]::NewGuid().ToString('N') + '.dll')
Copy-Item (Join-Path $installDir 'Lotus.Core.dll') $coreCopy
Add-Type -Path $coreCopy
Say "installed version: $((Get-Item $guard).VersionInfo.FileVersion)"

function New-Guard { return New-Object Lotus.Core.GuardClient ([Lotus.Core.GuardProtocol]::PipeName), $true }
function Get-Policy { $reply = (New-Guard).Read(); if ($reply.Ok) { return [Lotus.Core.GuardReads]::ReadPolicy($reply) }; return $null }
function Send-Policy($policy) { return (New-Guard).Apply($policy.ToJson()) }
function Get-Session { return [string][Lotus.Core.Json]::GetString((New-Guard).Read().Data, 'session', '') }
function Get-Device { return (((& $guard --scan) -join "`n") | ConvertFrom-Json).devices | Where-Object { $_.id -eq $Target } }
function Read-Screen { return [string][Lotus.Core.WindowsSession]::Read() }
function Forget-Target {
    & pnputil.exe /remove-device "$Target" /subtree | Out-Null
    if ($LASTEXITCODE -ne 0) { & pnputil.exe /remove-device "$Target" | Out-Null }
}
function Find-Target { Start-Process pnputil.exe -ArgumentList '/scan-devices' -WindowStyle Hidden }
function Get-EventTime($e) {
    if ($e.t -is [DateTime]) { return $e.t.ToLocalTime() }
    return [DateTime]::Parse($e.t).ToLocalTime()
}
function Get-Events {
    if (-not (Test-Path $eventsFile)) { return @() }
    return @(Get-Content $eventsFile | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
}

$saved = Get-Policy
if ($null -eq $saved) { Say 'RESULT: LOTUS Guard does not answer, nothing was tested'; exit 1 }
if ((Read-Screen) -ne 'Present') {
    # With the screen locked already, the target would count as connected before, and nothing would be held.
    Say "RESULT: the screen is locked or nobody is signed in ($(Read-Screen)), so nothing was tested. Start this while you are at the PC."
    Remove-Item $coreCopy -ErrorAction SilentlyContinue
    exit 1
}
try {
    Check 'the target is connected' ($null -ne (Get-Device)) "target=$Target"
    Check 'someone is at the screen at the start' ((Read-Screen) -eq 'Present') "read=$(Read-Screen)"

    # Armed, with nothing blocked but by this rule. Whatever is trusted stays trusted, and the
    # target is taken off the list for the length of the test.
    $hold = $saved.Clone()
    $hold.Armed = $true
    $hold.Storage = [Lotus.Core.StorageMode]::Allow
    $hold.Pnp = [Lotus.Core.PnpMode]::Allow
    $hold.Input = [Lotus.Core.InputRule]::Always
    $hold.Strict = $false
    $hold.HoldWhileLocked = $true
    foreach ($entry in @($hold.Trusted | Where-Object { $_.Matches([Lotus.Core.DeviceScanner]::ScanOne($Target)) })) {
        [void]$hold.RemoveTrust($entry.Kind, $entry.Id)
        Say "   taken off the trusted list for the test: $($entry.Id)"
    }
    $reply = Send-Policy $hold
    Check 'the rule is on and the target works' ($reply.Ok -and (Wait-Until { $d = Get-Device; $d.problem -eq 0 -and $d.state -eq 'Allowed' } 25)) "code=$($reply.Code) $($reply.Message) state=$((Get-Device).state)"
    Check 'the service sees someone at the screen' (Wait-Until { (Get-Session) -eq 'present' } 10) "session=$(Get-Session)"

    # The target goes away before the screen is locked, so that it is new when it comes back.
    Forget-Target
    Start-Sleep -Seconds 5
    Say '   locking the screen'
    Start-Process rundll32.exe -ArgumentList 'user32.dll,LockWorkStation' -Wait
    $locked = Wait-Until { (Read-Screen) -eq 'Away' } 15
    Check 'Windows reports the locked screen' $locked "read=$(Read-Screen)"
    if ($locked) {
        Check 'the service says nobody is there' (Wait-Until { (Get-Session) -eq 'away' } 10) "session=$(Get-Session)"
        $t0 = Get-Date
        Find-Target
        $held = Wait-Until { (Get-Device).state -eq 'Blocked' } 25
        $d = Get-Device
        Check 'a device that shows up while the screen is locked is switched off' $held "state=$($d.state) why=$($d.why)"
        Check 'the scan says why it waits' ($d.why -like 'Waiting, because it was plugged in while nobody was at this computer*') "why=$($d.why)"
        Start-Sleep -Seconds 8
        Check 'it is still off a moment later' ((Get-Device).state -eq 'Blocked' -and (Read-Screen) -eq 'Away') "state=$((Get-Device).state) read=$(Read-Screen)"

        foreach ($n in 1..3) { try { [Console]::Beep(880, 300) } catch { }; Start-Sleep -Milliseconds 200 }
        Say '   waiting for someone to unlock the screen, for five minutes at most'
        $unlocked = Wait-Until { (Read-Screen) -eq 'Present' } 300
        Check 'the screen was unlocked again' $unlocked "read=$(Read-Screen)"
        if ($unlocked) {
            Check 'the service sees that someone is back' (Wait-Until { (Get-Session) -eq 'present' } 10) "session=$(Get-Session)"
            Start-Sleep -Seconds 8
            $d = Get-Device
            Check 'unlocking does not switch the device on' ($d.state -eq 'Blocked' -and $d.problem -ne 0) "state=$($d.state) problem=$($d.problem)"
            Check 'the scan still says why it waits' ($d.why -like 'Waiting, because it was plugged in while nobody was at this computer*') "why=$($d.why)"
            $released = @(Get-Events | Where-Object { $_.type -eq 'released' -and $_.id -eq $Target -and (Get-EventTime $_) -ge $t0 }).Count
            Check 'the log has no release of it' ($released -eq 0) "released=$released"
            # Plugged in again with someone there: the hold is over.
            Forget-Target
            Start-Sleep -Seconds 3
            Find-Target
            Check 'found again with someone at the screen, it works' (Wait-Until { $d = Get-Device; $null -ne $d -and $d.problem -eq 0 -and $d.state -eq 'Allowed' } 25) "state=$((Get-Device).state) problem=$((Get-Device).problem)"
        }
    }
}
finally {
    $reply = Send-Policy $saved
    Check 'the policy from before is back' $reply.Ok "code=$($reply.Code) $($reply.Message)"
    if (-not $saved.Armed) {
        Check 'and the target works under it' (Wait-Until { $d = Get-Device; $null -ne $d -and $d.problem -eq 0 } 30) "state=$((Get-Device).state) problem=$((Get-Device).problem)"
    }
    Remove-Item $coreCopy -ErrorAction SilentlyContinue
    Say "RESULT: passed=$script:passed failed=$script:failed"
}
