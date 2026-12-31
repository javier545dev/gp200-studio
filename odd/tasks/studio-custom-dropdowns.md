# Studio: every dropdown uses the custom themed menu

Branch `feat/effect-artwork` (UI polish continues there).

## Specs

- **S1** (L1) "el boton de respaldo ponle un dropdown como el que tiene el menu de 3 puntos": done in c5bd9f8 (Respaldo
  opens `HeaderMenu` with "Respaldar los 256 presets" / "Restaurar un respaldo…").
- **S2** (L2) "todos los dropdown que sean como los de 3 puntos que no es nativo sino custom": every remaining
  MenuFlyout / ContextMenu in GP200 Studio is replaced by the app's `HeaderMenu` (same look: Surface1, 1 px Line2
  border, radius 10, shadow, icon + label rows, separators, keyboard navigation, light dismiss): the preset list bank
  menu, slot kebab menu, "En este Mac" kebab menu, and the Drum area menus (and any other found). Items, actions,
  enabled states and confirmations stay the same.
- **S3** ComboBox dropdown popups (model selector, EQ ON/OFF, latency, settings combos…) get the same visual style as
  `HeaderMenu` through a shared theme style (surface, border, radius, shadow, row height, hover/selected colors), so
  every dropdown in the app looks alike; behaviour unchanged.
- **S4** Tests (headless): no MenuFlyout/ContextMenu/MenuItem left in app/Studio (a guard test that scans the visual
  tree of the main areas or the source), each converted menu opens a HeaderMenu with the same items in order, actions
  still fire; ComboBox popup style applied.

- **S5** (L4) "el boton de respaldo creo que debemos moverlo a otro lugar puede ser en el boton de 3 puntos": the
  "Respaldo" button leaves the PRESETS panel header; its two actions ("Respaldar los 256 presets", "Restaurar un
  respaldo…") move into the header "…" menu as a separate group (after a separator), with the same icons and the same
  behaviour and guards (connection/busy checks, confirmation, backup folder rules) as today. Docs that say
  "Presets → Respaldo/Backup" point to the "…" menu.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1 | parent inline | done | c5bd9f8 |
| T2 | S2-S5 | gentle-ai-worker | done | feat(studio) custom dropdowns |

## Log

- **L1** (user, 2026-12-31): "el boton de respaldo ponle un dropdown como el que tiene el menu de 3 puntos"
- **L2** (user, 2026-12-31): "todos los dropdown que sean como los de 3 puntos que no es nativo sino custom"
- **L3** (parent): T1 RED by compilation (LibraryPanel.BackupMenu missing), GREEN 24/24 LibraryPanelTests, full Studio
  1237/1237. Remaining native menus found: app/Studio/UI/Library/LibraryPanel.cs (6 MenuFlyout/MenuItem sites:
  local kebab ~l.670, Kebab helper ~l.838, BankMenu ~l.1033, SlotMenu ~l.1042), app/Studio/UI/Areas/Drum/DrumAreaWindow.cs (2).
- **L4** (user, 2026-12-31): "el boton de respaldo creo que debemos moverlo a otro lugar puede ser en el boton de 3 puntos"
- **L5** (worker, T2, 2026-12-31): S2-S5 implemented, uncommitted.
  RED: `NoNativeMenusTests` failed listing the 13 native-menu lines (LibraryPanel.cs 539-1068, DrumAreaWindow.cs 689/693);
  `DropdownStyleTests` 3 failed (PopupBorder Surface1 expected, Fluent `#f2f2f2` found); the per-menu tests failed to compile
  (`LibraryPanel.OpenMenu`, `DrumAreaWindow.CellMenu` missing). GREEN: after the change the 7 test classes touched = 112/112
  (`DropdownStyleTests`, `DropdownInstallTests`, `NoNativeMenusTests`, `LibraryPanelTests`, `HeaderPolishTests`, `ShellLayoutTests`,
  `DrumGridTests`), full `dotnet test Studio.Tests` 1265/1265 (was 1237), `dotnet build Studio` 0 warnings 0 errors.
  S2: LibraryPanel local kebab, `Kebab` helper, `BankMenu`, `SlotMenu`, right-click menus of pedal and local rows and the Drum
  cell chooser are `HeaderMenu` (`LibraryPanel.OpenMenu`, `DrumAreaWindow.CellMenu`); a kebab builds its menu on click, anchored to
  the clicked button, hosted in the row's panel while open, closed by `RebuildPedalRows`/`RebuildLocal`; `HeaderMenu.ConsumeRecentDismissal()`
  keeps the "press on the anchor closes, does not reopen" rule for per-click menus. Only "Exportar .prst" got an icon.
  S3: `UI/Controls/DropdownStyles.cs` (row styles as Avalonia styles; the frame is set when the ComboBox template is applied because
  Fluent's template values outrank style setters), installed once into `Application.Styles` by `DropdownStyles.Install()` from
  `EditorWindow`, `AreaView` and `LibraryPanel`; `App.cs` is outside T2's surface, one call in `App.Initialize` would be the tidier home.
  S5: "Respaldo" button, `LibraryBackupHost` and `LibraryPanel.BackupMenu` removed; the header "…" menu is Importar, Guardar como,
  Exportar | Deshacer, Rehacer | Respaldar los 256 presets (Icons.Backup), Restaurar un respaldo… (Icons.Import), calling
  `LibraryPanel.StartBackup/StartRestore` (= `Fire(BackupAsync/RestoreAsync)`, same `RequirePedal` guard, no new write path).
  Not done (outside the surface): README.md:52 and docs/reddit/*.md say "Presets → Backup"; design/editor-signal-flow/REPORT-04.md:100;
  the confirmation text "…desde «Respaldo», usa antes «Respaldar los 256 presets»" (MacText.cs:104, LibraryPanel.Backup) still names the old button.
  Screenshots regenerated (26 ok); `area-ajustes.png` reappeared untracked.

- **L6** (parent): confirmation text no longer names the removed button ("Para poder restaurar todo después, usa antes «…» → «Respaldar los 256 presets»."); README and Reddit drafts say the "…" menu. Full Studio 1265/1265, build 0 errors.
