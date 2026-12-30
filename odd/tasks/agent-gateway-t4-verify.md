# Gateway T4 verification: S16-S17 (agent permissions in the app, dialog timing)

Worktree `.worktrees/w-agentperm`, commits `5684978` (app agent mode) and `fdd6278` (gateway honors app grants),
reviewed read-only against `odd/tasks/agent-gateway.md` S16-S17 (diff `b7ad0d7..HEAD -- Gateway Mac`). Nothing was
built, run or connected; no MIDI was opened. Line numbers refer to HEAD `94e3430`.

## Verdicts

| Spec | Verdict | Summary |
|---|---|---|
| S16 grant fails closed on file/process anomalies | **pass** | missing, corrupt, partial, old version, null fields, bad ranges, dead pid, reused pid (start time), action or slot outside the grant all fall back to the dialog |
| S16 grant authenticity ("only while that app process is alive") | **FAIL** | the grant carries no secret and the gateway never checks that `Pid` is the GP200 app: any same-user process (the agent's own shell, `write` tool) can forge it (D1) |
| S16 agent cannot create/extend a grant **through gateway tools** | **pass** | no gateway tool can write `agent-grant.json` |
| S16 never-skipped list | **concern** | IR overwrite, upload_snaptone, undo always ask; but `write_preset` that destroys unreadable scenes is not undoable and still uses the grant (D2) |
| S16 every touched slot covered | **pass** | swap/move/rename pass both/all slots |
| S16 app side (delete on off/close/startup, no pedal while on, journal list, MacText) | **pass** | minor notes D6, D8 |
| S16 journal "aprobado por permiso" | **pass** | |
| S17 50 s dialog, cancel/timeout never writes | **pass** with concern | 50 s counts only the dialog, not the whole call (D5) |
| S1-S15 safety model still holds for the changed approval path | **pass** | validation, journal-before-approval, readback, undo unchanged; warnings now invisible with a grant (D3) |

## Evidence

### Grant parsing and validation (fail closed)

- `Mac/Device/AgentGrant.cs` `Refusal(...)` (~l.108-126): tool group null -> refusal; `File.Exists` false -> refusal;
  `Read` returns null on IO/JSON errors; `Version != 1`, null `Actions`/`Slots`, `Pid <= 0`, null or invalid range ->
  refusal; `Dead()` requires `startOf(pid) == grant.ProcessStart` (dead pid or reused pid with another start time ->
  refusal); action group by ordinal match; every slot must be in a range; any exception -> refusal string. Never throws.
- Partial file: `AgentGrants.Write` writes `<path>.<pid>.tmp` then `File.Move(..., overwrite: true)` (atomic rename).
  A truncated file deserializes to an error or to defaults that fail the checks above.
- Clock skew: `Created` is never used; validity depends only on the kernel start time of the pid, so wall-clock skew
  cannot extend a grant. (Start time is converted local -> UTC; a time-zone change between app start and gateway start
  can only cause a mismatch, i.e. fail closed: D7.)
- Tests: `Gateway.Tests/AgentGrantTests.cs` l.62-90 theory (`stale-pid`, `wrong-start`, `corrupt`, `slot-out`,
  `action-not-allowed`, `bad-range`, `old-version`) through the public tool interface, each asserting the dialog was
  asked and a "no" wrote nothing.

### Gateway approval path

- `Gateway/GatewayTools.Grant.cs:19-31` `ApproveAsync`: `undoable == false` -> forced refusal "no se puede deshacer";
  grant accepted only when `refusal is null && !cancel.IsCancellationRequested`; otherwise the old
  `approver.ApproveAsync` dialog. Journal `Approval` set to "aprobado por permiso" / "aprobado en el diálogo"
  (`WriteJournal.cs` `MarkApproval`, field `Approval`).
- Only two call sites: `GatewayTools.cs:713` (preset writes: write_preset, edit_preset, reorder_chain, write_scene,
  undo -> `[slot]`, `undoable: true`) and `GatewayTools.Guarded.cs:54` (bank, drums, IR, SnapTone, settings,
  footswitch; `touched = p.Target == BankTarget ? p.Slots ?? [p.Slot] : []`, `undoable: p.NoUndo is null`). Both still
  check `cancel` right after approval (`GatewayTools.cs:715`, `Guarded.cs:55`) and again before the write
  (`GatewayTools.cs:751`, `Guarded.cs:80`).
- Order unchanged: plan/validate -> `journal.BeginAction` with the before files (Guarded.cs:32, GatewayTools.cs
  equivalent) -> approval -> re-open session, re-read, write -> readback -> `journal.Finish`.
- Never-skipped: `AgentActions.GroupOf` has no entry for `undo_last_write`, `upload_snaptone` (AgentGrant.cs Groups
  dictionary) -> always the dialog; `upload_snaptone` also sets `NoUndo` (`GatewayTools.Resources.cs:211,227`); IR
  overwrite sets `NoUndo` when the slot is occupied (`Resources.cs:149`) -> `undoable: false` -> dialog. Tests
  `AgentGrantTests.cs` l.107 and l.121.
- Slot coverage: swap and move pass `[first, second]` / `[source, destination]` to `BankOperationAsync`
  (`GatewayTools.Library.cs` ~l.55-67) which becomes `ActionPlan.Slots` (l.121-123) -> every touched slot is checked.
  Test `Every_touched_slot_of_a_bank_operation_must_be_inside_the_ranges` (l.92).
- No gateway tool can produce the grant: `read_slot` writes only `<name>.prst` with `FileMode.CreateNew`
  (`GatewayTools.cs:272-284`) inside the realpath-checked home (`InsideHome`, l.231-238); `backup_full` writes to
  a timestamped folder under the agent backups root (l.314); the journal root is fixed. None writes a `.json` named
  `agent-grant.json` and none follows a caller-supplied symlink to it. No tool exposes the grant path or lets the
  agent change actions/ranges.

### S17 timing

- `Gateway/Approval.cs`: `DefaultSeconds = 50`, `KillMargin = 5`, `SecondsFrom` accepts 5-300 only
  (`NumberStyles.None`, invariant), set once in `Program.cs`. AppleScript `giving up after {Seconds}`; process killed
  at `Seconds + 5`; `Approved` requires exit 0, `button returned:Aplicar` and `gave up:false`; any exception -> false.
- Tests `AgentGrantTests.cs` l.154 (cancelled call with a grant writes nothing), l.168 (50 s default), l.179 (timeout
  writes nothing).

### App side

- Start: `EditorWindow.Agents.cs:39-65` refuses while a live operation runs, resets the live session, `SetDisconnected`,
  `PedalLock.Release()`, then writes the grant. Stop: l.68-77 deletes the grant (`AgentMode.Stop` deletes only a grant
  with this pid or an unreadable one). Close: `EditorWindow.cs:115-119` `Closed` -> `EndAgentModeOnClose()`.
  Startup: `EditorWindow.cs:107` `Opened` -> `ClearStaleAgentGrant()` (deletes a grant whose pid is dead/reused or that
  cannot be read). A crash leaves the file, but the gateway rejects it because the pid is dead.
- No pedal while on: `EditorWindow.PedalLock.cs:17` `PedalBusy()` returns the agent text while `agentMode.IsOn`; both
  connect entry points check it (`EditorWindow.cs:1458` auto-connect, `1478` manual toggle) before `AcquirePedal`
  (l.1503). The drum area needs `window.live` (`DrumAreaWindow.cs:252-255`), which is null in agent mode.
- Journal list: `AgentMode.Actions()` reads `entrada.json` since the mode started (`firstSequence`), shows `Approval`
  translated (`EditorWindow.Agents.cs:131`).
- MacText: all 62 `MacText.T("…")` literals and group labels in the changed Mac files have a pair in
  `Mac/Infrastructure/Text/*` (checked by script); `MacText.Agents.cs:34-35` has both approval strings.

## Defects

### D1 (HIGH, security, S16) The grant is not authenticated: an agent can forge it and skip every dialog

- Evidence: `Mac/Device/AgentGrant.cs` `Dead()` (~l.104) only compares `startOf(grant.Pid)` with
  `grant.ProcessStart`; `Refusal` (~l.108-126) never checks *which* process the pid is, the file owner, its mode, or
  whether it is a symlink. `GatewayTools.Grant.cs:21` trusts the result. The path is fixed and documented
  (`~/Library/Application Support/GP200 Replica/agent-grant.json`, `Gateway/README.md`).
- Exploit (same user, which is exactly the Pi agent: it has `bash` and `write`): write
  `{"Version":1,"Actions":["edit","write","bank","resources"],"Slots":[{"From":0,"To":255}],"Pid":<any live pid>,
  "ProcessStart":<its start ms>}` where the pid is the agent's own `sleep` process, the Pi process, the gateway itself,
  or the GP200 app while it is open with agent mode **off** (its start time is readable with `ps -o lstart`). The next
  `write_preset`/`swap_presets`/`set_setting` writes with no human involved and is journaled as "aprobado por
  permiso". This defeats the purpose of S3 (dialog as the human gate against the agent) and S16 (c).
- Tests do not cover it: `AgentGrantTests` only uses the fake `AppPid`/`AppStart`; no test with another live
  process's pid (e.g. `Environment.ProcessId` of the test/gateway).
- Fix (in order of strength):
  1. Do not trust the file for authority. Have the app serve its in-memory grant over a Unix domain socket in a 0700
     directory while the mode is on; the gateway connects, gets the peer pid with `LOCAL_PEERPID`
     (`getsockopt(SOL_LOCAL, LOCAL_PEERPID)`), verifies the peer executable path (`proc_pidpath`) is the GP200 app
     (ideally its code signature), and uses only the grant returned over the socket. Mode off or app closed = socket
     gone = dialog. This also closes the "app open with mode off" forgery that file checks cannot close.
  2. If the file stays as a hint, at least: reject `grant.Pid` equal to the gateway pid or any of its ancestors;
     require the pid's executable path (`proc_pidpath`/`Process.MainModule.FileName`) to be the app (`GP200 Mac`
     apphost or the app dll host); `lstat` the file and refuse a symlink, a uid other than `geteuid()`, or any group/
     world permission bits; refuse a group/world-writable parent directory; create the file with
     `UnixCreateMode = UserRead|UserWrite` (and the tmp with `FileMode.CreateNew`).
  3. Add tests: forged grant naming the test process pid/start time must fall back to the dialog; symlinked and 0666
     grant files must fall back.
