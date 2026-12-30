# GP-200 agent gateway, T2 (S8-S11) independent verification

Worktree `.worktrees/w-gwedit`, branch `w-gwedit`, HEAD `94bce6c`. The change under review is `3fea705` (edit_preset, reorder_chain, read_scenes, write_scene, live_set, live_revert).
This was a read-only review. Nothing was built or run, and MIDI was never opened. The tests were read, not executed.
I could not find the protocol chapters (`03-routing.md`, chapters 4/10) anywhere under `~/Documents/gp-200-presets`. The routing and Scene layout checks below compare against the upstream code that implements them instead: `Editor/Source/Model/ChainRouting.cs`, `PresetDocument.SetCustomRouting`, `Mx42Capabilities.cs` SceneLayout, and `Mx42PresetTransactions.cs`.

## Verdict per spec

| Spec | Verdict | Summary |
|---|---|---|
| S1-S7 (regression) | pass | 3fea705 does not touch the lock, the approver or McpServer. `write_preset` keeps validate → journal → approval → re-read → write → readback → finish. The new tools all run inside `CallAsync`'s semaphore and `Locked`. |
| S8 edit_preset | pass with concerns | Guarded flow, catalog range and menu validation, every change is listed in the dialog, undo works (D6, D8). |
| S9 reorder_chain | **concern** | Dual Chain bytes match upstream `SetCustomRouting`. However, `dual:false` on a serial preset silently rewrites routing, with no firmware gate and nothing listed in the dialog (D1). The Scenes policy gate is bypassed (D4). |
| S10 scenes | concern | Bank save, restore and undo are well designed and journaled. Gaps: the Scene loss can still be silent when the Scene service is partial (D2), write_scene may store BASE≠slot without saying so (D3), "read" tools switch presets (D5). |
| S11 live | pass with concerns | Never persists and needs no approval. The live readback is ignored, so "restores exactly" is never confirmed (D7). |

## Evidence of what holds

- **Guarded order** (`Gateway/GatewayTools.cs`, GuardedWriteAsync 571-709):
  1. read and plan with the first session (577-584)
  2. `journal.Begin` with the `antes.prst` and `antes.gpscene` / `nuevo.gpscene` copies (585-589)
  3. the dialog: change lines plus a keep or clear Scene note (591-606)
  4. the approval; anything but "Aplicar", or an agent cancel, stops with `cancelada` (614-619)
  5. reconnect, re-check firmware, re-read the slot and the bank, refuse on change (621-648)
  6. the last cancel check, `MarkWriting`, then the write (650-663)
  7. readback compare against `expected` (666-667), the Scene restore with its own readback (669-701)
  8. `Applied` (702)

  A mismatch becomes `Mismatch`/`ScenesLost` and is reported as an error (661-665, 697-701).
- **Undoability**: `ScenesLost` was added to `MayHaveWritten` (`WriteJournal.cs`, 3fea705 diff), and so was `Writing`. A crash between the plain write and the Scene restore therefore still leaves an undo that restores `antes.gpscene` (UndoAsync 488-513, Plan with `Keep = Parse(savedScenes)` at 501). Undo refuses when the Scene service has disappeared (497-498).
- **Parameter validation** (`Parameter` 864-885): the name must exist in the catalog's algorithm. Selectors accept only catalog menu values. Numbers must be finite and inside `info.Bounds(effect)` (the effect-dependent range of the detected catalog). Models with unknown parameters are refused (`Known` 858-860). `RequireModels` runs against `session.Catalog` before planning (354, 372, 464), and `RequireFirmware` checks catalog against detected firmware (`check` parameter).
- **write_scene** (447-484): accepts only A-H, only `index < bank.View.Count`, only Scene-owned words (`bank.View.Owns`, 472-477). `SceneBanks.WithScene` re-checks ownership and finiteness (`Mac/Device/SceneBanks.cs` 74-77).
- **Scene snapshot patching** (`SceneBanks.Rebase` 52-68): writes `stored.Chain` at `SceneLayout.Order` = 77 (`Editor/Source/Model/Mx42Capabilities.cs:18`, 11 bytes, inside Identity 66..159), BASE words at `BaseWords + 60*m + 4*i`, bypass at +660 (`BypassInState`), `HasBase` = 1, and reseals the CRC at `Revision` = 36. All of this matches the upstream layout constants. `Rebase` only runs when `SameBlocks` holds (same model code per block, same FxLoopMode and RoutingRaw, same MX42 Start/Split/End; 527-533). Scene words are indexed by block, so a pure reorder keeps their meaning.
- **Dual Chain bytes** (`Mac/Device/ChainEdits.cs` 31-64) are equivalent to upstream `SetCustomRouting` (`PresetDocument.cs:264-270`) and `ChainRouting.SetEnabled(false)` (mode 0, Send = Return = 11): mode `0x80|Split` in header +18, Send/Return at chain +6/+7, and the MX42 config Start/Split/End. `ValidMode` and the `0≤S≤Split≤R≤11` guard are kept, and empty A/B branches are allowed as upstream allows them. The checksum algorithm (byte sum, big-endian, last 4 bytes) matches `PresetDocument.cs:56/321`. Dual requires `catalog.IsMx42 && Detected.Has(Chain)` (390-391). It needs all 11 distinct blocks (437-441) and refuses unknown branch names and `order` that disagrees with `dual`.
- **Live** (LiveSetAsync 760-783, LiveRevertAsync 785-803): runs through `WithPedal`, so it holds the lock. It only calls `LiveEditing.ApplyAsync` (no STORE, `PedalPort.cs` UsbLive). The baseline is captured once per active slot and cleared when a guarded write hits that slot (653). Revert refuses when the active slot changed.
- **Concurrency**: one `SemaphoreSlim` serializes every tool (`CallAsync` 128-158). The `liveBaseline` state is only mutated inside it. Every pedal access goes through `Locked` (`TryAcquire` or refuse). The lock stays held across the approval dialog, so the app cannot connect while the human is deciding.
- **S6**: there is still no raw MIDI, firmware or FX Lab tool (Definitions 90-123). There are no `Console.Write` calls in `Gateway/*.cs`. Unknown fields inside `changes`, and unknown top-level arguments, are refused before the pedal is touched (`Changes` 809-832, `RequireKnownArguments` 948-955).
- **Dialog injection**: the new dialog text adds only catalog labels and names, numbers formatted invariantly, and the pedal preset name, which already went through the verified `OsascriptApprover` escaping. Agent-supplied strings (a module or branch name) appear only in refusal texts, never in the dialog.
- **Tests** (`Gateway.Tests/EditToolsTests.cs`) go through `harness.Call(tool, args)`, the public interface. They cover:
  - invalid edits refused without asking (57)
  - no-op edits refused (86)
  - cancel writes nothing, and undo (97)
  - incomplete order (141)
  - Dual Chain without the Chain capability (154)
  - Scene keep and Scene clear warning (223-275)
  - a failed Scene restore that is journaled and then undone (276)
  - write_scene refusals (324, 336)
  - live refusals (374, 384)

