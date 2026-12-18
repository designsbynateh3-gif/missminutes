# OpenMissMinutes installer for Windows.
# Installs the Miss Minutes mascot into an existing OpenClaw desktop tray app.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File install.ps1
#   powershell -ExecutionPolicy Bypass -File install.ps1 -TrayDir "D:\OpenClawTray"
#   powershell -ExecutionPolicy Bypass -File install.ps1 -GoogleApiKey "AIza..."
param(
    [string]$TrayDir = "",
    [string]$GoogleApiKey = "",
    [string]$VoiceModel = "gemini-3.8-flash-lite-tts",
    [string]$Voice = "Kore",
    [switch]$NoVoice
)

$ErrorActionPreference = 'Stop'

function Resolve-TrayDir([string]$given) {
    if ($given -and (Test-Path (Join-Path $given 'OpenClaw.Tray.WinUI.exe'))) { return $given }
    if ($env:OPENCLAW_TRAY_DIR -and (Test-Path (Join-Path $env:OPENCLAW_TRAY_DIR 'OpenClaw.Tray.WinUI.exe'))) { return $env:OPENCLAW_TRAY_DIR }
    $candidates = @(
        'D:\OpenClawTray',
        'C:\OpenClawTray',
        (Join-Path $env:LOCALAPPDATA 'Programs\OpenClawTray'),
        (Join-Path $env:ProgramFiles 'OpenClawTray'),
        (Join-Path ${env:ProgramFiles(x86)} 'OpenClawTray'),
        (Join-Path $env:LOCALAPPDATA 'OpenClawTray')
    )
    foreach ($c in $candidates) {
        if (Test-Path (Join-Path $c 'OpenClaw.Tray.WinUI.exe')) { return $c }
    }
    throw "OpenClaw tray not found. Install the OpenClaw desktop app first, or pass -TrayDir with its folder."
}

$root = $PSScriptRoot
$petDir = Join-Path $env:LOCALAPPDATA 'MissMinutePet'
$toolDir = Join-Path $petDir 'tool'
$trayDir = Resolve-TrayDir $TrayDir
$trayExe = Join-Path $trayDir 'OpenClaw.Tray.WinUI.exe'

Write-Output "Using OpenClaw tray at: $trayDir"

# 1. Stop the tray and any old watcher so files are unlocked.
Get-Process OpenClaw.Tray.WinUI -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Get-Process MissMinuteHeal -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch {} }
Start-Sleep -Milliseconds 1500

# 2. Copy the helper tool and animation frames.
New-Item -ItemType Directory -Force -Path $toolDir | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $petDir 'frames_new') | Out-Null
# Clear old frames first so removed sequences never linger after an upgrade.
Remove-Item (Join-Path $petDir 'frames_new\*.bin') -Force -ErrorAction SilentlyContinue
Copy-Item (Join-Path $root 'tool\*') $toolDir -Force
Copy-Item (Join-Path $root 'assets\frames_new\*.bin') (Join-Path $petDir 'frames_new') -Force

# 3. Turn on the companion and voice settings (with a one-time backup).
$settingsPath = Join-Path $env:APPDATA 'OpenClawTray\settings.json'
if (Test-Path $settingsPath) {
    $backup = $settingsPath + '.bak-openmissminutes'
    if (-not (Test-Path $backup)) { Copy-Item $settingsPath $backup -Force }
    $json = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
    $json | Add-Member -NotePropertyName ShowDesktopCompanion -NotePropertyValue $true -Force
    if (-not $NoVoice) {
        $json | Add-Member -NotePropertyName VoiceTtsEnabled -NotePropertyValue $true -Force
        $json | Add-Member -NotePropertyName UseGatewayVoice -NotePropertyValue $true -Force
    }
    $json | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $settingsPath -Encoding UTF8
    Write-Output 'Enabled desktop companion settings.'
} else {
    Write-Warning "OpenClaw settings not found at $settingsPath. Run OpenClaw once first."
}

# 4. Patch the mascot control and dependency list.
Copy-Item (Join-Path $toolDir 'MissMinuteMascot.dll') (Join-Path $trayDir 'MissMinuteMascot.dll') -Force
$env:OPENCLAW_TRAY_DIR = $trayDir
Push-Location $toolDir
try {
    $healOut = & (Join-Path $toolDir 'MissMinuteHeal.exe')
    Write-Output ("Self-heal: " + $healOut)
} finally { Pop-Location }

# 4b. Refresh the gateway helper and restart the gateway when its package updated.
$clawctl = Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\clawctl.exe'
if (Test-Path $clawctl) {
    try {
        & $clawctl setup | Out-Null
        & $clawctl gateway-service restart --json | Out-Null
        Write-Output 'Gateway helper refreshed and gateway restarted.'
    } catch {
        Write-Warning ("Gateway refresh failed: " + $_.Exception.Message)
    }
}

# 5. Start the tray.
Start-Process -FilePath $trayExe -ArgumentList '--background' -WorkingDirectory $trayDir
Start-Sleep -Seconds 5

# 6. Start the watcher now and on every login.
$startup = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Startup\Miss Minute Self Heal.lnk'
$ws = New-Object -ComObject WScript.Shell
$sc = $ws.CreateShortcut($startup)
$sc.TargetPath = 'wscript.exe'
$sc.Arguments = '"' + (Join-Path $toolDir 'launch-heal.vbs') + '" "' + (Join-Path $toolDir 'MissMinuteHeal.exe') + '"'
$sc.WorkingDirectory = $toolDir
$sc.WindowStyle = 7
$sc.Description = 'Keep Miss Minutes as the OpenClaw desktop companion after updates'
$sc.Save()
Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $toolDir 'launch-heal.vbs') + '" "' + (Join-Path $toolDir 'MissMinuteHeal.exe') + '"')

# 7. Optional: configure the gateway speech voice.
if (-not $NoVoice) {
    $configured = $false
    if ($GoogleApiKey) {
        $node = Get-Command node -ErrorAction SilentlyContinue
        if (-not $node) {
            Write-Warning 'Node.js not found. Install Node.js, then run: node src\scripts\set-voice.mjs <google-api-key>'
        } else {
            Push-Location (Join-Path $root 'src\scripts')
            try {
                & node set-voice.mjs $GoogleApiKey $VoiceModel $Voice
                $configured = $true
            } finally { Pop-Location }
        }
    }
    if (-not $configured) {
        Write-Output 'Voice is not configured yet. Set it up with:'
        Write-Output "  node `"$root\src\scripts\set-voice.mjs`" <your-google-api-key>"
        Write-Output 'Or run install.ps1 again with -GoogleApiKey.'
    }
}

Write-Output ''
Write-Output 'OpenMissMinutes is installed. Type in the OpenClaw chat box to talk to Miss Minutes.'
