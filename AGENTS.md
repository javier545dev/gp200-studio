# AGENTS.md: gp-200-presets

Entry point for coding agents. One repository with clear folders:

1. **Song presets** for the Valeton GP-200: real `.prst` files generated from JSON specs (The 1975 set),
   plus research on community firmware and tone resources (`presets/`, `tools/`, `docs/`, `research/`).
2. **`app/`**: **GP200 Studio**, an Avalonia port of Goaltoday's Windows `GP200_Custom_Editor` (macOS first, not
   macOS-only), with an MCP gateway for agents. Its history was added with `git subtree` (formerly the separate
   `editor-macos` repo); read `app/AGENTS.md` before touching it.

## Repo map

| Path | Repo / branch | What |
|---|---|---|
| `/` | this repo (`develop`, `main`, feature branches) | presets, tools, docs, research, design |
| `app/` | same repo (subtree; upstream Goaltoday/GP200_Custom_Editor) | GP200 Studio (`app/Studio`), MCP gateway (`app/Gateway`), core, upstream sources, all .NET tests, `app/odd/tasks/` |
| `presets/songs/the-1975.json` | | song spec source for the The 1975 presets: 12 documented songs + 3 unverified Dual Chain design drafts (`14-` … `16-`) |
| `presets/songs/ai/` | | AI drafts written by `tools/suggest.mjs` |
| `presets/the-1975/` | | generated `.prst` (15 songs + `13-Dual-Chain-Demo.prst`, which is built by `app/tools/dual-preset`, not from the spec) and `README.md` guide (block settings, scene plan, Dual Chain lines) |
| `presets/drums/` | | drum pattern library (S8d): one pattern per `.json` (`README.md` documents the format), `ai/` = drafts written by `tools/suggest-drums.mjs` |
| `presets/concerts/` | | concert files (concert-mode S2): an ordered list of songs of the songs files with slot, notes and scene order; `README.md` documents the format, `example.json` |
| `tools/` | | `build.mjs`, `import.mjs`, `suggest.mjs`, `suggest-drums.mjs`, `gp200_verify.py`; `lib/` (`prst`, `song`, `scenes`, `draft`, `prompt`, `audio`, `ai` providers, `drums`, `drum-prompt`, `concert`); `data/effects.json`, `data/template.prst`, `data/drum-patterns.json`; `dev/make-contract.mjs` |
| `tools/test/` | | `node --test` suites: `prst`, `build`, `import`, `scenes`, `routing`, `suggest`, `audio`, `contract`, `drums`, `drums-library`, `suggest-drums`, `concert`; `helpers/tone.mjs` |
| `fixtures/ai/` | | golden vectors shared by the JS tools and the C# port (`app/Ai`) |
| `docs/` | | firmware and tone research (below) |
| `research/` | | song tone notes, community presets; `research/raw/` is git-ignored |
| `design/` | | `editor-signal-flow/` (artboards 01-04, briefs `BRIEF-04*.md`, `REPORT-04.md`; 04 is the implemented one), `app-logo/` (cable logo chosen) |
| `odd/tasks/song-integration.md` | | ODD feature document for presets <-> editor integration (Specs, Tasks T1-T21, Log) |
| `fxlab/` | git-ignored | local FX Lab packages (e.g. `DropTune`) |

## Preset tooling

Node.js >= 22, no dependencies.

```sh
npm run build    # node tools/build.mjs presets/songs/the-1975.json -> presets/the-1975/
npm test         # node --test "tools/test/*.test.mjs"
node tools/build.mjs <spec.json> [--out <dir>]
node tools/import.mjs presets/the-1975/*.prst --artist "The 1975" > presets/songs/imported.json
node tools/suggest.mjs "<song - artist>" [--provider gemini|claude|openai|prompt] [--model <id>] \
  [--youtube <url>] [--audio <file>] [--section mm:ss-mm:ss] [--response <file>] [--out <spec.json>]
node tools/suggest.mjs --refine presets/songs/ai/<file>.json "<feedback>" --provider <p>
node tools/suggest-drums.mjs "<song - artist>|<genre>" [--bpm N] [--meter 4/4] [--bars N] \
  [--provider gemini|claude|openai|prompt] [--model <id>] [--response <file>] [--out <file>]
node tools/dev/make-contract.mjs   # regenerate fixtures/ai/*.json; only when a rule changes on purpose
```

