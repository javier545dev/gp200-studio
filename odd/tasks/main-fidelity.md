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
- **L2** (T1 44b04bb, T2 fef20bc, T3 9cfc5a7, T4 7a28a3e; merged up to a5b2ddd; T5 256d758): the four region workers
  stayed in their surfaces and added structural tests seen failing first. Parent wiring: IFlowActions.SetDual in
  EditorWindow (upstream ChainControls behaviour, native loop mode remembered per preset), library CollapseRequested
  -> LibraryToggle, CurrentSlot/Unsaved marks, BASE scene head column widened (it showed "BASI"). RED tests for the
  three. Screenshots of the running app against `.worktrees/ref-04-s.png`: header, scene bar, flow, legend, library,
  inspector cards, scene chips and status bar now follow the artboard; Dual chain checked live (branches, mix box,
  "Unsaved" chip). Still different: rail icons are text glyphs (artboard uses drawn icons), a long tile name such as
  "Guitar EQ 1" wraps at fit zoom, the drop target lacks the dashed "SOLTAR" outline, scene chips in the inspector do
  not move the scene bar (hook suggested by T1). Tests: Mac 216/216, Ai 61/61, Core 12/12, 0 warnings.
- **L3** (user, 2026-12-28): "revisa esos dise;os con fable que propusiste y pasalos al app que creamos nada esta
  coherente con el dise;o, botones con texto no centrado, iconos mas peque;os de lo normal. la barra inferior no
  permite hacer resize y la parte de la cadena no se parece, el menu de escenas y su selector esta mal colocado la
  barra izquiera tampoco esta bien"
- **L4** (parent): previous pass judged "close" from downscaled screenshots; not enough. New method: artboard and app
  captured at the same 1480x923 size at 2x, cropped per region (`/tmp/gp200-fable/`), and Fable (author of the design)
  reviews them with the HTML and the code, writing an exact per-region change list (`/tmp/gp200-fable/REVIEW.md`).
  Added spec **S9**: the lower panel (inspector) is resizable with the artboard's grip between flow and inspector.
- **L5** (2026-12-29): user feedback on scene names, broken connector lines, missing flow details (dB meters, dual chain
  captions, mix box, FX loop pills) and the inspector/library looks. Detached workers (Fable; flow finished by Opus
  after Fable hit HTTP 429): w-inspector 0a04d9e, w-library b94e546 (pressed scene shows "A Ritmo seco"; "En este Mac"
  groups, dates, select mode), w-dual 75f7602 (presets/the-1975/13-Dual-Chain-Demo.prst built with Core), w-flow f229de8
  (continuous cables, ports on the line, dB meters, dual captions/lanes/mix box, SEND/RETURN, AssertRunsAreContinuous).
  Merged; Mac 265/265, Ai 61/61, Core 12/12, 0 warnings. Not seen on screen: the app could not start (Avalonia
  RenderTimer -6661 = display off). Known gaps from the flow report: branch pan not read yet (shows "RAMA A"), input
  meter stays "—" (one USB stereo pair, shown on Salida), flow dots static.
- **L6** (user, 2026-12-29): "el selector de escenas como podemos ubicarlo de modo que salgan los nombres ? y el
  listado de presets deberia poder permitir el resize". Decision (parent): every scene button with a stored scene
  shows letter + name ("A Ritmo seco") as in the artboard screenshot the user sent; names trim with an ellipsis and a
  tooltip when the bar is narrow, the explanation text trims first; the library column gets a vertical splitter.
- **L7** (user, 2026-12-29): "no vi un selector de efectos cuando toque un banco vacio abra ese selector de efectos
  segun su tipo"; clarified: "Un bloque de la cadena (cualquiera)". Decision (parent; the artboard has no picker):
  clicking a block tile (not dragging) opens a popup anchored to it with the models of that block's type, grouped by
  sub-category when the catalog has it, a search box, the current model marked; picking one changes the model like the
  inspector selector, which opens the same picker.
- **L8** (user, 2026-12-29, screenshot /tmp/gp200-fable/zoom60.jpg): "mira lo que pasa al ponerle zoom de 60". At 60 %
  the app applies the artboard's low-zoom rules (.zlow: no block numbers, no summaries, small names, no mix caption);
  with dual lanes empty it looks broken. Decision (parent): readable at every zoom: numbers and summaries always shown
  (scaled), names never wrap (ellipsis), empty lanes keep a readable box "Rama vacía · arrastra un bloque aquí" with
  the dashed line stopping at the box edges, mix box keeps "MEZCLA A/B".
- **L9** (user, 2026-12-29): "lo ideal es que fuera como un canva para evitar ese problema extraño o que opinas tu es
  sobre ingenieria?"; after the proposal: "ok hazlo manteniendo el diseño que hemos fijado". Decision: the signal flow
  becomes a canvas: one fixed layout at 100 % (the current approved look), zoom = uniform scale of that layout
  (50 %-150 %), pan by trackpad/scroll and by dragging empty space, pinch and Cmd+wheel zoom, "Ajustar" fits and
  centres. Replaces the per-zoom relayout and compact thresholds inside the flow. Supersedes Fable F8 deliberately.
