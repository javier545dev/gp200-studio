# "Efectos" area: browse every effect of every type

Branch `feat/macos-port`.

## Specs

- **S1** (L1/L2) A rail area "Efectos" (above Firmware, icon in the rail style) shown as an in-window view like the other
  areas: the whole effect catalog grouped by type (PRE, WAH, DST, AMP, NR, CAB, EQ, MOD, DLY, RVB, VOL) with the count
  per type, a search box across all types, and a type filter.
- **S2** Each model shows its source mark, the same as the effect picker (catalog, device: FX Lab installed / NAM name,
  "no verificado"); without Custom detected the view says the list is the app catalog only.
- **S3** Selecting a model shows its card: type, name, parameters with range, step and default.
- **S4** "Usar en el bloque" applies the model to the block of its type in the open preset through the same model
  change path as the picker (live edit, undo, unsaved chip), then returns to the Editor with that block selected;
  disabled with a reason when no preset is open or the model is read-only ("no verificado").
- **S5** Artboard 04 language (AreaView kit), every string through MacText.T, tests for grouping, counts, search,
  marks, card, apply path and disabled reasons.

## Tasks

- T1 S1-S5 (worker `.worktrees/w-fx`).

## Log

- **L1** (user, 2026-12-29): "tambien tenemos alguna seccion para listar todos los efectos de todo tipo"
- **L2** (user, after the proposal): "si"
- **L3** (ef18d06, merged): Efectos area (rail above Firmware). Mac 433/433, Ai 61/61, Core 12/12.
