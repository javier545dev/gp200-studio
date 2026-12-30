# GP-200 agent gateway — independent read-only verification

Worktree `.worktrees/w-gateway`, branch `w-gateway`, range `d87fa5b..HEAD` (2f3be3f pedal lock, 3791ea2 MCP gateway).
Spec: `odd/tasks/agent-gateway.md` S1-S7. Method: static reading only (no build, no tests run, no gateway/app run, no MIDI).
Not read in full under the evidence budget: `Gateway/README.md`, `Gateway.Tests/Fakes.cs`, `Mac/UI/Library/FullBackup.cs`/`LibraryPanel.cs` diffs, upstream `BankService.ReplaceManyAsync` internals.

## Verdict per spec

| Spec | Verdict | Summary |
|---|---|---|
| S1 MCP server, reuse of transport | **pass** | Hand-written JSON-RPC over stdio (`Gateway/McpServer.cs:14-81`); reuses `PedalDevice`/`LiveEditing`, `BankPedal`, `FirmwareDetector`, `FullBackup` (`Gateway/PedalPort.cs:30-53`, `GatewayTools.cs:174-182`). |
| S2 read tools | **pass (with concern)** | All five present (`GatewayTools.cs:40-51,104-181`). `read_slot` folder is unrestricted (D6). |
| S3 write_preset | **concern** | Approval gate is correct and fail-closed; order is right. Readback exception leaves the journal `pendiente` and un-undoable (D2); readback compares only name + 11 effects (D4); long-held session during 120 s dialog (D5). |
| S4 undo_last_write | **pass (with concern)** | Restores exact `antes.prst` bytes with approval + readback; skips failed/mismatch entries, which also means a partial/mismatched write can never be undone by tool (D3). |
| S5 exclusive lock | **fail** | Acquisition is not atomic: `TryAcquire` deletes the file before `CreateNew`, so two racing processes can both "win" (D1). Pid reuse is not detected (D7). |
| S6 refusals / no raw access | **pass** | Only 7 tools, no raw MIDI/firmware/FX Lab; stdout redirected to stderr; refusals logged. Notification-form `tools/call` still executes (D9). |
| S7 docs + tests | **concern** | Good coverage of refusal paths through `CallAsync`/MCP, but no tests for the lock race, pid reuse, readback exception, or osascript-missing through the tool (D10). README not reviewed in depth. |

## Check-by-check evidence

### 1. S3 approval gate and ordering
- Only an explicit "Aplicar" approves: `Approval.cs:40-41` requires exit 0, `button returned:Aplicar` and `gave up:false`. "Cancelar" → osascript error -128 (non-zero exit) → no. Dialog gives up after 120 s (`Approval.cs:35-36`), process killed at 135 s → `(-1,"")` → no (`Approval.cs:52-56`). osascript missing / Process.Start failure → exception caught → `false` (`Approval.cs:27-31`). Default button is Cancelar. **OK.**
- Order in `WritePresetAsync`/`GuardedWriteAsync`: extension/exists/size (`GatewayTools.cs:188-194`) → decode+checksum+completeness (`:195`, `PresetValidator.cs:11-30`) → lock → firmware/catalog match + models (`:198-199`) → read current slot + `journal.Begin` (antes/nuevo/entrada pendiente) (`:232-235`) → approval (`:239`) → `ReplaceManyAsync` (`:246`) → readback + compare (`:254-255`) → `journal.Finish` (`:257`) → mismatch thrown as error (`:259-260`). **Matches spec.**
- Cancel → `journal.Finish(Cancelled)` and refusal, nothing written (`:239-243`). Write exception → `Failed` journaled (`:248-252`).
- Gap: readback exception is not handled (D2).

### 2. Validation
- Size 44..64 KiB both on file length and bytes (`GatewayTools.cs:192-193`, `PresetValidator.cs:13-14`). Checksum and format are enforced by `PresetDocument` ctor (`Editor/Source/Model/PresetDocument.cs:66,70`). Completeness counts mirror BankService (`PresetValidator.cs:27-29`). **OK.**
- Models: `RequireModels` checks every module against `session.Catalog` (`PresetValidator.cs:33-42`). `session.Catalog` is `CatalogRuntime.Current` = the editor preference profile (`PedalPort.cs:49`, `DeviceSession.cs:27`), not literally "the detected firmware", but `RequireMatchingFirmware` refuses any Stock/Custom mismatch first (`PresetValidator.cs:45-51`), so the effective catalog equals the detected one. **OK** (Stock-vs-Custom covered by tests at `WriteToolsTests.cs:99-128`).
- `prstPath`: read-only, must end in `.prst`; any readable file is accepted, but non-PRST content is rejected by the decoder. No write via prstPath. **OK.**
- `read_slot` folder: `Path.GetFullPath(folder)` + `CreateDirectory` anywhere the user can write, silent overwrite of an existing same-named file (`GatewayTools.cs:139-145`). File name is sanitized (`:149-153`), so no traversal through the preset name; the folder itself is arbitrary (D6).
- AppleScript injection: message/title wrapped in a string literal with `\` and `"` escaped (`Approval.cs:35-38`); arguments go via `ArgumentList` (no shell). Preset names cannot break out. A NUL in a name would make Process.Start throw → treated as "no" (fail-closed). **OK**; confirm curly quotes/newlines render (see real-pedal list).

