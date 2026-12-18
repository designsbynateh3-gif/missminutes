# Removes OpenMissMinutes from this PC and restores the original OpenClaw mascot.
param([string]$TrayDir = "")

$ErrorActionPreference = 'Stop'
$petDir = Join-Path $env:LOCALAPPDATA 'MissMinutePet'
$trayDir = $TrayDir
if (-not $trayDir -and $env:OPENCLAW_TRAY_DIR) { $trayDir = $env:OPENCLAW_TRAY_DIR }
if (-not $trayDir) {
    foreach ($c in @('D:\OpenClawTray', 'C:\OpenClawTray', (Join-Path $env:LOCALAPPDATA 'Programs\OpenClawTray'))) {
        if (Test-Path (Join-Path $c 'OpenClaw.Tray.WinUI.exe')) { $trayDir = $c; break }
    }
}

Get-Process OpenClaw.Tray.WinUI -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Get-Process MissMinuteHeal -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Start-Sleep -Milliseconds 1500

$startup = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Startup\Miss Minute Self Heal.lnk'
if (Test-Path $startup) { Remove-Item -LiteralPath $startup -Force }

$settingsPath = Join-Path $env:APPDATA 'OpenClawTray\settings.json'
$backup = $settingsPath + '.bak-openmissminutes'
if (Test-Path $backup) { Copy-Item $backup $settingsPath -Force }

if ($trayDir) {
    $trayExe = Join-Path $trayDir 'OpenClaw.Tray.WinUI.exe'
    $uiBackup = Join-Path $trayDir 'OpenClaw.SetupEngine.UI.dll.bak-miss-minute'
    if (Test-Path $uiBackup) {
        Copy-Item $uiBackup (Join-Path $trayDir 'OpenClaw.SetupEngine.UI.dll') -Force
        Remove-Item -LiteralPath $uiBackup -Force
    }
    $depsBackup = Join-Path $trayDir 'OpenClaw.Tray.WinUI.deps.json.bak-miss-minute'
    if (Test-Path $depsBackup) { Copy-Item $depsBackup (Join-Path $trayDir 'OpenClaw.Tray.WinUI.deps.json') -Force }
    Remove-Item -LiteralPath (Join-Path $trayDir 'MissMinuteMascot.dll') -Force -ErrorAction SilentlyContinue
    if (Test-Path $trayExe) { Start-Process -FilePath $trayExe -ArgumentList '--background' -WorkingDirectory $trayDir }
}

if (Test-Path $petDir) {
    foreach ($name in 'tool', 'frames_new', 'frames', 'voice') {
        $p = Join-Path $petDir $name
        if (Test-Path $p) { Remove-Item -LiteralPath $p -Recurse -Force }
    }
    Write-Output "Removed $petDir (logs kept). Delete the folder to remove logs too."
}
Write-Output 'OpenMissMinutes removed.'
