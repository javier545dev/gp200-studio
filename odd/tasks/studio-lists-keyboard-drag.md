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
| T1 | S1-S4 | gentle-ai-worker | done for the Library, flow, tiles, picker and Effects model list (L4); MIDI port list location unverified | |

## Log

- **L1** (user, 2026-12-30): "en el listado de preset deberia poder usar las flechas para subir o bajar al igual todas las listas. ahora si quiero seleccionar un preset no puedo, los componentes que permiten drap and drop deberia mostrar el cursos para arrastrar"
- **L2** (explore): pedal rows are `Border`s (`app/Studio/UI/Library/LibraryPanel.cs:688-745`) with no Focusable/Tapped,
  `PointerPressed` starts `DragDrop.DoDragDropAsync` immediately (no threshold); "En este Mac" is a ListBox (`:481`,
  arrows work). Effect picker rows (`UI/Picker/EffectPicker.cs:212`, `UI/Areas/Effects/EffectsAreaWindow.cs:245`) are
  Borders without keys. Drag sources: LibraryPanel rows (no cursor), `UI/Flow/SignalFlowView.cs:1186-1199` (Hand),
  `UI/WorkspaceControls.cs:94-276` (Hand); no shared cursor helper. No pedal-row selection event exists in git history
  since the subtree import (0866081), so this is a missing feature of the port, not a regression from today's commits.