- Until fixed, S16 should not be considered safe to enable.

### D2 (MEDIUM, S16 "anything not undoable") write_preset with unreadable scenes is approved by the grant

- Evidence: `GatewayTools.cs:673` `scenesUnknown = session.Detected.Scenes > 0 && session.Scenes is null`;
  l.690-691 warns "no se pueden conservar las escenas… se borrarán"; yet l.713 always passes `undoable: true`. The
  scenes are destroyed and were never journaled (they could not be read), so undo cannot restore them.
- Same class in bank operations: `GatewayTools.Library.cs` warning when `Detected.Scenes > 0 && Scenes is null`
  (~l.115-116) for non-Mx42 catalogs, but `NoUndo` stays null.
- Fix: pass `undoable: !(scenesUnknown && writing.SceneOnly is null)` at l.713 (and set `NoUndo` in the bank plan
  for that condition) so the dialog is always shown; add a grant test for it.

### D3 (MEDIUM) Plan warnings are never seen by a human when a grant approves

- Evidence: `Guarded.cs:22` and `GatewayTools.cs:690-701` put warnings (scenes will be cleared, scenes cannot be
  checked, drum warnings) only into the dialog message; with a grant the dialog is skipped and the warning is not
  stored in `entrada.json` nor shown in the app banner (`AgentActionEntry` has no warning field).
