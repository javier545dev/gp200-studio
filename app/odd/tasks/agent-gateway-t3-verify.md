# Gateway T3 (S12-S15) independent verification

Worktree `.worktrees/w-gwt3`, branch `w-gwt3`, commit `22e03bf` (docs `3159bdf`). This was a read-only review: no build, no tests run, no pedal or MIDI.
Scope: the new tools only. The S1-S11 safety model (lock, approval, journal, readback) is checked to see that it still holds for them.
Note: the protocol file `06-resources.md` is not in this repository or its parent, so the IR rules were checked against
the app's own path (`IrService`, `Mac/UI/Areas/Ir/IrAreaWindow.cs:232`).

## Verdict per spec

| Spec | Verdict | Summary |
|---|---|---|
| S12 drums | **concern** | save_drum_pattern is guarded correctly: whole bank journaled, `changed == 1` confirm, 100-pattern readback, undo touches one pattern. audition_drums changes the drum tempo and the active pattern without approval or journal, and never restores them (D3). |
| S13 library | **concern** | Every touched slot and its Scene bank is journaled, re-read before writing, read back, and undo restores every slot (swap and move restore both). The readback never checks that a slot expected to have *no* Scenes really has none (D4). |
| S14 IR/SnapTone | **concern** | Inventory is saved before and after. The dialog says when a slot is overwritten. The catalog readback checks that every other slot is unchanged. Gaps: undo ordering around non-undoable entries (D1), SnapTone bytes re-read from disk after approval (D2), input files not confined to home and not checked as regular files (D5), and smaller items (D6, D7). |
| S15 footswitch/settings | **pass** | Ranges are checked before journal and dialog (upstream builders). Only the named selector or footswitch slot is written. The re-check compares only the edited settings. Readback verifies each edit. Undo applies the old values, and a partial failure is reverted correctly because unchanged edits are filtered out (`GatewayTools.Settings.cs:214`). |
| S3/S4 model for T3 | pass | `GuardedActionAsync` (`GatewayTools.Guarded.cs:22-112`) runs: plan with a short session (31), journal `BeginAction` (32), dialog (52), cancel or no approval leads to `cancelado` with nothing sent (53-55), reconnect and refuse on change with `posicion-cambiada` (57-77), `MarkWriting` (79), write (81-87, `fallo`), readback (88-101, `sin-verificar` / `verificacion-fallida` reported as an error), then `aplicado` (102). Only an explicit "Aplicar" with `gave up:false` approves (`Approval.cs:41-42`). Any osascript failure means no (`Approval.cs:28-32`). AppleScript text is escaped (`Approval.cs:38`). |
| S5 lock | pass (unchanged) | `PedalLock` was not touched by 22e03bf. Every T3 write and read goes through `Locked`/`WithPedal` (`GatewayTools.cs:172-185`). T3 undo dispatches before `UndoAsync`'s own `Locked` (`GatewayTools.cs:577` vs `585`), so the lock is never nested. |
| S6 exposure | pass | No raw MIDI, firmware or FX Lab tool (test `NewToolsAreListedAndFirmwareOrMidiStillAreNot`, `T3ToolsTests.cs:510`). Refusals are `GatewayRefusal` with "no se envió nada". There is no `Console.Write` in `Gateway/*.cs`. |
| Serialization | pass | All tool calls are serialized by `one` (`GatewayTools.cs:19,112,158`), and the pedal is held through the file lock. |
| Tests (S7) | concern | 27 tests in `Gateway.Tests/T3ToolsTests.cs` go through `harness.Call` (the public tool interface) and cover cancel, changed, mismatch, bad input and refusals. The D1, D2 and D4 paths are not covered. `AuditionDrumsPlaysInRamWithoutApprovalAndStoresNothing` (`:112-126`) asserts that the tempo stays changed to 96, which locks in D3. |

## Defects

### D1 (medium): undo_last_write skips non-undoable entries and can delete or revert newer work
`WriteJournal.LastUndoable` skips every entry with `NoUndo` (`Gateway/WriteJournal.cs:118-120`). The comment there says such an entry "never touches a preset slot, so undoing an older write stays coherent". That is wrong for IR:
1. upload_ir puts A into empty slot 5. This entry can be undone.
2. upload_ir puts B over slot 5. This overwrite has `NoUndo`.
3. undo_last_write skips entry 2 and undoes entry 1. `UndoIrAsync` deletes slot 5, which now holds B.

