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

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1 | worker (MCP tool + app action) | core + MCP tool done, app action pending | |
| T2 | S2 | worker, after T1 | MCP tool `load_setlist` done (uncommitted); app action pending | |
| T3 | S3 | worker | done | fe86bab |
| T4 | S4 | needs real-pedal evidence first | blocked | |
| T5 | S5 | worker (History area, Diario A/B) | done | feat(studio) history |
| T6 | S6 | worker (History area, Respaldos) | done | feat(studio) history |
| T7 | S7 | worker | done | 8ebd401 |
| T8 | S8a | worker, after T1 | pending | |
| T9 | S8b | worker, after T8 and T3 | pending | |
| T10 | S8c | worker | done | ddadb03 |
| T11 | S8d | worker | pending | |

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
