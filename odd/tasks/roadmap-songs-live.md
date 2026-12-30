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
| T1 | S1 | worker (MCP tool + app action) | in progress | |
| T2 | S2 | worker, after T1 | pending | |
| T3 | S3 | worker | pending | |
| T4 | S4 | needs real-pedal evidence first | blocked | |
| T5 | S5 | worker | pending | |
| T6 | S6 | worker | pending | |
| T7 | S7 | worker | pending | |
| T8 | S8a | worker, after T1 | pending | |
| T9 | S8b | worker, after T8 and T3 | pending | |
| T10 | S8c | worker | pending | |
| T11 | S8d | worker | pending | |

## Log

- **L1** (user, 2026-12-30): "Que más hay pendiente por desarrollo? Oqe me sugieres para agregar como funcionalidad"
- **L2** (user): "Todas son excelentes para hacer, tomamos todas y para drums qué podemos hacer?" (all six suggestions
  plus the pending cleanups are approved).
- **L3** (user choice to "¿Qué funcionalidades de batería agregamos?"): Batería por canción, Modo práctica, Editor de pasos (grid), Patrones por IA y biblioteca.
