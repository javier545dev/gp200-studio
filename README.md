# GP200 Studio and GP-200 presets

**GP200 Studio** is a macOS editor for the Valeton GP-200 (Goaltoday Custom firmware 0.8.4), an Avalonia port of
Goaltoday's [GP200_Custom_Editor](https://github.com/Goaltoday/GP200_Custom_Editor), plus an MCP gateway so AI agents
can read and edit the pedal with your approval. The repo also holds song presets generated as real `.prst` files from
a JSON spec. Unofficial, not affiliated with Valeton. GPL-3.0.

- `presets/the-1975/` - 12 presets for The 1975 plus a guide with every block setting and
  the scene plan for each song.
- `docs/custom-firmware.md` - community firmwares (Scenes, NAM, Dual Chain) and how to use them.

## Screenshots

GP200 Studio (`app/`), rendered offscreen. Every section: [docs/screenshots](docs/screenshots/README.md).

| Editor | AI draft |
|---|---|
| ![Editor](docs/screenshots/area-editor.png) | ![AI](docs/screenshots/area-ia.png) |
| **Effects** | **Settings → Firmware** |
| ![Effects](docs/screenshots/area-efectos.png) | ![Firmware](docs/screenshots/settings-firmware.png) |

## Run GP200 Studio (macOS)

Requirements: macOS, the [.NET 10 SDK](https://dotnet.microsoft.com/download), a GP-200 over USB (Custom firmware 0.8.4
for scenes A-H, NAM and the other Custom features; most reading also works on stock). `ffmpeg` (Homebrew) is optional:
the USB level meter and "Listen on the Mac" use it.

```sh
git clone https://github.com/javier545dev/gp200-studio.git
cd gp200-studio
app/scripts/run-studio.sh            # builds if needed and starts GP200 Studio
app/scripts/make-app.sh              # optional: an unsigned app/bin/GP200 Studio.app for Finder
```

### Firmware support and branches

GP200 Studio detects what the connected firmware supports and enables the extra features only when the pedal answers
for them (the firmware reports no version number). Custom 0.8.4 keeps working exactly as before.

| Firmware | What GP200 Studio does | Status |
|---|---|---|
| Custom **0.8.4** (and stock 1.8.x for basic editing) | everything in this README | tested on a real pedal |
| Custom **0.8.5** | adds scene names on the pedal (read, show, rename) and footswitch ON/OFF LED colors, in the app and the MCP gateway | detected and covered by automated tests; **not yet tested on a real 0.8.5 pedal** |

