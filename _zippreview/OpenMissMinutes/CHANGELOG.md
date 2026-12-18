# Changelog

All notable changes to OpenMissMinutes are listed here.

## 2026-12-18 — Gateway auto-heal after OpenClaw updates

### Added
- `MissMinuteHeal` watcher now watches the OpenClaw gateway package. When the package
  updates or `clawctl gateway-service status` fails, it runs `clawctl setup` to stage the
  isolated-session helper, restarts the gateway so it runs from the new package, and
  verifies the status. This fixes the tray connection failing after frequent gateway
  updates.
- `install.ps1` also runs `clawctl setup` and `clawctl gateway-service restart` during
  installation when `clawctl` is present.

## 2026-12-17 — TVA workstation animations (25 fps)

### Added
- Added individually rendered 25 fps TVA workstation work and Sacred Timeline-check
  sequences. Sustained `Working` mood enters the terminal loop after 12 seconds; a timeline
  review is available after at least 60 seconds idle and stops when activity returns.
- Workstation art follows the reference photo's rounded red television, left CRT, right
  perforated speaker and tuning dial, with detailed TVA timeline telemetry and a compact
  dark retro keyboard. Miss Minutes retains her original hand-drawn laptop-working poses.
- Added `tva` and `timeline` test commands for the animator.

### Changed
- Updated the frame map and release documentation for the new animation ranges.

## 2026-12-17 — Animation refresh (25 fps)

### Changed
- Folder-inspection animation now plays all 56 original drawer poses in order,
  covering the drawer opening, card sorting, and close/look-up beat.
- Tea timing follows the original illustrated cup lift, eyes-closed sip, lower, and savor
  poses. Wide speech shapes now have a small upper-tooth highlight.
- Tea now uses the original illustrated cup/hand sequence (1200-1265) with gentle
  per-frame breathing drift, replacing the awkward rotating cutout rig.
- Added individually rendered speaking (1440-1464) and listening (1470-1494) loops.
  Speaking mouth placement is cleaned up above the lower clock marker.
- Animator timing is 40 ms per frame (25 fps); user chat and TTS playback request the
  corresponding listening and speaking expressions.
- Refreshed subtle motion on older held-pose sequences and thinking, preserving the art.
- Regenerated `assets/frames_new/` with 678 frames at that release point. Every mapped sequence has no
  consecutive duplicate frames; all binaries are 192x208 BGRA and fit within bounds.

### Verified
- Both Release .NET builds pass with 0 errors; the mascot build emits WinUI CA1416
  platform-compatibility warnings. `tools/build_frames.py` passes Python syntax compilation
  and generated all 678 frames at that release point. The packaged tool binaries matched the Release build outputs.
- Not installed to the running app.

## 2026-12-17 — Voice fix (quota limit + offline fallback)

### Fixed
- Voice went silent when Google TTS returned `429` (daily free-tier limit on
  `gemini-3.8-flash-tts`). Switched the default model to `gemini-3.8-flash-lite-tts`
  in `install.ps1` and `src/scripts/set-voice.mjs` (separate quota, tested working).
- `src/MissMinuteHeal/VoiceSpeaker.cs`: when the gateway returns no audio or an
  error, the watcher now tries a local pool of Google API keys directly with the
  same Gemini TTS model and Texas delivery style, then OmniRoute's OpenAI-style
  speech endpoint, then the built-in Windows voice (`System.Speech`, Zira). Config
  lives in `%LOCALAPPDATA%\MissMinutePet\voice-fallback.json` (`googleKeys`,
  `audioProfile`, `url`, `apiKey`). Logs `Google key pool returned ...`,
  `OmniRoute returned ...`, and `playing local fallback`.

## 2026-12-17 — Persona applied to the OpenClaw agent

### Applied (agent workspace, via gateway `agents.files.set`)
- `SOUL.md` replaced with the Miss Minutes TVA persona (`personality/SOUL.md`):
  Southern voice, TVA language, modes, agent recognition, jealousy levels 0-4 and
  boundaries, signature lines. The old "friendly orange clock companion" text is gone.
