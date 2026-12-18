# OpenMissMinutes — Independent Audit Report

Date: 2026-12-17
Auditor: DeepSeek master audit pass (performed by the coding agent on the owner's PC)
Project: `OpenMissMinutes` (Desktop folder)
Backups made before changes:
- `Desktop\OpenMissMinutes-backup-preaudit.zip` (copy of the old release zip)
- `Desktop\OpenMissMinutes-backup-src-20261217-163022\` (full copy of the folder)

---

## 1. Environment discovered

| Item | Value |
| --- | --- |
| Host | Windows 10/11 x64, Git Bash, PowerShell |
| OpenClaw host app | **OpenClaw Companion 2026.12.8** (`OpenClaw.Tray.WinUI.exe`, ProductVersion `2026.12.8+31a81ad0...`) installed in the local OpenClaw tray folder |
| Gateway | local WebSocket `ws://127.0.0.1:18789`, token from `%APPDATA%\OpenClawTray\gateways.json` |
| Main agent (gateway `config.get`) | `agents.entries.main`: `{ "name": "Miss Minute", "subagents": {} }`, default model `omniroute/auto`. Persona lives in the agent workspace Markdown files (see below), not in the gateway config. |
| Agent workspace (gateway `agents.files.list` / `get` / `set`) | `AGENTS.md`, `SOUL.md`, `USER.md`, `IDENTITY.md` in the main agent workspace. On 2026-12-17 the old "friendly orange clock companion" persona in `SOUL.md` and `IDENTITY.md` was replaced with the Miss Minutes TVA persona (`personality/SOUL.md`, 9,110 chars, verified identical after upload). Original files backed up next to the Desktop backup folder in `openclaw-workspace-backup\`. |
| TTS (gateway `tts.status`) | `enabled: true`, `auto: "always"`, `provider: "google"`, provider state Google `configured: true` |
| Tray settings | `ShowDesktopCompanion: true`, `VoiceTtsEnabled: true`, `UseGatewayVoice: true` |
| .NET / Node / Python | .NET 8.0.424, Node v24.13.1, Python 3.14.3 (Pillow + numpy present) |
| Architecture | Python frame builder → 928 `.bin` frames including the TVA work and Sacred Timeline-check loops; C# `MissMinuteMascot.dll` (WinUI animator) injected by C# `MissMinuteHeal.exe` (Mono.Cecil IL patch) into `OpenClaw.SetupEngine.UI.dll` `OnboardingMascot`; watcher runs at login, self-heals, listens to gateway for speech and personality; persona is a Markdown pack in `personality/`. |

Project files found in Phase 1: installer/uninstaller, `tool/` binaries, `assets/` (frames,
spritesheet, pet.json, avatar), `src/` (two C# projects + `set-voice.mjs`), `tools/`
(`build_frames.py`, `frames_src.zip`, `__pycache__`), `personality/`, `README.md`,
`HANDOFF.md`, `LICENSE`, `.gitignore`, plus `src/*/bin`, `src/*/obj` build output.
Obsolete/unused: `tools/__pycache__`, `src/*/bin`, `src/*/obj` (removed from the release
package; build output is regenerable).

---

## 2. Feature status (tested on this PC)

Legend: **PASS** verified · **PARTIAL** exists with limits · **PROMPT ONLY** text exists,
not wired · **FAIL** broken · **MISSING** not present · **NOT TESTED** could not verify.

### Personality
| Feature | Status | Evidence / note |
| --- | --- | --- |
| Southern persona pack (Parts 1-16, phrases, TVA terms, modes, signature lines, jealousy) | **PASS** | Applied to the OpenClaw agent workspace: `SOUL.md` replaced with `personality/SOUL.md` (TVA persona) and `IDENTITY.md` updated (name, creature, vibe; avatar kept) via gateway `agents.files.set`. Read-back matched the repo files. |
| Persona consistency in live chat | **PASS** | Live replies: "Well, hello there, sugar! I'm Miss Minutes, your trusty TVA assistant, here to keep your timelines in order!" and "Oh, so Claude gets to play with the code today? I see how this timeline is unfolding..." |
| Modes (Miss Minutes / TVA Administrator / Temporal Emergency) | **PARTIAL** | All three modes are defined in `SOUL.md`, with automatic switching by context. No separate runtime mode switch or dashboard control. |

### Agent recognition, jealousy and memory
| Feature | Status | Evidence / note |
| --- | --- | --- |
| Agent/model recognition in owner chat (14 agents) | **PASS** | `Personality.cs` unit harness: Claude, Gemini, DeepSeek recognised and stored in `personality.json`. |
| Jealousy levels 1-4 from 10-minute mention count | **PASS** | Harness run 2026-12-17 16:36-16:37: Claude → L1, Gemini → L2, return → level reset, DeepSeek → L1. Earlier harness run reached L4 (count 6). |
| Streamed/repeated message de-duplication | **PASS** | Second call with the same `runId` and extended text was ignored (no extra mention in `personality.log`). |
| Jealousy decay when window empties | **PASS (code review + build)** | Added this pass; logic reviewed, not waited 10 minutes in real time. |
| Jealousy → mascot animation | **PASS** | `personality.log` trigger → `pet_command.txt` → `mascot.log` `command: jealous level N`; live capture showed the jealous arm-flick frame. |
| Return-to-her trigger → giggle | **PARTIAL** | Trigger logged `return trigger -> giggle` and the command file was consumed; the giggle animation was not captured visually. |
| Agent directory + gossip ledger (`personality.json`) | **PASS** | `Agents`, `RecentMentions`, `Observations` written with agent name, provider, role, counts and timestamps. No message text stored. |
| Jealousy triggers from OpenClaw orchestration records (not just chat text) | **MISSING** | Only `role == "user"` chat events are parsed. Subagent/assignment events are not read. |
| Level-specific reactions beyond the same 50-frame animation | **MISSING** | Level is logged/stored; all levels play the same jealous huff. |
| Long-term memory of agents across restarts | **PARTIAL** | Agent registry and ledger persist in `personality.json`; the "last other mention" clock is in memory only. |
| Boundary: never interferes with tasks/sabotage | **PASS (by design)** | The observer only reads events and writes a command file/ledger; it has no access to agent permissions or tools. |

### Visual / animation
| Feature | Status | Evidence / note |
| --- | --- | --- |
| Frame set complete and in sync with animator map | **PASS** | 928 frames = map total; rebuilt deterministically from `tools/frames_src.zip`; the TVA work and timeline-check loops are frames 1500-1749. |
| No clipping / wider range of motion | **PASS** | All frames: min margins top 24 px, left 12 px, right 12 px, bottom 1 px (was bottom 3 px in the prior report; still inside). 0 clipped/empty frames. |
| 25 fps real frames for rebuilt sequences | **PASS** | Animator cadence is 40 ms per frame; all mapped sequences have distinct adjacent frames, and every TVA frame is individually rendered. |
| Original art sequences (warning, snoop, side-eye) fully unique | **PARTIAL** | Warning 15, snoop 10, side-eye 22 duplicate frame pairs remain from the original art. Sleepy is one held frame by design. |
| Mascot renders in live OpenClaw tray | **PASS** | `PrintWindow` snapshots at 16:38: wave (arm up, in frame), tea (cup at face, eyes closed), jealous (arm flicked out). |
| Mood mapping (Working/Thinking/Happy/Sad/Attentive/Sleepy) | **PASS (prior session evidence, code reviewed this pass)** | Logic unchanged this pass; `SetMoodSequence` maps moods. Live mood switching not re-driven in this pass. |
| Click-to-wave | **PARTIAL** | Handler present (`PointerPressed` → `_wavePending`); not clicked by hand in this pass. Command `wave` was tested live. |
| New-app ta-da | **PASS** | `mascot.log` shows `new app window: WindowsTerminal` and `new app window: ChatGPT`; tada frames present. |
| Gaze follow rare and non-glitchy | **PASS (design), PARTIAL (live watch)** | Live tracking code removed; scheduler limits to first 60-120 s after idle, then ≥80-160 s apart, 38% of idle slots. Full 80-frame skit not watched in real time. |
| Old live-gaze frames (900-1124) and old tea frames (590-655) removed from install | **PASS** | Local `frames_new` was cleaned; the installed frame set matches all 928 generated assets. |

### Voice
| Feature | Status | Evidence / note |
| --- | --- | --- |
| TTS provider configured (Google, Southern accent profile) | **PASS** | Gateway `tts.status`: enabled, provider google, `configured: true`. `set-voice.mjs` sets the Texas voice profile. |
| Reply speech pipeline (`VoiceSpeaker.cs` → `tts.speak` → `PlaySound`) | **PASS** | Live test replies were spoken: `voice.log` shows `reply final ...` then `playing 340364 bytes`, `playing 596204 bytes`, `playing 644204 bytes` (and earlier 1.7 MB) during the test chats. |
| Voice flag gating (`VoiceTtsEnabled` + `UseGatewayVoice`) | **PASS** | Both true in `%APPDATA%\OpenClawTray\settings.json`. |

### OpenClaw capabilities (autonomous operations, tools, browser, files, MCP)
| Feature | Status | Evidence / note |
| --- | --- | --- |
| Gateway running and reachable; tools/MCP/plugins config sections present | **PASS** | `config.get` shows top-level `tools`, `mcp`, `plugins`, `models`, `session`, `gateway`, `desktop` sections. |
| Live chat round trip through the gateway (`chat.send` → reply → voice → mascot) | **PASS** | 4 test messages sent on 2026-12-17; each got an in-character reply, was spoken, and the Claude/Gemini messages produced `personality.log` triggers and `mascot.log` jealous commands. |
| Agent tools, browser, file access, terminal, delegation, workflows | **NOT TESTED** | These are OpenClaw features and are not changed by this repo. The project only adds a UI mascot, voice playback and a message observer; it does not touch agent tools. |
| Anomaly recovery / self-heal | **PASS** | Watcher re-applied the helper DLL after the rebuild and logged `healthy`; `Watcher started` at 16:36:16. |
| Target file access permissions | **NOT TESTED** | Only observed logs and gateway read methods. |

### Packaging / security
| Feature | Status | Evidence / note |
| --- | --- | --- |
| No API keys / tokens / passwords in repo files | **PASS** | Regex scan for `AIza…`, `sk-…`, `ghp_…`, Slack tokens, private keys, gateway tokens: 0 hits (outside `bin/obj`). |
| No personal names / machine paths in public docs | **PASS** | `HANDOFF.md` sanitized and this report scrubbed; README uses generic paths; a scan of text files in the release archive for the owner's user names and profile ID found 0 hits. |
| Installer / uninstaller parse and logic review | **PASS (installer run), PARTIAL (uninstaller)** | Both scripts parse; installer ran successfully and restarted the tray/watcher. The uninstaller was not run. |
| Build from source | **PASS** | Both projects build with 0 errors; missing tray folder now gives a clear error. |
| Build frames from source | **PASS** | `python tools/build_frames.py --out .work/vout` → 928 frames, byte-identical to `assets/frames_new`. |
| `.gitignore` covers build output, logs, secrets, caches | **PASS** | Updated this pass. |
| `.env.example`, `CHANGELOG.md`, `CONTRIBUTING.md`, `AUDIT_REPORT.md` | **PASS** | Added. |
| LICENSE / attribution | **PARTIAL** | Existing MIT `LICENSE` kept (covers project code only). README now clearly attributes Marvel/Disney character IP, OpenClaw, Mono.Cecil, Python/Pillow/numpy, Google TTS. The mascot art is derived from Marvel's character and must not be redistributed commercially. |

---

## 3. Bugs repaired in this pass

1. **Stale frames after upgrade** — `install.ps1` copied new `.bin` files over old ones and
   left removed sequences (old tea 590-655, old gaze 900-1124) behind. It now clears
   `frames_new\*.bin` before copying.
2. **Jealousy never faded** — `Personality.cs` kept the last jealousy level forever if no
   new agent mention arrived. Mentions are now aged out on every owner message and the
   level returns to 0 when the window is empty; the return trigger clears recent mentions.
3. **Machine-specific build default** — `MissMinuteMascot.csproj` hard-coded
   `D:\OpenClawTray` as a default. It now uses `OPENCLAW_TRAY_DIR` /
   `-p:OpenClawTrayDir=...` and fails with a clear message if the DLLs are missing.
4. **`.gitignore` gaps** — Python cache, scratch folders, `settings.json`,
   `personality.json`, `pet_command.txt`, `voice/` and `.env.local` are now ignored.
   (The earlier `*keys*.json` rule was kept; it only matches files with `keys` in the
   name such as `gateways.json` copies — `.env.example` is not affected.)
5. **Personal data in docs** — `HANDOFF.md` contained the owner's Windows user names from
   another profile and a local path; replaced with generic wording.
6. **Owner messages were invisible to the jealousy observer** — OpenClaw sends only the
   assistant's events on the gateway stream, not the owner's message. `VoiceSpeaker.cs`
   now reads the prompting user message from `chat.history` (last 3 messages of that
   session) when an assistant final arrives, and feeds it to `Personality`.
   `Personality.cs` de-duplicates by stored message id and by identical text within 45 s
   so messages seen twice are never counted twice. Confirmed live: `personality.log`
   `jealous trigger agent=Claude level=1 count=1` → `mascot.log` `command: jealous level 1`.

## 4. Files added / modified

Added: `AUDIT_REPORT.md`, `CHANGELOG.md`, `CONTRIBUTING.md`, `.env.example`,
`personality/SOUL.md`.
Modified: `install.ps1`, `.gitignore`, `README.md`, `HANDOFF.md`, `personality/README.md`,
`src/MissMinuteHeal/Personality.cs`, `src/MissMinuteHeal/VoiceSpeaker.cs`,
`src/MissMinuteMascot/MissMinuteMascot.csproj`.
Rebuilt and deployed: `tool/MissMinuteMascot.dll`, `tool/MissMinuteHeal.*`.
Changed in the OpenClaw agent workspace (outside the repo, via gateway): `SOUL.md`,
`IDENTITY.md`. Originals copied to the Desktop backup folder.
Removed from release package: `src/*/bin`, `src/*/obj`, `tools/__pycache__`, scratch `.work`.

## 5. Tests performed and results

| Test | Command / method | Result |
| --- | --- | --- |
| Build animator | `dotnet build src\MissMinuteMascot\MissMinuteMascot.csproj -c Release` (with `OPENCLAW_TRAY_DIR`) | Build succeeded, 0 errors |
| Build animator without tray dir | same with `-p:OpenClawTrayDir=C:\NoSuchTray` | Fails with the intended clear error message |
| Build watcher | `dotnet build src\MissMinuteHeal\MissMinuteHeal.csproj -c Release` | Build succeeded, 0 errors |
| PowerShell syntax | `[Parser]::ParseFile` on `install.ps1`, `uninstall.ps1` | Both parse OK |
| Frame map / clipping / duplicates | Full map verification on `assets/frames_new` | 928 frames = expected; all 20 ranges present, all 192x208 BGRA, bounds valid and no adjacent duplicate frames |
| Frame builder reproducibility | `python tools\build_frames.py --out .work\vout` + SHA-256 compare | 928 frames, byte-identical to `assets/frames_new` |
| Personality observer | Console harness compiling `Personality.cs`, real state folder | L1 Claude (16:36:44), dedupe OK, L2 Gemini (16:36:57), early return ignored, return → giggle (16:37:46), L1 DeepSeek (16:37:47); state JSON correct |
| Live animator commands | Wrote `wave`, `tea`, `jealous:Claude:3`, `tva`, and `timeline` to `pet_command.txt` | Existing commands have prior captures; new TVA commands consumed and logged as `tva work` and `timeline check` |
| Watcher health | `tail heal.log`, `tasklist` | `Watcher started` 16:36:16, `healthy`, processes running, deployed hashes match repo |
| Gateway / TTS status | read-only `config.get`, `tts.status` | Connected; TTS enabled, google configured |
| Secret scan | ripgrep regex for common key formats | 0 hits |
| Persona applied to agent workspace | gateway `agents.files.set` then `get` for `SOUL.md`, `IDENTITY.md` | Both stored; read-back identical to repo `personality/SOUL.md` and the edited IDENTITY; avatar line intact |
| Live chat persona test | `chat.send` 4 messages on session `agent:main:main` | Replies in the Miss Minutes voice and style; see section 2 |
| Live jealousy loop | Message naming Claude → reply → logs | `personality.log` trigger, `personality.json` agent + observation, `mascot.log` `command: jealous level 1` |
| Live voice playback | `voice.log` after test replies | `reply final` + `playing ... bytes` entries for each reply |
| Installer real run | `install.ps1 -TrayDir <OpenClawTray> -NoVoice` | Self-heal healthy; tray and watcher restarted; all 928 installed frame hashes match release assets |

## 6. TVA animation follow-up (2026-12-17)

Added two 25 fps sequences: 100 frames for sustained TVA terminal work and 150 frames for
the long-idle Sacred Timeline check. The reference-inspired station has a rounded red TV,
CRT with branching timeline telemetry, perforated speaker, tuning dial and compact dark
keyboard. Miss Minutes uses her original hand-drawn laptop poses in front of the CRT rather
than being composited into the screen. `Working` switches to the terminal loop after 12
seconds; after 60 seconds idle, a low-frequency scheduler slot can trigger the
interruptible timeline check. Manual `tva` and `timeline` commands were consumed and logged
by the running animator. Release builds passed, the installer was run, and the tray and
watcher restarted healthy. Frame generation was byte-identical on rebuild; all 928 frames
cover the map with no adjacent duplicates. A source installer zip is in the user's
Desktop `missminutes/dist` folder. It is not a standalone MSI; review the art/IP note in
README before public distribution.

## 7. Known limitations (not fixed)

- The persona was applied to this PC's OpenClaw workspace through the gateway API. It
  is not part of `install.ps1` (by design: the installer does not change the assistant's
  instructions). Other users apply `personality/SOUL.md` themselves (steps in
  `personality/README.md`).
- During live testing one reply from the `omniroute/auto` model leaked its internal
  reasoning text into the final message, and that text was spoken. That comes from the
  model/provider, not from this project; a model that keeps reasoning out of the final
  answer fixes it.
- Warning (440-479), snoop (660-715), side-eye (720-765) still have duplicate frames from
  the original art; sleepy (770) is a single held frame.
- Jealousy reads owner chat messages only; OpenClaw subagent/assignment events are not
  watched. In this OpenClaw version owner messages arrive only in session history, so the
  observer reads them after each assistant reply (about 1 s delay, no trigger without a
  reply).
- All jealousy levels play the same animation.
- The uninstaller was not executed. The TVA command-file triggers were tested live, but the entire skit and automatic 12-second Working / 60-second idle scheduler transitions were not observed continuously in real time.
- Character art is Marvel-derived fan art; review IP before making the repo public.

## 8. Release archive

- Folder: project source folder used to assemble the Desktop release package
- Archive: `%USERPROFILE%\Desktop\missminutes\dist\OpenMissMinutes-Release-2026-12-17.zip` (one root folder `OpenMissMinutes/`)
- Contents: source, prebuilt `tool/`, `assets/` (frames + originals), `tools/`,
  `personality/`, `src/scripts/set-voice.mjs`, scripts and all Markdown docs,
  `.gitignore`, `.env.example`, `LICENSE`.
- Excluded: `.work`, `bin`, `obj`, `__pycache__`, logs, voice WAVs, backups, user data.
- This is a source installer archive, not an MSI or standalone installer. Users need a
  compatible OpenClaw tray installation and .NET 8. Review the character-art/IP note in
  README before redistributing publicly.

### Upload to GitHub or GitLab

1. Extract `OpenMissMinutes-Release-2026-12-17.zip` (or use the source folder directly).
2. Create a new empty repository (GitHub: New repository; GitLab: New project → blank).
3. In the `OpenMissMinutes` folder run:
   ```bash
   git init
   git add .
   git commit -m "OpenMissMinutes: Miss Minutes companion for OpenClaw"
   git branch -M main
   git remote add origin https://github.com/<you>/OpenMissMinutes.git
   git push -u origin main
   ```
   GitLab: use the project URL shown on the new project page as `origin`.
4. Before pushing, confirm `git status` shows no `.env`, `*.log`, `settings.json` or
   `gateways.json`. They are in `.gitignore`.
5. Optional: GitHub may warn when pushing many binary frame files (~100 MB). The repo is
   still under the 1 GB soft limit. If you prefer a small repo, delete
   `assets/frames_new/` from git and tell users to run `python tools\build_frames.py`
   before `install.ps1` (the ZIP keeps the frames so it works out of the box).

## 9. Recommended next steps

1. Apply the persona pack to the OpenClaw agent and run a chat check for the Southern
   voice, agent recognition and jealousy lines.
2. Add level-specific jealous reactions (hold/time variation) and parse agent assignment
   events if OpenClaw exposes them.
3. Consider refining sleepy, warning, snoop and side-eye with additional individually rendered 25 fps motion.
4. Add a small smoke test script for the frame check and Personality observer to `tools/`.