- **L3** (T1 worker, 2026-12-30, uncommitted; `Risk: item 1`): S1-S4 for the surfaces outside `UI/Areas/**`.
  - **S1** `LibraryPanel` rows: press/move/release instead of an immediate `DoDragDropAsync`; the drag starts after
    `LibraryPanel.DragThreshold` (4 px, either axis) through the seam `BeginDrag`; a release without that movement is a click
    (`ChooseRow`): non-empty row -> `PedalSlotSelected(slot)` (only while the pedal is connected; offline the row is only marked,
    `PickedSlot`); empty slots do nothing. Double click on the name renames from the row's own press (`ClickCount == 2`), not
    from `DoubleTapped` on the name, because the first click may rebuild the rows. In select mode a click toggles the check box.
    Window: `EditorWindow.SelectPedalSlotAsync` = `new BankService().SelectAsync(slot)` (the upstream selection primitive used by
    `EditorWorkspace.SelectDevicePreset`, which backs up unsaved pedal state, sends the selection and reads it back) then
    `session.AcceptSnapshot` + `ApplyPedalStateAsync` (the path the 1.5 s poll already uses when the pedal changes preset by
    itself; it keeps a dirty working copy in `departed-working`). No new MIDI path, no interface change (`ILibraryHost`
    untouched: the panel raises an event). Guards: not connected -> status text, busy -> status text, same slot -> only shows it.
  - **S2** pedal list `PedalList` is focusable (a row press focuses it); Up/Down/Home/End pick over the visible non-empty rows
    (bank headers and empty slots skipped), Enter/Space choose the picked row; keys are ignored from a `TextBox`. The picked row is
    painted in place (no rebuild). Effect picker already had Up/Down/Enter; added PageUp/PageDown and Home/End (Home/End only while
    the search box is empty, otherwise they stay the caret keys).
  - **S3** `Studio/UI/Controls/DragCursor.cs`: `DragCursor.Apply/Shared/Kind`. macOS = `StandardCursorType.DragMove`: in
    `libAvaloniaNative.dylib` 11.3.22 the cursor switch lists `dragCopyCursor`, `openHandCursor`, `dragLinkCursor` in the
    DragCopy, DragMove, DragLink order of the enum, so DragMove is, by inference from the disassembly (not seen on a screen), the system open (grab) hand; other platforms keep `Hand`
    (no grab hand in the standard set). Applied to pedal rows (online only: offline they cannot be dragged), `ChainBlock`
    tiles (`WorkspaceControls.cs`; the bypass area keeps its click hand) and the SEND/RETURN pills (`SignalFlowView.cs`).
    Only three `DoDragDropAsync` sources exist in `Studio/` (grep), all covered.
  - **S4** tests: `ListKeyboardTests` (click, below/above threshold, empty slot, offline, double click, Up/Down/Home/End/Enter/Space,
    focus after click, search box keys, window without pedal), `DragCursorTests` (helper, tiles, pills, rows online/offline,
    bypass area), `EffectPickerTests.Home_End_and_the_page_keys...`. Strings via `MacText.Library.cs`.
  - RED (before the implementation, stubs only): `dotnet test Studio.Tests --filter "ListKeyboardTests|DragCursorTests|Home_End_and_the_page"`
    -> Failed 15, Passed 3, Total 18 (assertion failures: no selection event, no drag/click split, no `PedalList`, cursor not applied).
  - GREEN: same filter -> Passed 18, Failed 0 (three consecutive runs). `dotnet build Studio` exit 0, 0 warnings. Full
    `dotnet test Studio.Tests`: 572 passed, 2 failed (`FirmwareWindowTests.The_assistant_uses_the_area_window_chrome` and
    `Firmware_is_a_versions_card_and_one_list_of_four_steps`, "Sequence contains no matching element": they come from the other
    worker's uncommitted edit of `Studio/Updates/FirmwareWindow.cs`, not from this task).
  - Lists inside `UI/Areas/**` (not touched, for the next round; "works" = by control type, not exercised by a test): Settings nav
    `SettingsNav` ListBox (Up/Down native), IR list ListBox (native), FX Lab `FxLabList` ListBox (native), Profile mode ListBox
    (native), Effects types ListBox (native), `AreaKit.Tabs` ListBox (native), NAM/SnapTone destination, drum patterns/voice/meter/bars and
    Settings combos are ComboBoxes (native Up/Down). **Needs work:** the Effects model rows (`Areas/Effects/EffectsAreaWindow.cs:245-254`,
    Borders with `PointerReleased`/`DoubleTapped`, no focus or keys). Not verified: where the MIDI port list lives (no list control found in Areas).
  - Not covered by tests (needs hardware): the live branch of `SelectPedalSlotAsync` (needs a real `LiveEditing`, which only
    `PedalDevice.ConnectAsync` creates).
- **L4** (T1 worker, 2026-12-30, uncommitted; `Risk: item 1`): S2/S4 for the Effects area model list (the one item L3 left pending).
  - `EffectsAreaWindow` (`UI/Areas/Effects/EffectsAreaWindow.cs`): the model list `EffectsList` ScrollViewer is `Focusable`; a left press on a
    row focuses it (the click itself is unchanged: `Select`, card). Keys (`OnListKey`, ignored from a `TextBox` and with Ctrl/Meta/Alt):
    Up/Down move the selected model over `Visible` (what a click does: card shown, row painted in place, scrolled into view), Home/End go
    to the ends, PageUp/PageDown move `PageSize` rows (viewport height / 32 px row stride, at least 1; 10 before the first layout), all
    clamped; Enter = `UseSelectedAsync()` (what a double click does, same refusals; nothing selected: nothing). With no selection
    Down/PageDown start at the first model and Up/PageUp at the last; a selection filtered out by the search counts as none. Arrows never
    apply a model. The handler is attached on the Tunnel route because the ScrollViewer's own PageUp/PageDown scrolling marks the key
    handled before a Bubble handler runs (seen in the first GREEN attempt). Space is not bound (no double-click equivalent).
  - Tests: 8 in `ListKeyboardTests` (`Effects_*`, `IEffectsHost` fake, never MIDI): Down/Up across group headers and card, Up with no
    selection, Home/End/PageUp/PageDown with clamping, Enter vs refusal, Enter without selection, search filter + search box keys, click
    selects and focuses (then a real `KeyPress` Down), Meta modifier ignored.
  - RED (a `PageSize => 1` stub only, no key handling or focus): `dotnet test Studio.Tests --filter "FullyQualifiedName~ListKeyboardTests.Effects_"`
    -> Failed 6, Passed 2, Total 8 (the 2 passes are the negative cases: Enter without selection, Meta ignored; failures are assertions:
    not focusable, selection stays -1, page not > 1, no focus after click).
  - GREEN: same filter -> Passed 8, Failed 0 (exit 0); with `EffectsAreaTests` 17/17 on two more runs. Full `dotnet test Studio.Tests`
    exit 0: 582 passed, 0 failed. `dotnet build Studio` exit 0, 0 warnings, 0 errors.
  - Not covered: the drag cursor is n/a (these rows are not drag sources); the MIDI port list location is still unverified (L3).
