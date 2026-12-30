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
- T6 S5 redesign leftovers. Route: inline (parent). Commits 56015a1, 72e0371.
- T7 Merge the worker branches, full test run, review. Route: inline.
- T8 S6 visual pass and hardware test. Route: inline with the user.

## Log

- **L1** (user, 2026-12-28): "Cerremos tofo lo faltante visual y de último probamos"
- **L2** Prep (parent): `MacText` is partial and merges per-area `Catalog*` dictionaries; `EditorWindow.OpenArea`
  dispatches each rail area to a partial method `Open<Area>Area(ref bool opened)` that each area implements in its
  own file under `Mac/UI/Areas/<Area>/` (`partial class EditorWindow`), so parallel workers never edit shared files.
  Firmware BIN verification / post-update check were proposed but not confirmed by the user: out of scope here.
- **L3** (T6 56015a1, 72e0371): inline pedal rename (double-click or menu; Enter renames, Escape/leaving cancels;
  `ILibraryHost.AskNameAsync` removed), amber `ListBoxItem` selection app-wide, status line as a polite live region,
  Dual Chain Alt+Left/Right crossing groups (start -> A, lanes -> end; back: end -> A, lanes -> start) with
  announcements, drop zones after the last block of every group, scene JSON lookup on a background task with redraw.
  RED observed for inline rename, live region and amber selection; the Alt-arrow and group-end tests failed at compile
  time (missing DropAtGroupEnd), so the Alt-arrow assertion itself was not seen failing. Mac.Tests 89/89, 0 warnings.
  The workers run as background Pi processes (`subagent_run` cannot target the editor repo from this session:
  "Foreign repository launch requires an interactive parent session").
- **L4** (T1-T5 merged: fxlab f873290, nam 0ce7496, ir 4c85a04, drum b9679b1, settings 1951006): every worker
  stayed inside its surfaces and reported RED first. Decision (parent): upstream closes the live session before device
  panels (`OpenDevicePanel`), but in the Mac port the Custom capabilities live in `editor.live.Session`, so the areas
  keep the session, open modally, refuse writes during a live edit and rely on `DeviceMidi.OperationGate`; to confirm on
  hardware. Left out by workers: MIDI ports panel, Windows release notes, EXP preset setting, draggable EQ graph (numeric
  fields), IR Preview. Drum asks once before the first temporary RAM write (upstream writes each click without asking).
  Messages from Core services stay in English as upstream. Worktrees needed a `.worktrees/tools` symlink
  (Ai.csproj reads ../../tools). Tests: Mac 176/176 (incl. every-area check), Ai 61/61, Core 12/12, 0 warnings.
  Slice note: area commits are 680-1580 lines each, above the ~400 guide; each is one area and reviewable alone.
- **L5** (reviews + fix ded35fc): native risk reviews per area worktree (the whole batch exceeded the native context budget):
  FX Lab review-f978599614dc1181 approved, no findings; NAM review-9cf67112d1ba34a4 approved with R1-001 (live-edit
  guard only before confirmation, non-modal window), R1-002 (loader/recovery only gate buttons), R1-003 (stale
  in-use flag); IR/SnapTone review-abe835d180f73f85 approved with R1-001 (SnapTone upload without OperationGate);
  Drum review-aacdb8e877c64eee approved with R1-001 (two drum windows could overwrite the bank); Settings
  review-d858bbdaf7e6d799 approved, no findings. Fixed: NAM rechecks connection, live edit, loader+recovery and a
  fresh slot read after confirmation (RED test first); NAM, Drum, Footswitch and Settings now open modally like
  upstream's device panels (FX Lab, IR, SnapTone already were). Not applied: the SnapTone gate, because
  SnapToneImportService.LoadAsync already takes DeviceMidi.OperationGate (wrapping it would deadlock). T6 review
  review-8885cca2bb71ae34 (worktree .worktrees/t6) is stuck: it was started with the reliability lens, whose reviewer
  is pinned to the unsupported openai-codex/gpt-5.6-sol; unblocking needs the user (change that profile or abandon).
  Tests: Mac 177/177, Ai 61/61, Core 12/12, 0 warnings.
- **L6** (T8 visual pass + fix c160320): launched the real app (OmniWM needed the window floated and placed) and clicked
  every rail area with real mouse events: all 9 open their window (NAM, IR, SnapTone, FX Lab, Footswitch, Drums,
  Settings, Profile, Firmware) and explain the offline state. Fixed what the shots showed: Fluent's blue accent
  (check boxes, tab indicator) now amber app-wide through SystemAccentColor resources; IR said nothing until a click
  when offline. RED for both. Seen: Firmware showed "Latest: not available" because GitHub's unauthenticated limit
  (60/h) was used up by these checks (403, resets in ~16 min); the reason shows in the window's status line.
  Tests Mac 178/178, Ai 61/61, Core 12/12, 0 warnings. Pending: hardware test (S6, needs the GP-200) and the stuck
  T6 review (needs the user).
- **L7** (user, 2026-12-28): "la seccion de ajustes en el sidebar lateral debe quedar en la parte de abajo al final junto con perfil de modo que queda en la parte de arriba toda la edicion y en la parte inferior perfil y ajustes". Done in b555ec5: the rail is a two-row Grid; editing areas (Editor, NAM, IR, SnapTone, FX Lab, Footswitch, Batería, Firmware) on top, Perfil and Ajustes docked at the bottom. RED test first; Mac 179/179; checked on screen.
