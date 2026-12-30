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
| T1 | S1 S2 S6(docs for reads) | gentle-ai-worker (reads) | done | feat(gateway) read_preset |
| T2 | S3 S4 S5 S6 | gentle-ai-worker (writes), after T1 | pending | |
| T3 | S1-S5 | parent: verify, native review (writes), real-pedal reads then approved writes | pending | |

## Log

- **L1** (user, 2026-12-30): "También por mcp podemos listar los efectos y sus escenas? Sus ir y nam?"
- **L2** (user): "No puedes escribir?" (answered: existing writes listed; missing: direct block model change, IR/NAM
  assignment, NAM upload).
- **L3** (user): "Todo eso si es posible crealo" (answer to the proposal: reads read_preset + NAM inventory first,
  then the missing writes).
- **L4** (T1, 2026-12-30, worker): `read_preset { slot }` (S1) and the `nam` section of `inventory` (S2) implemented, read-only,
  no approval. Files: `app/Gateway/GatewayTools.Presets.cs` (new), `GatewayTools.cs` (definition, dispatch, `nam` in
  inventory), `PedalPort.cs` (`IPedalResources.ReadNamAsync`), `app/Studio/Device/NamInventory.cs` (new, real NAM reader),
  `app/Gateway.Tests/ReadPresetTests.cs` (new, 35 tests), `Fakes.cs` (`FakeResources.Nam`), `McpServerTests.cs` (29 names);
  docs: `app/Gateway/README.md`, `docs/mcp.md`, `app/AGENTS.md` (table, 29 tools).
  - **RED**: `dotnet test Gateway.Tests --filter FullyQualifiedName~ReadPresetTests` before the tool existed:
    exit 1, `Failed: 27, Passed: 8, Total: 35` (the 8 passes are the `NamInventory.Row` parser tests: that file was written
    together with the fakes so they compiled, so no pre-implementation failure was observed for the parser; the tool-list
    expectation in `McpServerTests` was updated with the implementation, not run red separately).
  - **GREEN**: same filter exit 0, `Passed: 35`; `dotnet test Gateway.Tests` exit 0, 263 passed, 0 failed;
    `dotnet test Studio.Tests` exit 0, 637 passed, 0 failed; `dotnet build Gateway -c Release` exit 0, 0 warnings, 0 errors.
  - **Facts (IR / NAM / SnapTone are model codes, not parameter words)**: the block's `Effect.Code` selects them and the
    15 parameter words are the model's own. CAB user IR n (0-19) = code `0x0a100000 + n`
    (`app/Editor/Source/Model/Catalog.cs:85`, same code in the Stock and MX42 catalogs; the catalog name is the generic
    "User IR" until `UpdateUserIrNames` renames it, which the app does on IR reads, the gateway does not). SnapTone n (0-9) =
    `0x0f000000 + n`, 0-4 in AMP, 5-9 in DST (`Catalog.cs:73`, `UpdateMxName(slot.Index<5?3:2, ...)`); slot numbers are
    n+1 as in `inventory`/`upload_snaptone`. NAM slot k (1-32) = code `0xea0b0000 | (k-1)` in the Custom catalog,
    family 11 (`app/Editor/Source/Services/Mx42NamService.cs:109`, `Mx42Model.cs:79` identity, `Mx42Model.cs:291` `WireCode`;
    ordinal 32 = NONE); the MX42 catalog names it from `Mx42NamLabels[ordinal]` (`Mx42Model.cs:268`).
  - NAM names: upstream `Mx42Integration.ReadNamNames` (`app/Editor/Source/Transport/Mx42Integration.cs:90`; also run on connect,
    `LiveEditing.cs:31`) asks service 3 op 0 per slot but folds "occupied" into the label (`NAM 05 · empty`), so a NAM
    literally named "empty" would look empty. `NamInventory.Row` repeats the same validation and keeps the flag. Core internals
    (`Mx42Integration`, `Mx42Capability`) are only visible to the `GP200 Studio` assembly, hence the wrapper in `Studio/Device`.
    Gate: `DetectedFirmware.Has(FirmwareFlags.NamNames)`.
  - **What read_preset does on the pedal**: bank read of the slot (as `read_slot`); on a Scene-capable pedal the same
    transactional export as `read_scenes` (loads the slot briefly, returns to the active preset with its unsaved edits;
    failure = refusal naming the active preset to check), but it saves no `.gpscene`; IR / SnapTone / NAM name catalogs are read
    only when the preset uses one, and a failure there only nulls the name (with a `note`). A catalog that disagrees with the
    detected firmware gives a `warning` instead of a refusal.
  - Not done / for T3: real-pedal reads (nothing here opened MIDI). Other docs still saying 28 tools: root `README.md:133`,
    `odd/tasks/docs-screenshots-mcp.md:14` (outside this task's edit surfaces).
