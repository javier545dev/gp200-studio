# Studio: select presets, arrow keys in every list, drag cursor

Branch `feat/studio-ai-area`.

## Specs

- **S1** (L1) "ahora si quiero seleccionar un preset no puedo": in Presets → "En la GP-200", a single click on a
  non-empty row selects that preset the way the upstream editor does (the pedal switches to it and the editor shows it,
  when connected; offline: the row becomes the selected one). A drag starts only after the pointer moves past a small
  threshold, so a click is never swallowed by drag-and-drop. Double click still renames. Empty slots: no load.
- **S2** (L1) "en el listado de preset deberia poder usar las flechas para subir o bajar al igual todas las listas":
  the pedal preset list is keyboard-focusable; Up/Down move the selection (skipping bank headers and empty slots for
  loading), Enter/Space select like a click; Home/End jump to first/last. Every other list in Studio supports Up/Down
  too (effect picker, Effects area, FX Lab, Settings nav, MIDI list, drum patterns, NAM/IR/SnapTone slot lists...).
- **S3** (L1) "los componentes que permiten drap and drop deberia mostrar el cursos para arrastrar": every drag source
  (pedal preset rows, signal-chain blocks, workspace tiles, any other `DoDragDropAsync` source) shows a grab cursor on
  hover, set through one shared helper.
- **S4** Tests (Avalonia headless): click selects, click without movement never starts a drag, arrows move selection
  in each list, drag sources expose the cursor; strings via MacText.T if any.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S4 | gentle-ai-worker after the header-connection worker | pending | |

## Log

- **L1** (user, 2026-12-30): "en el listado de preset deberia poder usar las flechas para subir o bajar al igual todas las listas. ahora si quiero seleccionar un preset no puedo, los componentes que permiten drap and drop deberia mostrar el cursos para arrastrar"
- **L2** (explore): pedal rows are `Border`s (`app/Studio/UI/Library/LibraryPanel.cs:688-745`) with no Focusable/Tapped,
  `PointerPressed` starts `DragDrop.DoDragDropAsync` immediately (no threshold); "En este Mac" is a ListBox (`:481`,
  arrows work). Effect picker rows (`UI/Picker/EffectPicker.cs:212`, `UI/Areas/Effects/EffectsAreaWindow.cs:245`) are
  Borders without keys. Drag sources: LibraryPanel rows (no cursor), `UI/Flow/SignalFlowView.cs:1186-1199` (Hand),
  `UI/WorkspaceControls.cs:94-276` (Hand); no shared cursor helper. No pedal-row selection event exists in git history
  since the subtree import (0866081), so this is a missing feature of the port, not a regression from today's commits.