## Defects (by severity)

### D1 (medium): `reorder_chain(dual:false)` silently rewrites routing and is not firmware-gated
Where: `GatewayTools.cs:404-408`, `ChainEdits.cs:44-51`.

What happens:
- `WithoutDual` always writes mode 0 and Send = Return = 11, and writes MX42 config words.
- It does this even when the preset is not Dual. That covers serial presets with FX loop Send/Return inside the chain, or FxLoopMode 1.
- It also does it on Stock firmware or a non-MX42 catalog, because only the `dual:{…}` branch is gated.

The result:
- The dialog shows no line, because "Dual Chain: activada -> desactivada" is only added when `Dual(document)`, and the chain line only appears when the order changed.
- `SameContent` will usually differ, so the write proceeds with an empty or misleading change list.
- The FX loop position is moved or reset without the human seeing it. It is approval-gated, journaled and undoable, but the approval is not informed.

Fix: when `!ChainEdits.Dual(document)` and `dual == false`, treat it as `WithOrder` (or refuse "Dual Chain ya está desactivada"). Gate any routing rewrite behind `IsMx42 && Has(Chain)`. Always add a "Send/Return x/y -> 11/11" line whenever `RoutingRaw` or `FxLoopMode` change. Add a test: a serial preset with Send/Return not at 11, `dual:false` → refused or no routing change.

### D2 (medium): Scene loss can still be silent when the Scene service is partial
Where: `PedalPort.cs` (`Scenes` is non-null only with SceneSnapshot **and** SceneRestore **and** PresetAdmission, and `Has` = all flags, `FirmwareDetection.cs:42`), `GatewayTools.cs:582, 588, 597-600`.

What happens:
- On Custom firmware that has SceneSnapshot (`Detected.Scenes` > 0) but lacks one of the other flags, `bank` is null and `hadScenes` is false.
- write_preset, edit_preset and reorder_chain then write with no Scene warning at all.
- The spec says the dialog must warn whenever Scenes cannot be kept.

Fix: if `session.Detected.Scenes > 0 && session.Scenes is null`, add "Atención: no se pueden conservar las escenas de este preset (el firmware no ofrece restaurarlas)" to the dialog, or refuse.

### D3 (low-medium): write_scene can change the stored preset without listing it
Where: `GatewayTools.cs:482-483`, `SceneBanks.cs:85`.

What happens:
- `WithScene` builds the bundle with `Create(LivePreset, …)`, so `Stored` = LIVE with the BASE words applied, and upstream `Import` stores `BasePreset` as the slot.
- Nothing checks that `edited.Stored` equals the slot just read (`before`).
- If the exported BASE or LIVE differs from the stored preset (stale BASE words, an EXP-driven LIVE, a CAB key observation), write_scene would also rewrite the base preset.
- The readback compares against `Stored`, so the mismatch is not caught as an error, and the dialog only lists the Scene line.

