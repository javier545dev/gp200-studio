# GP-200 agent gateway: independent re-verification (read-only)

Worktree `.worktrees/w-gateway`, branch `w-gateway`, range `d87fa5b..HEAD` (2f3be3f, 3791ea2, 291f2c5, 94a3012, 0002d65).
Spec `odd/tasks/agent-gateway.md` S1-S7. Previous defects `odd/tasks/agent-gateway-verify.md` D1-D10.
Method: static reading only. I did not build, run tests, run the gateway or the app, or touch MIDI. Line numbers refer to HEAD.
Not read in full: `Gateway.Tests/Fakes.cs`, test bodies (names only), `Gateway/README.md` (grepped only), upstream `BankService.ReplaceManyAsync`, and the full `PresetComparison` (only spot-checked).

## Verdict per spec

| Spec | Verdict | Summary |
|---|---|---|
| S1 MCP stdio server, reuses transport | **pass** | Hand-written JSON-RPC (`McpServer.cs`). Reuses `PedalDevice` (now shared with the app, `Mac/Device/PedalDevice.cs`), `BankPedal`, `FirmwareDetector` and `FullBackup.WriteAllAsync` (`FullBackup.cs`, also used by `LibraryPanel.cs:1070`). |
| S2 read tools | **pass** | All five are present. `read_slot` is confined to home and never overwrites (`GatewayTools.cs:141,157-179`). |
| S3 write_preset | **pass (minor concerns)** | The approval gate fails closed. The order is now validate → backup/journal → approval (USB closed) → reconnect + re-read → write → readback over all records → journal. A readback exception is journaled. Residual: N1, N2, N4. |
| S4 undo_last_write | **pass (minor concern)** | Restores the exact `antes.prst` bytes with approval and readback. Applied, unverified, mismatched and failed writes are undoable. Residual: N3, N5. |
| S5 exclusive lock | **pass (concern)** | Acquisition is now an atomic `flock`, there are no pid checks, the kernel releases the lock on crash, and the app is gated. Residual hardening: N6, N7. |
| S6 refusals, no raw access | **pass** | Exactly 7 tools. Refusals happen before `ReplaceManyAsync`. stdout carries only the protocol, and writes go through a semaphore. Residual: N8, N9. |
| S7 docs + tests | **pass** | README documents the client timeout over 120 s and asks to close the app. New tests cover every former gap (see D10). Missing tests are listed under N10. |

## D1-D10: fixed?

| ID | Status | Evidence |
|---|---|---|
| D1 lock race | **fixed** | `Mac/Device/PedalLock.cs:62-75`: one `FileStream(OpenOrCreate, FileShare.None)` is kept open for the whole hold (an exclusive `flock` on .NET/macOS). The lock file is never deleted (`:99-109` deletes only `.owner`). Race test: `Mac.Tests/PedalLockTests.cs:109`. |
| D2 readback exception unjournaled | **fixed** | `GatewayTools.cs:329-334`: the entry gets `Stop(WriteJournal.Unverified, …)`, and `Unverified` is in `MayHaveWritten` (`WriteJournal.cs:52`). Test: `WriteSafetyTests.cs:27`. |
| D3 failed/mismatched writes not undoable | **fixed** | `WriteJournal.cs:52-66` covers Applied, Unverified, Mismatch and Failed. Tests: `WriteSafetyTests.cs:46,60,74`. |
| D4 readback compared only name + effects | **fixed** | `PresetValidator.cs:59-81` compares every record except types 0/1, the slot-index bytes of records 2/8, and the CTRL padding, using `PresetComparison.EquivalentFunctional` (MX42) or `Equivalent`. Test: `WriteSafetyTests.cs:85,99`. Whether type 1 is volatile still has to be confirmed on the pedal (list item 4). |
| D5 session held during the 120 s dialog | **fixed** | The first session is disposed before approval (`GatewayTools.cs:273-278`). After approval it reconnects (`:296`), re-checks firmware, re-reads the slot and refuses `posicion-cambiada` (`:303-308`). The lock stays held (`Locked`, `:96-101`). `McpServer.cs:47-66` runs calls off the read loop and honors `notifications/cancelled`. Tests: `WriteSafetyTests.cs:112,131,145`, `McpServerTests.cs:95`. |
| D6 read_slot folder | **fixed** | `GatewayTools.cs:154-163` (`InsideHome`) and `:166-179` (`CreateNew`, `-2` suffixes). Symlinks are not resolved (N9). |
| D7 pid reuse | **fixed** | Liveness no longer uses pids. `.owner` only names the holder in messages. Test: `PedalLockTests.cs:84,97`. |
| D8 app re-grabs between calls | **documented** | README and MCP `instructions` (`McpServer.cs:93-95`) say to close the app. The optional lease was not implemented, as noted in L3. |
| D9 tools/call without id executes | **fixed** | `McpServer.cs:52` and `:110`. Test: `McpServerTests.cs:87`. A related edge case remains (N8). |
| D10 test gaps | **fixed** | Tests for the lock race, pid reuse, readback throw, undo after a mismatch or failure, osascript failing to start through `write_preset` (`WriteSafetyTests.cs:158`), and unknown arguments (`:170`, enforced in `GatewayTools.cs:61,358-366`). |

