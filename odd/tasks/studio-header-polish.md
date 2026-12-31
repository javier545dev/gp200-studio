# Studio: header bar polish

Branch `feat/studio-ai-area` (UI polish continues there).

## Specs

- **S1** (L1) "pulimos la barra del header para que este mejor organizada": right side of the header in clear groups:
  connection (status pill + Conectar / Reiniciar ahora) | separator | document (Guardar + "…" menu). Consistent
  spacing, heights and alignment with the rail/header design (`design/editor-signal-flow/` artboard 04, `UiTheme`).
- **S2** (L1) "el boton guardar le ponemos un icono": Guardar shows a save (disk/arrow-down) line icon plus its label,
  same icon style as `Icons` (20 px line icons; 16 px in buttons).
- **S3** (L1) "el idioma lo mvemos para setting": the ES/EN switch leaves the header; language is changed only in
  Ajustes → App → Idioma (existing page), which must still switch the UI live.
- **S4** (L1) "acomodamos el ... para que abra un dropdown custom y no el nativo que se ve horrible": the "…" button
  (`MoreMenu`) opens a custom dropdown drawn with the app theme (UiTheme surfaces, border, radius, hover, item icons
  and shortcut hints, separator), anchored bottom-right of the button, closing on click outside / Escape / item
  click; items unchanged: Importar, Guardar como, Exportar | Deshacer, Rehacer. Keyboard reachable.
- **S5** Strings via `MacText.T` (Spanish -> English pairs); tests updated.

- **S6** (L3) The connection status chip and the Conectar/Desconectar button become ONE header control with a line
  icon (plug/USB, same style as Icons): disconnected = primary button, icon + "Conectar", status dot gray (tooltip
  says the GP-200 is disconnected); connecting = disabled with "Conectando…" if the app has that state; connected =
  secondary/quiet button with green status dot + icon + "GP-200 conectada", whose hover (and tooltip/automation name)
  shows "Desconectar"; click toggles exactly as today (`ToggleLiveAsync`). Errors/reconnect states the old pill showed
  keep a visible text. "Reiniciar ahora" stays a separate button. Strings via MacText.T.

- **S7** (L5) "el boton de preset con su icono en el header quitalo, ya tenemos uno en la misma barra aside": the
  header's "Presets" toggle (`LibraryToggle`, icon + label, left of the preset name) leaves the header. The library
  stays collapsible from its own aside (the « button in the PRESETS panel), and when collapsed the aside keeps a slim
  strip with an expand button (same icon, tooltip "Mostrar la lista de presets") so it can always be reopened; the
  existing keyboard shortcut/auto-hide behaviour (narrow windows) keeps working through the same visibility logic.

- **S8** (L6) "el logo lo vamos a poner en la barra vertical del aside de primero asi ocupamos tambien ese espacio que
  esta alli": the app logo (cable mark, `appLogo`, design/app-logo/01-cable-onda.html) leaves the header and becomes
  the first element at the top of the vertical area rail, filling the empty corner above "Editor"; the header then
  starts with the preset code/name.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S5 | gentle-ai-worker | done | feat(studio) header polish |
| T2 | S6 | gentle-ai-worker | done | |
| T3 | S7 S8 | gentle-ai-worker | done | |

## Log

