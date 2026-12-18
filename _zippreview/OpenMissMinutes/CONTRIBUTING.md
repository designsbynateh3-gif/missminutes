# Contributing to OpenMissMinutes

Thanks for wanting to help. This is a small Windows companion project built on top of
the OpenClaw desktop tray. Keep changes small, keep the existing behaviour working, and
say what you tested.

## Ground rules

- **Do not commit secrets.** No API keys, gateway tokens, `gateways.json`,
  `settings.json`, logs or voice files. Start from `.env.example` for local values.
- **Do not redistribute OpenClaw or Marvel assets.** Frame PNG/BIN art and the mascot
  sprite come from the original project; only this repo's own code is MIT licensed.
  See the credits in `README.md`.
- **Keep the patches surgical.** The animator DLL is injected into
  `OnboardingMascot` by IL patch. Keep `Install(object)` simple and do not rename types
  used by `Program.cs` (`MissMinuteMascot.MascotPatch.Install`).
- **Keep the frame map in sync.** `tools/build_frames.py` and
  `src/MissMinuteMascot/MascotPatch.cs` must use the same frame numbers. Run the frame
  check (below) after changing art.
- **Do not depend on machine-specific paths.** Use `-TrayDir`, `OPENCLAW_TRAY_DIR`, or
  the common install paths.

## Build and check

```powershell
# Animator DLL (needs the OpenClaw tray folder for WinUI reference DLLs)
$env:OPENCLAW_TRAY_DIR = "C:\path\to\OpenClawTray"
dotnet build src\MissMinuteMascot\MissMinuteMascot.csproj -c Release

# Watcher / voice / personality
dotnet build src\MissMinuteHeal\MissMinuteHeal.csproj -c Release

# Rebuild frames (Python 3 + Pillow + numpy) and compare with checked-in assets
python tools\build_frames.py --out .verify_out
```

Copy rebuilt binaries into `tool\` only after a clean build. Update `CHANGELOG.md` with
one or two lines under a new heading: what changed and why.

## Code style

- C#: .NET 8, no new NuGet packages unless really needed. Keep the existing
  `Nullable disable` style. Log to `%LOCALAPPDATA%\MissMinutePet\*.log`; never print
  tokens or message text to logs.
- Python: standard library + Pillow + numpy only. `tools/build_frames.py` must stay
  deterministic: same zip in, same bytes out.
- PowerShell: keep `install.ps1` and `uninstall.ps1` working with and without `-TrayDir`.

## Reporting bugs

Include: Windows version, OpenClaw Companion version, which command or feature failed,
and the last lines of the matching log (`mascot.log`, `heal.log`, `voice.log`,
`personality.log`). Redact anything personal before posting.