## Checks requested

1. **S3 gate and order.** Only `exit 0` plus `button returned:Aplicar` plus `gave up:false` approves (`Approval.cs:41-42`). Cancelar exits non-zero. The dialog gives up after 120 s. The process is killed at 135 s or on agent cancel and returns `(-1,"")` (`Approval.cs:25,49-61`). An osascript that is missing or fails to start throws, which is caught and returns `false` (`Approval.cs:28-32`). Parse errors (`Decode`, `GatewayTools.cs:228`; `RequireModels`, `:233`) happen before any pedal write. Order: validate (`:220-233`) → read the slot + `journal.Begin` (`:273-280`) → approval (`:290`) → agent-cancel check (`:292`) → reconnect + re-read (`:296-316`) → `ReplaceManyAsync` (`:321`) → readback (`:329`) → compare + `journal.Finish` (`:335-337`). A mismatch is thrown as a refusal with the journal path (`:339-340`). **OK.**
2. **Validation.** Size is checked on the file and the bytes (`:224-226`, `PresetValidator.cs:13-14`). Checksum and format come from the `PresetDocument` constructor, and completeness counts mirror BankService (`PresetValidator.cs:26-29`). Models are checked against `session.Catalog`, and a Stock/Custom mismatch is refused first (`PresetValidator.cs:33-52`), so the effective catalog is the detected one. `prstPath` is only read. AppleScript text: `\` and `"` are escaped and passed through `ArgumentList` (`Approval.cs:35-39,47`), so preset names cannot inject. **OK.** Undo does not re-validate models (N5).
3. **S4.** Undo restores `antes.prst` bytes (`:244-247`) through the same guarded path, with a warning when the slot differs from `nuevo.prst` (`:252-253`). `MarkUndone` runs only after success (`:256`). A failed or cancelled undo leaves the write undoable. Nothing is overwritten silently: the current content is journaled again. **OK.**
4. **S5.** Atomic, and the kernel releases the lock on exit or crash. The gateway takes and releases it per call (`GatewayTools.cs:96-101`) and at process exit (`Program.cs:39`). The app takes it in `ToggleLiveAsync` before connecting (`EditorWindow.cs` `AcquirePedal()` before `PedalDevice.ConnectAsync`), releases it in `SetDisconnected` (`EditorWindow.cs:2307-2310`; every `live = null` path at `:1492,1528,1627,2273` calls it) and on window `Closed` (`:113-117`). Auto-connect probes `PedalBusy()` first (`:1453-1457`). The IR and SnapTone areas act only when `live` is set (`IrAreaWindow.cs:169`, `SnapToneAreaWindow.cs:222`). There are no blocking waits at startup: the longest is 2×15 ms of `Thread.Sleep` inside `TryAcquire`. **OK.**
5. **S6.** Seven tools, none raw (`GatewayTools.cs:42-53`). `Console.SetOut(Console.Error)` (`Program.cs:20-21`). A grep found no `Console.Write`/`Console.Out` in `Gateway/`, `Mac/Device`, or `Mac/Infrastructure`. Responses are serialized by the `writing` semaphore (`McpServer.cs:21-33`). **OK.**
6. **Serialization.** Calls now run concurrently on `Task.Run` (`McpServer.cs:57`), and `GatewayTools` serializes them with `SemaphoreSlim(1,1)` (`GatewayTools.cs:19,58,82`). Cross-process serialization comes from the flock. **OK.**
7. **Tests.** Refusals are exercised through `CallAsync` and the MCP loop with fakes. Coverage is good (see D10).

