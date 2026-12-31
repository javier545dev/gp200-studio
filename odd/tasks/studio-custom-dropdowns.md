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
| T2 | S2-S5 | gentle-ai-worker | in progress | |

## Log

- **L1** (user, 2026-12-31): "el boton de respaldo ponle un dropdown como el que tiene el menu de 3 puntos"
- **L2** (user, 2026-12-31): "todos los dropdown que sean como los de 3 puntos que no es nativo sino custom"
- **L3** (parent): T1 RED by compilation (LibraryPanel.BackupMenu missing), GREEN 24/24 LibraryPanelTests, full Studio
  1237/1237. Remaining native menus found: app/Studio/UI/Library/LibraryPanel.cs (6 MenuFlyout/MenuItem sites:
  local kebab ~l.670, Kebab helper ~l.838, BankMenu ~l.1033, SlotMenu ~l.1042), app/Studio/UI/Areas/Drum/DrumAreaWindow.cs (2).
- **L4** (user, 2026-12-31): "el boton de respaldo creo que debemos moverlo a otro lugar puede ser en el boton de 3 puntos"
