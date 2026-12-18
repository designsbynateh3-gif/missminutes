# Personality and runtime behaviour

Two layers work together.

## 1. Conversation persona (OpenClaw agent workspace files)

OpenClaw loads the agent's character from Markdown files in the main agent workspace:
`SOUL.md` (personality and voice) and `IDENTITY.md` (name, creature, vibe, avatar).
`AGENTS.md` holds workspace rules and `USER.md` holds user preferences.

This repo ships the Miss Minutes persona as:

- `personality/SOUL.md` — the TVA persona in agent-memory format: identity, Southern
  voice, modes, agent/model recognition, TVA metaphor, jealousy (triggers, levels 0-4,
  hard boundaries), signature lines. Applied on this PC to `SOUL.md` on 2026-12-17.
- `personality/miss-minutes-persona.md` — the longer reference pack (Parts 1-16) for
  other tools, agents, or future edits.
- `IDENTITY.md` was also updated: name "Miss Minutes", creature "TVA digital intelligence
  and operations coordinator", vibe "charming, mischievous, observant, warmly Southern,
  sharp, theatrical, dependable". The existing avatar was kept.

**To apply it yourself** (any OpenClaw install, including a fresh one):

1. Open the OpenClaw desktop app.
2. Open the agent workspace folder (usually `%USERPROFILE%\.openclaw\workspace`, shown
   by the gateway method `agents.files.list` for `agentId: "main"`).
3. Replace `SOUL.md` with `personality/SOUL.md`. In `IDENTITY.md`, set the Name to
   "Miss Minutes" and the Creature/Vibe lines to match (keep the `Avatar:` line).
4. Send a chat message. The agent picks up the files on the next run; restart the tray
   if the old voice still shows up.
5. Optional: back up the old files first, as was done on this PC
   (`openclaw-workspace-backup\` next to the Desktop backup folder).

The installer does not touch the agent workspace or gateway config. This is done on
purpose so installing the mascot never changes your assistant's instructions by surprise.

## 2. Observed behaviour in the desktop companion (automatic)

The watcher (`MissMinuteHeal.exe --watch`) listens to the gateway. OpenClaw sends the
assistant's final replies on the event stream, and the watcher reads the owner's message
from the session history (`chat.history`) when a reply arrives. A `Personality` observer
in `src/MissMinuteHeal/Personality.cs` reacts to those messages:

| Behaviour | Trigger | Effect |
| --- | --- | --- |
| Agent recognition | owner's message names Claude, Gemini, ChatGPT/OpenAI/Codex, DeepSeek, Copilot, Cursor, Grok, Llama, Qwen, Mistral, Kimi, Perplexity, Windsurf or Kilo Code | adds/updates the agent in the registry and the gossip ledger |
| Jealousy level 1-4 | how many agent mentions in the last 10 minutes (1 → L1, 2 → L2, 3-4 → L3, 5+ → L4) | drops `jealous:<agent>:<level>` into `pet_command.txt`; the mascot plays the **jealous huff** animation |
| Owner comes back to her | owner mentions her again 45 s - 5 min after using another agent | drops `giggle` → **shy giggle** animation |

State files (in `%LOCALAPPDATA%\MissMinutePet\`):

- `personality.json` — agent directory, recent mentions (last 10 min), jealousy level and
  observations (`fact` + `commentary`). Only agent names and timestamps are stored —
  never message text, credentials or personal data.
- `personality.log` — trigger log.
- `pet_command.txt` — one-shot command file from the watcher to the mascot animator. The
  animator deletes it after reading. Valid commands:
  `jealous:<agent>:<level>`, `gaze`, `wave`, `tada`, `tea`, `giggle`, `snoop`, `sideeye`,
  `sweetdark`. You can write it by hand to test any animation:
  `echo wave > "%LOCALAPPDATA%\MissMinutePet\pet_command.txt"`
