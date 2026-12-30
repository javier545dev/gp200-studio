# Rail areas as in-window views with navigation

Branch `feat/macos-port`. The rail areas (NAM, IR, SnapTone, FX Lab, Footswitch, Batería, Firmware, Perfil, Ajustes)
open today as modal windows (`AreaWindow : Window`, `ShowDialog`). The rail already looks like navigation in artboard
04 (selected entry with the amber edge bar). Make every area a view shown inside the main window.

## Specs

- **S1** (L1/L2) Clicking a rail entry shows that area's view in the main window's content area, replacing the editor
  (library column, scene bar, flow and inspector); the entry is marked as selected (amber edge bar, like Editor
  today) and the others are not. Clicking Editor goes back to the editor exactly as it was (same preset, selection,
  scene, zoom, splitter height). The header (Presets toggle hidden or disabled outside the editor, connection chip,
  Conectar, Preset con IA, Guardar, ⋯, ES|EN) and the status bar stay visible in every view.
- **S2** One view per area at a time by construction (no duplicates). A view is created fresh each time it is shown
  (it reads the pedal state again), except when the user comes back to an area with unsaved changes that its own
  guard asks to keep.
- **S3** Safety (why they were modal): while a view is reading or writing the pedal (its busy state) navigation to
  another area or back to the editor is refused with a status message, and the editor's live edits cannot run. A
  view with unsaved changes (Drums: bank edited, not saved) asks before leaving, with the same text its window used
  when closing. The shared `DeviceMidi.OperationGate` and every write guard (connection, live edit, confirmation,
  backup) stay as they are.
- **S4** Each view keeps its content, layout and behaviour from the area-polish work (header title/subtitle, chip,
  header actions, sections, status bar). Its header becomes the view's top bar inside the content area (no traffic
  light column: the main window header is above). Dialogs (confirmations, file pickers) still open over the main
  window.
- **S5** Keyboard: Cmd+1 Editor, Cmd+2.. the areas in rail order; Escape in an area goes back to the editor (subject
  to S3). Every visible string through `MacText.T`.
- **S6** Tests keep covering each area's behaviour (hosted in a test window); new tests cover navigation, selection
  mark, return-to-editor state, the busy guard and the unsaved-changes guard. Checked on screen for all 9 areas.

## Tasks

- T1 S1-S6 refactor (worker in `.worktrees/w-nav`), then merge, screenshots of all 9 views. Route: worker + parent.

## Log

- **L1** (user, 2026-12-29): "las vistas que abren como modales no seria mejor que sean vistas propias dentro con
  navegacion"
- **L2** (user, 2026-12-29, after the proposal: navigation from the rail, header and status bar shared, library hidden
  in areas, writes block navigation and live edits): "ok listo"
- **L3** (T1 b505ada refactor + 5a938f9 feature, merged): AreaWindow -> AreaView (UserControl); EditorWindow hosts one
  fresh view per area right of the rail, editor kept alive; rail marks the active entry; Presets toggle disabled
  outside the editor; busy view refuses navigation and holds live edits, connection toggle, scene commands and
  polling; Drum asks before leaving an unsaved bank; Cmd+1..9 and Escape. Mac 317/317, Ai 61/61, Core 12/12,
  0 warnings. Checked in the running app with real clicks: NAM, Ajustes, Batería open inside the window (one window,
  no modal), Editor returns with the same preset and layout.