### 3. S4 undo
- Restores exactly `antes.prst` bytes (`GatewayTools.cs:208-217`) through the same `GuardedWriteAsync` (new journal entry with its own antes, approval, readback). Marks undone only after success (`:220`); a cancelled undo stays undoable (test `WriteToolsTests.cs:190`).
- If the slot changed since the agent's write, the dialog is prefixed with a warning (`:218-219`) and the current content is journaled before overwrite — no silent clobber.
- `LastUndoable` returns only `Kind=write, Status=aplicado, !Undone` (`WriteJournal.cs:49-60`): failed/cancelled writes are skipped, so after a failed write #2 the tool undoes the older write #1 (warning shown since content differs). Acceptable, but see D3.

### 4. S5 lock
- Not atomic (D1). Stale detection by `Process.GetProcessById` only (`PedalLock.cs:88-96`): pid reuse → spurious "busy" until that unrelated process exits (D7).
- Release: gateway per call in `finally` (`GatewayTools.cs:98-109`) and at process exit (`Program.cs:38`); app on `SetDisconnected` (`EditorWindow.cs:2310`) and window `Closed` (`:116`). Crash → dead pid → ignored. **OK.**
- App refuses manual and auto connect while held (`EditorWindow.cs:1454-1458,1474-1478,1499-1503`), status text "Pedal en uso por un agente" (`PedalLock.cs:15,39`). Gateway refuses while app holds (`GatewayTools.cs:89-94`).
- No deadlock at startup: all checks are non-blocking, unreadable lock counts busy only for 5 s (`PedalLock.cs:18,70-71`).
- Usability: the app auto-connects every 3 s when free (`EditorWindow.cs:1449-1462`) and the gateway only holds the lock per call, so with the app open it will re-grab the pedal between agent calls (D8).

### 5. S6
- `Definitions` has exactly 7 tools (`GatewayTools.cs:40-51`), test asserts nothing raw (`McpServerTests.cs:37`). Unknown names rejected twice (`McpServer.cs:69-70`, `GatewayTools.cs:55`).
- Every validation refusal happens before `ReplaceManyAsync`. Errors and writes logged (`GatewayTools.cs:73-81,250,258`).
- stdout: protocol writer bound to raw stdout, `Console.SetOut(Console.Error)` (`Program.cs:20-21`); grep found no `Console.Write`/`Console.Out` in `Gateway/` or `Mac/Device`. **OK.**

### 6. Serialization
- MCP loop is strictly sequential (`McpServer.cs:16-28`) and `CallAsync` takes a `SemaphoreSlim(1,1)` (`GatewayTools.cs:18,56,83`). **OK** inside one process; cross-process exclusion depends on the lock (D1). Side effect: `ping`/`notifications/cancelled` are not processed during a 120 s dialog (D5).

### 7. Tests
- Refusals exercised through `CallAsync`/MCP with fakes: invalid files (checksum, size, format, unknown model), missing file/extension, firmware/catalog mismatch, failed write, mismatched readback, app holding lock, cancel/timeout, empty journal, cancelled undo (`WriteToolsTests.cs:44-210`, `ReadToolsTests.cs:58,101`, `ApprovalTests.cs:26-41`, `PedalLockTests.cs`, `PedalLockWindowTests.cs`). Good. Missing listed in D10.

## Defects (by severity)

**D1 — High — lock acquisition race (S5, risk item 4).** `Mac/Device/PedalLock.cs:46-53`: `ForeignHolder()` → `File.Delete(path)` → `CreateNew`. A and B both see "free"; A creates and writes its lock; B then deletes A's file and creates its own. Both believe they hold the pedal — exactly the two-programs-share-the-pedal failure S5 exists to prevent (app auto-connect every 3 s vs. a gateway call makes this reachable). Fix: never delete-then-create. Either (a) keep a `FileStream` open with `FileShare.None` for the whole hold (on macOS .NET maps this to an advisory `flock`, released by the kernel on crash — also removes stale-pid logic), or (b) `CreateNew` only, and for stale takeover write a temp file and `rename` over the stale one only after re-reading that the stale content is unchanged, then re-read to confirm ownership. Add a two-instance race test.