- **L1** (user, 2026-12-30): "tambien pulimos la barra del header para que este mejor organizada, el boton guardar le ponemos un icono  el idioma lo mvemos para setting y acomodamos el ... para que abra un dropdown custom y no el nativo que se ve horrible"
- **L2** (T1, gentle-ai-worker, 2026-12-30): S1-S5 implemented test-first, not committed.
  - RED: `HeaderPolishTests` (new, 20 tests) + the updated `ShellLayoutTests` header test and `LanguageTests` switch test
    against a no-behaviour `HeaderMenu` skeleton: `dotnet test Studio.Tests --filter "HeaderPolishTests|ShellLayoutTests|LanguageTests"`
    -> Failed 22, Passed 25, Total 47 (no `HeaderConnectionGroup`/`HeaderDocumentGroup`/`SaveButton`, header still showed ES/EN,
    `MoreMenu` still had a `MenuFlyout`, the dropdown never opened).
  - GREEN: same filter -> Failed 0, Passed 47. Full runs: `dotnet test Studio.Tests` 531 passed / 0 failed (exit 0);
    `dotnet test Ai.Tests` 61 / 0 (exit 0); `dotnet build Studio` 0 warnings, 0 errors (exit 0).
  - S1: `actions` = connection group (`ConnectionChip`, `ConnectButton`, `RestartNow`; gap 8) | `HeaderSeparator` (12 px each
    side) | document group (`SaveButton`, `MoreMenu`; gap 8); all 30 high on one centre line.
  - S2: `SaveButton` = `UiButtons.IconText(Header, Icons.Save, "Guardar", 16, gap 6)`; new `Icons.Save/Import/Export/Undo/Redo`.
  - S3: `BuildLanguageSwitch`, `LanguageButton`, `HookLanguageButton` removed; Ajustes -> Idioma (`SettingsLanguage`) unchanged and
    verified live through the real `SettingsAreaHost` (`PersistLanguageChoice`/`SettingsReadForTest` keep prefs and MIDI out of tests).
  - S4: `Studio/UI/Controls/HeaderMenu.cs` (Popup, light dismiss, Surface1, Line2 border, radius 10, shadow, 30 px rows, hover/
    pressed from the theme, separator, Escape/Up/Down/Home/End/Enter, bottom-right anchor). No shortcut hints: none of the five
    actions has a real shortcut (only Cmd+1..9 and zoom keys exist), the `Hint` field stays unused.
  - S5: no new literals: every label reuses an existing `MacText.T`/`UiText.T` pair (`LanguageTests` literal scan green).
  - Left alone (outside the allowed surfaces): `MacText.cs` still holds the now-unused pair "Idioma: cambiar a inglés";
    `Buttons.cs` (UiButtons) untouched, `IconText` already covered the icon+label button.