Fix: in the write_scene plan, require `PresetValidator.SameContent(new PresetDocument(before), new PresetDocument(edited.Stored), catalog)`, or list the preset differences in the dialog.

### D4 (low-medium): Dual Chain bypasses the upstream `Mx42Policy.RequireScenes()` gate
Where: `ChainEdits.Routed` writes the bytes directly (`ChainEdits.cs:54-64`), whereas `PresetDocument.SetCustomRouting:266` calls `Mx42Policy.RequireScenes()` first. The gateway checks only `Has(Chain)`.

Risk: on firmware with Chain but without the Scenes policy, the gateway writes a routing the app itself would refuse to author.

Fix: also require the same policy condition (or `Detected.Has(SceneSnapshot)`), or document why it is unnecessary.

### D5 (low-medium, confirm on pedal): Scene "reads" switch the active preset and send Apply
Where: `UsbScenes.ReadAsync` → `Mx42PresetTransactions.ExportAsync` → `Transaction(Reload(slot); Backup)` (`Mx42PresetTransactions.cs:196-206, 180-194`).

What happens:
- read_scenes, and the first and second reads of every guarded write when the service exists, select another slot, come back, then re-apply the original working preset.
- That is pedal-side state traffic inside a "solo lectura" tool.
- If restoring fails mid-way, the pedal can be left on another preset, or with live edits (including the agent's `live_set`) lost. S6 says errors leave the pedal unchanged.

Fix: describe this in the read_scenes tool description and README, and surface a restore failure as an explicit error naming the slot left active. Note too that every write_preset on a Scene-capable pedal now does 2-3 of these round trips.

### D6 (low): undo after write_scene does not warn when the Scenes changed after the agent's write
Where: `GatewayTools.cs:507-508`.

What happens: the `warn` callback compares only the preset (`written` vs current), not the Scene bank. If the human edited Scenes after the agent's write_scene, undo overwrites them without the "Atención: la posición cambió…" line.

Fix: when `nuevo.gpscene` exists, also compare it with the current bank (`scenes.Same`) and warn.

### D7 (low): live_set and live_revert ignore the readback that `ApplyAsync` returns
Where: `GatewayTools.cs:776, 797`, `IPedalLive.ApplyAsync` "returns the readback".

Risk: "live_revert restores exactly" is never confirmed, and a partially applied live_set is reported as success.

Fix: compare the result with `PresetValidator.SameContent` against the candidate or the baseline, and return `verified:false` with the difference otherwise. Keep `liveBaseline` when a revert fails to verify.

### D8 (low): `SameScenes` ignores the ownership masks and the active Scene
Where: `GatewayTools.cs:536-541`.

Risk: a bank whose Owned masks changed on the pedal would pass the readback. Also, Rebase recalls BASE (Active = 255): after a kept-Scene write the pedal plays BASE rather than the Scene that was active, and this is not mentioned anywhere.

Fix: compare `Owned` too, and say "la pedalera vuelve a BASE" in the dialog or result.

### D9 (low): enabling an empty block (model None) is not refused
Where: `ApplyChanges` 897-902 has no `Known` or `IsNone` check for `enabled`. It is harmless to persist, but probably not intended.

Fix: refuse switching a block whose model is None.

### D10 (low, tests): missing cases through the public interface
- `dual:false` on a non-Dual preset (D1).
- write_scene undo restoring the bank.
- A Scene readback mismatch.
- A partial Scene service (D2).
- live readback mismatch.

The real `SceneBanks.Rebase` and `WithScene` are unit-tested (`SceneBanksTests.cs`), but the tool tests use `FakeScenes`, so the upstream import and export path is untested by design (no MIDI). That is acceptable, but it has to be covered by the on-pedal checks below.

## Must be confirmed on the real pedal (Custom 0.8.4)

1. edit_preset on a preset with Scenes:
   - the preset reads back equal to the planned one
   - the Scenes A-H owned words, the block switches and the count are identical after the plain write plus the `Import`
   - the pedal ends on BASE (D8)
2. reorder_chain (pure reorder) on a preset with Scenes: the Scenes still drive the same blocks, so the Order bytes at offset 77 are honored by the firmware.
3. Dual Chain on and off: the pedal plays Pre / A / B / Post as set, and the readback passes the CHAIN normalization accepted in `e05c330`. Then `dual:false` on a serial preset whose FX loop is inside the chain (D1).
4. write_scene:
   - only the chosen Scene changes
   - the base preset stays byte-identical (D3)
   - undo restores the previous bank
5. read_scenes leaves the same preset active, with the user's unsaved live edits intact (D5). Then pull USB mid-read and check what remains active.
6. live_set: audible, and nothing is stored (switch preset away and back → original). live_revert returns exactly to the read state, including block switches.
7. A crash or kill between the plain write and the Scene restore: the journal shows `escribiendo`, and undo restores the preset plus the Scenes.
8. The app/gateway lock during a 120 s dialog: the app shows "Pedal en uso por un agente" and does not auto-connect. This was carried over from S5.
9. The dialog renders long change lists (many changes) readably; osascript has text limits.