It warns only when the names differ (`GatewayTools.Resources.cs:132-133`). Re-uploading a fixed version under the same name deletes it with no warning.
After a SnapTone upload, undo_last_write also silently targets an older, unrelated write. The dialog names it, but the agent may think it is undoing the SnapTone.
Fix: in `UndoIrAsync`, refuse when any newer journal entry with status may-have-written targets the same IR slot. More generally, refuse undo when the newest may-have-written entry is `NoUndo` and tell the agent so, unless an explicit entry id is given. Add a test for each case.

### D2 (medium): upload_snaptone uploads the file from disk after approval, not the validated bytes
The CLO is read and validated before planning, and those bytes are journaled as `nuevo.clo` (`GatewayTools.Resources.cs:162-163,179`). The write passes the **path** again: `LoadSnapToneAsync(full, …)` (`:184`) leads to `SnapToneImportService.LoadAsync(SnapToneLibrary.Archive(work, clo), …)` (`Gateway/PedalPort.cs` UsbResources). That re-reads the file up to 120 s or more later, after the human approved. If the file changes in that window, an unvalidated file different from the journal copy is uploaded.
Fix: write the validated bytes to the journal folder (already done) and upload from that copy, or from a private temp copy created before planning.

### D3 (medium; confirm on the pedal): audition_drums changes device state with no approval, journal or restore
`AuditionDrumsAsync` selects the target pattern (`GatewayTools.Drums.cs:287`, `SelectAsync`) and changes the drum tempo through the same settings path set_setting guards: `Settings.ApplyAsync(DeviceSettings.SetDrum(2, wanted))` (`:289`). Neither is restored afterwards, and there is no drum-revert tool. The pattern bytes stay in RAM (good), but if the pedal keeps the drum BPM or the selected pattern across power cycles (global record `0x1001/0x1002`), audition persists a change. The spec says "play live without saving".
Fix: restore the previous tempo and selection (an `audition_drums {stop:true}` or `drums_revert` mirroring live_revert), or leave the tempo out of audition. Find out on the pedal whether these values survive a power cycle. Update the test that asserts the tempo stays at 96.

### D4 (medium-low): bank-operation readback does not check that Scenes are absent where none are expected
`BankOperationAsync` verify checks Scenes only when `expect.Scenes is { }` (`GatewayTools.Library.cs:159-164`). Cases:
- swap where only one slot had Scenes;
- move onto a destination whose source had none;
- undo of those, where a slot without journaled Scenes gets a plain `ReplaceManyAsync`.

In all of them the slot expected to have **no** Scene bank is never checked. If the MX42 transaction or the plain write leaves stale Scenes behind, readback still says `verified: true`.
Fix: when `session.Scenes` is available and the expectation has no Scenes, read the bank and require `!View.HasScenes`. Add a fake-based test.

### D5 (low): input files are not confined to home and not checked as regular files
`InputFile` (`GatewayTools.Resources.cs:35-45`) and `PatternFile` (`GatewayTools.Drums.cs:140-147`) accept any absolute path and follow symlinks. The error message says "o no es un archivo normal", but there is no regular-file check. FIFOs and devices are rejected only by accident (length 0). read_slot is restricted to `GatewayPaths.AllowedRoot`, and the inputs should follow the same policy.
Fix: require the resolved path (after `ResolveLinkTarget`) to be inside `paths.AllowedRoot`. Reject a link target, directory or special file by checking `File.GetAttributes` / `FileSystemInfo.LinkTarget`, or `UnixFileMode` plus a `FileStream` opened with `FileOptions` to check that the file is regular.

### D6 (low): IR journal copy and the bytes sent come from two separate reads
`IrService.ReadWav(full, …)` parses the file (`GatewayTools.Resources.cs:84`), and `File.ReadAllBytesAsync(full)` reads it again for `nuevo.wav` (`:89`). A change between the two reads makes the journal disagree with what was sent.
Fix: read the bytes once and parse from them (or from a temp copy of them).

### D7 (low): two definitions of an occupied IR slot
Upload decides "occupied" with `IrInventory.Occupied` (`State != 1 && Name.Length > 0`, `Mac/UI/Library/IrInventory.cs:11`). Undo and readback treat a slot as empty only when `State == 1` (`GatewayTools.Resources.cs:131,142,144`). A slot with `State != 1` and an empty name counts as empty: no "sobrescribe" warning, and the upload is undoable by deletion even though it overwrote real data.
Fix: use one rule. Treat `State == 1` as empty and everything else as occupied, so a nameless slot gets the overwrite warning and `NoUndo`.