- **build**: validates every effect, parameter name and range against `tools/data/effects.json` before writing;
  invalid spec -> exit 1, e.g. `error: 02-The-Sound: AMP J-120 CL: Gain=150 outside 0..100`.
- **Spec**: per song `file`, `name` (1-16 ASCII), all 11 `blocks` `PRE WAH DST AMP NR CAB EQ MOD DLY RVB VOL`
  (`effect`, `on`, optional `params` by display name; unset = device default). Scenes: `{ "label", "changes" }`
  relative to BASE; build checks them against the chain and estimates memory with Goaltoday's SC10 formula
  (380 bytes, 4 scenes).
- **Spec `drums`** (optional, roadmap-songs-live S8a): `{ "pattern": "Pop 1" | 1-100, "bpm": 40-250 }`. `pattern` is one of
  the pedal's 100 stock drum pattern names (`tools/data/drum-patterns.json`, a copy of upstream
  `DeviceSettings.DrumPatterns`, matched ignoring case and outer spaces) or its number 1-100 (the gateway's drum slot
  numbering); `bpm` is a whole number 40-250 and defaults to the song's own `bpm`. Validated by `tools/lib/song.mjs`
  (`resolveDrums`, also returned by `buildSong`) and by `app/Ai` (`SongBuilder.ResolveDrums`) with the same texts, e.g.
  `drums: pattern 101 outside 1..100`, `drums: bpm 39 outside 40..250`, `drums: unknown pattern "X" (a number 1-100 or
  a name such as "Pop 1")`; the contract vectors are in `fixtures/ai/songs.json` (`expect.drums`). It does not change the
  `.prst`, the guide or AI drafts (`suggest.mjs` does not write it, and `--refine` drops it). The gateway's `load_song` /
  `load_setlist` leave the pedal on it after the write (`app/Gateway/README.md`); the song's tempo is not written to the
  preset tempo or to a DLY Sync. `01-Chocolate` carries `{ "pattern": "Pop 1" }` (stock pattern 48, its own 100 BPM).
