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
| T2 | S2 | worker, after T1 | pending | |
| T3 | S3 | worker | done | fe86bab |
| T4 | S4 | needs real-pedal evidence first | blocked | |
| T5 | S5 | worker | pending | |
| T6 | S6 | worker | pending | |
| T7 | S7 | worker | pending | |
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
