# Roadmap: song to pedal, setlists, live view, scene-safe model changes, A/B, backup history

Branch: new feature branches per item (stacked on feat/studio-ai-area until the stack is split and merged).

## Specs

- **S1** (L1-L2) "Canción → pedal" de una vez: pick a song from `presets/songs/*.json` (app and MCP) and write its
  preset to a chosen slot, then create and fill its scenes A-D from the spec's structured scenes (song-integration
  T3/T4), with backup, approval and undo like every write.
- **S2** Setlist: an ordered list of songs written to consecutive banks, backing up every overwritten slot first
  (song-integration T5).
- **S3** Live view: full-screen stage view with song name, current and next scene, section notes; scene recall A-H
  via CC80 (song-integration T6).
- **S4** Change a block model without losing Scenes: rebuild the scene bank for the new model (verify on the pedal
  first how the firmware validates per-block scene keys/masks).
- **S5** A/B compare a preset with its previous version from the write journal, one click / one tool call (T9).
- **S6** Backup history: browse full backups and the agent write journal in the app, restore one preset from there.
- **S7** Pending cleanups: journal detail of unverified NAM upload; rename AiDraftWindow and keep the AI form when
  leaving the area; single header in Firmware inside Settings; `.app`/launcher that sets DOTNET_ROOT; fix the MCP
  timeout figure in app/AGENTS.md (code: >55 s).
- **S8** Drums (L3), all four selected:
  - **S8a** Drums per song: the song JSON defines a drum pattern and BPM; `load_song` leaves the pedal on that
    pattern and tempo, with DLY sync following the tempo.
  - **S8b** Practice mode: drums plus automatic scene changes per section (intro, verse, chorus...) with a count-in,
    to rehearse the whole song (song-integration T11).
  - **S8c** Step editor (grid) in the Batería area: per instrument and step, create/edit patterns, audition live
    before saving.
  - **S8d** AI drum patterns and a library: AI proposes a pattern from song/genre/BPM; patterns are saved as JSON in
    the repo for reuse and versioning.

- **S9** (L7) Local content with sync on connect: a local library on this Mac holds presets (per target slot), drum
  patterns, IR/NAM/SnapTone files and global settings prepared offline (by the user in the app or by agents);
  each item records the pedal content it was prepared against (fingerprint). When the GP-200 connects, the app shows
  "N cambios pendientes" and a Sync view listing every pending item with target, before/after summary and status
  (ready / conflict when the pedal changed since / invalid); the user selects items, the app makes a full backup
  first and sends them through the existing guarded write paths with one confirmation; sent items leave the queue,
  failures stay with their reason. Nothing is sent automatically without that confirmation. Agents can queue items
  offline through the gateway too (no pedal needed).

- **S10** (L8-L9) Monitor on the Mac: an "Escuchar en el Mac" switch routes the GP-200 USB audio input
  ("GP-200 Audio", 6 in / 4 out, 44.1 kHz) to the Mac's output device, with volume and a latency/buffer choice, so the
  user can practise through the Mac speakers/headphones without a DAW. Off by default, stops on disconnect, never
  touches the pedal's settings (requires pedal Global Settings → USB Audio → Normal; say so when the device is absent).

