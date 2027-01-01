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
| T2 | S3 S4 S5 S6 | gentle-ai-worker (writes), after T1 | done | e59f799 2ee5c29 |
| T3 | S1-S5 | parent: verify, native review (writes), real-pedal reads then approved writes | done | real pedal 2026-12-30 (read_preset, inventory, set_block_model/resource + undo); upload_nam not run |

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
- **L5** (T2, 2026-12-30, worker): S3, S4, S5 and S6 implemented, test-first with the gateway fakes (nothing opened MIDI or touched a
  pedal). Not committed. Files: `app/Gateway/GatewayTools.BlockModels.cs` (new: `set_block_model`, `set_block_resource`),
  `GatewayTools.NamUpload.cs` (new: `upload_nam`), `GatewayTools.cs` (definitions, dispatch, `GuardedWriteAsync` takes an async plan so a plan can read
  the IR/SnapTone/NAM inventory; the old synchronous plan is a wrapper), `PedalPort.cs` (`IPedalResources.UploadNamAsync`),
  `app/Studio/Device/NamLoader.cs` (new: wraps upstream `A2LiteModel` and `Mx42NamService.Upload`), `Studio/Device/AgentGrant.cs` (groups),
  tests `Gateway.Tests/BlockModelTests.cs` (29), `NamUploadTests.cs` (34), `AgentGrantTests.cs` (+7), `Fakes.cs`, `McpServerTests.cs` (32 names);
  docs `app/Gateway/README.md`, `docs/mcp.md`, `app/AGENTS.md`, root `README.md` (32 tools).
  - **Decisions.** (1) Separate tools, not an `edit_preset` option: `edit_preset`'s `changes` are parameter edits on the models the block already has, and a
    model change has its own refusals and its own dialog (parameters to factory defaults, Scenes). (2) `set_block_model { slot, module, model }`: `model` is the
    name (any case) or `0x…` code from `Catalog.ForModule(module)` (the list the app's picker offers; the refusal lists it); applied with the editor's own
    `PresetDocument.SetAlgorithm` (parameters = the new model's factory defaults; it also restarts expression/quick assignments pointing at that block, which the
    dialog lists and carries as a warning). Refused with nothing written: unknown model, same model, NONE (points to `edit_preset` enabled:false), FX Lab / Drop Tune,
    user IR / SnapTone / NAM (points to `set_block_resource`; the catalog names every user IR "User IR", so those are caught before the ambiguity check).
    (3) `set_block_resource { slot, module, ir | snaptone | nam: n }` (the clearest: not "User IR 3" names, which the catalog does not distinguish): IR only in CAB
    (`0x0a100000+n`), SnapTone 1-5 in AMP / 6-10 in DST (`0x0f000000+n`, numbered as `inventory`), NAM only in AMP (`0xea0b0000|(k-1)`, Custom catalog); the slot must
    be occupied in the inventory read in the same session (IR state != 1, SnapTone state 0, NAM `occupied`; NAM without `NamNames` is refused because occupancy
    cannot be known), same code as the block now = refused. (4) **Scenes are NOT kept** (deviation from "keep them when the firmware can"): the upstream
    `Mx42PresetBundle.Validate` (`Editor/Source/Services/Mx42PresetTransactions.cs:26-28`, also `Mx42SceneUsb.cs` identity/keys/ownership) checks per block that the
    Scene key (`SceneKeyForIdentity`) and mask (`SceneMask`) match the block's model, and `SceneBanks.Rebase` only rewrites BASE/LIVE words, so a rebased bank for another
    model would not validate on import. Building those snapshot bytes by hand without a hardware check was judged riskier than the app's own rule for "blocks change"
    (`write_preset` with other blocks): the bank is saved to the journal, cleared by the write, the dialog warns "las escenas se borrarán" (so a grant never skips it, T4 D3) and
    `undo_last_write` restores preset and bank. If a real pedal shows a bank can follow a model change, only the plan's `Keep` needs to change (T3 check on hardware).
    (5) `upload_nam { slot 1-32, file, name? }`: **a safe upload path exists**, so it is implemented, no raw MIDI: validation = `A2LiteModel.ParseWeights` (the NAM area's
    `CheckModel`; the C# port of the Goaltoday check for the native loader: WaveNet A2 Lite, 48 kHz, 1871 finite weights, head_scale = last weight; `tools/gp200_verify.py`
    covers CLO/other files and has no C# port in Studio), the name rule is upstream `Mx42NamCodec.Name`, the upload is `Mx42NamService.Upload` (preflight, recovery folder,
    chunks, commit, physical readback), reached through `Studio/Device/NamLoader.cs` because `Mx42*` internals are only visible to the Studio assembly. File rules = `upload_ir`
    (`InputFile`: inside the home folder after resolving links, read once, upload from a private copy). Needs `NamUpload` + `NamRecovery` (the app refuses without it) +
    `NamNames`; refused when the active preset uses that NAM; occupied slot = ATENCIÓN line; journal `nuevo.nam` + inventories; NoUndo always.
    (6) **S6 deviation, fail closed:** `upload_nam` is mapped to `resources` as asked, but an upload into an EMPTY NAM slot cannot be undone either (the editor has no NAM delete or read
    back), and the grant rule is "cannot be undone -> dialog", so in practice `upload_nam` always asks, empty slot included. Making the empty slot grantable is one flag on the plan,
    but the `resources` label the user reads in the app ("Subir IR a ranuras vacías y cambiar ajustes y footswitch", `AgentActions.Label` + `MacText.Agents.cs`) does not mention NAM
    and its catalog is outside this task's surfaces, so it was not widened without the user's say-so. The `edit` label ("Editar parámetros, cadena y escenas") also does not name models; same catalog constraint.
  - **RED / GREEN** (`dotnet test Gateway.Tests --filter …`, from `app/`):
    - S3+S4 (`BlockModelTests`): RED exit 1, `Failed: 29, Passed: 0, Total: 29` (`ArgumentException: Herramienta desconocida: set_block_resource` / `set_block_model`). The first GREEN run
      had `Failed: 2, Passed: 27`: the catalog ambiguity above (fixed in the tool) and an over-long preset name in my own test (fixed in the test); then exit 0, `Passed: 29`.
    - S5 (`NamUploadTests`): RED exit 1, `Failed: 34, Passed: 0, Total: 34` (unknown tool); GREEN exit 0, `Passed: 34` (first run, no changes needed).
    - S6 (`AgentGrantTests` +7, `McpServerTests` list of 32): RED `Failed: 2` of 333 (`GroupOf` returned null for the three tools; an `edit` grant did not skip the dialog for `set_block_model` /
      `set_block_resource`). The other new grant tests (no group / slot outside / Scenes / assignments / upload_nam always asks) pass before the mapping because an unmapped tool already fails closed. The
      MCP tool-list expectation was updated together with the tools, not run red separately (as in L4). GREEN: `dotnet test Gateway.Tests` exit 0, `Passed: 333, Failed: 0` (263 before + 70);
      `dotnet test Studio.Tests` exit 0, `Passed: 637, Failed: 0`; `dotnet build Gateway -c Release` exit 0, 0 warnings, 0 errors; `dotnet build Studio` exit 0, 0 warnings, 0 errors.
  - **Not done / for T3 (hardware, user-run):** real-pedal checks of `set_block_model` / `set_block_resource` (does the readback match for each family; does a preset with Scenes undo cleanly),
    `upload_nam` end to end (never run against a pedal; `Mx42NamService.Upload` itself is upstream and was not changed), and whether a Scene bank can follow a model change. Other docs still saying 28 tools:
    `odd/tasks/docs-screenshots-mcp.md:14` (outside this task's edit surfaces).
- **L6** (T2, 2026-12-30, worker): fixes for the advisory findings of native review `review-0efd42cc85440261` (approved), test-first with the gateway fakes (no MIDI). Files:
  `app/Gateway/GatewayTools.Guarded.cs`, `GatewayTools.cs`, `GatewayTools.NamUpload.cs`, `GatewayTools.BlockModels.cs`; tests in `NamUploadTests.cs`, `BlockModelTests.cs` and the new
  `BlockModelRefusalTests.cs`.
  - **R4-001** a failing inventory read after a confirmed NAM upload no longer says "No se escribió nada": `upload_nam`'s verify turns the reader's refusal into "se envió la subida a NAM 02 pero no se
    pudo releer el inventario NAM (…)", and the generic guarded flow drops a reader refusal's "No se escribió nada" from its `sin-verificar` message (so IR / SnapTone benefit too). Journal `Unverified`.
  - **R3-003** `First(...)` -> `FirstOrDefault`: before the dialog an inventory without the slot number is a refusal with nothing sent ("NAM 02 no está en el inventario NAM de la pedalera"); after the write it is
    `ActionCheck(false, …"no tiene esa ranura")` (journal `Mismatch`), no `InvalidOperationException`.
  - **R3-005** the "active preset uses this NAM" check is one helper (`RequireNamNotActive`) run in the plan and again in the post-approval recheck: refused, nothing sent, journal `Cancelled`.
  - **R3-001** `GuardedWriteAsync` gained an optional `recheck` run after the approval (same session as the slot re-read); `set_block_resource` re-resolves the IR / SnapTone / NAM slot and stops with
    `WriteJournal.Changed` and nothing sent if it is empty, unreadable or its name changed ("La ranura USER IR 02 «Mesa 2» cambió mientras se pedía la aprobación…").
  - **R3-002** the codes are right, no change: Drop Tune is `0x0400f084` in PRE (`ForModule(0)` once `SetDrop(true)`) and `0xe9000020` as the universal code in every other block (`ForFamily(slot, 0)`), both
    upstream `Mx42Model.IsDrop`; FX Lab is the `0xeb` prefix. The default catalog has no `ParametersKnown=false` entry and no ambiguous name except "User IR" (caught earlier as a resource), and `ForModule` never lists
    FX Lab or the universal Drop Tune code, so the choice was split into `ChooseModel(offered, module, currentCode, text)` (internal) and tested over hand-made entries plus a real catalog with Drop Tune on
    (enabled by reflection, `Catalog.SetDrop` is internal to the Editor assembly).
  - **R3-004** the invalid-file tests now assert the upstream reason: "not a NAM JSON model" for non-JSON / non-object files, "Native NAM requires exactly one WaveNet A2 Lite at 48 kHz, 1871 finite weights and
    matching head_scale" for the rest (including each broken field).
  - **RED / GREEN** (`dotnet test Gateway.Tests --filter "NamUploadTests|BlockModelTests"`, from `app/`): RED exit 1, `Failed: 11, Passed: 63, Total: 74`: R4-001 (message lacked the slot / said nothing was written),
    R3-003 ("Sequence contains no matching element" before the dialog, "no coincide" absent after), R3-005 (the upload went through), R3-001 (all 6 resource cases wrote the preset; the happy-path
    test saw 1 `read-ir` instead of 2). GREEN: same filter exit 0, `Passed: 74`; `BlockModelRefusalTests` exit 0, `Passed: 10` (characterization of behaviour that already held, so no RED beyond the
    `ChooseModel` extraction); R3-004 is a strengthening of assertions (the text was already there, no RED). Full: `dotnet test Gateway.Tests` exit 0, `Passed: 354, Failed: 0`; `dotnet build Gateway -c Release`
    exit 0, 0 warnings, 0 errors. Not committed.