## New or residual defects (by severity)

**N1. Medium: a process killed mid-write leaves the entry `pendiente`, and undo then skips it.** `WriteJournal.cs:52` excludes `Pending`. If the gateway is killed after "Aplicar" during `ReplaceManyAsync` (`GatewayTools.cs:321`), for example by the client stopping the server or a SIGKILL, the slot may be partly written but `undo_last_write` either refuses or undoes an older write. Fix: before `ReplaceManyAsync`, persist a status such as `escribiendo` (approved, write started) and add it to `MayHaveWritten`. An entry still `pendiente` then provably never wrote.

**N2. Low/Medium: stdin EOF does not cancel running calls.** `McpServer.cs:35,70`: when the client disconnects, the loop ends and `Task.WhenAll(calls)` waits. A pending dialog still writes on "Aplicar" with no agent to receive the result. Fix: on EOF, cancel every token in `running` before `WhenAll`, which closes the dialog as a no.

**N3. Low: agent cancellation after approval is ignored.** `cancel` is checked only at `GatewayTools.cs:292`. The reconnect and re-read (`:296-316`) can take seconds, and a `notifications/cancelled` arriving then still writes and returns success to a client that has already dropped the request. Fix: check `cancel.IsCancellationRequested` again right before `:321`, and document that the write is committed once it starts.

**N4. Low: a cancel during the dialog is journaled and reported as a human "no".** `Approval.cs:57-61` returns false, so `GatewayTools.cs:290-291` says "La persona no aprobó…". This is fail-closed but misleading in logs and the journal. Fix: test `cancel.IsCancellationRequested` first and use the "El agente canceló" message.

**N5. Low: undo does not re-check models, and journal files are trusted.** `GatewayTools.cs:250` checks only `RequireMatchingFirmware`. If the firmware or profile changed between the write and the undo (Stock 1.8.2 ↔ Custom 0.8.4), or `antes.prst` in `~/Documents/GP200 Respaldos/agente/diario` was edited by anything with file access, undo sends models the current catalog does not have. The human still approves, but S3's model check is bypassed. Fix: also call `PresetValidator.RequireModels(document, session.Catalog)` in the undo check.

**N6. Low (hardening): the lock depends on .NET's implicit flock.** `PedalLock.cs:66` relies on .NET mapping `FileShare.None` to `flock(LOCK_EX|LOCK_NB)`. Setting `DOTNET_SYSTEM_IO_DISABLEFILELOCKING=1`, or a home directory on a filesystem without flock, silently disables S5. Fix: after acquiring, open a second `FileShare.None` handle and treat success as "locking unavailable → refuse", or P/Invoke `flock` explicitly. Also, `TryAcquire` catches only `IOException` (`:69-74`), so an `UnauthorizedAccessException` or `CreateDirectory` failure propagates. In the app this is outside the try in `ToggleLiveAsync` (exception in a UI handler). Catch it and return busy or unavailable.

