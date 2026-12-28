# Song integration: presets repo + macOS editor

Connects the song preset generator (this repo) to the Goaltoday 0.8.4 engine ported in `editor-macos/`.
Branch `feat/song-integration` (stacked on `feat/the-1975-presets`); editor work goes on `editor-macos` `feat/macos-port`. Workers read until `## Log`.

## Specs

- **S1** Goal (user): "que funcionalidad adicional podemos integrar para aprovechar todo lo nuevo que tenemos ahora". Selected: "Cargar canción + escenas al pedal", "Setlists por banco", "Modo en vivo con CC80", "Validar DSP y memoria de escenas".
- **S2** Load song + scenes (accepted description): "Del JSON de canciones al pedal en un clic, con BASE y escenas A-D creadas automáticamente."
- **S3** Setlists (accepted description): "Ordena un repertorio en bancos consecutivos con respaldo previo de los slots."
- **S4** Live mode (accepted description): "Vista de escenario con botones A-H y la guía de cada canción; también desde un controlador MIDI."
- **S5** Validation (accepted description): "Avisa antes de cargar si un preset o sus escenas no caben."
- **S6** Order (user): "Ya, en paralelo". Accepted meaning: "Empiezo con lo que no toca el pedal (escenas estructuradas en el JSON, validación de DSP) mientras haces la prueba." Anything that writes to the pedal waits for the hardware check of the port (editor-macos S5).
- **S7** Constraints carried over: scenes only document what research supports (no invented song sections); Goaltoday upstream files stay untouched, new editor features live in our own module; backups before any pedal write.

## Tasks

| ID | Specs | Task | Route | Commit |
| --- | --- | --- | --- | --- |
| T1 | S2 S5 S7 | Structured scenes in `songs/*.json` (per-scene block/param changes relative to BASE), validated against the preset chain; README still renders the human text | inline/worker | |
| T2 | S5 | Generator validation: DSP load and scene-memory fit from Goaltoday data (pending exploration) | pending explore | |
| T3 | S2 S7 | Offline `.gpscene` output (BASE + A-D) from a song, using Goaltoday's scene file format; no pedal write | pending explore | |
| T4 | S2 S6 | Editor (Mac): load song -> preset + scenes to a chosen slot, with backup (after hardware check) | blocked | |
| T5 | S3 S6 | Editor (Mac): setlist -> consecutive banks, backup of overwritten slots (after hardware check) | blocked | |
| T6 | S4 S6 | Editor (Mac): live/stage view, A-H via CC80, song guide (after hardware check) | blocked | |

## Log

- **L1** (user, original request): "que funcionalidad adicional podemos integrar para aprovechar todo lo nuevo que tenemos ahora"
- **L2** (user answers, 2026-12-28): functions = all four options; order = "Ya, en paralelo".
- **L3** (context): Goaltoday 0.8.4 editor already handles 8 scenes, CC80 recall, offline Scene files (LocalSceneFile, since editor 0.8.2), FX Lab, NAM. Port state: editor-macos odd/tasks/macos-port.md L19 (review approved, hardware S5 pending).