- Fix: journal the warning and show it in the app's action list, or require the dialog whenever a plan carries a
  warning.

### D4 (LOW) Grant checked once, before the pedal is re-opened

- Evidence: `GatewayTools.Grant.cs:21` evaluates the grant at approval time; the write happens after re-opening the
  session and re-reading (`Guarded.cs:40-80`, `GatewayTools.cs:716-751`). If the human presses "Terminar modo agente"
  in that window the write still proceeds. The app cannot touch the pedal meanwhile (gateway holds the lock), so the
  impact is one write after revocation.
- Fix: re-evaluate `AgentGrants.Refusal` immediately before the write when the approval came from the grant; refuse
  with nothing sent if it changed.

### D5 (LOW, S17) The 50 s limit is per dialog, not per call

- Evidence: `Approval.cs` starts the 50 s (+5 s kill margin) after the plan has already read the pedal (bank state,
  scenes); write and readback follow. A late "Aplicar" can push the call past the client's 60 s. Cancellation is only
  honored up to the write (`GatewayTools.cs:751`, `Guarded.cs:80`), so the write completes while the client has
  already reported a timeout (journal stays correct).
- Fix: give the dialog `min(Seconds, deadline - elapsed - write budget)` from the start of the tool call, or document
  that the agent must read the journal / `read_slot` after a client timeout.

