# Mac editor UI redesign (signal flow pro)

Implements design artboard `../design/editor-signal-flow/04-signal-flow-pro.html` (presets repo, commit 847c72c; report in REPORT-04.md) in the Avalonia Mac editor.
Branch `feat/macos-port`. Our own UI module: it no longer mirrors the upstream WPF windows file by file (user accepted). Core/Ai stay shared. Workers read until `## Log`.

## Specs

- **S1** User approval (verbatim): "esta perfecto todo empieza la construccion". The artboard 04 is the visual spec; map it to Avalonia controls, do not copy HTML.
- **S2** Signal flow (verbatim request): "no se ven los secuencia de preset como entra y sale el audio pasando por cada componente". ENTRADA -> blocks -> SALIDA with cables; bypassed blocks dashed with the cable passing through; category color and LED per block; short parameter summary under each block.
- **S3** Routing is the real model: serial chain by default; Dual Chain (IN/A/B/OUT from Mx42ChainConfig Start/Split/End, BLEND, ALIGN, phase B, pan A/B) and FX loop SEND/RETURN (series/parallel) drawn when present.
- **S4** Scenes on the chain: the scene bar (BASE + A-H, with labels when known) drives the flow; blocks and values the selected scene changes are marked (amber); a "Cambios por escena" table and an "En cada escena" strip for the selected block.
- **S5** Zoom (verbatim): "ponerle un boton de zoom in / out o - / +" -> −/+/Ajustar with %, Cmd +/−/0; low zoom simplifies tiles.
- **S6** Drag and drop (verbatim): "debe ser posible hacer drag and drop para cambiar la cadena de efectos de esa forma" -> reorder blocks, move between common and lanes A/B, drag SEND/RETURN; invalid drops explained; keyboard alternative.
- **S7** Compact inspector (verbatim): "la parte inferior donde estan los parametros de configuracion podrian hacerse mas compacto" -> model select, controls typed by catalog (knob / toggle / menu), small knobs in one row, scene strip, side panel tabs (Cambios por escena / Enrutamiento).
- **S8** Library (verbatim): "la lista de presets que quede ocupando todo el alto y que podamos ocultarlo y mostrarlo con un boton" and "reordenar los preset o renombrar o eliminar o duplicar todo eso es necesario como gestion de presets" -> full-height collapsible column; sources "En la GP-200" (256 slots by bank, empty slots) and "En este Mac"; drag = swap, context menu (Renombrar, Duplicar en…, Mover a…, Intercambiar con…, Exportar, Eliminar), bank menu, inline rename (16 chars), multi-select, confirmation with backup, Respaldo; pedal operations through Core BankService, disabled with explanation when disconnected.
- **S9** Chrome: left rail (Editor, NAM, IR, SnapTone, FX Lab, Footswitch, Batería, Ajustes, Perfil; unbuilt areas keep the "not yet available" dialog), header (preset, saved state, connection pill, Conectar, Preset con IA, Guardar, ES/EN), status bar with "Carga de DSP: en la pantalla de la GP-200".
- **S10** Meters: L/R input/output level from the GP-200 USB audio (CoreAudio); "sin audio USB" when absent. No DSP meter.
- **S11** Keeps every existing behavior and test (live editing, scenes, saves, ES/EN, AI panel); all strings through MacText with ES/EN; layout tests measure real bounds at 1440x900 and 1080x760.

## Tasks

| ID | Specs | Task | Route | Commit |
| --- | --- | --- | --- | --- |
| T1 | S1 S9 S8 S11 | Theme tokens (MacTheme) + new shell: icon rail, header, scene bar, status bar, full-height collapsible library column (existing list inside); layout tests | inline | 914ace0 |
| T2 | S2 S4 S5 | SignalFlowView: tiles, cables (serial), bypass dashed, param summary, scene markers, zoom; replaces chain buttons | inline | 83dd771 |
| T3 | S3 | Dual Chain lanes + mix box + FX loop rendering from the document routing words | inline | 1436d03 |
| T4 | S6 | Drag and drop + keyboard moves through Core ChainRouting/ChainFx, invalid-drop messages | inline | |
| T5 | S7 S4 | Compact inspector + scene strip + side panel tabs (scene diff, routing) | inline | |
| T6 | S8 | Library management (sources, swap, menus, rename, multi-select, confirm + backup, Respaldo) | inline | |
| T7 | S10 | USB audio level meters (CoreAudio) | inline | |

## Log

- **L1** (user): "esta perfecto todo empieza la construccion" (after reviewing artboard 04 on the canvas).
- **L2** (context): Design history and evidence are in design/editor-signal-flow/REPORT-04.md and macos-port.md L23-L26. Worker route unavailable (subagents.json still points gentle-ai-worker at openai-codex/gpt-5.6-terra after reload), so tasks run inline.
- **L3** (T1, 914ace0): Mac/UI/UiTheme.cs holds the artboard 04 tokens (surfaces, text, amber accent, category colors, sizes). It is named UiTheme because Window already has a Theme property. The new shell has a header (brand, Presets toggle, preset name, Archivo menu with Importar/Guardar como/Exportar, undo/redo, Conectar accent, Preset con IA, Guardar, ES/EN), an icon rail (Editor + 8 areas that open the existing 'not yet available' dialog), a full-height LibraryColumn with a hide/show ToggleButton (starts hidden under 1240 px, decided on Opened), a scene bar and a status bar with the DSP note. RED: ShellLayoutTests 4/4 failing; GREEN: Mac.Tests 30/30. Seen in the running app: shell correct. Minor: the checked Presets toggle uses the Fluent blue instead of the amber accent. The chain is still the old button row (T2).
- **L4** (T2 + title bar, 83dd771): Mac/UI/Flow/SignalFlowView draws ENTRADA -> tiles -> SALIDA. A CableLayer behind the tiles draws straight cables at the tile port line, dashed into a bypassed block. Each tile shows a summary of its first 3 params (hidden below 70 % zoom). Zoom: − / % / + / Ajustar (60-150, step 10); on open, a chain wider than the view is fitted once, and the user's zoom is kept across refreshes. MarkSceneChanges marks tiles amber (API ready; scene data is wired in T5). ChainBlock is restyled as a pedal tile (category stripe, 'NN · MOD', name, LED ON/OFF checkbox), with the same API and drag code. User request "como hacemos para que la barra no salga ya que le resta estetica al app": ExtendClientAreaToDecorationsHint + PreferSystemChrome + title-bar height = header; the header keeps 80 px free for the traffic lights. Fluent checked-toggle resources are amber. RED: SignalFlowTests (compile) + title-bar test; GREEN: Mac.Tests 37/37. Seen in the running app: fits at 74 %, straight cables, no grey bar.
- **L5** (T3, 1436d03): FlowRouting.From(doc) reads the real routing: Dual from ChainRouting.Enabled(FxLoopMode), the 4 groups from ChainRouting.Groups, BLEND/ALIGN/phase from ChainRouting, and the FX loop from ChainFx.Mode(RoutingWord(1)) (send/return byte: group nibble + position). SignalFlowView lays tiles on a Canvas: common row in the middle, lane A above, lane B below, mix box (BLEND/ALIGN/phase), OUT row, jacks. Cables: straight within a row, cubic S-curves for fork and merge; an empty lane is a straight bypass into the mix box. SEND/RETURN badges are centred on the gap, SEND above the cable and RETURN below, with 'Loop de efectos · serie/paralelo' in the heading. RED: DualChainFlowTests (compile); GREEN: Mac.Tests 41/41. Not visually checked in the running app: the default preset is serial, so the dual layout is verified by measured positions only.
