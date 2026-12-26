#requires -Version 5.1
# Run in Windows PowerShell after activating the widget from Game Bar.
# No injection, game connection, synthetic training records or second pipe client.
[CmdletBinding()]
param([switch]$AutoStarted)
$ErrorActionPreference = 'Stop'
$family = 'CS2PracticeHUD.Widget_9k1a1ht476yn0'
$package = Get-AppxPackage -Name 'CS2PracticeHUD.Widget'
if (!$package -or $package.PackageFamilyName -ne $family -or $package.Status -ne 'Ok') {
    throw 'The Game Bar package is not registered or needs repair.'
}
$log = Join-Path $env:LOCALAPPDATA "Packages\$family\LocalState\activation.log"
$session = (Get-Process -Id $PID).SessionId
function Get-HudProcess([string]$Name) {
    $found = @(Get-Process -Name $Name -ErrorAction SilentlyContinue | Where-Object SessionId -eq $session)
    if ($found.Count -ne 1) { throw "Expected one $Name in this session. Open CS2 Practice HUD in Win+G." }
    return $found[0]
}
function Read-HudTime([string]$line) {
    if (!$line) { throw 'Missing activation event' }
    [datetime]::ParseExact($line.Substring(0,23),'yyyy-MM-dd HH:mm:ss.fff',[Globalization.CultureInfo]::InvariantCulture)
}
$widget = Get-HudProcess 'PracticeHud.Widget'
$hostProcess = Get-HudProcess 'PracticeHud.Desktop'
if ($widget.Path -ne (Join-Path $package.InstallLocation 'PracticeHud.Widget.exe')) { throw 'Wrong widget path' }
$start = $widget.StartTime.AddMilliseconds(-1)
$events = Get-Content -LiteralPath $log -Encoding UTF8
$ready = $events | Where-Object { $_ -match '^\d.{22} widget ready' } | Select-Object -Last 1
if ((Read-HudTime $ready) -lt $start) { throw 'No Game Bar activation in this process' }
if ($AutoStarted) {
    $launch = $events | Where-Object { $_ -match '^\d.{22} starting packaged desktop' } | Select-Object -Last 1
    $requested = Read-HudTime $launch
    if ($requested -lt $start -or $requested -gt $hostProcess.StartTime -or
        $hostProcess.Path -ne (Join-Path $package.InstallLocation 'Desktop\PracticeHud.Desktop.exe')) {
        throw 'Expected automatic launch of this package desktop'
    }
    Write-Output 'PASS automatic launch of the bundled desktop'
}
if ($hostProcess.StartTime.AddMilliseconds(-1) -gt $start) { $start = $hostProcess.StartTime.AddMilliseconds(-1) }
for ($i=0; $i -lt 2; $i++) {
    if ($i) { Start-Sleep -Seconds 4 }
    if ($widget.HasExited -or $hostProcess.HasExited) { throw 'A HUD process exited' }
    $latest = Get-Content -LiteralPath $log -Encoding UTF8 |
        Where-Object { $_ -match '^\d.{22} desktop (connected|unavailable|heartbeat timeout|launch failed)' } |
        Select-Object -Last 1
    if ($latest -notmatch ' desktop connected CS2PracticeHud\.Widget\.v2 (hidden|visible)' -or
        (Read-HudTime $latest) -lt $start) { throw "No current v2 frame: $latest" }
    if ($i -and $latest -ne $previous) { throw 'Connection restarted during verification' }
    $previous = $latest
}
Write-Output "PASS Game Bar $($package.Version), widget PID $($widget.Id), desktop PID $($hostProcess.Id)"
Write-Output $latest