### D6 (LOW) Grant file permissions and temp name

- `AgentGrants.Write` uses default umask (typically 0644) and a predictable `<path>.<pid>.tmp` without `CreateNew`.
  Not exploitable beyond D1 (same user), but see D1 fix 2.

### D7 (INFO) Start time comparison through local time

- `ProcessStartOf` converts `Process.StartTime` (local) to UTC; processes with different cached time zones could
  disagree and the grant would fail closed (availability only). Comparing raw `proc_pidinfo` start seconds/usec
  would be exact.

### D8 (INFO) Two app instances

- `AgentMode.Start` overwrites a grant written by another live app instance; `Stop` then correctly leaves the other's
  grant alone. Unlikely; consider refusing to start when another live app's grant exists.

## Unchanged S1-S15 checks (spot-checked for the new approval path)

1. S3: dialog approval only via `Approved(exit 0, "button returned:Aplicar", "gave up:false")`; exceptions, missing
   osascript, kill on timeout -> false (`Approval.cs:30-41, 49-50, 53-71`). Order and readback unchanged.
2. Validation, firmware catalog checks, `read_slot` realpath containment unchanged; AppleScript quoting escapes `\`
   and `"` (`Approval.cs:47`).
3. Undo always goes through the dialog (`GroupOf("undo_last_write") == null`).
4. Lock: unchanged; agent mode makes the app release and stop acquiring (see App side).
5. No new tools; tool list unchanged except the `write_preset` description. Logs go to `ConnectionLog`, not stdout.
6. Serialization through `Locked(...)` unchanged.
7. Refusal paths tested through the public tool interface (`AgentGrantTests`), except the D1/D2 cases.

## To confirm on the real pedal / running app

- With the app open and agent mode on (default all groups, all slots): one `edit_preset` writes without a dialog,
  readback passes, journal `Approval = "aprobado por permiso"`, banner lists it.
- Ranges: a write to a slot outside the configured ranges shows the dialog.
- `upload_ir` into an occupied slot and `upload_snaptone` show the dialog even with the mode on.
- "Terminar modo agente" and quitting the app (Cmd+Q and window close) delete `agent-grant.json`; the next write asks.
- Force-quit the app (kill) with the mode on: the next gateway write asks; restarting the app deletes the stale file.
- While the mode is on the app does not auto-connect or connect on demand; after ending it, it reconnects.
- Measure a write's end-to-end time with a late "Aplicar" (~45 s) against Pi's 60 s timeout.
- After D1 is fixed: a hand-written grant naming another process must not skip the dialog.
