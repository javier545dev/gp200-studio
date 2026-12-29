# Main window fidelity to artboard 04

Branch `feat/macos-port`. The main editor window drifted from the approved Fable artboard
`design/editor-signal-flow/04-signal-flow-pro.html`. Reference render: `.worktrees/ref-04-s.png` (1480x923 render of the
final artboard). Current app: `.worktrees/v-main-s.png`. The artboard's top "PROTOTIPO" strip is prototype chrome only:
not part of the app.

## Specs

- **S1** (L1) "no veo la barra superior como la creamos todo esta raro y no esta coherente con el diseño propuesto por
  fable": the main window matches artboard 04 region by region (S2-S7), with real data instead of the sample data.
- **S2** Header (56 px, `s1`): the column over the rail holds the macOS traffic lights (the artboard's "GP-200 EDITOR"
  mark has no room there; the app name already shows in the macOS menu bar). Then: outlined "Presets" button with
  its icon (toggles the library), slot chip ("01-A" style, from the preset index), title (preset name, 18 px bold)
  with subtitle "<artist> · <song> · <bpm> BPM" when a song spec is known, else the current "LOCAL/EN VIVO · slot ·
  BPM" line; save-state chip ("● Guardado" / "● Sin guardar"). Right: connection chip, amber "Conectar" (or
  "Desconectar" when live), a vertical separator, "Preset con IA", "Guardar", the ES|EN segmented switch. File and
  undo/redo move out of the header into a "⋯" menu button or the macOS menu, keeping their behaviour.
- **S3** Scene bar (46 px): "ESCENAS" label, segmented BASE / A-H buttons (BASE amber when active; letters with no
  stored scene dimmed), then the one-line explanation. It drives the same scene commands as today.
- **S4** Signal flow: header "RUTA DE LA SEÑAL · <mode> · N bloques", "Niveles E/S: …" chip, zoom - 100 % + Ajustar,
  "Cadena doble" switch. Tiles like the artboard: category colour strip, "NN CAT" caption, model name, coloured LED
  dot + ON/OFF text instead of a check box, value summary under the tile; cables with port dots; input/output jacks
  with the L/R level bars; the legend line under the flow.
- **S5** Library: "PRESETS" header with Respaldo and collapse buttons; segmented "En la GP-200 / En este Mac" with
  icons; last-read notice card; search box + "Seleccionar"; pedal presets grouped by bank ("BANCO 01 · 4 de 4",
  collapsible) with "01-A" codes, current row highlighted, empty slots in italics, "⋯" per row.
- **S6** Inspector: block header with category colour bar, "Bloque NN · CAT" / "<family> · N modelos", model
  selector, routing chip, "Encendido" switch; each knob and switch in its own card (name, big value, range);
  "Perillas: …" hint; "EN CADA ESCENA" chips showing what each scene changes for this block. Right panel tabs
  "Cambios por escena" / "Enrutamiento · <mode>" with the artboard's table look.
- **S7** Status bar: left message; right "Carga de DSP: en la pantalla de la GP-200 · Firmware <profile> · <mode>".
- **S8** Behaviour and tests stay; every visible string through `MacText.T`; checked on screen against the reference.

## Tasks

- T1 S2, S3, S7 header, scene bar, status bar (`Mac/UI/EditorWindow.cs`, `Mac/UI/SceneToolbar.cs`). Route: worker.
- T2 S4 signal flow (`Mac/UI/Flow/**`, `Mac/UI/WorkspaceControls.cs` tiles). Route: worker.
- T3 S5 library (`Mac/UI/Library/**`). Route: worker.
- T4 S6 inspector (`Mac/UI/EditorWorkspace.cs`, `Mac/UI/RotaryKnob.cs`). Route: worker.
- T5 S8 merge, wire cross-region hooks, screenshots against the reference, fixes. Route: inline.

## Log

- **L1** (user, 2026-12-28): "no veo la barra superior como la creamos todo esta raro y no esta coherente con el
  dise;o propuesto por fable"
