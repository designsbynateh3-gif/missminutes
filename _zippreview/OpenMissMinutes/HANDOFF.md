# HANDOFF — Miss Minutes animation + personality session

Audience: DeepSeek (independent audit and test).
Repo: `OpenMissMinutes` project source folder.
Runtime files: `%LOCALAPPDATA%\MissMinutePet\` (frames, tool, logs, state)
OpenClaw tray: local OpenClaw installation (patched UI DLL gets `MissMinuteMascot.dll` copied next to it)

## Current follow-up — TVA workstation animations

The requested TVA computer work and Sacred Timeline check are now integrated. Sustained
`Working` for 12 seconds switches to the 100-frame terminal work loop. After at least 60
seconds of mouse/keyboard inactivity, the idle scheduler may select the interruptible
150-frame timeline-check skit; user activity cancels it. Manual `tva` and `timeline`
commands are available in `pet_command.txt`. Both loops are 25 fps and use the original
hand-drawn laptop artwork in front of the reference-inspired CRT/speaker/dial/keyboard.
The complete 928-frame set was regenerated deterministically and checked for map coverage,
size, bounds and adjacent duplicates. Release builds passed, the installer was run, and
both the tray and self-heal watcher restarted successfully. The Desktop source-package zip
is ready for release review; it is not an MSI or standalone installer. Public redistribution
still needs to honor the art/IP note in README.

---

## 1. What the owner asked for (this session)

1. Fix the **tea** animation — it was "STILL HORRIBLE"; take time and make it good.
2. Make the **eye-follow** a rare, pre-rendered "skit" (she watches something for a few
   seconds, occasionally) instead of constant live tracking. The live version felt
   glitchy and kept snapping back — remove it.
3. **Wider range of motion** — hands were getting cut off while waving; she needs more
   room to move.
4. Add the pasted **TVA / Miss Minutes personality** (Parts 1-16: Southern persona, agent
   recognition, TVA language, gossip ledger, modes, jealousy/possessiveness with levels
   0-4) to her behaviour. Research the Loki/TVA character for inspiration.
5. Leave this handoff file so everything can be audited and tested.

---

## 2. Result in one page

| Area | Before | After |
| --- | --- | --- |
| Framing | 0.95 scale, wave hand 1 px from the top edge | **0.88 scale** about the feet; all frames have >= 24 px top, >= 12 px side, and >= 1 px bottom margin. No clipping. |
| Wave (540-583) | rebuilt once already, but arm was stiff/close to the edge | Rebuilt: 44 frames, arm swings up (7-frame ease-out + overshoot), 2.5 sine waves +/-18 deg around the shoulder with a body sway, lowers over 6 frames. Zero duplicate frames. |
| Tea (was 590-655) | AI-generated 66 frames; cup/face smeared, scribbles on the face | **Original artist-drawn cup/hand poses (1200-1265, 66 frames)**: retimes the source poses to show the offer, lift, eyes-closed sip, lower, and savor beats while preserving the hand-attached cup anatomy. Contact-sheet checked; no consecutive duplicates. |
| File inspection (660-715) | repetitive small subset; papers obstructed the action | All 56 original drawer-opening, sorting, and closing drawings now play in order at 25 fps; contact-sheet checked. |
| Eye follow | `MascotPatch.cs` polled the cursor every 70 ms and snapped between 9 gaze frames (glitchy); 225 extra frames (900-1124) | Live tracking code and those 225 frames are **removed**. Replaced by one 80-frame skit (1300-1379): rest -> glance left -> down-left -> down -> down-right -> right -> up-right -> up -> center, with 2-frame saccades, 8-frame holds, natural blinks from the idle loop and a 1 deg body lean. Played rarely by the scheduler (see 3.2). |
| Ta-da (800-839) | narrow V, 6 px hop | Wider V (top -30 deg), 8 px hop, bigger jiggle, 0.88 scale gives it room. |
| Shy giggle (840-883) | 3.6 deg sway | 4.6 deg sway, 5.5 px peek hop, 0.88 scale. |
| Jealous huff | did not exist | New 50-frame animation (1380-1429): little wind-up, snaps away 7.5 deg with the arm flicked out palm-out ("well, excuse me!"), eyes glance aside then side-eye back, foot-tap bobs, turns back with a tiny "hmph" nod. |
| Error / sad (400-435) | 36 frames that were literally one frozen image (mean step 0.01) | Original art + 1.1 deg fuming shake and bob (period 12) -> all 36 frames unique. |
| Sweet dark (490-534) | nearly frozen (mean step 0.03) | Original art + slow 0.8 deg sway (period 15) -> all 45 frames unique. |
| Personality / behaviour | voice + Tada + random quirks only | New `Personality.cs` observer: recognises 14 other AI agents/models in the owner's chat messages, keeps an agent directory + gossip ledger, computes jealousy level 1-4 from the last 10 minutes of mentions, and drives the jealous-huff animation. Owner returning to her after using another agent -> shy giggle. Persona text pack written to `personality/`. |

Generated frame count: **928** `.bin` files, including tea, gaze, jealous, speaking, listening, TVA work, and the Sacred Timeline skit. Old 590-655 and 900-1124 ranges are not generated.

---

## 3. Animation system

### 3.1 Frame generation — `tools/build_frames.py` (rewritten)

Input: `tools/frames_src.zip` (unaltered originals, 414 frames, zipped before any edits).
Output: `assets/frames_new/f_XXX.bin` (192x208 BGRA). Run: `python tools/build_frames.py`
(about 15 s; `--only reframe,wave,tada,giggle,tea,gaze,jealous,tva,timeline` for partial rebuilds,
`--out DIR` to write elsewhere). With no `--only`, stale `f_*.bin` files in the output
folder are deleted.

Key pieces:
- `KEEP_ORIGINAL` + `reframe()` — original frames re-framed at `REF_SCALE = 0.88`,
  `REF_CX = 96`, `REF_BOTTOM = 203` (premultiplied bicubic affine). `add_life()` adds the
  fume shake / slow sway to error and sweet-dark.
- `cut_arm(pilot=550)` / `remove_arm()` / `find_rest_angle()` — cut-out arm rig from the
  clean raised-hand pilot. Rest angle is -141 deg. Body art of pilot 550 is pixel-identical
  to idle 300 outside the arm, so poses mix freely.
- `build_wave()`, `build_tada()`, `build_giggle()` — arm rig, composite, optional
  squash/hop/rotate about the feet.
- `build_tea()` retimes the original individually illustrated cup/hand poses from source
  frames 590-655 around the offer, lift, eyes-closed sip, lower, and savor beats. It
  preserves the hand/cup anatomy and avoids rotating a detached cutout.
- `build_snoop()` plays all 56 source drawings (660-715) in order: drawer opening, card
  sorting, then closing and looking up. A restrained feet-anchored drift adds life.
- `build_gaze_follow()` — uses `shift_pupils()` (pupil mask from the cream eye whites,
  feathered paste, clip 1 px larger so the pupil tucks under the outline) on the idle
  loop frames; 2-frame saccades, 8-frame holds.
- `build_jealous()` — uses the pilot arm rig (left arm), pre-shifted eye faces
  (`shift_pupils(idle, +/-4, ...)`) pasted back before rotation, rotation about the feet.
- `shift_pupils()` unchanged in approach from first pass but the writeback bug is fixed
  and it is now used only for build-time renders.

### 3.2 Frame map (must match `MascotPatch.cs`)

| Frames | Count | Animation |
| --- | --- | --- |
| 300-324 | 25 | idle loop |
| 330-348 | 19 | Working (brief work mood) |
| 350-373 | 24 | Thinking / Curious |
| 380-391 | 12 | Happy / Celebrating |
| 400-435 | 36 | Error / Sad (fume shake) |
| 440-479 | 40 | Warning / Attentive |
| 490-534 | 45 | Sweet dark |
| 540-583 | 44 | Wave |
| 660-715 | 56 | Snoop |
| 720-765 | 46 | Side-eye |
| 770 | 1 | Sleepy |
| 800-839 | 40 | Ta-da |
| 840-883 | 44 | Shy giggle |
| 1200-1265 | 66 | Tea |
| 1300-1379 | 80 | Gaze follow |
| 1380-1429 | 50 | Jealous huff |
| 1440-1464 | 25 | Speaking |
| 1470-1494 | 25 | Listening |
| 1500-1599 | 100 | TVA terminal work (4-second loop) |
| 1600-1749 | 150 | Sacred Timeline check (6-second idle skit) |

### 3.3 Measured quality (generated frame set; deployed to the running app)

Opacity bounds: top min 24 px, left/right min 12 px, bottom min 1 px (measured across generated sequences).
Duplicate consecutive frames and mean pixel step:

| Sequence | n | dups | step avg | step min | step max |
| --- | --- | --- | --- | --- | --- |
| idle | 25 | 0 | 1.512 | 0.593 | 3.384 |
| working | 19 | 0 | 2.644 | 1.028 | 6.017 |
| thinking | 24 | 0 | 0.875 | 0.387 | 1.450 |
| happy | 12 | 0 | 9.745 | 0.436 | 16.250 |
| error | 36 | 0 | 4.315 | 3.180 | 5.757 |
| warning | 40 | 0 | 2.837 | 0.309 | 5.639 |
| sweetdark | 45 | 0 | 2.640 | 0.523 | 4.428 |
| wave | 44 | 0 | 7.097 | 2.661 | 13.575 |
| snoop | 56 | 0 | 1.097 | 0.171 | 2.482 |
| sideeye | 46 | 0 | 2.565 | 0.396 | 5.733 |
| tada | 40 | 0 | 8.584 | 2.125 | 23.841 |
| giggle | 44 | 0 | 5.646 | 1.113 | 13.400 |
| tea | 66 | 0 | 1.679 | 0.302 | 5.198 |
| gaze | 80 | 0 | 1.608 | 0.267 | 9.234 |
| jealous | 50 | 0 | 5.415 | 0.378 | 19.783 |
| speaking | 25 | 0 | 1.102 | 0.364 | 5.449 |
| listening | 25 | 0 | 1.933 | 0.250 | 5.243 |
| TVA work | 100 | 0 | verified | — | — |
| timeline check | 150 | 0 | verified | — | — |

All generated sequences have distinct adjacent frames; low-motion original-art loops retain restrained movement to preserve their illustrated appearance. Tea, snoop, and speaking were regenerated and contact-sheet checked after their latest refinements.

### 3.4 Animator — `src/MissMinuteMascot/MascotPatch.cs` (rewritten) + `.csproj`

- 40 ms per frame (25 fps), `DispatcherTimer` 12 ms, copy straight into one
  `WriteableBitmap(192, 208)` shown at 180x180 Uniform.
- **Removed:** all live cursor tracking (`GetCursorPos`, `UpdateGaze`,
  `TryGetMascotScreenCenter`, `XamlRoot.ContentIslandEnvironment` /
  `Microsoft.UI.Win32Interop`, the 900-1124 gaze frames, the
  `Microsoft.InteractiveExperiences.Projection` reference in the csproj).
- **Quirks:** `TeaQuirk (1200,66)`, `SpeakingSeq (1440,25)`, `ListeningSeq (1470,25)`, `SnoopQuirk (660,56)`, `SideEyeQuirk (720,46)`,
  `SweetDarkQuirk (490,45)`, `WaveQuirk (540,44)`, `TadaQuirk (800,40)`,
  `GiggleQuirk (840,44)`, `GazeFollowQuirk (1300,80)`, `JealousQuirk (1380,50)`,
  `TvaWorkSeq (1500,100)`, `TimelineCheckQuirk (1600,150)`.
- **Scheduler** (`OnTick`, idle only; real OpenClaw moods always win and clear pending
  triggers):
  - click on mascot → `_wavePending` → Wave.
  - random quirk interval 4.2-7.8 s when the mouse is idle, 5.6-10.5 s otherwise.
  - busy mouse (`mouseIdle == false`): roll 0-99 → if gaze allowed (`now >= _nextGazeAllowedMs`) and roll < 38 → GazeFollow and next allowed = now + 80-160 s; else SideEye (<58), Giggle (<72), Wave (<83), SweetDark (<91), Tada (<96), Tea (else).
    - mouse idle >= 12 s: normal idle quirks; after >= 60 s, roll 91-99 selects the timeline-check skit.
  - first gaze allowed 60-120 s after entering idle. Skits (Tea, Snoop, Timeline check, TVA work) are cancelled if the user returns (idle < 2 s).
  - sustained `Working` mood changes from the original pose to the TVA console loop after 12 seconds.
- **Command file** `%LOCALAPPDATA%\MissMinutePet\pet_command.txt` polled every 400 ms,
  deleted after reading. Commands: `jealous:<agent>:<level>` (level 1-4, logs
  `command: jealous level N`), `gaze`, `wave`, `tada`, `tea`, `giggle`, `snoop`,
  `timeline`, `tva`, `sideeye`, `sweetdark`. Used by the personality observer and for manual testing.
- **New-app watch (unchanged logic, kept):** foreground window poll every 250 ms; ignores
  own process + shell processes; needs visible, titled, unowned, non-tool window; new
  hwnd only; 4 s startup grace; 6 s cooldown; first window is the baseline; UWP apps are
  resolved through `ApplicationFrameHost` child process. On trigger logs
  `new app window: <process>` and queues Tada.
- `Diag()` log lines: `animator loaded`, `animator unloaded`, `new app window: X`,
  `command: jealous level N`.

### 3.5 Personality subsystem — `src/MissMinuteHeal/Personality.cs` (new) + `VoiceSpeaker.cs`

- `VoiceSpeaker.OnChatEvent` now also passes `role == "user"` chat events to
  `Personality.ObserveUserMessage(text, runId)`; assistant `final` handling for speech is
  unchanged.
- `Personality.cs`:
  - 14 agent rules: Claude/Anthropic, Gemini/Bard, ChatGPT/OpenAI/GPT/Codex,
    DeepSeek, Copilot, Cursor, Grok/xAI, Llama/Meta, Qwen, Mistral, Kimi/Moonshot,
    Perplexity, Windsurf/Codeium, Kilo Code.
  - de-dupes streamed/repeated user messages per `runId` (20 s, prefix rule).
  - state in `%LOCALAPPDATA%\MissMinutePet\personality.json`: `Agents` (displayName,
    provider, role, mentions, firstSeen, lastSeen), `RecentMentions` (pruned to 10 min),
    `Jealousy` (level, mentionsLastWindow, lastTriggerAt), `Observations` (at, kind,
    agent, level, fact, commentary; capped 200). **No message text is stored.**
  - jealousy level from mentions in the last 10 min: 1 → L1, 2 → L2, 3-4 → L3, 5+ → L4;
    writes `jealous:<agent>:<level>` (12 s trigger cooldown) and logs to `personality.log`.
  - return trigger: no other agent mentioned, self-mention pattern, last other-agent
    mention 45-300 s ago, 60 s cooldown → writes `giggle`.
- `personality/miss-minutes-persona.md` — condensed full persona pack (Parts 1-16 +
  jealousy triggers/levels/boundaries) for the OpenClaw agent's instructions.
- `personality/README.md` — how the persona pack and the observed behaviour fit together.
- The OpenClaw gateway config lives under a separate Windows profile and was **not**
  modified. A read-only gateway `config.get` check on 2026-12-17 showed the main agent is
  named "Miss Minute" but no persona text is present in the gateway config (see `AUDIT_REPORT.md`). The persona text needs to be
  added to the agent's instructions by the owner (see 6).

---

## 4. Files changed this session

New:
- `tools/build_frames.py` (rewritten generator; first version existed from the earlier pass)
- `tools/frames_src.zip` (originals backup)
- `personality/miss-minutes-persona.md`, `personality/README.md`
- `src/MissMinuteHeal/Personality.cs`
- `HANDOFF.md` (this file)

Modified:
- `src/MissMinuteMascot/MascotPatch.cs`, `src/MissMinuteMascot/MissMinuteMascot.csproj`
- `src/MissMinuteHeal/VoiceSpeaker.cs`
- `tool/MissMinuteMascot.dll`, `tool/MissMinuteHeal.exe`, `tool/MissMinuteHeal.dll`,
  `tool/MissMinuteHeal.deps.json`, `tool/MissMinuteHeal.runtimeconfig.json` (rebuilt binaries)
- `assets/frames_new/*.bin` (928 generated and verified release frames)
- `tool/*` updated with the fresh Release helper binaries and installed to the running app
- `README.md`

Deployment: installer executed on 2026-12-17 with `-TrayDir <OpenClawTray> -NoVoice`; installed frame set matched all 928 release asset hashes. OpenClaw tray and watcher restarted, and animator log reports installed and loaded.

Not changed: `install.ps1`, `uninstall.ps1`, `src/MissMinuteHeal/Program.cs`,
`src/scripts/set-voice.mjs`, `assets/spritesheet.webp`, `assets/pet.json`,
`assets/avatar/*`.

---

## 5. Evidence collected

- Both .NET source projects build successfully: mascot build (0 errors; existing WinUI platform warnings) and watcher Release build (0 warnings, 0 errors).
- `python -m py_compile tools/build_frames.py` passed; full generation wrote 928 frames. A second generation was SHA-256 byte-identical to the release asset set.
- All 20 mapped sequences in `assets/frames_new` contain distinct adjacent frames; all 928 binaries are correctly sized 192x208 BGRA with full frame-map coverage. New sequence bounds are x=13..179, y=31..203 on the 192x208 canvas.
- Tea, snoop, and speaking contact sheets were inspected after regeneration. Tea contains 66 individually rendered source-art frames; snoop contains all 56 inspection drawings in order; speaking/listening contain 25 individual frames each.
- Source Release builds succeeded (the mascot build reports existing WinUI CA1416 platform-compatibility warnings but no errors); packaged helper binaries match Release outputs. Installer parse passed, self-heal reports healthy, runtime tray and watcher processes are present, and installed frame hashes match.

## 6. What was NOT done / known limitations (audit list)

1. **Persona wiring.** Originally not wired. It was applied later on 2026-12-17 through
   the gateway `agents.files.set`: `SOUL.md` = `personality/SOUL.md`, `IDENTITY.md`
   updated. `tools/` and the installer still do not change the agent workspace. See
   `AUDIT_REPORT.md` for the live test evidence.
   Owner action: add `personality/miss-minutes-persona.md` to the agent's instructions
   (workspace identity file or agent custom instructions). The agent is already named
   "Miss Minute" in `agents.entries.main`.
2. Warning (440-479), snoop (660-715), and side-eye (720-765) preserve their original illustration poses with gentle per-frame motion.
3. **Sleepy (770)** is one held frame at 500 ms per the original design.
4. Tea is based on the original source illustrations. Only subtle transform drift is added; no procedural cup, eyelids, or steam is used.
5. **Jealousy triggers** come only from the owner's chat text naming another agent
   (gateway chat events). Changes made in other apps, model pickers, or other gateway
   clients that do not emit `chat` user events will not trigger it. Level only scales
   the log/JSON; the same 50-frame jealous animation plays for all levels (no
   level-specific animation yet).
6. **Gaze follow** no longer reads the real cursor. It is a scripted 80-frame skit played
   at most once per 80-160 s and only on some active-idle slots (38 % of those slots).
7. **Not watched in real time**: the full tea/jealous/wave sequences were verified from
   rendered contact sheets and single live captures, not by watching the complete motion
   in the tray app. Click-to-wave on the real mascot was not exercised by hand; the
   `wave` command path exercises the same quirk code.
8. New TVA command-file triggers can be tested with `echo timeline > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"` and `echo tva > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"`. Automatic sustained-work and long-idle timing is wired but not fully observed in real time.
9. Old tool copies of `MissMinuteMascot.pdb` etc. are not shipped; only the files listed
   in section 4 are synced.

## 7. Quick audit commands

```powershell
# rebuild + verify frame set
python tools\build_frames.py --out .verify_out
python - <<'PY'
from PIL import Image; import numpy as np, os
W,H=192,208; D=".verify_out"
for f in sorted(os.listdir(D)):
    a=np.asarray(Image.open(os.path.join(D,f)) if False else Image.frombytes("RGBA",(W,H),open(os.path.join(D,f),"rb").read()))
    ys,xs=np.where(a[:,:,3]>8)
    g=(ys.min(),xs.min(),W-1-xs.max(),H-1-ys.max())
    if min(g)<0: print("CLIPPED",f,g)
print("frames", len(os.listdir(D)))
PY

# test animator commands live
echo wave > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"
Get-Content "%LOCALAPPDATA%\MissMinutePet\mascot.log" -Tail 5

# test personality detection without the gateway
# (compile src\MissMinuteHeal\Personality.cs into a console app and call
#  Personality.ObserveUserMessage("ask Claude to do it", "run1"); see section 5)

# health
Get-Content "%LOCALAPPDATA%\MissMinutePet\heal.log" -Tail 5
Get-Content "%LOCALAPPDATA%\MissMinutePet\mascot.log" -Tail 8
Get-Content "%LOCALAPPDATA%\MissMinutePet\voice.log" -Tail 5
```

## 8. Suggested next steps

1. Apply the persona pack to the OpenClaw agent and add level-specific jealous reactions
   (e.g. longer hold / extra side-eye for level 3-4).
2. Give Sleepy a real 25 fps animation if desired; remaining open work is mostly non-animation polish.
3. Optional: a "gossip ledger" view in the tray UI, and agent recognition for model names
   shown in OpenClaw's own agent picker if the gateway exposes them on the event stream.
4. Clean stale frames in `install.ps1` before copying.