**D2 — Medium — readback exception leaves write unrecorded/undoable (S3, S4).** `Gateway/GatewayTools.cs:254`: if `session.Bank.ReadAsync(slot)` throws after a successful `ReplaceManyAsync`, the generic catch (`:78-82`) returns "Error en write_preset", the journal stays `pendiente`, and `LastUndoable` (`WriteJournal.cs:58`) will never offer it — the pedal may be changed with no undo path via the tool. Fix: wrap the readback in try/catch, `Finish(folder, Mismatch or "sin-verificar", error)` and report "written but not verified, backup at …".

**D3 — Medium — mismatched/failed writes cannot be undone via tool.** `WriteJournal.cs:58` accepts only `aplicado`. A `verificacion-fallida` or `fallo` write may have changed the slot (partial write), yet `undo_last_write` either refuses or undoes an older, different write. Fix: allow undo of the newest `write` entry whose status is `aplicado`, `verificacion-fallida` or `fallo`/unverified (dialog already warns when content differs), or document the manual restore from `antes.prst` in the error text.

**D4 — Medium — readback compares only name + 11 effects.** `PresetValidator.cs:54-66` ignores EXP (type 12), quick (16), CTRL (15), scenes/routing and other header records. A write that corrupts those passes as `verified`. Fix: compare the decoded record set (all record types/values except volatile ones such as slot index/checksum), or compare normalized bytes as BankService does if it has such a helper.

**D5 — Medium — pedal session and MCP loop held through the 120 s dialog.** `GatewayTools.cs:232-246` reads `before`, then waits up to 120 s with the USB session open and the lock held; the MCP loop is blocked (`McpServer.cs:22`). Risks: (a) the pedal session may idle out and the write fails or lands on a stale state; (b) the user may change the slot on the pedal itself, so `antes.prst` is stale; (c) MCP clients with ~60 s tool timeouts will report failure while the write still executes after "Aplicar"; `notifications/cancelled` is ignored. Fix: ask for approval before opening the session (keep the lock), then connect, re-read the slot and refuse if it differs from the journaled `before`; document the client timeout requirement in README (or honor `notifications/cancelled` by aborting before the write).

**D6 — Low — `read_slot` folder is unrestricted and overwrites silently.** `GatewayTools.cs:139-145`. Not a pedal risk, but lets an agent create directories and overwrite `<pos> <name>.prst` anywhere writable. Fix: refuse existing files (or add `-2` suffix), optionally restrict to under the user's home / `GP200 Respaldos`.

**D7 — Low/Medium — pid reuse not detected.** `PedalLock.cs:72,88-96` only checks the pid exists. After a crash, an unrelated process with the same pid keeps the pedal "busy" (app shows "Pedal en uso por un agente"). Fix: store process start time (or use `flock` per D1) and compare; also check the process name.

**D8 — Low (usability) — app re-grabs the pedal between gateway calls.** `EditorWindow.cs:1449-1462` auto-connects whenever free; the gateway releases after each call (`GatewayTools.cs:108`). With the app open, a multi-call agent flow gets intermittent "La app está conectada" refusals. Fix: document "close the app" in README/instructions, or let the gateway hold the lock for a short session lease.

**D9 — Low — `tools/call` sent as a notification still executes.** `McpServer.cs:67-72`: no id → the tool (including `write_preset`) runs, result discarded. Approval still protects the pedal. Fix: reject/ignore `tools/call` without id.

**D10 — Low — test gaps.** No tests for: lock race (two `PedalLock` instances interleaved), pid reuse, readback throwing after write, undo after mismatch, osascript start failure through `write_preset` (only via `OsascriptApprover` unit), `additionalProperties:false` not enforced (unknown args silently ignored, `GatewayTools.cs:34`).

## Must be confirmed on the real pedal / real Mac

1. Real dialog: `osascript` shows title/message with «», curly quotes, accents and newlines from real preset names; "Cancelar" exits non-zero; "Aplicar" output is exactly `button returned:Aplicar, gave up:false`; giving up after 120 s returns `gave up:true`; Esc/closing = cancel.
2. Pedal session survives being held open ~120 s idle before `ReplaceManyAsync` (D5); the write lands on the right slot and the readback matches on Goaltoday Custom 0.8.4 (MX42 catalog) and, if available, stock 1.8.2.
3. `write_preset` with a stock-only or MX42-only model is refused on the opposite firmware; a firmware/profile mismatch is refused.
4. `undo_last_write` restores byte-identical content (compare a fresh `read_slot` with `antes.prst`), including EXP/CTRL/quick settings that the readback does not compare (D4).
5. Lock: start the app connected, call the gateway → refused; disconnect app → gateway works and the app shows "Pedal en uso por un agente" during a call; kill -9 the gateway mid-call → app reconnects; app and gateway started at the same moment never both connect (D1 — expected to be reproducible only rarely; fix before relying on it).
6. `backup_full` output equals the app's full backup for the same pedal (diff the two folders).
7. The MCP client (Pi/Claude) tool timeout is longer than 120 s, otherwise a late "Aplicar" writes while the agent believes it failed.