- `IDENTITY.md` updated: name "Miss Minutes", creature "TVA digital intelligence and
  operations coordinator", new vibe line. Avatar kept. Originals backed up next to the
  Desktop backup folder (`openclaw-workspace-backup\`).

### Fixed
- Owner messages were not visible to the jealousy observer (OpenClaw sends only assistant
  events on the gateway stream). `VoiceSpeaker.cs` now reads the prompting user message
  from `chat.history` when an assistant reply finishes, and `Personality.cs` de-duplicates
  stored messages and repeated text. Verified live: Claude mention → reply in character →
  `jealous trigger` → mascot `command: jealous level 1`; reply spoken by the voice.

### Added
- `personality/SOUL.md` (the applied persona file).

## 2026-12-17 — Audit, fixes and release packaging

### Fixed
- `install.ps1`: old `.bin` frames are now cleared from `frames_new` before copying, so
  removed sequences never linger after an upgrade.
- `src/MissMinuteHeal/Personality.cs`: jealousy fades back to level 0 when the 10-minute
  window empties. The "owner returned" trigger now clears recent mentions so later
  jealousy counts start fresh.
- `src/MissMinuteMascot/MissMinuteMascot.csproj`: removed the hard-coded `D:\OpenClawTray`
  default. Pass `-p:OpenClawTrayDir=...` or set `OPENCLAW_TRAY_DIR`. A clear build error
  now appears when the OpenClaw tray DLLs are missing.
- `.gitignore`: no longer ignores all `*keys*.json` in a way that could hide
  `.env.example`-style templates; added Python cache, scratch folders, settings and
  runtime state files.
- `HANDOFF.md`: removed machine-specific user names and paths from public docs.

### Added
- `AUDIT_REPORT.md` — independent audit: feature status, tests, evidence, limits, upload steps.
- `CHANGELOG.md`, `CONTRIBUTING.md`, `.env.example`.
- `README.md`: credits and third-party attribution section, requirements tested, links to
  the new docs, generic install paths, note about rebuilding generated frames.

### Verified in this pass
- Both C# projects build with 0 errors.
- At that release point, `tools/build_frames.py` rebuilt 642 frames from `tools/frames_src.zip`; the later animation refresh expands this to 678 frames.
- Frame map matches `MascotPatch.cs`; no frame is clipped (min margins 24/12/12/1 px).
- No rebuilt or idle sequence has duplicate frames.
- Personality observer: levels 1→2→return→1, de-duplication of streamed messages.
- Live tray: wave, tea and jealous commands render in the app; self-heal watcher healthy.

## Earlier — Animation rework and personality behaviour (previous session)

- Frames re-framed at 0.88 scale about the feet for wider motion with no hand clipping.
- Earlier tea animation was a cut-out sip rig (1200-1279, 80 frames); replaced by the original hand-drawn poses in the 25-fps refresh.
- Live cursor eye-tracking removed; replaced by a rare pre-rendered gaze-follow skit
  (1300-1379) scheduled at most once per 80-160 s.
- Wave, ta-da and shy giggle rebuilt; error/sad and sweet dark given motion.
- New jealous huff animation (1380-1429).
- `Personality.cs` observer: recognises 14 AI agents/models in owner messages, keeps an
  agent directory and gossip ledger, maps mentions in 10 minutes to jealousy levels 1-4.
- `pet_command.txt` command channel between the watcher and the mascot animator.
- `personality/miss-minutes-persona.md`: TVA persona pack (Parts 1-16) for the agent.
- `HANDOFF.md` handoff for audit.

## Earlier — Initial release

- Mascot DLL patch injected into OpenClaw `OnboardingMascot`, frame animator, self-heal
  watcher, gateway voice playback, installer/uninstaller, frame builder, README.