### D8 (low): test gaps
There are no tests for D1 (undo after an IR overwrite with an older undoable entry), D2 (CLO changed after approval), D4 (stray Scenes after a swap or move) or a partial multi-edit set_footswitch failure followed by undo. The audition test should assert the state is restored (D3).

## Checked and fine (evidence)
- Drum bank save: the whole bank is journaled before asking (`GatewayTools.Drums.cs:335`). The re-check compares the full bank (`:339-343`). The upload is refused unless exactly one pattern differs from what the pedal holds (`:346-348`, upstream confirm callback). All 100 patterns are read back (`:350-356`). Undo rebuilds from the current bank with only the journaled slot replaced (`:329-330,361-367`), and warns when the slot changed after the agent's save (`:331-332`). Retimed patterns without Drum Length are refused before asking (`RequireLength`, test `:174`). The app's grid uses the same factory lengths (`Mac/UI/Areas/Drum/DrumAreaWindow.cs:131-132`).
- Library: on the Custom catalog without full Scenes the operation is refused, matching upstream `Mx42Policy` (`GatewayTools.Library.cs:104-105`). The journal gets `antes-<pos>.prst` and `.gpscene` for every slot (`:112-116`). The re-check covers preset and Scenes (`:125-137`). The live baseline is dropped when the active slot is touched (`:140`). Undo re-validates models against the current catalog (`:222`) and refuses when Scenes cannot be restored (`:223-224`). The move dialog says when it replaces a preset (`:72-74`), matching the app's library (`Mac/UI/Library/LibraryPanel.cs:989-999`).
- Rename: names are checked as 1-16 printable ASCII (`GatewayTools.Library.cs:22-32`). Pedal-supplied names in the dialog are escaped for AppleScript (`Approval.cs:38`).
- IR: the app's conversion is used (`IrService.ReadWav(…, useLeftChannelForStereo24: true)`, same as `IrAreaWindow.cs:232`). Names go through `IrService.CanonicalName` and must be ASCII, 1-16 characters (`GatewayTools.Resources.cs:26-32`). WAV size is 44 B to 64 MiB. The catalog must have exactly 20 IR / 10 SnapTone slots (`:47-59`). Readback confirms the name with `IrService.ImportConfirmed`, retried 3 × 250 ms (`:65-74,112-116`), and every other slot is unchanged. The transport runs under `DeviceMidi.OperationGate` (`PedalPort.cs` UsbResources).
- Settings: `SetGlobal`/`SetEq`/`SetFootswitch` range checks run before the journal (`GatewayTools.Settings.cs:216-224`). Footswitch arguments are strict: an exact key set, TAP or HOLD, and combinations TAP only (`:162-197`). Undo accepts only `global|eq|footswitch` from the journal (`:255-256`).

## To confirm on the real pedal (user-run session, full backup first)
1. audition_drums: after a power cycle, check whether the drum BPM and selected pattern changed by audition are still there (D3).
2. save_drum_pattern on Custom 0.8.4: the upload changes exactly one pattern, and the readback of the whole bank matches after reboot. Check also with a bank that already holds retimed (Drum Length) patterns.
3. undo of save_drum_pattern restores the pattern byte-for-byte.
4. swap_presets / move_preset / rename_preset with Scenes on one or both slots: the Scenes follow the preset, and the slot without Scenes ends up with none (D4). Undo restores both slots and their Scenes.
5. move_preset onto an empty slot and its undo: the source slot becomes empty again (`BankService.IsCleared`) and shows as empty in the app's library.
6. upload_ir into a free slot: the audio is correct by ear, and the catalog shows the name. Undo deletes it and the slot reads `State == 1`.
7. upload_ir over an occupied slot: the dialog text says "sobrescribe", and undo_last_write does not touch it (D1).
8. upload_snaptone with a final `.clo`: the catalog name with 15 vs 16 characters (1.8.2 truncation), and that the tone sounds right.
9. set_footswitch and set_setting: each change persists after a power cycle, and undo restores it. Check also that changing "MIDI In Source" / "Input CH USB" does not cut off the editor's own USB control.
10. The app refuses to connect while the gateway holds the lock during a T3 approval wait (120 s), and recovers afterwards.
