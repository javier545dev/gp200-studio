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
- **S8** Second request (user): "podemos aprovechar alguna caracteristica para desarrollar una funcionalidad buena e util. ademas de poder manejar mejor el pedal desde el editor". Selected all four:
  - "Del pedal al repo (versionar sonidos)": "Lee presets y escenas del pedal y los guarda como JSON de canción, con diffs legibles y respaldo."
  - "Comparar A/B en vivo": "Alterna con una tecla entre el preset original y el editado mientras ajustas."
  - "Macros y mapeo MIDI/teclado": "Una perilla que mueve varios parámetros, más atajos y asignación de un controlador MIDI."
  - "Tempo y práctica por canción": "Fija el BPM de la canción al cargarla y arranca batería y escena para ensayar cada sección."
- **S9** Third request (user): "creo que podemos tambien agregar un apartado para generar preset a partir de una cancion usando ia como lo hace una web que propusiste". Provider (user): "debe ser ambas o incluso gemini ya que es el mejor para analisis de audio y video, pero si consideras algun otro correcto lo ponemos". Where (user): "Ambos, terminal primero".
- **S7** Constraints carried over: scenes only document what research supports (no invented song sections); Goaltoday upstream files stay untouched, new editor features live in our own module; backups before any pedal write.

## Tasks

| ID | Specs | Task | Route | Commit |
| --- | --- | --- | --- | --- |
| T1 | S2 S5 S7 | Structured scenes in `songs/*.json` (per-scene block/param changes relative to BASE), validated against the preset chain; README still renders the human text | inline | e637800 |
| T2 | S5 | Scene-memory fit: port Goaltoday `Sc10Capacity.Estimate` (380-byte budget, 4 scenes) and `WideSize` (8 scenes) to the generator. DSP load cannot be computed: no per-effect DSP data exists (L5) | inline | 78f443d |
| T3 | S2 S7 | Offline scene bundle: needs a snapshot captured from the pedal as a template (L5); move after the hardware check | blocked | |
| T4 | S2 S6 | Editor (Mac): load song -> preset + scenes to a chosen slot, with backup (after hardware check) | blocked | |
| T5 | S3 S6 | Editor (Mac): setlist -> consecutive banks, backup of overwritten slots (after hardware check) | blocked | |
| T6 | S4 S6 | Editor (Mac): live/stage view, A-H via CC80, song guide (after hardware check) | blocked | |
| T7 | S8 | Pedal -> repo, offline part: `tools/import.mjs` turns .prst files into song JSON blocks (inverse of build, round-trip byte-identical) | inline | 23497d4 |
| T8 | S8 | Pedal -> repo, device part: editor reads the active preset/bank and scenes and exports song JSON (after hardware check) | blocked | |
| T9 | S8 | Editor A/B compare of original vs edited live preset (after hardware check) | blocked | |
| T10 | S8 | Editor macros (one control -> several params with ranges) + keyboard shortcuts + MIDI controller mapping (after hardware check) | blocked | |
| T11 | S8 | Song tempo on load + practice mode (drums + scene per section) (after hardware check) | blocked | |
| T12 | S9 S5 S7 | `tools/suggest.mjs`: AI draft of a song spec (providers: gemini with optional audio/YouTube analysis, claude, openai, prompt-only), validated by the build catalog checks, marked as AI draft | inline | |
| T13 | S9 | Mac editor panel that uses T12 (after hardware check) | blocked | |

## Log