- **L3** (user, 2026-12-30): "ahora vamos a resolver un problema en el header con el conectado y el boton de conectar / desconectar, unifiquemos eso para que quede mejor. agregamos un icono tambien"
- **L4** (T2, gentle-ai-worker, 2026-12-30): S6 implemented test-first, not committed.
  - RED: new `HeaderConnectionTests` (11 tests) + the updated `HeaderPolishTests`/`ShellLayoutTests` against a no-behaviour
    `PaintConnectionForTest` skeleton (plus the `Icons.Plug` constant so the tests compile):
    `dotnet test Studio.Tests --filter "HeaderConnectionTests|HeaderPolishTests|ShellLayoutTests"` -> Failed 9, Passed 46,
    Total 55 (chip/pill still there, no dot/plug icon, no state texts or tooltips, no hover swap, group order test).
  - GREEN: same filter plus `LanguageTests` -> Failed 0, Passed 57 (the old `The_header_shows_the_connection_state` pinned
    `ConnectionPill`; rewritten against `ConnectButton`). Full: `dotnet test Studio.Tests` 551 passed / 0 failed (exit 0);
    `dotnet build Studio` 0 warnings, 0 errors (exit 0).
  - Design: `ConnectButton` = `UiButtons.Shape(Button, Header)` with content dot (7 px) + `Icons.Plug` (16 px, viewBox 16,
    stroke 1.5) + label; `ConnectionChip`/`ConnectionPill` removed (nothing else used them). `PaintConnection` had only
    connected/disconnected; the old pill never showed errors, reconnects or "held by an agent" (those only reach the status
    bar), so the states are Disconnected / Connecting (new `connecting` flag around `PedalDevice.ConnectAsync`, disabled
    "Conectando…") / Connected. Hover on Connected swaps the label to "Desconectar" and back on exit; both connected labels
    share one reserved width; the tooltip/automation name say "Desconectar la GP-200"/"Desconectar" when connected.
  - Strings: 4 new pairs in `MacText.Header.cs` ("Conectando…", "Conectando con la GP-200…", "GP-200 desconectada. Pulsa para
    conectar", "Desconectar la GP-200"); "Conectar", "Desconectar", "GP-200 conectada" reuse existing pairs.
  - Screenshots regenerated (`dotnet run --project tools/Screenshots -- ../docs/screenshots`, exit 0). The untracked
    `docs/screenshots/area-ajustes.png` reappeared (byte-identical to `settings-general.png`, `cmp`): left for the parent to delete.
- **L5** (user, 2026-12-31): "el boton de preset con su icono en el header quitalo, ya tenemos uno en la misma barra aside"
- **L6** (user, 2026-12-31): "el logo lo vamos a poner en la barra vertical del aside de primero asi ocupamos tambien ese espacio que esta alli"
- **L7** (T3, gentle-ai-worker, 2026-12-31): S7 and S8 implemented test-first, not committed.
  - RED (S7): new `LibraryCollapseTests` (9 tests) + the updated `ShellLayoutTests`, `LibraryResizeTests`, `AreaNavigationTests`
    against the old header toggle: `dotnet test Studio.Tests --filter "LibraryCollapseTests|ShellLayoutTests|LibraryResizeTests|AreaNavigationTests|LibraryPanelTests.The_library_collapse|SceneBarTests"`
    -> Failed 15, Passed 52, Total 67 (no `LibraryStrip`/`LibraryExpand`, header still had `LibraryToggle`).
  - RED (S8): the rail-logo tests were written before the code but the header-side ones were not run red separately; observed with
    the rail logo temporarily commented out: `A_narrow_window_keeps_a_20_px_logo`, `The_rail_starts_with_the_cable_logo_centred_above_the_editor_entry`,
    `The_rail_stacks_every_area_from_the_top_with_three_separators` -> Failed 3, Passed 1 (`The_header_starts_with_the_preset_code_and_has_no_logo` is a guard that passed because the header edit was already in).
  - GREEN: `dotnet test Studio.Tests` -> Passed 1036, Failed 0 (exit 0); `dotnet build Studio` 0 warnings, 0 errors (exit 0).
  - S7: `LibraryToggle` (ToggleButton) is gone; the state is the `libraryOpen` bool (`SetLibraryOpen`/`ApplyLibraryVisibility`). `LibraryPanel.CollapseRequested`
    -> collapse; `LibraryStrip` (40 px column, `EditorWindow.LibraryStripWidth`, Surface1, right line) holds `LibraryExpand` (`ButtonKind.Icon`, `Icons.PresetsToggle` 16 px,
    tooltip and automation name "Mostrar la lista de presets", English "Show the preset list") and shows only while collapsed in the editor; areas hide column and strip and
    the choice comes back with the editor; narrow windows (< `UiTheme.LibraryAutoHideWidth`) open collapsed with the strip. The code had **no keyboard shortcut** for the library (Cmd+1..9
    are areas), so there was none to keep. Removed the unused pair "Ocultar la lista de presets" from `MacText.Header.cs`; `MacText.cs` (outside the allowed surfaces)
    still has the unused pair "Mostrar u ocultar la lista de presets".
  - S8: `appLogo` is built in `BuildRail` as the first child of the rail stack (`RailLogo`, 36 px block, logo centred, automation name/tooltip "GP-200 Editor" kept, 22 px / 20 px narrow
    through `ApplyNarrowHeader`); the header's left group now starts with the slot chip (code). The logo block takes 38 px of the rail's slack: `The_rail_stacks_every_area_from_the_top_with_three_separators`
    now opens at 930 px (the app default height) to keep its "> 40 px apart" check; at 900 px the rail is full (Sincronizar and Perfil nearly touch), below that it already overflowed.
  - Tests: new `LibraryCollapseTests` (9); updated `ShellLayoutTests` (toggle tests rewritten around collapse/strip/logo), `LibraryResizeTests` (main width keeps the strip's 40 px),
    `AreaNavigationTests`, `LibraryPanelTests`, `SceneBarTests`.
  - Screenshots regenerated (`dotnet run --project tools/Screenshots -- ../docs/screenshots`, exit 0). The untracked `docs/screenshots/area-ajustes.png` reappeared again
    (byte-identical to `settings-general.png`, `cmp`): left for the parent to delete.
