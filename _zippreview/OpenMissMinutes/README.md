# OpenMissMinutes

Miss Minutes as a desktop companion for the **OpenClaw** Companion Windows tray app.

She replaces the default mascot in the OpenClaw onboarding / desktop companion control.
She idles, reacts to the app mood (working, thinking, happy, error, sleepy), does small
idle skits (tea, wave, shy giggle, side-eye, sweet dark, snoop, and a Sacred Timeline
check), works at a retro TVA console during sustained activity, watches the room with
her eyes once in a while, does a "ta-da!" when you open a new app, gets theatrically
jealous when you hand work to other AI agents, and speaks her chat replies with a Texas
accent through the OpenClaw gateway text-to-speech voice.

> Fan project. Not affiliated with Marvel, Disney, or the OpenClaw authors. See
> [Credits and third-party components](#credits-and-third-party-components).

## Features

- **Animated mascot** (928 pre-rendered frames, 25 fps) injected into OpenClaw's
  `OnboardingMascot` control. The original mascot is hidden, not deleted.
- **Mood reactions:** Idle, Working, Thinking/Curious, Happy, Error/Sad, Attentive,
  Sleepy map to matching frame sequences. Working continuously for 12 seconds switches
  Miss Minutes to her TVA terminal work animation; brief work states keep the original pose.
- **Idle personality skits:** tea break, wave, shy giggle, side-eye, sweet dark, snoop,
  ta-da, a rare gaze-follow skit (at most once per 80-160 s), and a Sacred Timeline
  check after prolonged inactivity.
- **Click to wave** on the mascot; **ta-da** when a new app window opens.
- **Jealous huff:** the watcher recognises other AI agents (Claude, Gemini, ChatGPT,
  DeepSeek, Copilot, Cursor, Grok, Llama, Qwen, Mistral, Kimi, Perplexity, Windsurf,
  Kilo Code) in your chat messages, sets a jealousy level 1-4 from mentions in the last
  10 minutes, and plays the jealous animation. Coming back to her after using another
  agent plays a happy giggle.
- **Agent directory and gossip ledger** in `%LOCALAPPDATA%\MissMinutePet\personality.json`
  (agent names and timestamps only, never message text).
- **Voice:** your chat replies are spoken through the OpenClaw gateway TTS voice with a
  Southern accent (`src/scripts/set-voice.mjs`).
- **Self-healing:** a background watcher re-applies the patch and restores the helper DLL
  within about 10 seconds after an OpenClaw update. It also watches the OpenClaw gateway
  package: after a gateway update it runs `clawctl setup` and restarts the gateway, so the
  tray reconnects by itself.
- **Persona pack** for the OpenClaw agent in `personality/miss-minutes-persona.md`.

## What is in this repo

| Path | What it is |
| --- | --- |
| `install.ps1` | One-step installer. Patches the OpenClaw tray on this PC and starts the watcher. |
| `uninstall.ps1` | Removes Miss Minutes and restores the original OpenClaw mascot. |
| `tool/` | Prebuilt helper: `MissMinuteMascot.dll` (animator), `MissMinuteHeal.exe` (patcher + self-heal watcher + voice + personality observer), Mono.Cecil. |
| `assets/frames_new/` | 928 pre-rendered animation frames (192x208 BGRA, 25 fps). See the frame map below. |
| `assets/spritesheet.webp`, `assets/pet.json`, `assets/avatar/` | Mascot artwork and pet metadata (original assets). |
| `src/MissMinuteMascot/` | C# source for the animator control injected into OpenClaw's `OnboardingMascot`. |
| `src/MissMinuteHeal/` | C# source for the healer, gateway watcher, `VoiceSpeaker.cs` (plays chat replies) and `Personality.cs` (agent recognition + jealousy). |
| `src/scripts/set-voice.mjs` | Configures the gateway TTS provider (Google Gemini TTS) and runs a test line. |
| `tools/build_frames.py` | Rebuilds all animation frames from the source art in `tools/frames_src.zip` (Python 3 + Pillow + numpy). |
| `personality/` | `SOUL.md` (TVA persona applied to the OpenClaw agent workspace), `miss-minutes-persona.md` (longer reference pack) and `README.md` (how it fits with the observed behaviour). |
| `AUDIT_REPORT.md` | Independent audit: feature status, tests, evidence, limits, upload steps. |
| `CHANGELOG.md` | Changes by release. |
| `CONTRIBUTING.md` | How to build, test and contribute. |
| `HANDOFF.md` | Engineering handoff for the animation + personality work. |

Generated frames are checked in so the installer works without Python. To change them,
edit `tools/build_frames.py` and rebuild; the script is deterministic (same zip in, same
bytes out).

## Frame map (25 fps, 40 ms per frame)

| Frames | Animation | Notes |
| --- | --- | --- |
| 300-324 | Idle loop | original art, re-framed |
| 330-348 | Working | original |
| 350-373 | Thinking / curious | original |
| 380-391 | Happy / celebrating | original |
| 400-435 | Error / sad | original art + fuming shake |
| 440-479 | Warning / attentive | original |
| 490-534 | Sweet dark | original art + slow sway |
| 540-583 | Wave | rebuilt cut-out arm swing, 44 frames |
| 660-715 | Snoop | all 56 original drawer-opening, sorting, and closing poses in order |
| 720-765 | Side-eye | original |
| 770 | Sleepy | original |
| 800-839 | Ta-da (new app opened) | rebuilt, both arms up + hop, 40 frames |
| 840-883 | Shy giggle | rebuilt, sway + down-cast eyes, 44 frames |
| 1200-1265 | Tea | original illustrated offer, lift, eyes-closed sip, lower, and savor poses, retimed at 25 fps |
| 1300-1379 | Gaze follow | occasional eye-follow skit, 80 frames |
| 1380-1429 | Jealous huff | theatrical "well, excuse me!", 50 frames |
| 1440-1464 | Speaking | varied individual mouth shapes, glances, blink, and upper-tooth detail; 25-frame loop |
| 1470-1494 | Listening | attentive gaze and gentle nods, 25-frame loop |
| 1500-1599 | TVA computer work | reference-inspired retro television console, original laptop poses, 4-second loop |
| 1600-1749 | Sacred Timeline check | idle skit with notice, inspect, resolve, and return beats |

Every frame is drawn at 0.88 scale about the feet so raised hands and wide gestures keep
head room and side room. New animation loops are rendered as individual 25 fps frames.

## Requirements

- Windows 10/11 (x64).
- OpenClaw Companion desktop tray app installed (tested with 2026.12.8). Common install
  folders are detected; use `-TrayDir` or `OPENCLAW_TRAY_DIR` for a custom folder.
- .NET 8 runtime (the OpenClaw tray already needs it).
- Node.js 22+ (only to configure speech with `set-voice.mjs`).
- Python 3 with Pillow and numpy (only to rebuild animation frames).
- A Google AI Studio API key with access to Gemini TTS **for speech** (optional).

## Install

Open PowerShell in this folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1 -TrayDir "C:\path\to\OpenClawTray" -GoogleApiKey "YOUR_GOOGLE_AI_KEY"
```

`-TrayDir` is optional if OpenClaw is in a usual place. `-GoogleApiKey` is optional;
without it Miss Minutes animates but does not talk. Do not paste a real key into files
you share; `.env.example` lists the optional local variables. You can set up speech later:

```powershell
node src\scripts\set-voice.mjs YOUR_GOOGLE_API_KEY
```

The key is saved only in your local OpenClaw gateway config. Never commit it.

## How it works

1. OpenClaw draws its mascot with a WinUI `UserControl` (`OnboardingMascot` in
   `OpenClaw.SetupEngine.UI.dll`).
2. `MissMinuteHeal` adds one call to `MissMinuteMascot.MascotPatch.Install` at the end of
   that control's constructor. The original mascot is hidden and an image with a single
   `WriteableBitmap` is drawn on top. Frames are copied into the same pixel buffer, so
   nothing flickers.
3. The animator reads the control's `Mood` property and picks the matching frame
   sequence. Sustained `Working` switches to the TVA console after 12 seconds. In `Idle`
   she plays random quirks, a wave on click, occasional gaze-follow, and the interruptible
   Sacred Timeline check after prolonged inactivity; she also does "ta-da!" for a new app
   window and plays the jealous huff when the watcher spots another AI agent.
4. The watcher (`MissMinuteHeal.exe --watch`) runs at login. Every 10 seconds it checks
   that the patch is still in place (OpenClaw updates replace the DLL) and re-applies it
   if needed.
5. The watcher also listens on the local OpenClaw gateway WebSocket
   (`ws://127.0.0.1:18789`). When a chat reply from the assistant finishes, it calls
   `tts.speak` and plays the returned WAV with `winmm.dll` `PlaySound`. Speech only plays
   when `VoiceTtsEnabled` and `UseGatewayVoice` are true in `%APPDATA%\OpenClawTray\settings.json`.
6. The same stream feeds `Personality.cs`: the owner's messages are scanned for other AI
   agents, recorded in `personality.json`, and turned into a jealousy level (0-4) that
   triggers the jealous animation.
7. The persona lives in the OpenClaw agent workspace files (`SOUL.md` and `IDENTITY.md`).
   `personality/SOUL.md` is the Miss Minutes TVA persona in that format, and
   `personality/miss-minutes-persona.md` is the longer reference pack. The installer does
   not change the agent workspace or gateway config; see `personality/README.md` to apply
   it yourself (it is already applied on the machine this repo was built on).

Logs are in `%LOCALAPPDATA%\MissMinutePet\`:

- `mascot.log` - animator install, commands and frame errors.
- `heal.log` - watcher and self-heal actions.
- `voice.log` - chat replies seen and speech results. Check this first if she is silent.
- `personality.log` - agent mentions, jealousy triggers and return triggers.
- `personality.json` - agent directory, recent mentions, observations (no message text).

## Test any animation by hand

Write a one-shot command file; the animator picks it up within about 0.4 s and deletes it:

```cmd
echo wave > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"
echo tada > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"
echo tea > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"
echo jealous:Claude:2 > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"
echo gaze > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"
echo timeline > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"
echo tva > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"
echo giggle > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"
```

## Build from source

```powershell
# Animator DLL (needs your OpenClaw tray folder for WinUI reference DLLs)
dotnet build src\MissMinuteMascot\MissMinuteMascot.csproj -c Release -p:OpenClawTrayDir="C:\path\to\OpenClawTray"
# or set the environment variable once: $env:OPENCLAW_TRAY_DIR = "C:\path\to\OpenClawTray"

# Watcher / voice / personality
dotnet build src\MissMinuteHeal\MissMinuteHeal.csproj -c Release

# Animation frames (Python 3 with Pillow and numpy)
python tools\build_frames.py
```

Copy `MissMinuteMascot.dll` into `tool\`, and `MissMinuteHeal.exe`, `MissMinuteHeal.dll`,
`.deps.json` and `.runtimeconfig.json` into `tool\`. Then copy
`assets\frames_new\*.bin` to `%LOCALAPPDATA%\MissMinutePet\frames_new\` and the tool
files to `%LOCALAPPDATA%\MissMinutePet\tool\`; the running watcher restores the mascot
DLL and restarts the tray automatically.

`build_frames.py` applies one shared 0.88 scale to every frame, rebuilds the wave, ta-da,
and shy giggle, plays all 56 original file-inspection poses in order, retimes the original
hand-drawn tea poses, and renders gaze-follow, jealous, speaking, listening, TVA work and
Sacred Timeline-check sequences frame by frame. The animator advances at 40 ms per frame
(25 fps). The builder removes stale frames it no longer produces.

## Troubleshooting

- **No speech:** check `%LOCALAPPDATA%\MissMinutePet\voice.log`. A `429` or quota error
  means your Google API key ran out of quota for that TTS model. The watcher then tries
  a pool of extra Google keys directly with the same Texas style, then OmniRoute, then the
  built-in Windows voice (Zira) last, so she still talks. Extra keys and fallbacks live in
  `%LOCALAPPDATA%\MissMinutePet\voice-fallback.json` (`googleKeys`, `audioProfile`, `url`,
  `apiKey`, optional `model` and `voice`). To restore the gateway voice, pick another model
  in `set-voice.mjs` or another key. On a fresh install, confirm `VoiceTtsEnabled` and
  `UseGatewayVoice` are true in OpenClaw settings.
- **Mascot reverts after an OpenClaw update:** the watcher repairs the patch within about
  10 seconds and restarts the tray. You can also run `tool\MissMinuteHeal.exe` manually.
  If the tray is in a new folder, run `install.ps1 -TrayDir "<new folder>"` again.
- **OpenClaw is in another folder:** set `OPENCLAW_TRAY_DIR` to that folder before running
  the tool, or pass `-TrayDir` to `install.ps1`.
- **Persona not active in chat:** the persona is an OpenClaw agent workspace file, not a
  mascot feature. Replace the workspace `SOUL.md` with `personality/SOUL.md` and update
  `IDENTITY.md` (see `personality/README.md`), then send a new chat message.

## Release packaging note

The Desktop distribution is a source installer archive for GitHub/GitLab Releases, not a
standalone MSI and not a bundle of OpenClaw. It contains this project's installer, source,
artwork, generated animation frames, and helper binaries; users need a compatible OpenClaw
tray installation and .NET 8. Before publicly redistributing, review the Marvel/Disney art
and character-IP restrictions described below: the fan artwork is not licensed by this
project's MIT license.

## Credits and third-party components

- **OpenClaw Companion** — the host app this project patches. OpenClaw and its DLLs are
  not included in this repo; the installer only modifies your local installation, and
  `uninstall.ps1` restores the backup.
- **Marvel / Disney** — Miss Minutes is a character from Marvel's *Loki*. This is a
  non-commercial fan project. Character names, designs and the derived mascot artwork are
  not licensed by this repo's MIT license. Swap in your own artwork before publishing or
  redistributing.
- **Mono.Cecil** (MIT) — IL patching library shipped in `tool/`.
- **.NET 8 / WinUI / Windows App SDK** — runtime used by the helper.
- **Python, Pillow, numpy** — build-time only tools for `tools/build_frames.py`.
- **Google Gemini TTS** — optional voice provider, configured in your own OpenClaw
  gateway with your own API key.
- **Original project code and frame art** — MIT licensed, see `LICENSE`.

## License

MIT for this project's own code. See [LICENSE](LICENSE). Third-party components and
character IP remain the property of their owners.
