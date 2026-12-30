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

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S5 | gentle-ai-worker | in progress | |

## Log

- **L1** (user, 2026-12-30): "tambien pulimos la barra del header para que este mejor organizada, el boton guardar le ponemos un icono  el idioma lo mvemos para setting y acomodamos el ... para que abra un dropdown custom y no el nativo que se ve horrible"
