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
- **S6** Advance from the pedal's footswitches (L7/L8, option A "el show sigue al pedal"): while the Live concert show is open
  and the pedal connected, the show follows what the app already observes: the active slot equal to a concert song's slot moves
  the show to that song (the next matching one after the current when a song repeats); the active scene moves to the section of
  the current song with that scene (the next matching one after the current section). Read-only: never sends a slot or scene
  because of a follow. Scene status polled about every 0.5 s while the show is open. The "Conciertos" area warns when the concert
  slots are not consecutive ("Patch + no recorrerá el concierto en orden: …").
- **S7** Pedal presets in a concert (L9/L10): an entry may be `{ "pedalSlot": "45-B", "slot"?, "notes"?, "sections"? }` instead of
  `songsFile` + `song`: "usa el preset que está en 45-B". Loading the concert copies that preset WITH its scene bank and 0.8.5 scene
  names to the entry's slot in the concert block (list order, consecutive by default), under the same guarded write (full backup, one
  approval naming source -> target, journal, undo, stop on failure); the originals are never modified. `pedalSlot` equal to the target
  slot means "use it in place" (nothing written for it). Sections of such an entry are checked against the copied bank at load time
  (a scene the preset lacks refuses before anything is sent). The file validation checks the slot syntax/range, no target slot
  repeated, and that a source slot is not also a target of an EARLIER entry (it would already be overwritten). The Conciertos area
  offers "Añadir preset de la GP-200" (pick from the connected pedal's slot names; typing a position works offline). The show uses
  the preset name read from the pedal as title.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S2 | worker (format + JS/C# validation + vectors + example concert) | done | 6ad51bf |
| T2 | S3 | worker (gateway tools + app action) | done (gateway 461f132; app in the load commit) | |
| T3 | S4 | worker (Studio area) | done | |
| T4 | S5 | worker (Live show mode) | done | |
| T5 | S6 | investigation (6f36f9c) + worker | done | b77b67e |
| T6 | S7 | worker: format JS/C#/vectors | done | 75461cd |
| T7 | S7 | worker: gateway load_concert copy | done | bd3e608 |
| T8 | S7 | worker: app load copy + area + show | done | (app commit) |

## Log

- **L1** (user, 2027-01-01): "Que pasa si queremos programar el uso de unos presets y escenas para un concierto y
  registramos unas canciones con sus presets y escenas específicas. Es posible tener eso?"
- **L2** (user): "Revisa como hacer algo así y donde estaría? Que falta para completarlo? No necesitamos pdf ni nada de eso"
- **L3** (user): "Pero dime como sería eso y que parte tendría" — parent explained the flow (build at home, load before the
  show, play in Live) and pieces 1-5 (S2-S6).
- **L4** (user): "Ok empieza" — approval of the design; branch `feat/concert-mode` from `develop`.
- **L5** (worker, 2027-01-01): T1 implemented (S2), not committed. Files: `tools/lib/concert.mjs` (`resolveConcert`, `loadConcertFile`,
  `parseSlot`, `positionLabel`), `app/Ai/Concert/ConcertFile.cs` (mirror, same error texts), `fixtures/ai/concerts.json` (85 vectors from
  `node tools/dev/make-contract.mjs concerts`, which regenerates only that file), `tools/test/concert.test.mjs`,
  `app/Ai.Tests/ConcertContractTests.cs`, contract loops in `tools/test/contract.test.mjs`, `presets/concerts/README.md` and
  `presets/concerts/example.json` (5 The 1975 songs from bank 20: sections and notes on `01-Chocolate`, Dual Chain `14-` and `15-`), docs in
  `AGENTS.md` and `fixtures/ai/README.md`. RED: `node --test tools/test/concert.test.mjs` failed on the missing `tools/lib/concert.mjs`
  and `dotnet test Ai.Tests` on the missing `Gp200.Ai.Concert` namespace; GREEN: `npm test` 525/525 (exit 0), `dotnet test Ai.Tests` 320/320
  (exit 0). Decisions for review: slots follow the gateway (`"01-A"` = index 0, bank 1-based, so `"10-A"` = 36); missing slots are handed out
  by a cursor from `firstSlot` that explicit slots do not move; `song` is found by `file`, then patch `name`, then `song` title (as
  `SongsFile.Find`); `songsFile` is a repo-relative `presets/songs/*.json` path (checked lexically, and on disk by real path so a symlink cannot
  leave the folder); a concert does not build its songs; default sections are the song's scenes A-H with their labels, or one `BASE` section.
- **L6** (parent): T2 load_concert + app LoadConcertAsync (Gateway 643/643), T4 show mode (36 tests), T3 Conciertos area (rail now 15
  areas; 4 rail test files adjusted for the extra area with parent approval). Full Studio.Tests 1529/1529, build 0 warnings. Not yet on
  the real pedal.
- **L7** (parent, T5 investigation, user: "Vamos con el 2 investiga"): no unsolicited pedal->app channel today (CoreMIDI input
  opened only inside `Exchange`, `app/Editor/Source/Transport/CoreMidiBackend.cs:143`); the app polls the active preset
  (`EditorWindow.cs` ~1783, 500 ms idle / 150 ms after activity, `DevicePollSchedule`) and the active scene (`SceneToolbar`, on slot
  change or every 2 s). Footswitch actions include Patch +/-, Patch A-D, Bank +/-, scene actions and MIDI
  (`DeviceSettings.cs:34`). Valeton manual: a MIDI control mode (FS 7+8) makes each footswitch send up to 3 CC/PC messages on a
  configurable USB/DIN output channel, but it takes the footswitches away from presets/scenes. Options: A "follow the pedal" via the
  existing polls (read-only; the show moves when the observed slot/scene matches a concert song/section; concert slots should be
  consecutive so Patch + walks the set); B listen to MIDI-mode CC on a persistent input port (needs real-pedal proof and loses scene
  footswitches). Recommended: A.
- **L8** (user): chose "A: el show sigue al pedal".
- **L9** (user): "Ojo pero allí me estas indicando un orden que va en secuencia y si el preset esta lejos digamos 01a 99b 88c 23b";
  then "Sin depender de algo externo como podemos solucionarlo y como tenías planeado hacerlo sin este cambio".
- **L10** (user): approved "usa el preset de 45-B" entries copied with their scenes into the concert block ("Sí, agrégalo").
- **L11** (parent): T6-T8 done with fakes (npm 568, Ai 360, Gateway 672, Studio 1590); bank rebuild on the target slot not yet proven on the real pedal.
