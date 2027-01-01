# Concert mode

Plan a concert as an ordered list of existing songs (each with its preset and scenes), load it into the pedal in one
guarded write, and play it from the app's Live view. Builds on song specs, `load_setlist` and the app song writer (S11 of
`roadmap-songs-live.md`).

## Specs

- **S1** User need (L1): "programar el uso de unos presets y escenas para un concierto y registramos unas canciones con sus
  presets y escenas específicas". No PDF or print export (L2: "No necesitamos pdf ni nada de eso").
- **S2** Concert file (approved design, L3/L4): `presets/concerts/<name>.json`:
  `{ "name", "songs": [ { "songsFile", "song", "slot"?, "notes"?, "sections"?: [ { "label", "scene" } ] } ], "firstSlot"? }`.
  Each entry points to a song in a songs file (no duplicated preset data). `slot` is the pedal position (e.g. "10-A" or
  0-255); missing slots are assigned consecutively from `firstSlot` (required when any slot is missing). `sections` is the
  concert's scene order for that song (scene A-D or BASE); when absent the song's own scenes/sections are used. `notes` is
  stage text. Validated by `tools/lib/concert.mjs` and a C# mirror with the same error texts and shared golden vectors
  (`fixtures/ai/concerts.json`): name 1-64 chars, 1-100 songs, no repeated slot, slot in range, song exists in its file,
  section scene exists in that song, notes <= 500 chars, songsFile inside the repo `presets/songs/`.
- **S3** Load a concert (approved design): MCP `list_concerts`, `read_concert`, `load_concert` (writes every song to its
  slot with the guarded setlist write: full backup, one approval listing slots/songs/overwritten names, journal, undo,
  stop on failure) and in the app "Cargar concierto…" with the same rules (reuse the app song writer).
- **S4** "Conciertos" area (approved design): create, rename, delete a concert; add songs from the library; reorder by
  dragging; edit slot, notes and section order per song; save to `presets/concerts/`. Works offline.
- **S5** Show mode in "En vivo" (approved design): pick a concert; big current song with slot and BPM, current and next
  section/scene, notes, next song, "canción N de M". "Siguiente sección" changes the scene, "Siguiente canción" selects the
  next song's preset (same path as clicking a preset; never writes), back and jump to any song, keyboard shortcuts.
  On opening it reads the pedal's slot names and warns when a slot does not hold the expected song
  (e.g. "10-B no tiene 75 Chocolate: ¿cargar el concierto?").
- **S6** Optional, later: advance from a pedal footswitch (investigate first).

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S2 | worker (format + JS/C# validation + vectors + example concert) | in progress | |
| T2 | S3 | worker (gateway tools + app action) | pending | |
| T3 | S4 | worker (Studio area) | pending | |
| T4 | S5 | worker (Live show mode) | pending | |
| T5 | S6 | investigation | pending | |

## Log

- **L1** (user, 2027-01-01): "Que pasa si queremos programar el uso de unos presets y escenas para un concierto y
  registramos unas canciones con sus presets y escenas específicas. Es posible tener eso?"
- **L2** (user): "Revisa como hacer algo así y donde estaría? Que falta para completarlo? No necesitamos pdf ni nada de eso"
- **L3** (user): "Pero dime como sería eso y que parte tendría" — parent explained the flow (build at home, load before the
  show, play in Live) and pieces 1-5 (S2-S6).
- **L4** (user): "Ok empieza" — approval of the design; branch `feat/concert-mode` from `develop`.
