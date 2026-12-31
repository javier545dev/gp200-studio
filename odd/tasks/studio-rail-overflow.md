# Studio: rail overflow menu and user order / pinning

Branch `feat/studio-ai-area`.

## Specs

- **S1** (L1) "si la pantalla es muy chica salgan un icono de tres puntos para ver las demas funcionalidades": when the
  window is too short for every rail item, the items that do not fit move into a "…" (Más) button at the end of the
  top group; it opens the app's custom themed dropdown (same look as the header `HeaderMenu`) listing the hidden areas
  with icon + label; choosing one opens that area. The selected area, if hidden, is shown highlighted inside the menu
  and the "…" button gets the selected marker. Recomputed on resize. The logo and the docked Perfil/Ajustes stay.
- **S2** (L1) "la opcion de ordenar o fijar para que el usuario pueda tener control de lo que ve primero o no": the user
  can pin areas (pinned areas are always visible, never moved into "…") and reorder the top-group areas. Entry points:
  right-click (context menu, themed) on a rail item → "Fijar" / "Quitar fijación", "Subir", "Bajar"; and in the "…"
  menu a "Personalizar barra…" item opening a small themed panel/list with the areas, pin toggles and up/down (or drag)
  plus "Restablecer orden". Order and pins persist in the app data folder (AppPaths.Root, historical name kept; corrupt
  or missing file = default order). New areas added in future versions appear at the end of the user order.
- **S3** Keyboard: Cmd+1..9 keep pointing to the same areas as today (bound to areas, not positions), so a custom order
  never changes a shortcut. Rail items in "…" remain reachable by keyboard (menu navigation like HeaderMenu).
- **S4** Strings via MacText.T (ES→EN); tests (headless); screenshots regenerated.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S4 | gentle-ai-worker | in progress | |

## Log

- **L1** (user, 2026-12-31): "podemos hacer que si la pantalla es muy chica salgan un icono de tres puntos para ver las demas funcionalidades, la opcion de ordenar o fijar para que el usuario pueda tener control de lo que ve primero o no"
- **L2** (parent decisions): shortcuts stay bound to areas (no surprise when reordering); Perfil/Ajustes stay docked
  at the bottom; "…" lives at the end of the top group.