Branches: `main` and `develop` carry both, with runtime detection. Two firmware branches stay active:
[`firmware/0.8.4`](https://github.com/javier545dev/gp200-studio/tree/firmware/0.8.4) for fixes that only concern
0.8.4, and [`firmware/0.8.5`](https://github.com/javier545dev/gp200-studio/tree/firmware/0.8.5) for new 0.8.5 work;
both are merged into `develop` through pull requests. Which firmware brings what, and the alternatives (including the
AnalogRefactored replacement firmware, which GP200 Studio does not support):
[docs/firmware-comparison.md](docs/firmware-comparison.md).

Make a full backup (the "…" menu → Back up all 256 presets) before writing to the pedal. The app never writes firmware. Details and
troubleshooting: [app/scripts/README.md](app/scripts/README.md); the agent gateway: [docs/mcp.md](docs/mcp.md).

## Layout

One repository (`develop`, `main`, feature branches) with one folder per concern:

| Folder | What |
|---|---|
| `app/` | **GP200 Studio** (Avalonia port of Goaltoday's GP200_Custom_Editor, `app/Studio`), the MCP gateway for agents (`app/Gateway`), core, upstream sources and all .NET tests |
| `presets/` | generated `.prst` files and their song specs (`presets/songs/`) |
| `tools/` | build/import/suggest tools and their JS tests (`tools/test/`) |
| `fixtures/` | golden vectors shared by the JS tools and the C# port |
| `docs/`, `research/`, `design/` | firmware and tone research, song notes, UI designs |

Start with `AGENTS.md` (and `app/AGENTS.md` for the app). Feature specs and logs live in `app/odd/tasks/` and
`odd/tasks/`. Pedal backups go to `~/Documents/GP200 Respaldos/` (`agente/` for the gateway and its journal); that
folder and the app data folders keep their historical names for compatibility. Work in progress by agents uses
`.worktrees/` (ignored).

## Load a preset

Open the `.prst` file in the Valeton GP-200 editor or in Preset Forge
(<https://preset-forge.com>) and write it to a free slot. The settings are starting points:
adjust gain, EQ and the VOL level to your guitar and monitoring.

## Build

Requires Node.js 22 or newer, no dependencies.

```sh
npm run build   # node tools/build.mjs presets/songs/the-1975.json -> presets/the-1975/
npm test        # node --test
```

`node tools/build.mjs <spec.json> [--out <dir>]` validates every effect, parameter name and
range against the GP-200 effect catalog before writing anything; an invalid spec exits with
code 1 and a message such as `error: 02-The-Sound: AMP J-120 CL: Gain=150 outside 0..100`.

Spec format: each song names a `.prst` `file`, a patch `name` (1-16 ASCII characters) and all
11 `blocks` (`PRE WAH DST AMP NR CAB EQ MOD DLY RVB VOL`), each with `effect`, `on` and optional
`params` by display name. Unset params use the device defaults.

Scenes (Custom firmware) are `{ "label", "changes" }` per scene, where `changes` maps a block to
`{ "on"?, "params"? }` with absolute values relative to BASE. The build checks each change against
the preset chain and estimates the four-scene memory with Goaltoday's SC10 formula (380 bytes);
the guide shows `Scene memory (estimate): N of 380 bytes` per song.

## AI draft of a song

```sh
GEMINI_API_KEY=... node tools/suggest.mjs "Robbers - The 1975" --youtube https://www.youtube.com/watch?v=...
ANTHROPIC_API_KEY=... node tools/suggest.mjs "Robbers - The 1975" --provider claude
OPENAI_API_KEY=... node tools/suggest.mjs "Robbers - The 1975" --provider openai
node tools/suggest.mjs "Robbers - The 1975" --provider prompt > prompt.txt   # paste into any chat
node tools/suggest.mjs "Robbers - The 1975" --provider prompt --response answer.json
node tools/suggest.mjs --refine presets/songs/ai/robbers.json "darker, less chorus" --provider claude
node tools/build.mjs presets/songs/ai/<file>.json
```

`node tools/suggest.mjs "<song - artist>" [--provider gemini|claude|openai|prompt] [--model <id>]
[--youtube <url>] [--audio <file>] [--response <file>] [--out <spec.json>]` asks a model for a
preset draft and writes a one-song spec (default `presets/songs/ai/<file>.json`, never overwritten).

- The prompt carries the whole effect catalog (about 41 KB, roughly 10k tokens), and the answer
  must match a JSON schema. Every draft goes through the same checks as the build (effects,
  parameter ranges, scenes, scene memory); an invalid draft is sent back with the error, up to
  3 attempts, and nothing is written if it is still invalid.
- `--audio <file>` (mp3, wav, m4a, aac, flac, ogg; needs ffmpeg) is measured by code for every
  provider: level, crest factor (compression/distortion), spectral centroid (brightness) and energy
  in five bands from 80 Hz to 10 kHz go into the prompt as numbers. Gemini also gets the same audio
  as WAV to listen to (up to 14 MB, so the base64 request stays under its 20 MB limit).
  `--section 1:30-2:10` measures and sends only that part; an isolated guitar track gives the best
  numbers, a full mix also counts bass, drums and vocals. The measurements are stored in
  `source.features` of the draft.
- `--youtube <public url>` works with Gemini only (the video is not downloaded or measured
  locally); `--section` is then passed as an instruction.
- `prompt` makes no network call: it prints the prompt and schema, and `--response` validates an
  answer pasted from any chat (code fences and surrounding text are ignored).
- API keys are read only from `GEMINI_API_KEY`, `ANTHROPIC_API_KEY` or `OPENAI_API_KEY`, are sent
  only to that provider (redirects are refused, errors use fixed wording) and are never written or
  printed. `GP200_AI_ENDPOINT` replaces the provider URL for the tests and is accepted only on
  localhost. Each call is billed by the provider and times out after 3 minutes.
- AI drafts use scenes A-D only; `on` must be `true` or `false`; an explicit `--out` that already exists is
  refused before any request; the default `presets/songs/ai/<file>.json` is only known after the answer,
  so a clash there is refused at write time (the call is already billed).
- Default models follow the providers' docs as of 2026-12 (`gemini-helium`, `claude-opus-5-6`,
  `gpt-6.3-astra`); use `--model` to change them.
- `--refine <spec.json> "<feedback>"` sends an existing one-song draft back with your feedback
  ("darker", "less gain on the chorus") and asks for only the needed changes. The result goes to
  the next free `<name>-rN.json` next to it (chosen before any request), keeps the original
  `source` (request, recording, features) and adds `refinedFrom` and `feedback`. The original is
  never modified. It works with every provider, including `prompt` (+ `--response`).
- Drafts are marked `source.type: "ai-draft"` and their notes say they are not researched: check
  them by ear before playing live.

## Import

```sh
node tools/import.mjs presets/the-1975/*.prst --artist "The 1975" > presets/songs/imported.json
```

`node tools/import.mjs <file.prst>... [--artist <name>]` turns `.prst` files (for example ones
exported from the pedal or another editor) into a song spec on stdout, so tone changes can be
kept in git as readable JSON. Song details a preset does not hold (`album`, `bpm`, `guitar`,
scenes) are left empty to fill in. Rebuilding an imported spec gives byte-identical blocks; the
routing and other template bytes come from this repo's template. Files that are not presets,
have a bad checksum or use effects outside the stock catalog (Custom firmware NAM, FX Lab,
Drop Tune) fail with exit code 1 and print nothing.

## MCP gateway

`app/Gateway` is an MCP server (stdio) that lets an agent such as Pi, Claude Code or Claude Desktop read the
GP-200 and write presets, Scenes, drums, IR/SnapTone, footswitches and settings to it **only after you approve each
write** in a macOS dialog. Every write is journaled and read back, and `undo_last_write` restores the previous state.
Build it with `cd app && dotnet build Gateway -c Release`, then register it in your client.

- [`docs/mcp.md`](docs/mcp.md): user guide (build, register, the 35 tools, safety model, agent mode, workflows,
  troubleshooting).
- [`app/Gateway/README.md`](app/Gateway/README.md): technical reference.

## Credits

The `.prst` layout, the effect catalog (`tools/data/effects.json`, generated from Valeton's
`algorithm.xml`) and the device-written template (`tools/data/template.prst`) come from
Preset Forge by Manuel Rödig (<https://github.com/phash/gp200editor>, GPL-3.0, commit
`c06057d`). This repository is therefore distributed under GPL-3.0 as well.