**N7. Low: the `ForeignHolder` probe takes the exclusive lock briefly.** `PedalLock.cs:89` runs every 3 s from app auto-connect, and its collision window with the gateway's `TryAcquire` is covered only by 3 tries × 15 ms (`:62-69`). When a collision exhausts the retries, the gateway refuses with "Otro programa…" because the owner file was deleted on release. This is rare and fail-closed. If it shows up, widen the retry window (for example 10 × 20 ms).

**N8. Low: protocol edge cases.** (a) `tools/call` with `"id": null` does not match `request["id"] is { }` (`McpServer.cs:52`). It runs inline in the read loop (`:68`) with no cancellation support, and JSON-RPC forbids a null id anyway. Reject it with -32600. (b) Duplicate in-flight ids overwrite `running[key]` (`:56`), and the first call to finish removes the other's entry (`:62`). Reject duplicates. (c) The `calls` list is never pruned (`:20,57`), which is negligible.

**N9. Low: path checks are lexical.** `InsideHome` (`GatewayTools.cs:154-163`) uses `GetFullPath` without resolving symlinks, so a symlink under home can point outside. It writes only new `.prst` files, so the impact is small; resolve with `ResolveLinkTarget`/realpath of the existing prefix. `prstPath` (`:220-227`) accepts any `*.prst` node, so a FIFO would block the gateway in `ReadAllBytesAsync` while holding the call semaphore (not the pedal lock). Require `File.GetAttributes` to show a regular file. `~` is not expanded, so relative paths resolve against the gateway's cwd. Document that.

**N10. Low: journal order uses local time.** `Program.cs:24` passes `() => DateTime.Now`, and `LastUndoable` orders by folder name (`WriteJournal.cs:30,58`). At the DST fall-back hour, a newer write can sort before an older one, and undo then targets the wrong entry. Fix: use UTC in the id, or a monotonic sequence number, while keeping local time inside `entrada.json`.

**N11. Info: missing tests.** There are no tests for N1 (kill during write), N2 (EOF with a pending dialog), N5 (undo with models outside the catalog), or `TryAcquire` throwing `UnauthorizedAccessException`.

No High defects found.

## Must be confirmed on the real pedal / real Mac

1. Real osascript dialog: «», accents, newlines and quotes from real names render. Cancelar and Esc exit non-zero. The exact output on Aplicar is `button returned:Aplicar, gave up:false`. 120 s with no answer returns `gave up:true`. Killing osascript (agent cancel) closes the dialog.
2. The flock actually excludes on this Mac: start the app connected, then call the gateway → refused. Disconnect the app, run a gateway call → the app shows "Pedal en uso por un agente". `kill -9` the gateway mid-call → the app reconnects on its next tick. Confirm `DOTNET_SYSTEM_IO_DISABLEFILELOCKING` is not set in the MCP client environment.
3. Close, approve, reconnect: the second `LiveEditing.ConnectAsync` right after the first session's release works on Goaltoday Custom 0.8.4 (and stock 1.8.2 if available), and the write lands on the right slot.
4. Readback `verified: true` on both firmwares for a normal preset. Record type 1 (dropped by `Comparable`) holds nothing a user can change, and bytes 0-1 of records 2 and 8 are only the slot index. A preset differing only in EXP/CTRL/quick reports a mismatch if the pedal drops it.
5. Writing to an empty slot: `before` must decode (`GatewayTools.cs:278-280`, `WriteJournal.cs:36`). Otherwise writes to empty slots fail with a generic error.
6. Change the slot on the pedal while the dialog is open → `posicion-cambiada`, nothing written.
7. `undo_last_write` restores byte-identical content: compare a fresh `read_slot` with `antes.prst`.
8. `backup_full` matches the app's full backup for the same pedal (diff the folders).
9. The Pi/Claude MCP client timeout is above 120 s, and a client-side timeout sends `notifications/cancelled`, which closes the dialog.