- **L1** (user, original request): "que funcionalidad adicional podemos integrar para aprovechar todo lo nuevo que tenemos ahora"
- **L2** (user answers, 2026-12-28): functions = all four options; order = "Ya, en paralelo".
- **L3** (context): Goaltoday 0.8.4 editor already handles 8 scenes, CC80 recall, offline Scene files (LocalSceneFile, since editor 0.8.2), FX Lab, NAM. Port state: editor-macos odd/tasks/macos-port.md L19 (review approved, hardware S5 pending).
- **L4** (T1, e637800): Every scene is now {label, changes} with absolute values; "+10 over base" became BASE+10 (VOL 85->95, 80->90). The build checks unknown block, unknown param, out-of-range value, empty changes, unknown field and text-only scenes, and on failure it exits 1 with an exact message and writes nothing. RED: 7 failing tests observed first. GREEN: node --test 26/26. The 12 .prst files and the README are byte-identical (sha of presets/the-1975/*). Worker route gentle-ai-worker failed before editing ("model 'gpt-5.6-terra' not supported with a ChatGPT account", agent file ~/.pi/agent/agents/gentle-ai-worker.md), so T1 was done inline.
- **L5** (explore, editor 0.8.4): No DSP cost/load data exists in Editor/Data or Source, and the pedal's live DSP % is never read. So S5 "DSP" is only achievable by measuring on the pedal or curating a table by hand. Scene memory: `Sc10Capacity.Estimate(preset, 4 scenes)` is an estimate (base 74 B; runs of equal words cost 2 B; small integer literals 0..200 cost 1 B; raw floats 5 B) against 380; `WideSize` handles 8 scenes. Scenes are addressed per (module, slot) as float words, 60 B per block = the 15 f32 of the .prst block. Offline scene files are JSON envelopes (`gp200-mx42-scene-preset/v1`) holding a 4144/6800-byte MBS1/MBS2 snapshot; `LocalSceneFile.Export` only rewrites an existing file, and no seam builds one from a .prst plus changes. Not read: Protocol/*.zip and Mx42SceneUsb transport.
- **L6** (T2, 78f443d): `tools/lib/scenes.mjs` ports `Sc10Capacity.Estimate`: 74 B header, runs of up to 255 equal words cost 2 B, integers 0..200 cost 1 B, other words 5 B; scene A is compared with BASE and B-D with A. Words are each block's catalog param slots (plus VOL slots 13 and 14) as float32 bits. The build fails if the estimate exceeds 380 (`<file>: scene memory estimate N bytes exceeds 380 (SC10, four scenes)`), writes nothing, and the README lists `Scene memory (estimate): N of 380 bytes` for each song. All 12 songs fit at 97-117 B. RED was observed for the 2 build tests before wiring; the codec unit test was written with the code. node --test 30/30; .prst unchanged (same sha). Limits: block on/off is not a word, so it costs nothing here; slots come from the stock catalog (effects.json), so a Custom/MX42 algorithm with different slots may differ; 8-scene `WideSize` is not ported because it needs snapshot masks; DSP load remains unavailable.
- **L7** (user, 2026-12-28): S8 request and selections (all four).
- **L8** (T7, 23497d4): `node tools/import.mjs <file.prst>... [--artist <name>]` prints a song spec. Rebuilding the 12 imported presets is byte-identical. It errors on a non-preset, a checksum mismatch or an effect id outside the stock catalog (Custom NAM/FX Lab/Drop Tune), with exit 1 and no stdout. RED (module missing, 4 failing) was observed before the code. node --test 35/35. README documents import plus the scene schema and memory estimate. Limit: routing and template bytes are not imported, so they come from the repo template.
- **L9** (user, 2026-12-28): "toma uno de los creados", clarified as "Plantilla para generar escenas": build the scene file for one of our presets (01-Chocolate, BASE + A-D) from scratch in the Goaltoday format, validated by the editor's own reader, with no pedal write and no firmware test. CoreMIDI showed no ports, so no pedal is connected. Explorer launched to map Mx42SceneSnapshot/ScenePresetBundle construction.
- **L10** (T3 finding, 2026-12-28): Offline generation for 01-Chocolate is blocked by device-specific catalog state. Validation (`Mx42PresetBundle.Validate`, Services/Mx42PresetTransactions.cs) requires the MX42 profile and, per block, the identity, scene key (`SceneKeyForIdentity`, Model/Mx42Model.cs:331) and mask (`SceneMask`) of the pedal's catalog. For CAB codes with top byte 0x0a (every song: Chocolate CAB = 0x0a000011), the scene key depends on the pedal's CAB map (`HasMx42DeviceCabMap`, set only from a device read, Mx42Model.cs:322). Without that map the editor uses a baseline order, and on the pedal it refuses with "This firmware does not publish the complete CAB map. Read a stable live Scene context to verify this CAB identity". Universal EQ codes also need `EqModels` from the pedal ("Read an EQ NONE preset on the pedal", Mx42Model.cs:334). A file built offline could pass the editor parser and still name the wrong CAB in its scenes. Decision: do not fabricate. One read of a live scene context on the user's GP-200 provides the CAB map and EQ models; after that, generation for every song can run offline. Snapshot layout for the generator is mapped (header 0-63, identity 66 / order 77 / keys 94 / ownership 138, states at 160+664i, BASE 2816, LIVE 3480, bypass +660, CRC32 at 36).
- **L11** (user, 2026-12-28): S9 request; providers = Gemini (audio/video), Claude, OpenAI, plus a prompt-only mode; terminal first, then the editor.