- **S11** (L12) App action for S1/S2 (the MCP tools exist): in GP200 Studio, "Cargar canción…" (pick a song of a
  presets/songs/*.json file, a target slot, scenes on/off, drums on/off) and "Cargar setlist…" (pick songs in order and
  the first slot) write through the app's own confirmation and backup rules, with the same two-phase logic as the
  gateway (plain preset write + verify, reread bank, seed like create_scenes, fill A-D, import + verify, names persisted
  on 0.8.5 only when they change, drums, Dual Chain routing), reusing Studio device primitives (no second protocol).
  One confirmation listing slots, songs and overwritten names; a full backup first for setlists.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1 | worker (MCP tool + app action) | MCP done (ed673d6, real pedal L13); app action: T15 (L15) | |
| T2 | S2 | worker, after T1 | MCP done (d25ac0e, real pedal L13); app action: T15 (L15) | |
| T3 | S3 | worker | done | fe86bab |
| T4 | S4 | needs real-pedal evidence first | blocked | |
| T5 | S5 | worker (History area, Diario A/B) | done | feat(studio) history |
| T6 | S6 | worker (History area, Respaldos) | done | feat(studio) history |
| T7 | S7 | worker | done | 8ebd401 |
| T8 | S8a | worker, after T1 | done | 09d7a05 ba304df c2b8dcc; drums verified with load_song on the pedal (L13) |
| T9 | S8b | worker, after T8 and T3 | done | feat(studio) practice |
| T10 | S8c | worker | done | ddadb03 |
| T11 | S8d | worker | done | e54f2e1 94e313b; audition_drums from the library verified on the pedal |
| T12 | S9 | worker (Studio sync core + view) | done | feat(studio) sync |
| T13 | S8a | worker: drum undo fixes (review-1f1b97ea86f93d0c R1, R4) | done | 2718f80 |
| T14 | S10 | worker (Studio audio monitor) | done | feat(studio) audio monitor |
| T15 | S11 | worker | done in the working tree, not committed; not verified on the real pedal (L15) | |

## Log

- **L1** (user, 2026-12-30): "Que más hay pendiente por desarrollo? Oqe me sugieres para agregar como funcionalidad"
- **L2** (user): "Todas son excelentes para hacer, tomamos todas y para drums qué podemos hacer?" (all six suggestions
  plus the pending cleanups are approved).
- **L3** (user choice to "¿Qué funcionalidades de batería agregamos?"): Batería por canción, Modo práctica, Editor de pasos (grid), Patrones por IA y biblioteca.
- **L3** (T1 core + MCP tool, 2026-12-30, uncommitted): `load_song { songsFile, song, slot, scenes? }` (33rd gateway tool) writes a song of
  `presets/songs/*.json` in ONE guarded write with ONE dialog: preset (built by the C# port in `app/Ai`, nothing duplicated), first Scene
  bank (`IPedalScenes.CreateFresh`, the `create_scenes` seeding; an overwritten slot's old Scenes are dropped and kept in the journal) and
  Scenes A-D from the spec's `scenes` through `PlanScene` (the code `write_scene` now shares), through the Scene import, with readback of
  preset and bank; journal keeps `antes.prst` + `antes.gpscene`, `undo_last_write` restores both (or removes the bank and checks it is gone).
  Core (UI-free, reusable by the app action): `app/Studio/Songs/SongLibrary.cs` (`SongsFile`, `SongBuilds.Build`). Agent mode: group `write`;
  a non-empty slot always carries `Atención: se sobrescribe «<name>» en <pos>.` (warning = dialog even with a grant). Refusals send
  nothing (tested: no write, no dialog, no journal): unknown / ambiguous song, invalid spec (`Canción no válida: 01-Chocolate: AMP J-120 CL:
  Gain=150 outside 0..100.`), song without scenes, spec SC10 estimate > 380 (build text), pedal estimate > limit, scene word the pedal's Scenes
  do not store (`Escena B: Las escenas no guardan «Feedback» de DLY; …`), no Scenes firmware (offers `scenes: false`, preset-only plain write).
  Other edits: `SceneBanks.WithoutScenes/Size`, `IPedalScenes.CreateFresh/Size`, `AgentActions` (`load_song` = write), docs (`docs/mcp.md`,
  `app/Gateway/README.md`, `app/AGENTS.md`, root README: 32 -> 33 tools), McpServerTests list.
  RED: `Studio.Tests/SongLibraryTests` failed to compile before `Studio/Songs` existed (`SongsFile`/`Songs` namespace missing); the gateway
  tests were written before the tool but their RED was observed afterwards by mutation, each reverted: tool unregistered -> 27 of 33 failing,
  no overwrite warning -> 3 failing (dialog name, grant, undo-with-scenes), no pedal memory check -> 1, `load_song` not in group `write` -> 2,
  undo not expecting "no scenes" -> 1 (a test added for it). GREEN: Studio.Tests 709/709 (15 new), Gateway.Tests 390/390 (35 `LoadSongTests`,
  2 new `SceneBanksTests` on the real upstream snapshot code), Ai.Tests 61/61, `dotnet build Gateway -c Release` 0 errors. Not run: `npm test`
  (no fixture touched). Not verified on the real pedal: the stripped-bank seeding for a slot that already has Scenes (`WithoutScenes` then
  `FirstBank`, tested only on the 4144-byte layout), the Scene import of a different preset into an occupied slot, and the pedal's own
  `WideSize` of a filled bank; do the first run with `backup_full` and an empty slot.
- **L4** (T2 + T1 review fix, 2026-12-30, uncommitted): **Review fix review-a5a254eadbfc9040.** R1-dialog-untrusted-text: new `SongText.Clean`
  (`Studio/Songs/SongLibrary.cs`): control, format (bidi override, zero-width) and line/paragraph separator characters become spaces, whitespace runs
  collapse, length capped at 60 with `…` (never splitting a surrogate pair). `load_song` and `load_setlist` run every songs-file text that reaches a dialog through it
  (title, artist, scene labels, preset name) plus the overwritten name read from the pedal. R4-001: the songs-file reader is now one helper (`ReadSongsFile`)
  whose every refusal ends with `No se escribió nada.`: it also catches `UnauthorizedAccessException` (unreadable file; before it escaped as an unhandled error without the closing),
  OS-rejected paths (`ArgumentException`, NUL) and `FileInfo` failures, and trims a trailing `.` of the OS message (no `..`).
  **S2 `load_setlist { songsFile, songs, firstSlot, scenes? }`** (34th gateway tool; the argument is `firstSlot`, a position or index, not a bank number):
  song *i* goes to slot `firstSlot + i`, each built exactly as `load_song` (the Scene-bank planning is now the shared `PlanSongScenes`, same call order). It runs through
  the library's multi-slot flow (`BankOperationAsync` -> `GuardedActionAsync`): ONE dialog (`GP-200 · Cargar setlist del agente`) listing every slot, the song and the name overwritten;
  `antes-<pos>.prst` + `antes-<pos>.gpscene` for every touched slot in the journal before anything is sent; per-slot readback (preset content and Scene content, `despues-<pos>.*`);
  `undo_last_write` through `UndoBankAsync` restores all slots (old banks back, created banks removed and checked). Changes to the shared flow: `BankOperationAsync` gets
  `title`, `precheck` (runs before the generic Custom-catalog refusal so the Scenes refusal offers `scenes: false`) and `incomplete` (a run that stopped half way becomes a
  `verificacion-fallida` readback problem); `BankState.Read` keeps every bank read, empty ones too (the fresh bank is built from the pedal's own empty one); a run of 3+ consecutive
  slots is named `01-A..15-D` in the journal folder (60 positions overflow the 255-byte folder name). Refusals send nothing (no journal, no dialog): empty/non-list/non-text `songs`,
  repeated song, unknown/ambiguous song (the `load_song` texts), invalid song (`Canción no válida: 02-The-Sound: AMP J-120 CL: Gain=150 outside 0..100.`), range past 64-D
  (`No caben 2 canciones desde 64-D: …`), song without scenes, scene memory over the pedal limit or an unowned scene word (both prefixed `«<file>» (<pos>): `), no Scenes firmware (`scenes: false` offered).
  Half-way failure: the run stops, `se detuvo en 02-C: <error>; escritas: 02-B; sin escribir: 02-C, 02-D`, journal `verificacion-fallida`, undo restores every slot of the range.
  **Agent mode: group `write`** (not `bank`): the tool creates content from a spec like `load_song`/`write_preset`; the `bank` group is for rearranging presets that already exist (swap/move), and the grant's
  slot ranges already have to cover every slot of the run (`ApproveAsync` gets all touched slots); any non-empty slot adds `Atención: se sobrescriben N presets: <pos> «<name>», …`, a warning, so it always shows the dialog.
  Docs: `app/Gateway/README.md`, `docs/mcp.md` (33 -> 34 tools), McpServerTests list.
  RED: `Studio.Tests/SongLibraryTests` (`SongText`) and the new `Gateway.Tests/LoadSetlistTests` (37) + 7 R1/R4 tests in `LoadSongTests` were written before the code; the implementation went in the same session, so RED was observed afterwards by
  mutation, each reverted: `load_setlist` unregistered -> 36 of 37 `LoadSetlistTests` failing; `SongText.Clean` returning the raw text -> 11 of 31 `SongLibraryTests` failing and 5 `LoadSongTests`/`LoadSetlistTests`;
  songs-file reader catching only `IOException` (the old code) -> 2 failing (unreadable file, invalid path); no overwrite warning -> 3 failing; `incomplete` ignored -> 2 failing (half-way failure); no range name -> 1 failing (60-song setlist).
  GREEN: Gateway.Tests 434/434 (exit 0; 37 new `LoadSetlistTests`, 7 new in `LoadSongTests`), `dotnet build Gateway -c Release` 0 warnings 0 errors, Studio.Tests 755/756: the one failure is `HistoryAreaTests.Journal_entries_are_parsed_from_entrada_json_newest_first_by_sequence`
  (another worker's untracked S6 work, not touched here); `SongLibraryTests` 31/31. Not verified on the real pedal: a multi-slot Scene import run (each slot is a separate Scene import transaction, the pedal switches presets while it reads/writes), the
  scene memory the pedal accepts across many presets, and the undo of a run that wrote Scenes into slots with old banks; do the first run with `backup_full` and 2-3 empty slots.
- **L5** (parent): follow-ups from reviews: load_setlist reports a failed slot as unwritten without rereading it (review-3f3649333e3812d7 R3-001/R4); History restore clears Scenes (no .gpscene restore).

- **L6** (T8 / S8a + L5 follow-up, 2026-12-30, uncommitted): **Drums per song.** The song spec takes an optional `drums: { pattern, bpm }`: `pattern` = one of the pedal's 100 stock
  names (new `tools/data/drum-patterns.json`, a copy of upstream `DeviceSettings.DrumPatterns`, shared with the C# port as an embedded resource; matched ignoring case and outer spaces) or its
  number 1-100 (the gateway's drum slot numbering), `bpm` = whole number 40-250 (the range of `SetDrum(2, …)`, `audition_drums`, the app's Settings) defaulting to the song's own `bpm`. Validated in
  JS (`tools/lib/song.mjs`: `resolveDrums`, `DRUM_PATTERNS`, `buildSong` returns `drums`) and C# (`Ai/Song/SongBuilder.cs`: `ResolveDrums`, `SongDrums`) with the same texts (`drums: pattern 101 outside 1..100`,
  `drums: bpm 39 outside 40..250`, `drums: unknown pattern "X" (a number 1-100 or a name such as "Pop 1")`, …), after blocks and scenes, before the SC10 estimate. Contract: 18 new vectors in `fixtures/ai/songs.json`
  (`expect.drums` when present), regenerated with `node tools/dev/make-contract.mjs songs` (new optional argument so `audio`/`drafts`/`prompts` are not rewritten; only `songs.json` changed). `01-Chocolate` carries
  `{ "pattern": "Pop 1" }` in `presets/songs/the-1975.json` (stock pattern 48, its own 100 BPM; the bank exposes names, the song's BPM was already in the spec; no pattern content invented). `.prst`, guide and AI drafts are unchanged
  (`--refine` drops `drums`). **Gateway:** `load_song` / `load_setlist` take `drums?` (default true). The drums are applied AFTER the preset (and, for a setlist, every slot) was verified, inside the same guarded flow
  (`GuardedWriteAsync` / `GuardedActionAsync` / `BankOperationAsync` got an optional `drums` stage; code in `Gateway/GatewayTools.SongDrums.cs`): the state is read with the first session (global drum record: pattern, tempo), one dialog line
  (`Batería: patrón 48 «Pop 1» a 100 BPM (ahora: patrón 1 «Classic Rock 1», 120 BPM)`), `antes-bateria.json` journaled before anything is sent, `DeviceSettings.SetDrum(0, pattern-1)` then `SetDrum(2, bpm)` through the settings service
  (it reads back and throws unless the pedal confirms), `despues-bateria.json`, result `drums {pattern, name, bpm, previousPattern, previousBpm, changed, verified}`. A drum change is a GLOBAL setting no slot grant covers, so it always shows the dialog
  (forced like a warning, even with an agent-mode `write` grant). Undo restores the previous pattern and tempo (`Batería (se restaura): …` in the undo dialog, warning if they moved since), for `load_song` (`UndoAsync`) and `load_setlist` (`UndoBankAsync`);
  drums that fail to verify after a verified preset leave the entry `verificacion-fallida` and undo restores both. A setlist applies only the FIRST song's drums (one drum state); later songs' drums are named in the dialog and ignored; a run that stops half way never applies them.
  Unreadable drum state refuses before anything is sent. **DLY Sync:** verified in code that nothing ties the drum tempo (global record 0x1002) to a delay's Sync, and the preset has its own patch tempo (`PresetDocument.Tempo`, record 2/92) that load_song does not touch; the 1975 specs use fixed ms (Sync OFF). So DLY Sync "following the tempo"
  is NOT implemented (not invented); it would need a decision (write the preset tempo, which changes the `.prst` bytes) and real-pedal evidence.
  **L5 follow-up (review-3f3649333e3812d7 R3-001/R4):** in `load_setlist` the slot whose write threw is reread best effort (preset, and Scene bank when the session reads Scenes) against the state it held before the run: `sin escribir` only if the reread proves it unchanged,
  else `estado desconocido: <pos> (la relectura difiere del estado anterior)`, and if the reread fails too `estado desconocido: <pos> (no se pudo releer: <error>)`; later slots stay `sin escribir` (or `ninguna`).
  Docs: `AGENTS.md` (spec `drums`, contract command, tests), `app/Gateway/README.md`, `docs/mcp.md`, `fixtures/ai/README.md`. Existing grant tests of `load_song`/`load_setlist` now pass `drums: false` (01-Chocolate carries drums, which force the dialog).
  RED: `tools/test/drums.test.mjs` failed to import (`DRUM_PATTERNS`/`resolveDrums` missing, 1 failing file) and, with the implementation partly in, 4 of 10 failed until the test helper was fixed (my `assert.throws(...).message` returns undefined); `Ai.Tests` failed to compile (`SongBuilder.ResolveDrums` missing);
  `Studio.Tests/SongLibraryTests` failed to compile (`SongBuild.Drums` missing) and then 1 failing (`SongException` expected, got `InvalidOperationException` from an int-backed `JsonNode`: fixed with `AsDouble`); `Gateway.Tests` 18 of 61 failing in the two touched classes
  (15 of the 20 new `SongDrumsTests` + 3 of the 4 new L5 tests in `LoadSetlistTests`; the 4th pins the unchanged-slot case that already held) before `GatewayTools.SongDrums.cs` and the flow changes existed.
  GREEN: `npm test` exit 0, 136/136 (10 new `drums`, 18 new contract vectors); `dotnet test Ai.Tests` exit 0, 78/78 (was 61: +17 vectors); `dotnet test Gateway.Tests` exit 0, 458/458 (was 434: +20 `SongDrumsTests`, +4 L5 in `LoadSetlistTests`);
  `dotnet test Studio.Tests` exit 0, 759/759 (+3 in `SongLibraryTests`); `dotnet build Gateway -c Release` exit 0, 0 warnings 0 errors. Never opened MIDI (fakes: `FakeSettings`/`FakeScenes` got `FailRead` / `FailAfterWriteAt`).
  Not verified on the real pedal: that `SetDrum(0, …)` + `SetDrum(2, …)` while a pattern plays leaves the pedal in the expected audible state, that the pedal keeps them across a power cycle, and the whole flow with a real preset write (do it with `backup_full` and an empty slot; `drums: false` skips it).
- **L7** (user, 2026-12-30): "podemos tener almacenado presets y drums y demas contenido de forma local para cuando conectemos el multiefectos sincronizarlo y enviarlos a la valeton"
- **L8** (user): "por usb el sonido no puede salir por la mac?" (answered: GP-200 Audio is a USB interface, 6 in / 4 out; needs a monitor app today).
- **L9** (user): "ok" (approves adding the in-app monitor).
- **L10** (T11 / S8d, 2026-12-30, uncommitted): **AI drum patterns and a library.** `presets/drums/*.json` (one pattern per file; `ai/` for drafts; `presets/drums/README.md` documents it): the file is the argument set of
  the gateway's `build_drum_pattern` (`name`, `meter`, `bars`, `bpm` hint, `steps` per instrument as a sixteenth grid, a list of steps or `{step, velocity}`) plus `genre` tags (1-5 lowercase kebab tags), `source` (`ai-draft` | `user`),
  optional `description` / `request` / `provider` / `model` and `format: 1`. Validated by `tools/lib/drums.mjs` (`checkDrumPattern`: ranges, instrument names, grid characters, at most four instruments per step, the Drum Live 400-byte limit
  computed as 2 per hit + 2 per distinct step after the first + 6) and mirrored by `app/Ai/Drums/DrumLibrary.cs` with the same texts; 74 vectors in `fixtures/ai/drums.json` (`make-contract.mjs drums` regenerates only that file; the audio
  measurement now only runs when asked for). Four starter patterns (`rock-8ths`, `four-on-the-floor`, `ballad-6-8`, `funk-16ths`) written by the assistant, marked `ai-draft` (not checked by ear).
  **`node tools/suggest-drums.mjs "<song - artist>|<genre>" [--bpm N] [--meter 4/4] [--bars N] [--provider …] [--model …] [--response <file>] [--out <file>]`**: same rules as `suggest.mjs` (providers/defaults now shared in
  `tools/lib/ai.mjs`, which `suggest.mjs` imports; keys only from the environment, `GP200_AI_ENDPOINT` localhost only, 3 attempts with the validator error sent back, `--provider prompt` prints prompt + schema with no network, `wx` write that never
  overwrites, existing `--out` refused before any request). Strict schema `{ name, description, meter, bars, bpm, genre, tracks: [{ instrument (enum), grid }] }`; `--meter`/`--bars` are enforced, `--bpm` replaces the model's hint;
  default output `presets/drums/ai/<slug>.json`. **Gateway (35th tool):** `list_drum_library { folder? }` (read-only, no pedal, no grant; default `presets/drums` relative to the gateway's cwd, inside the home, links neither followed nor listed;
  invalid files go to `invalid` with the validator text) and an optional `drumsFile` on `build_drum_pattern` / `audition_drums` / `save_drum_pattern` (`GatewayTools.DrumLibrary.cs`): the file is read once from inside the home, validated by `app/Ai`
  `DrumLibrary` and built with the grid's own encoder, so the existing guarded flows are untouched (build: no pedal; audition: RAM only, no approval, `drums_revert`; save: journal `antes/nuevo/despues.gpdrums`, dialog, readback, undo).
  Exactly one of `patternFile`/`drumsFile` for audition and save; `drumsFile` with `name`/`steps`/`meter`/`bars` is refused; the library's bpm is only a hint (audition changes the tempo only when `bpm` is passed).
  Docs: `AGENTS.md`, `app/Gateway/README.md`, `docs/mcp.md` (34 -> 35 tools), `fixtures/ai/README.md`, `presets/drums/README.md`, McpServerTests list.
  RED: `drums.mjs` missing (3 test files failing to import, `ERR_MODULE_NOT_FOUND`); `Ai.Tests` failed to compile (`Gp200.Ai.Drums` missing); the gateway tests were written before the code but their first run was blocked by another worker's Studio compile error
  (`PracticeSong.BeatsPerBar` CS0102), so RED was observed afterwards by mutation (tool unregistered -> 5 of 24 failing: the four tests that call `list_drum_library` and the tool-list test; the `drumsFile` tests pass because the argument is not tied to the registration). GREEN: `npm test` exit 0, 309/309 (was 136: +74 contract
  vectors, +71 `drums-library`, +28 `suggest-drums`; `suggest` 27/27 unchanged after moving the providers); `dotnet test Ai.Tests` exit 0, 156/156 (was 78); `dotnet test Gateway.Tests` exit 0, 477/477; `dotnet build Gateway -c Release` exit 0, 0 warnings 0 errors.
  Never opened MIDI, no real network call or key. Not verified on the real pedal: auditioning and saving a library pattern (same code path as a built `.gpdrum`, covered with fakes only).
- **L11** (real pedal, 2026-12-30, agent mode on): reads OK (read_preset 01-A, inventory with 32 NAM slots,
  list_drum_library). Backup `agente/2026-12-30 22-32-03`. write_scene B/C/D on 01-A verified, journal Approval
  "aprobado por permiso" (000038-000040). create_scenes 01-B (grant) 0->8 scenes, undo (dialog) -> 0 scenes, verified
  (000041/000042: R4-001 confirmed on hardware). set_block_resource 01-B CAB -> USER IR 01 verified + undo OK
  (000043/000044); read_preset then showed model "User IR" with no IR number/name (defect vs S1). set_block_model 01-B
  AMP J-120 CL -> UK 800 verified + undo OK (000045/000046). load_song 01-Chocolate -> 01-B FAILED on the pedal:
  "Scene identity/order does not match the native preset." Nothing changed (01-B still 75 The Sound, 0 scenes, drums
  Classic Rock 1 / 120 BPM; journal 000047). Cause: the scene bank is seeded from the slot's old bank, whose per-block
  identity keys belong to the old preset's models.
- **L12** (T1/T2 fix for L11 + read_preset resource defect, 2026-12-30, worker, uncommitted): **`load_song` / `load_setlist` now write in two phases inside the same guarded
  operation and the single approval.** Cause (L11): the bank was seeded from the slot's PREVIOUS bank (`CreateFresh(old, …)`), so its identity keys and ownership masks belong to the old preset's
  models and `Mx42PresetBundle.Validate` (run by the Scene import before anything is sent) rejects it. Phase 1: the preset is written plainly (`ReplaceManyAsync`) and read back (`SameContent`; a
  difference is a `Mismatch` and no Scene is sent). Phase 2: the bank the pedal now reports for the slot (`ReadScenes`, with the new models) is the seed of `CreateFirst` exactly like `create_scenes`
  (`SeedSongScenes`, `Gateway/GatewayTools.Songs.cs`), scenes A-D go through `PlanScene` like `write_scene` on the pedal's real masks, the bank is imported (`Scenes.WriteAsync`) and the existing readback verifies preset
  and bank; then the drums as before. The dialog's scene lines, size and refusals are still a PREVIEW from the old bank (`CreateFresh`, `PlanSongScenes`): the masks the pedal reports after the write decide, so a preview can
  differ from phase 2 (reported as below, never as success). `GuardedWriteAsync` got `WritePlan.SceneSeed` (a `banked` flag replaces `SceneOnly is null` in the scene-handling branches); the journal still keeps
  `antes.prst` + `antes.gpscene` (previous bank, if any) and writes `nuevo.gpscene` just before the import, so `undo_last_write` restores the previous preset and previous bank (or removes the bank and checks it is gone, as for
  `create_scenes`). **Phase 2 failure** (read, seed, a scene word the pedal's Scenes do not own, memory, import): `En 02-B: preset escrito, escenas no: <reason>. …undo_last_write restaura el estado anterior.`, journal `verificacion-fallida`
  (`Mismatch`), the refusal's own "No se escribió nada." is stripped (false by then). **`load_setlist`:** per slot the same two phases inside `BankOperationAsync`'s write step; a slot whose Scenes fail after its preset was written stops the
  run with `se detuvo en 02-C: preset escrito, escenas no: <reason>; escritas: 02-B; sin escribir: 02-D; preset escrito sin escenas: 02-C` (its preset is still checked by the readback, without Scenes); a failure of the plain write keeps the
  L5 logic (`sin escribir` only if the reread proves it unchanged, else `estado desconocido`). Undo restores every slot.
  **`read_preset` resources:** the block's resource is now identified by `ResourceOf(catalog, module, code)`: the native code (`0x0a100000 + n`, `0x0f000000 + n`, `0xea0b0000 | (k-1)`, as before) or, on the Custom catalog, the
  family/ordinal identity the catalog resolves the model name with (so a universal wire code `0xe9 | family << 16 | ordinal` in any block also gives `userIr` family 5 ordinals 70-89, `snapTone` family 3 ordinals 71-75 / family 2 ordinals 38-42, `nam`
  family 11). Hypothesis, not proven on hardware: the code the pedal reported for the IR was not the native one (the catalog named it "User IR" and no key was emitted, which the native-only match cannot do for `0x0a1000xx`); the code
  printed by that read was not kept. **Fakes:** `FakeScenes` now reproduces the hardware rule: every bank carries identity keys (the model codes of the preset it was seeded from; `CreateFirst`/`CreateFresh`/`Rebase`/`WithScene` inherit the
  seed bank's, the pedal reports the stored preset's), and `WriteAsync` throws `Scene identity/order does not match the native preset.` when they differ from the models of `bank.Stored` (counter `Rejected`); new hooks `FakeScenes.OnWrite`,
  `FakeBank.FailWriteAt/FailAfterWriteAt` (a plain write of one slot failing before/after the pedal stored it). Docs: `app/Gateway/README.md` (rows `read_preset`, `load_song`, `load_setlist`) and the tool descriptions.
  RED (observed with the production files `GatewayTools.cs`, `GatewayTools.Songs.cs`, `GatewayTools.Presets.cs` temporarily set aside with `git stash push -- <those three>` and restored with `git stash pop`; tests and fakes new): `dotnet test Gateway.Tests`
  exit 1, `Failed: 62, Passed: 429, Total: 491`; 46 of the 62 carry the hardware text `Scene identity/order does not match the native preset.` (every `load_song`/`load_setlist` success path onto a slot whose old models differ, i.e. the L11 failure), the other 16 are the
  tests of the new contract (phase 2 text and states, plain-write readback before any Scene, `read_preset` with universal codes). GREEN: `dotnet test Gateway.Tests` exit 0, 491/491 (baseline 477: +14 test cases = 4 `LoadSongTests`, 2 `LoadSetlistTests`, 8 `ReadPresetTests` cases; 6 existing `LoadSetlistTests` and 1 `LoadSongTests` rewritten for the two-phase call sequence and the new failure texts); `dotnet test Studio.Tests` exit 0, 1012/1012; `dotnet build Gateway -c Release` exit 0, 0 warnings 0 errors. Never opened MIDI (fakes only).
  Not verified on the real pedal: phase 2 itself (`ReadScenes` after the plain write, `CreateFirst` over that bank, the import of a bank with Scenes A-D; each primitive was proven separately: plain write, `create_scenes`, `write_scene`), that the
  pedal's masks after the write let scenes A-D of every song through (the preview used the old preset's masks), and which code a user IR really has in a read preset. A second candidate for the L11 message that this fix also removes: the Scene import's
  `Validate` also compares the slot index of the BASE/LIVE presets with the snapshot's, and a built `.prst` carries the template's index, not the slot's; phase 2 now builds the bundle from the preset READ from the slot. Do the first run on an empty slot with `backup_full`.
- **L13** (real pedal, after 0d144b4, agent mode on): load_song 01-Chocolate -> 01-B verified: 8 scenes, A MOD off /
  DLY Mix 8, B DST on, D VOL 95, drums Pop 1 100 BPM (journal 000048); undo verified back to 75 The Sound, 0 scenes,
  Classic Rock 1 120 BPM. load_setlist [01-Chocolate, 03-Robbers] at 01-B: both slots 8 scenes, drums Pop 1 (000050);
  undo verified both slots and drums back. read_preset now shows CAB `userIr {slot 1, name "MATCH2x12 G12M"}` (code
  0x0a100000, native code: the old miss was in the mapping, not a universal code); set/undo verified.
- **L14** (2026-12-31): user "integra la rama": gate on the exact tree (npm 309/309, presets rebuild unchanged, Core 26, Ai 156, Gateway 492, Studio 1085, Studio/Gateway/Screenshots builds 0 errors) then `git merge --no-ff feat/studio-ai-area` into develop = fe3e0b2 (local, no remote; main untouched).
- **L12** (parent, 2027-01-01): ODD cleanup found the app action of T1/T2 never built (MCP only); user: "Ataca todos lo pendientes uno detrás del otro".
- **L15** (T15 / S11, 2027-01-01, worker, uncommitted): **"Cargar canción…" and "Cargar setlist…" in GP200 Studio** (the app action of T1/T2; the MCP tools stay as they are). Same two-phase logic as the gateway
  (`GatewayTools.Songs.cs`, `GuardedWriteAsync` SceneSeed phase 2, `WriteBankAsync`/`NeedsNamePersist`, `GatewayTools.SongDrums.cs`), written once more over the app's own primitives, no protocol code:
  `Studio/Device/SongWriter.cs` (+ `.Types`, `.Scenes`, `.Device`), UI-free, behind two seams (`ISongDevice`: `BankPedal` -> upstream `BankService` for the plain write, `Mx42PresetTransactions` export / import for the bank,
  `SceneNamePersistence` for 0.8.5 names, upstream `DeviceSettings` for the drums; `ISongWriterHost`: connection, busy, the ONE confirmation, the full backup). Order: the songs file alone decides what it can (unknown / ambiguous / repeated
  song, range past 64-D, invalid spec with the build text, no scenes) without reading the pedal; then the pedal is read (slot names, old banks, drum state) and its refusals raised (no Custom/MX42 match, no Chain for a Dual Chain song,
  no Scenes firmware with the «Escenas» switch as the way out, a scene word the pedal's Scenes do not own, scene memory > 380, unreadable drums); ONE themed confirmation (slots, songs, overwritten names, scenes, drums, Dual Chain paths,
  what the write does not do, the backup rule); a setlist then takes a full backup (`SyncBackup.RunAsync` = `FullBackup.WriteAllAsync`; failure or no folder = nothing written); the slots are reread (a change while the dialog was open
  refuses) and the 0.8.5 names step is checked once; per slot, phase 1 = plain write + readback (`SongReadback` = the gateway's `PresetValidator.SameContent` rule), phase 2 = the bank the pedal reports NOW seeds
  `FirstBank`, scenes A-D (+ Dual Chain blend / align / inverted on VOL words 13/14, + 0.8.5 names when the label is one of the 31) are filled, imported, names persisted only when they change, preset and bank read back; then the first
  song's drums (never after a run that stopped). A failure stops the run; `Stopped` says which slots were written, unwritten or unknown (a plain write that threw is "unwritten" only when a reread proves the slot unchanged). Reported as
  "not applied" instead of done: the live pan of a Dual Chain song (no app path for it), the later songs' drums of a setlist, scene names that are not one of the 31. UI: `SongLoadDialog` (songs file box defaulting to
  `presets/songs/the-1975.json` found by `SongsFileLocator`, picker, song list or ordered setlist list with Añadir/Quitar/Subir/Bajar, first slot, scenes / drums switches), `EditorWindow.Songs.cs` (`liveBusy` while it runs like the scene scan,
  progress in the status line, `LibraryDialogs.ConfirmListAsync` / `InfoAsync` for the confirmation and the result), two buttons `LibraryLoadSong` / `LibraryLoadSetlist` under the search row of the library's pedal list
  (disabled offline with the tooltip "Conecta la GP-200 para cargar canciones."). **Deviation from the brief:** the entries are NOT in the header "…" menu: `ShellLayoutTests.cs:153` (outside this task's surfaces) pins its seven rows
  (`HeaderPolishTests` too); adding them there is one line in `EditorWindow.BuildHeader` (`LoadSongAsync` / `LoadSetlistAsync` are `internal` and ready) plus those two tests. Strings: `MacText.Songs.cs` (ES -> EN, covered by `LanguageTests`).
  `SongLibraryTests` now expects the 15 songs of `the-1975.json` (it said 12).
  RED: `SongWriterTests` (35) written first against a skeleton whose `RunAsync` / `Describe` threw `NotImplementedException`: `dotnet test Studio.Tests --filter SongWriterTests` exit 1, `Failed: 35, Passed: 0`. Then mutations of the implementation, each reverted:
  names persisted on every bank -> 1 failing; no backup for setlists -> 2; drums applied after a stopped run -> 2; bank seeded from the preview instead of the post-write reread -> 20 (the fake refuses a bank nobody read after the plain write, like the firmware).
  GREEN: `dotnet test Studio.Tests` exit 0, 1407/1407 (35 `SongWriterTests`, 19 `LoadSongUiTests`, +3 `LibraryPanelTests`, `SongLibraryTests` 12 -> 15 songs); `dotnet build Studio` exit 0, 0 warnings 0 errors. Not run: Gateway / Ai / Core tests and
  `dotnet build Gateway` (another worker owns those surfaces and was editing them). Never opened MIDI (fakes only).
  Not verified on the real pedal: the whole flow (`Mx42PresetTransactions` export / import while the app holds its live session, the preview export of every slot before the confirmation, the names step on 0.8.5, `SetDrum` after a
  setlist); do the first run from the app with a full backup and 2-3 empty slots. Known gap: the scene-planning code (`SongScenePlanner`) duplicates the gateway's `PlanScene` / `FillSongScenes` on purpose (the Studio cannot reference the
  Gateway); moving the gateway onto the Studio planner is a follow-up.
