# Gateway: read presets structurally, NAM inventory, block model / IR / NAM writes, NAM upload

Branch `feat/studio-ai-area` (stacked; gateway work).

## Specs

- **S1** (L1-L3) `read_preset { slot }` (read-only, no approval): structured preset: name, author, routing/chain order
  (incl. Dual Chain if present), and per block: module, model name (catalog of the detected firmware), on/off,
  parameters by display name with values; CAB → IR slot number and name when it uses a user IR; AMP → NAM/SnapTone
  slot and name when it uses one; scenes summary (count, active, per scene what differs from BASE) when the firmware
  has Scenes. Same slot argument conventions as `read_slot`.
- **S2** (L1-L3) `inventory` also lists NAM slots (occupied, name) when the firmware reports NAM names
  (`NamNames` capability); unchanged output for IR/SnapTone.
- **S3** (L3) Change the model of a block directly (e.g. `set_block_model { slot, module, model }` or an `edit_preset`
  option): validated against the detected catalog, same protected write as `edit_preset` (journal, macOS approval
  listing "AMP J-120 CL -> …", readback, undo), keeps Scenes when the firmware can keep them, and states in the
  dialog what happens to that block's parameters (device defaults) and to Scenes that own them.
- **S4** (L3) Assign a user IR to the CAB block / a NAM (or SnapTone) slot to the AMP block of a preset directly,
  validated (slot exists and is occupied), same protected write and undo.
- **S5** (L3) `upload_nam`: upload a NAM model file to a NAM slot, only if the firmware reports `NamUpload`; validate
  the file first like `tools/gp200_verify.py` / Goaltoday `validateLite()`/`validate()` rules already ported in the
  repo (find them), refuse invalid files with nothing sent; same rules as `upload_ir`: overwriting an occupied slot
  cannot be undone (pedal cannot export NAM audio/data) so it ALWAYS asks the dialog, even under agent mode; files
  only from the user's home folder. If the existing app code has no safe upload path, report and stop (no raw MIDI).
- **S6** Agent mode groups: S3/S4 join `edit`; `upload_nam` joins `resources` only for empty slots (overwrite always
  asks), mirroring `upload_ir`. Docs: `app/Gateway/README.md`, `docs/mcp.md`, `app/AGENTS.md` tool tables/count;
  MCP tool-list test.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1 S2 S6(docs for reads) | gentle-ai-worker (reads) | in progress | |
| T2 | S3 S4 S5 S6 | gentle-ai-worker (writes), after T1 | pending | |
| T3 | S1-S5 | parent: verify, native review (writes), real-pedal reads then approved writes | pending | |

## Log

- **L1** (user, 2026-12-30): "También por mcp podemos listar los efectos y sus escenas? Sus ir y nam?"
- **L2** (user): "No puedes escribir?" (answered: existing writes listed; missing: direct block model change, IR/NAM
  assignment, NAM upload).
- **L3** (user): "Todo eso si es posible crealo" (answer to the proposal: reads read_preset + NAM inventory first,
  then the missing writes).
