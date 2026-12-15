# Run after opening the installed widget in Game Bar. No CS2 session required.
param([switch]$AutoStarted)
$ErrorActionPreference = 'Stop'
$family = 'CS2PracticeHUD.Widget_9k1a1ht476yn0'
$log = Join-Path $env:LOCALAPPDATA "Packages\$family\LocalState\activation.log"
$session = (Get-Process -Id $PID).SessionId
function Get-HudProcess([string]$Name) {
    $matchesInSession = @(Get-Process -Name $Name -ErrorAction SilentlyContinue |
        Where-Object SessionId -eq $session)
    if ($matchesInSession.Count -ne 1) { throw "Expected one $Name in session $session" }
    return $matchesInSession[0]
}
$desktop = Get-HudProcess 'PracticeHud.DesktopHost'
$widget = Get-HudProcess 'PracticeHud.Widget'
if ($AutoStarted) {
    $expected = Join-Path (Split-Path -LiteralPath $widget.Path) 'DesktopHost\PracticeHud.DesktopHost.exe'
    if ($desktop.Path -ne $expected) { throw 'Connected to external host instead of bundled host' }
    $launch = Get-Content -LiteralPath $log | Where-Object { $_ -match ' starting packaged desktop' } | Select-Object -Last 1
    if (!$launch) { throw 'Missing automatic launch event' }
    $when = [datetime]::ParseExact($launch.Substring(0,23),'yyyy-MM-dd HH:mm:ss.fff',[Globalization.CultureInfo]::InvariantCulture)
    if ($when -lt $widget.StartTime.AddMilliseconds(-1) -or $when -gt $desktop.StartTime) {
        throw 'Launch event does not match current host and widget'
    }
    Write-Output 'Verified automatic launch of bundled desktop host'
}
$start = @($desktop.StartTime, $widget.StartTime) | Sort-Object -Descending | Select-Object -First 1
$mappings = 'HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppContainer\Mappings'
$sid = @(Get-ChildItem -LiteralPath $mappings | Where-Object { $_.GetValue('Moniker') -eq $family })
if ($sid.Count -ne 1) { throw 'Unable to identify the registered widget SID' }
$pattern = '^\\\\\.\\pipe\\Sessions\\' + $session + '\\AppContainerNamedObjects\\' + [regex]::Escape($sid[0].PSChildName) + '\\CS2PracticeHud\.Widget\.v1$'
for ($pass=0; $pass -lt 2; $pass++) {
    if ($pass) { Start-Sleep -Seconds 3 }
    if ($desktop.HasExited -or $widget.HasExited) { throw 'A HUD process exited' }
    $pipes = @([IO.Directory]::GetFiles('\\.\pipe\') | Where-Object { $_ -match $pattern })
    if ($pipes.Count -ne 1) { throw 'Missing or ambiguous session-scoped HUD pipe' }
    $latest = Get-Content -LiteralPath $log | Where-Object {
        $_ -match '^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} desktop (connected|unavailable)'
    } | Select-Object -Last 1
    if ($latest -notmatch ' desktop connected') { throw 'No current widget connection' }
    $time = [datetime]::ParseExact($latest.Substring(0,23),'yyyy-MM-dd HH:mm:ss.fff',[Globalization.CultureInfo]::InvariantCulture)
    if ($time -lt $start.AddMilliseconds(-1)) { throw 'Connection record predates the current processes' }
}
Write-Output "Installed Game Bar widget connected at $($time.ToString('HH:mm:ss.fff')) (desktop $($desktop.Id), widget $($widget.Id))"
