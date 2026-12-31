# Studio: IR auto-read with reload, SnapTone list like IR

Branch `feat/studio-ai-area`.

## Specs

- **S1** (L1) "el ir que al llegar a la pagina automaticamente lea los bancos": opening the IR area reads the IR slots
  from the pedal automatically when connected (no manual "Leer" first); offline: the usual empty/offline state, no
  error. Avoid re-reading on every visit if the data is fresh in this session, unless the pedal changed.
- **S2** (L1) "ponermos un boton de reload en la parte de arriba": the IR area header gets the icon-only reload button
  (`AreaKit.ReloadButton`, tooltip "Recargar") that re-reads the slots.
- **S3** (L1) "para los snaptone vamos a ponerle un listado tal como lo hace el ir": the SnapTone area shows its slots
  as a list with the same structure and behaviour as the IR list (slot number, name, occupied/empty, selection,
  actions), with the same auto-read on arrival and the same reload button.
- **S4** Strings via MacText.T; tests (headless, fakes; never MIDI); screenshots regenerated.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S4 | gentle-ai-worker | in progress | |

## Log

- **L1** (user, 2026-12-30): "hay un cambio de quedebemos hacer el ir que al llegar a la pagina automaticamente lea los bancos y ponermos un boton de reload en la parte de arriba, y para los snaptone vamos a ponerle un listado tal como lo hace el ir"