- **Spec `routing`** (optional, odd/tasks/dual-chain-songs.md T2): a **Dual Chain** preset (Custom firmware):
  `{ "mode": "dual", "pre": [...], "a": [...], "b": [...], "post": [...], "blend": 0-100 (default 50), "align": -32..32 (default 0),
  "inverted": true|false (default false), "pan": { "a": -100..100, "b": -100..100 } }`. `pre`, `a`, `b`, `post` list the 11 block names
  exactly once between them (`pre`/`post` may be empty, `a` and `b` may not); the chain order is `pre ++ a ++ b ++ post`. Bytes
  (`tools/lib/prst.mjs`, C# `app/Ai/Song/Prst.cs`): chain permutation at `0x94..0x9E` (`0x9F` is a template leftover), mode byte `0x42 =
  0x80|Split`, Send/Return `0x92/0x93 = Start/End` (Start = `len(pre)`, Split = Start + `len(a)`, End = Split + `len(b)`), VOL word 13 = packed
  CHAIN word `0x43400000 | End<<16 | Split<<12 | Start<<8 | Inverted<<7 | (Align+32)` and VOL word 14 = the BLEND float. A spec equivalent to
  `13-Dual-Chain-Demo.prst` (`pre` PRE WAH DST NR, `a` AMP CAB, `b` MOD DLY, `post` EQ RVB VOL) reproduces those bytes exactly
  (`tools/test/routing.test.mjs`). Without `routing` nothing changes (identity chain, mode 0, words 13/14 zero: the 12 built presets stay
  byte-identical). `pan` is **live only** (Mx42Integration 1/2 read, 1/3 write, capability BranchPan): validated, never written to the `.prst`,
  and only `load_song` applies it, after the verified write: `IPedalLive.ReadBranchPanAsync` / `SetBranchPanAsync` (Core's internal
  `LiveEditing`, bound by name in `LivePan`, `app/Gateway/PedalPort.cs`), only with the BranchPan capability and when the written slot is
  the active preset (decided before sending; the dialog has a `Pan en vivo: A -30, B 30 (se aplica …)` / `(no se aplicará: <reason>)` line);
  the pan read before the first send is journaled as `antes-pan.json` (marker `pan-enviado.json`, readback `despues-pan.json`), the result has
  `routing.pan.{a,b,applied,reason?,previousA?,previousB?}` and `undo_last_write` puts the previous pan back (`pan.restored`; if the pan cannot
  be read it still restores presets and scenes and says why). `load_setlist` reports `applied: false` (`usa load_song para aplicar el pan`).
  Errors (same texts in JS and C#, vectors `fixtures/ai/songs.json` `routing …`), all prefixed `routing: `: `expected { mode, pre, a, b, post,
  blend, align, inverted, pan }`, `unknown field "x"`, `mode is required ("dual")`, `unknown mode "x" (only "dual" is supported)`, `pre must be a
  list of blocks`, `a: unknown block "XYZ"`, `block AMP is listed more than once`, `block VOL is missing (pre, a, b and post must list the 11 blocks
  exactly once)`, `a needs at least one block`, `blend 101 outside 0..100`, `blend must be a number`, `align 33 outside -32..32`, `align must be a
  whole number -32..32`, `inverted must be true or false`, `pan must be { a, b }`, `pan.a 101 outside -100..100`, `pan.b is required (-100..100)`.
  **Scenes**: `changes.routing` may hold only `blend`, `align`, `inverted` (VOL words 13/14 are owned by the Scene, `SceneLayout.ChainMask`);
  `mode`/`pre`/`a`/`b`/`post` are refused (`scene A: routing: "pre" changes the Dual Chain topology; scenes may only change blend, align and
  inverted`), so is `pan` (`"pan" is live only, not a scene value`), an empty change, or any `routing` change in a song without `routing`
  (`the song has no Dual Chain routing`). The SC10 estimate counts the scene's CHAIN/BLEND words. The gateway's `load_song` / `load_setlist`
  write Dual Chain songs (dialog line `Cadena doble: A = AMP, CAB · B = MOD, DLY · mezcla 50`, each scene's blend/align/inverted change as
  `Escena B: cadena doble mezcla 50 -> 80`, refused without the firmware's Chain capability; undo restores). The AI drafts (`suggest.mjs`, app AI area)
  may write an optional `routing` (S4, below).
- **Dual Chain examples** (dual-chain-songs S5, `presets/songs/the-1975.json` entries 13-15, built to `presets/the-1975/14-…`, `15-…`, `16-…`):
  `14-I-Always-Wanna-Die` (pre PRE WAH DST AMP NR CAB · A EQ · B MOD DLY · post RVB VOL, wet/dry, blend 45, pan -30/30), `15-Oh-Caroline`
  (A EQ · B MOD = parallel wide chorus, post DLY RVB VOL, blend 50, pan -50/50, `drums` Pop 2) and `16-Fallingforyou` (A DLY · B RVB = delay and
  reverb side by side, blend 50, pan -60/60). Each has scenes A-D (A-C vary the blend through `changes.routing`). They are **unverified tone-design
  drafts** (`source.type: "unverified-draft"`: not researched against the recordings, tempos approximate): the guide lists the paths, BLEND/ALIGN/phase,
  the live pan, the drums and the marker. The guide also prints a `Drums:` line for any song with `drums` (added to `01-Chocolate`). Real-pedal check of DSP
  load and sound is T4 (the user). `13-Dual-Chain-Demo.prst` and the first twelve presets are unchanged (byte-identical).
- **import**: `.prst` -> spec on stdout; rebuild is byte-identical for blocks (and for a Dual Chain preset's routing area, except `0x9F`: its `routing` is decoded back; an unsupported mode, a CHAIN word that disagrees with the mode/send/return bytes or a chain that is not a permutation -> exit 1). Non-presets, bad checksum or
  non-stock effects (Custom NAM, FX Lab, Drop Tune) -> exit 1, nothing printed.
- **suggest**: AI draft, validated with the build checks, up to 3 attempts; never overwrites (`--out` that exists
  is refused; `--refine` writes `<name>-rN.json`). Keys only from `GEMINI_API_KEY` / `ANTHROPIC_API_KEY` /
  `OPENAI_API_KEY`, never written or printed. `GP200_AI_ENDPOINT` is for tests, localhost only.
  `--provider prompt` makes no network call. Drafts are `source.type: "ai-draft"`: unverified, check by ear.
  **Dual Chain in drafts** (dual-chain-songs S4): the strict JSON schema (`tools/lib/prompt.mjs` `DRAFT_SCHEMA`, C# `Prompts.DraftSchema`) has a
  required, nullable `routing` (`null` = single chain, the usual answer; else `{ mode: "dual", pre, a, b, post, blend, align, inverted, pan: null | { a, b } }`,
  block names from an enum) and the prompt says to use it only when two parallel paths fit (e.g. wide stereo: dry path A, wet path B).
  `toSong` (`tools/lib/draft.mjs`, C# `Draft.ToSong`) drops `null` fields and passes the rest to the build's routing rules, so a bad routing is
  repaired through the same loop with the exact `routing: …` error. Scenes of a draft never change the routing (`--refine` leaves a scene's
  `routing` change out of the draft it shows the model; the model may keep, change or drop `routing`). Regenerate
  `node tools/dev/make-contract.mjs drafts prompts` (several sections may be named).
- **suggest-drums** (S8d): same rules as `suggest` (providers and default models from `tools/lib/ai.mjs`, keys only from
  `GEMINI_API_KEY` / `ANTHROPIC_API_KEY` / `OPENAI_API_KEY` and never written or printed, `GP200_AI_ENDPOINT` localhost only
  for tests, up to 3 attempts with the validator error sent back, `--provider prompt` makes no network call and with
  `--response <file>` validates a pasted answer). The model answers `{ name, description, meter, bars, bpm, genre, tracks:
  [{ instrument, grid }] }` (strict JSON schema), which becomes a library pattern with `source: "ai-draft"` plus `request`,
  `provider`, `model`. It writes `presets/drums/ai/<name>.json` (or `--out`), never overwrites (an existing `--out` is refused
  before any request; the write uses `wx`). `--meter` and `--bars` are enforced (a different answer goes back for repair),
  `--bpm` replaces the model's tempo (it is only a hint). Drafts are unverified: check by ear.
- **Drum library** (`presets/drums/*.json`, format in `presets/drums/README.md`): one pattern per file, the argument set of the
  gateway's `build_drum_pattern` (`name`, `meter`, `bars`, `bpm`, `steps`) plus `genre` tags and `source` (`ai-draft` | `user`).
  Validated by `tools/lib/drums.mjs` (`checkDrumPattern`) and mirrored in C# (`app/Ai/Drums/DrumLibrary.cs`) with the same error
  texts; vectors in `fixtures/ai/drums.json` (`node tools/dev/make-contract.mjs drums` regenerates only that file). The gateway
  reads it with `list_drum_library` and takes a file as `drumsFile` in `build_drum_pattern` / `audition_drums` /
  `save_drum_pattern` (35 tools; those three keep their guarded behaviour, see `app/Gateway/README.md`).
- **Concert file** (`presets/concerts/<name>.json`, format in `presets/concerts/README.md`, odd/tasks/concert-mode.md S2):
  `{ "name", "firstSlot"?, "songs": [ { "songsFile", "song", "slot"?, "notes"?, "sections"?: [ { "label", "scene" } ] } ] }`. It only points at
  songs (`songsFile` = repo-relative `presets/songs/*.json`, `song` = the song's `file`, else patch `name`, else title), no preset data is copied.
  `slot`/`firstSlot`: `"01-A"` … `"64-D"` or 0-255 (same as the gateway); songs without `slot` take consecutive positions from `firstSlot`.
  `sections` = the concert's scene order (`BASE` or a scene the song has); absent = the song's own scenes. An entry may instead be
  `{ "pedalSlot", "slot"?, "notes"?, "sections"? }` (S7: a preset that already sits in the pedal, copied with its scenes to `slot` at load time;
  EITHER `songsFile`+`song` OR `pedalSlot`; `pedalSlot` is the source, not the target; `slot` == `pedalSlot` = in place; a `pedalSlot` that an
  EARLIER entry overwrites is an error; sections are kept as written, scene letters A-H/BASE only, none by default). Resolved entries carry
  `kind` (`song`|`pedal`), target `slot`/`position`, `sourceSlot`/`sourcePosition`, `inPlace`. Validated by
  `tools/lib/concert.mjs` (`resolveConcert`, `loadConcertFile`) and mirrored in `app/Ai/Concert/ConcertFile.cs` with the same error texts;
  vectors in `fixtures/ai/concerts.json` (`node tools/dev/make-contract.mjs concerts` regenerates only that file).
- Contract: `fixtures/ai/*.json` must stay green in both `tools/test/contract.test.mjs` and `app/Ai.Tests`.
  `node tools/dev/make-contract.mjs songs` regenerates only `songs.json` (also `drafts`, `prompts`, `audio`, `drums`, `concerts`; no argument =
  all six, which re-measures the audio with ffmpeg).

### `.prst` format notes (`tools/lib/prst.mjs`)

- 1224 bytes. Name at `0x44`, author `0x54` (16 B each), routing `0x94`, 11 blocks from `0xA0` (72 B each,
  params at +12, 15 slots), checksum at `0x4C6`.
- Layout from Preset Forge (phash/gp200editor, GPL-3.0, commit `c06057d`); hence this repo is GPL-3.0.
- Header, timestamps and the **controller/EXP region are copied from `tools/data/template.prst`** (device-written).
- Stock format: loads on stock and Custom firmware. Scene captures are not written by the generator.

### EXP1 -> VOL template caveat

- The template assigns **EXP1 to VOL Volume** (record `000a 0000 0000c842 00000000`: EXP1, module 10, param 0,
  100/0), so **every built preset inherits it** (`app/odd/tasks/exp-store-investigation.md`).
- On load the pedal applies the physical EXP position to Volume, so the stored VOL level is overridden.
- Writing a plain `.prst` with that mapping used to fail readback (pedal STORE saves LIVE with the EXP position);
  fixed in the editor in `5570107` (merge `6356392`, see `app/AGENTS.md`). The generator itself is unchanged.

## Firmware facts

Sources: `docs/custom-firmware.md`, `docs/firmware-comparison.md`, `docs/custom-firmware-research.md`,
`app/odd/tasks/usb-audit.md`.

- Newer firmware (2026-12-31, `docs/firmware-comparison.md`): Goaltoday **Custom 0.8.5** (scene names and scene editing
  on the pedal, Play View, Classic/Modern screens, USB update). The app and gateway detect it at runtime (7/8 scene-name
  probe, footswitch color reply) and add scene names and footswitch LED colors; 0.8.4 behaviour is unchanged. Not yet
  tested on a real 0.8.5 pedal (`odd/tasks/firmware-0.8.5.md` T4). **AnalogRefactored 1.1.3** is a full replacement
  firmware that the app and gateway do not support.
- Branches (user decision 2026-12-31): `main`/`develop` carry 0.8.4 + 0.8.5 with runtime detection; `firmware/0.8.4`
  (0.8.4-only fixes) and `firmware/0.8.5` (new 0.8.5 work) stay active and are merged into `develop` by pull request.
- Target: **Goaltoday GP-200 Custom 0.8.4** (8 scenes + BASE, native NAM A2 Lite x32, universal blocks,
  Dual Chain, FX Lab, Drop Tune). It patches a **stock 1.8.0 or 1.8.2** BIN in a browser page.
- User pedal path: **stock 1.7.4** (identity `01 00 02 00`, no Custom HELLO) -> **stock 1.8.2** (2026-12-29,
  presets/IR/SnapTone/footswitch identical in backups) -> **Custom 0.8.4** (presets written on 0.8.4 on 2026-12-30,
  `app/odd/tasks/load-1975.md`).
- Identity bytes stay `01 00 02 00` on 1.7.4 and 1.8.2: they **do not encode the version**. Custom is detected
  only by the MXE1 HELLO.
- BIN verification: stock 1.8.2 = 6 452 728 B, SHA-256
  `c368618773097b07c556c951eb10792f9d57be929323366648eb6e083d0d23af`; stock 1.8.0 = 6 451 048 B (`7ea40d3e…a191f2`).
  Generated Custom BIN: SHA-256 must match the page and the manifest `bin_sha256`; page must say "Firmware verified".
- Before updating Custom: select a stock patch (no chains, scenes or universal blocks).
- Recovery: bootloader is not touched; re-enter update mode and flash the Custom or verified stock 1.8.2.
- **Never flash from tools or agents.** The editor's Firmware assistant only guides; it never writes firmware
  (`app/odd/tasks/firmware-updates.md` S2), and the MCP gateway has no firmware tool.
- Backups live in `~/Documents/GP200 Respaldos/` (`antes de actualizar/`, dated folders, `agente/` for the gateway).
  The pedal cannot export IR/SnapTone audio: keep the original files.

## Tone resources policy

Sources: `docs/tone-upgrades-research.md`, `docs/tone-collection.md`.

- **Never commit or redistribute third-party IR or NAM files.** TONE3000 terms forbid re-uploading or
  redistributing the data files; only links, metadata and the plan go into `docs/`. Downloads stay in
  `/tmp/gp200-tones/NN-…/`.
- Facts are tagged `[HECHO]` / `[INFERENCIA]`; keep that convention when editing those docs.
- Verify every file before loading it: `python3 -I tools/gp200_verify.py <file-or-folder> [...]`
  (stdlib only, read-only, never executes inspected files; ports Goaltoday `validateLite()`/`validate()` from
  `GP200_Custom_0.8.4_R1.html`, commit `dd3daec`).

## Safety with the real pedal

- **Backup before any write** (app full backup or gateway `backup_full`).
- **App and gateway never share the pedal**: an exclusive `flock` on
  `~/Library/Application Support/GP200 Replica/pedal.lock`. Close or disconnect the app while an agent works.
- **Every persistent write needs the user's approval** in the native macOS dialog (gateway) or the app's
  confirmation. Agents never bypass, auto-answer or click those dialogs.
- **Do not click or type on the user's screen** (no synthetic input into their apps).
- Never open MIDI from scripts, tests or ad-hoc tools; tests use fakes.
- No raw MIDI/SysEx, firmware flashing or FX Lab install from agents.
- Connection log: `~/Library/Logs/GP200 Editor/conexion.log`.
- Data folder names are historical and kept for compatibility (existing preferences, `pedal.lock`, agent socket,
  backups): `~/Library/Application Support/GP200 Replica/`, `~/Library/Logs/GP200 Editor/`,
  `~/Documents/GP200 Respaldos/`. Do not rename them to "GP200 Studio".

## Workflow

- ODD: feature document `odd/tasks/<feature>.md` with `## Specs` (verbatim user quotes), `## Tasks`
  (ID, specs, route, commit), `## Log` (L1 = original request). Record commits as evidence.
- Branching (user global rules): features from `develop`; integrate `feat/x` -> `develop` with `git merge --no-ff`;
  promotion is the whole `develop` -> `main`. No GitHub Actions: verify locally. Push, PRs and merges to
  `develop`/`main` are the user's decision.
- Conventional Commits, work-unit slices (~400 changed lines), tests and docs with the behavior.

## Language

- The user writes **Spanish**: reply in neutral Spanish (tú/usted, no voseo).
- Repository artifacts (code, comments, commits, tests, these docs) in **English**. Existing Spanish research docs
  (`docs/custom-firmware-research.md`, `docs/tone-*.md`) and Spanish ODD Logs keep their language.
- Editor UI strings: always `MacText.T("<Spanish text>")`, with the Spanish -> English pair added to the area
  catalog in `app/Studio/Infrastructure/Text/MacText.<Area>.cs`; never hard-code visible text.
