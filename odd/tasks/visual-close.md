# Close every pending visual piece of the Mac editor

Branch `feat/macos-port`. Port the 8 rail areas that still show "no disponible" to Avalonia in the artboard 04 style
and finish the small visual items left by the redesign, then a final visual pass and the hardware test with the user.

## Specs

- **S1** (L1) "Cerremos todo lo faltante visual y de último probamos": every rail area (NAM, IR, SnapTone, FX Lab,
  Footswitch, Batería, Ajustes, Perfil) opens a working Avalonia window instead of the "no disponible" dialog.
- **S2** Each window keeps the behaviour of Goaltoday's Windows window (`Editor/Source/UI/<Window>.cs`) and uses the
  shared services in `Editor/Source/Services` (compiled in Core); it never invents device behaviour the upstream code
  does not have. Upstream files stay untouched.
- **S3** Every write to the pedal asks for confirmation, refuses without a connection, and makes or offers a backup
  first when upstream does; failures are shown, never swallowed.
- **S4** Visual style: `UiTheme` tokens (dark surfaces, amber accent), compact like the inspector; all visible text
  through `MacText.T` with English in a per-area catalog `Mac/Infrastructure/Text/MacText.<Area>.cs`
  (`static readonly Dictionary<string, string> Catalog<Area>`).
- **S5** Redesign leftovers: library selection in amber instead of Fluent blue; inline rename in the pedal list; status
  announcements as a polite live region; Dual Chain Alt+Left/Right crossing between groups and dropping at the end of
  a group; scene lookup off the UI thread.
- **S6** Final check: screenshots of every window next to the main shell, then the hardware test with the GP-200.

## Tasks

- T1 S1-S4 NAM area (`Mx42NamWindow`). Route: worker, worktree `.worktrees/nam`.
- T2 S1-S4 FX Lab area (`FxLabWindow`). Route: worker, worktree `.worktrees/fxlab`.
- T3 S1-S4 Drum area (`DrumGridWindow`). Route: worker, worktree `.worktrees/drum`.
- T4 S1-S4 IR and SnapTone areas (`IrWindow`, `SnapToneImportWindow`). Route: worker, worktree `.worktrees/ir`.
- T5 S1-S4 Settings, Profile and Footswitch areas (`SettingsWindow`, `DeviceProfilePanel`,
  `SceneFootswitchSettings`). Route: worker, worktree `.worktrees/settings`.
- T6 S5 redesign leftovers. Route: inline (parent).
- T7 Merge the worker branches, full test run, review. Route: inline.
- T8 S6 visual pass and hardware test. Route: inline with the user.

## Log

- **L1** (user, 2026-12-28): "Cerremos tofo lo faltante visual y de último probamos"
- **L2** Prep (parent): `MacText` is partial and merges per-area `Catalog*` dictionaries; `EditorWindow.OpenArea`
  dispatches each rail area to a partial method `Open<Area>Area(ref bool opened)` that each area implements in its
  own file under `Mac/UI/Areas/<Area>/` (`partial class EditorWindow`), so parallel workers never edit shared files.
  Firmware BIN verification / post-update check were proposed but not confirmed by the user: out of scope here.
