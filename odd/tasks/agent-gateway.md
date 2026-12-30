# Agent gateway: MCP read/write access to the GP-200 for agents

Branch `feat/macos-port`. Our own project; upstream `Editor/`, `Core/`, `Native/`, `Cli/` stay untouched (call them).
Pedal on the user's desk runs Goaltoday Custom 0.8.4 (detected), previously stock 1.8.2.

## Specs

- **S1** New console project `Gateway/` (net10.0, macOS) that speaks MCP over stdio (JSON-RPC 2.0: initialize,
  tools/list, tools/call; the official `ModelContextProtocol` NuGet package or a minimal hand-written server, worker's
  choice, no other new dependencies). It reuses the existing transport and services (ReadOnlyMidi, LiveEditing,
  bank/preset write paths, firmware detection, FullBackup logic) instead of re-implementing MIDI.
- **S2** Read tools: `pedal_status` (connected, firmware detected Stock/Custom + capabilities, active slot and name),
  `list_slots` (256 slot names), `read_slot` (writes the slot's .prst to a given folder or returns base64),
  `inventory` (IR and SnapTone slots), `backup_full` (same contents as the app's full backup, into
  ~/Documents/GP200 Respaldos/agente/<timestamp>).
- **S3** Write tool `write_preset(slot, prstPath)`: validates the .prst (size, checksum, decodes, every model exists
  in the catalog of the detected firmware), saves a backup of the target slot into a journal, shows the human a
  native macOS approval dialog (osascript) naming the slot, current name -> new name and the journal path, writes
  only after "Aplicar", reads the slot back and compares, and records the journal entry. "Cancelar" or no answer in
  120 s writes nothing.
- **S4** `undo_last_write`: restores the slot from the journal, with the same approval dialog and readback.
- **S5** Exclusive pedal lock: the gateway and the app never talk to the pedal at the same time (we saw sessions drop
  when two programs share it). A lock file in ~/Library/Application Support/GP200 Replica/ held by whoever is
  connected; the gateway refuses with a clear message while the app is connected, and the app does not auto-connect
  (status text "Pedal en uso por un agente") while the gateway holds it. Stale locks (dead pid) are ignored.
- **S6** Every refusal returns a clear error to the agent and changes nothing on the pedal. Errors and writes go to
  the connection log. Agents can never send raw MIDI, flash firmware or touch FX Lab in this version.
- **S7** Docs: `Gateway/README.md` (how to register it in Pi/Claude MCP config, tool list, safety model). Tests for
  every spec with fakes (no MIDI in tests).

- **S8** `edit_preset(slot, changes)`: change parameters (by module and parameter name, validated against the
  catalog ranges of the detected firmware) and turn blocks on/off, starting from the preset read from the pedal;
  same guarded write as S3 (journal, approval dialog listing every change "DLY Mix 25 -> 30", readback).
- **S9** `reorder_chain(slot, order, dual?)`: move blocks in the signal chain and, on Custom with the Chain
  capability, set Dual Chain branches (Pre / A / B / Post per the protocol routing chapter); same guarded write.
- **S10** Scenes: `read_scenes(slot)` reads the Scene bank of a preset (BASE + A-H, names, which parameters each
  scene owns) and saves it as .gpscene in the journal/backup; `write_preset`, `edit_preset` and `reorder_chain`
  never lose existing scenes: they save the bank first and restore it after the write when the preset keeps the
  same blocks (otherwise the approval dialog warns that scenes will be cleared). `write_scene(slot, scene, changes)`
  edits one scene with the same guarded flow.
- **S11** `live_set(changes)`: apply parameter changes to the active preset without saving (to audition), with no
  approval needed because nothing persists; `live_revert` restores the read state.

- **S12** Drums (Custom DrumLive/DrumBank/DrumLength): `read_drums` (current pattern bank, styles, BPM, length),
  `build_drum_pattern(steps per instrument, bpm, length, name)` producing a pattern in the format the app's drum
  grid uses, `audition_drums` (play live without saving) and `save_drum_pattern(slot)` with the guarded flow.
- **S13** Library actions already in the app: `rename_preset`, `swap_presets` / `move_preset` (bank operations),
  each with the guarded flow (journal of every touched slot, approval dialog, readback) and undo.
- **S14** Resources already in the app: `upload_ir(slot, wav)` and `upload_snaptone(slot, file)` into free or chosen
  slots (inventory before/after, approval, readback of the catalog), never overwriting an occupied slot without the
  dialog saying so.
- **S15** Device settings already in the app: `read_footswitch` / `set_footswitch` (TAP/HOLD assignments, mode,
  template) and `read_settings` / `set_setting` (global settings the app edits), guarded, with backup of the
  previous values. FX Lab install and firmware stay out of the gateway.

- **S16** Agent permissions in the app (user decision 2026-12-30) instead of a dialog per write. App area Ajustes ->
  "Agentes": a "Modo agente" switch that (a) releases the pedal (the app stays open, no auto-connect, visible banner
  "Agente con permiso" with a button to end it), (b) writes a grant file next to pedal.lock with: allowed actions
  (checkboxes, all four groups chosen by the user: edit params/chain/scenes; write_preset + rename; swap/move + save
  drum pattern; upload_ir to EMPTY slots + set_setting/set_footswitch), allowed slots (default all 256, editable
  ranges), the app pid and start time, (c) dies with the app: the gateway treats the grant as valid only while that
  app process is alive (pid + start time), and the app deletes it when the switch goes off or the app closes.
  The gateway skips the macOS dialog only when a valid grant covers the action and every touched slot; everything else
  keeps the dialog. Never skipped: IR/SnapTone overwrite of an occupied slot, upload_snaptone, anything not undoable.
  Unchanged with a grant: validation, journal, readback, undo. Every grant-approved write is journaled as
  "aprobado por permiso" and the app shows the list of agent actions while the mode is on.
- **S17** Align approval timing with MCP clients: Pi's MCP client times out at 60 s, so the dialog gives up at 50 s
  (configurable), and a cancelled call never writes.

## Tasks

- T1 S1-S7 (worker `.worktrees/w-gateway`). Risk: item 1 (writes to the pedal), item 4 (lock/concurrency).

- T2 S8-S11 (worker `.worktrees/w-gwedit`). Risk: item 1 (persistent writes, scene bank).
- T3 S12-S15 after T2 merges (same files). Risk: item 1.
- T4 S16-S17 (worker `.worktrees/w-agentperm`). Risk: item 2 (permission/guard), item 4 (cross-process grant).

## Log

- **L1** (user, 2026-12-29): "como podemos automatizar la carga presets y efectos nuevos efectos usando agentes"
- **L2** (user, choosing the first step): "read write con mcp es lo correcto"
- **L3** (verification, 2026-12-30): verifier defects D1-D10 fixed (`odd/tasks/agent-gateway-verify.md`).
  291f2c5 `fix(mac): atomic pedal lock` (D1, D7: flock held for the whole hold, no delete-then-create, no pid
  guessing; race test). 94a3012 `fix(gateway): ...` (D2 readback failure journaled `sin-verificar`; D3 undo of
  unverified/mismatched/failed writes; D4 readback over every record; D5 approval with the USB session closed, slot
  re-read before writing, `notifications/cancelled` honored, README client timeout > 120 s; D6 read_slot inside home,
  never overwrites; D8 README "close the app"; D9 tools/call without id runs nothing, unknown arguments refused; D10
  tests). Optional short lease (D8) not done. Still to confirm on the real pedal: the list in the verify report.
- **L4** re-verification defects N1-N11 fixed (worker left them uncommitted; parent ran build + tests: Mac 481, Core 16, Ai 61, Gateway 74, then committed).
- **L5** (user, 2026-12-30): "es posible usando el mcp modificar parametros de un preset y reordenarlo a nivel de efectos o escenas?" / "de ser posible agregamos eso como requerimiento y empezamos"
- **L7** (user, 2026-12-30): "desde el mcp seria bueno tambien construir ritmos de drum y demas acciones que ya tenemos"
- **L6** (worker `.worktrees/w-gwedit`, 2026-12-30): S8-S11 implemented in 3fea705 `feat(gateway): ...` (one slice,
- **L8** T2 verification defects D1-D10 fixed (`odd/tasks/agent-gateway-t2-verify.md`) in b5c460a
  `fix(gateway): close T2 verification defects D1-D10`: D1 `dual:false` on a serial preset only reorders (refused
  without `order`), routing changes listed (`Send/Return 2/7 -> 11/11`); D4 every routing rewrite gated on Chain +
  MX42 catalog (= upstream `Mx42Policy.RequireScenes`); D2 dialog warning + `scenesUnknown` when Scenes are detected
  without the full service; D3 write_scene lists `Preset guardado: …` differences; D5 Scene-read round trips
  documented (tool description, README), failed reads name the active preset; D6 undo warns when Scenes changed after
  the write; D7 live_set/live_revert verify the readback (`verified`, `differences`, baseline kept on failure); D8
  Scene readback compares Owned and Active, dialog/result say the pedal returns to BASE; D9 enabling a None block
  refused; D10 tests `Gateway.Tests/T2DefectsTests.cs` (21, RED observed: 17 failing before the fix). Totals:
  Gateway 129, Mac 481, Core 19, Ai 61, 0 failures; Mac and Gateway build 0 warnings. Still on-pedal checks: the
  list in the T2 verify report.
- **L9** S12-S15 implemented (worker `.worktrees/w-gwt3`, branch `w-gwt3`) in 22e03bf `feat(gateway): drums, library
  bank operations, IR/SnapTone uploads and device settings (S12-S15)` (one slice, ~1 900 authored lines: the tool
  dispatch and the shared guarded flow tie the four specs together). S12 `read_drums`, `build_drum_pattern` (no pedal,
  `.gpdrum` with the grid's encoded pattern), `audition_drums` (drum RAM + tempo like the grid, no approval),
  `save_drum_pattern` (Drum Bank upload, whole bank journaled, confirm exactly one changed pattern, bank readback, undo);
  S13 `rename_preset`, `swap_presets`, `move_preset` via `IPedalBank` (MX42 Scene-aware transactions; refused on MX42
  without the full Scene service, as upstream `Mx42Policy.RequireSceneBankAccess`), every touched slot and Scene bank
  journaled, readback incl. Scenes, undo restores every slot; S14 `upload_ir` (`IrService.ReadWav`), `upload_snaptone`
  (final `.clo`, `SnapToneImportService`), inventory before/after, `sobrescribe «…»` in the dialog, catalog readback;
  undo only for an IR put into an empty slot (overwrites have `NoUndo`, skipped by `undo_last_write`); S15
  `read_footswitch`, `set_footswitch`, `read_settings`, `set_setting` via upstream `DeviceSettings`, state records
  journaled, verified, undo applies previous values. Shared `GuardedActionAsync` (journal -> dialog -> re-read ->
  write -> readback), journal entries gain `Target`/`NoUndo`/`Slots`; `Mac/Device/DrumPatterns.cs` (UI-free) exposes the
  grid's helpers (Core internals are only visible to the Mac assembly). Tests `Gateway.Tests/T3ToolsTests.cs` (27,
  RED observed: 26 failing before the implementation; the MX42-without-Scenes refusal test was added with its fix).
  Totals: Gateway 156, Mac 481, Core 19, Ai 61, 0 failures; Mac and Gateway build 0 warnings. Still on-pedal checks:
  drum bank upload and RAM audition on Custom 0.8.4, swap/move/rename with Scenes, IR upload into a free slot and its
  undo, SnapTone `.clo` load, footswitch/settings readback. Scene FS assignments, IR/SnapTone rename/delete and NAM
  conversion stay out.
- L10 T3 verification defects D1-D8 fixed (`agent-gateway-t3-verify.md`), commit `3660424`. D1: `undo_last_write` is
  strictly the newest may-have-written entry; a `NoUndo` entry (IR/SnapTone overwrite) is refused by name instead of
  skipped, so an older write is never reverted or deleted behind it. D2/D6: input files are read once; IR and SnapTone
  go through a private copy (mode 700, deleted afterwards) of the validated bytes, which are also the journal copy.
  D3: `audition_drums` records the selected pattern, its RAM, the drum tempo and playing state before the first
  audition; new tool `drums_revert` restores and reads them back (a save of that pattern in between is kept); whether
  the pedal keeps selection/tempo across a power cycle is still a pedal check. D4: bank-operation readback reads the
  Scene bank of slots expected without Scenes and fails on stale ones. D5: `wavPath`, `cloPath`, `patternFile` must be
  inside home after resolving links, not a directory, size bounds checked before opening (FIFOs/devices report 0).
  D7: one rule, an IR slot is empty only when `State == 1` (upload warning/`NoUndo`, undo, readback, `inventory`).
  D8: `Gateway.Tests/T3DefectsTests.cs` (12 tests; RED observed: 9 failing before the fix; D6 journal bytes,
  in-home link and partial `set_footswitch` failure + undo already held). Totals: Gateway 168, Mac 481, Core 19,
  Ai 61, 0 failures; Mac and Gateway build 0 warnings.
- **L11** (2026-12-30, real pedal): edit_preset 01-C DLY Mix 22 -> 30 approved and verified (journal 000016); undo_last_write approved and verified (000017); readback equals the source preset (Mix 22). read_scenes, read_drums, read_footswitch, live_set/live_revert also confirmed on the pedal.
- **L12** (2026-12-30, real pedal, each approved and undone, all verified): reorder_chain 04-B (000020/21), set_setting USB Monitor 0 -> -1 (000022/23), upload_ir into empty USER IR 20 (000024/25), build_drum_pattern + save_drum_pattern 100 (000026/27). rename_preset 04-B stored the EXP pedal position in VOL Volume (000018, restored 000019): bank operations lack the EXP/tempo staging, fix in progress (w-renamefix).
- **L13** (2026-12-30, real pedal): after c891a40, rename_preset 04-B verified (000028) and undone (000030; first undo cancelled by the 60 s MCP client timeout while the dialog waited, 000029). swap_presets 04-B<->04-C still stored VOL Volume at the EXP position in one slot (000031, undone 000032); fix in progress (w-swapfix). Note: Pi's MCP client times out tool calls at 60 s, shorter than the 120 s approval dialog.
- **L14** (user, 2026-12-30): "porque en vez de ese dialogo agregamos los permisos en el app y asi bypasseas ese permiso" / choices: all four action groups; duration "Hasta cerrar la app (sesión)".
- **L16** (2026-12-30, real pedal): after fcc8c22, swap_presets 04-B<->04-C verified (000033) and undone verified (000034). Rename, swap, reorder, settings, IR into empty slot and drum save are now all confirmed on hardware.
- **L15** T4 S16-S17 implemented (worker `.worktrees/w-agentperm`): `5684978` feat(mac): agent mode with session permissions (Ajustes -> Agentes switch, four groups, ranges `01-A..64-D`; atomic `agent-grant.json` next to pedal.lock with actions, slots, pid, start time; pedal released, no connect, banner "Agente con permiso" + "Terminar modo agente" + journal actions; grant deleted on off/close, stale one at startup; `MacText.Agents.cs`); `fdd6278` feat(gateway): honor app grants (dialog skipped only for a valid grant covering the tool and every touched preset slot; fail closed on missing/corrupt file, dead or reused pid, action/slot not allowed; IR overwrite, upload_snaptone, undo always ask; journal `Approval` "aprobado por permiso" / "aprobado en el diálogo"; dialog gives up at 50 s, `GP200_APPROVAL_SECONDS` 5-300; README). Tests: Mac 501, Core 23, Ai 61, Gateway 187, 0 failures; builds 0 warnings. Not yet tried on the real pedal or the running app.
- **L17** T4 verification defects D1-D8 fixed (`agent-gateway-t4-verify.md`) in `c68e4ab` fix(gateway,mac): authenticate agent grants over a peer-verified socket; close T4 verification defects. D1: no file is an authority any more; while "Modo agente" is on the app serves its in-memory grant over `agent/grant.sock` (0600) in a 0700 directory next to pedal.lock (`Mac/Device/AgentGrantChannel.cs`); the gateway checks the directory (real dir, 0700), the peer uid (`LOCAL_PEERCRED`) and pid (`LOCAL_PEERPID`), and accepts the grant only when `proc_pidpath` names the `GP200 Mac` apphost with `GP200 Mac.dll` next to it inside `<repo>/Mac/bin/` (repo found by walking up from the gateway) or `[~]/Applications/GP200 Mac.app/Contents/MacOS/`; mode off, app closed, no socket, wrong peer, timeout, bad JSON -> dialog; legacy `agent-grant.json` deleted at app startup. D2: `write_preset` that would clear unreadable Scenes is not undoable -> dialog. D3: any plan warning (incl. Scenes to be cleared) forces the dialog. D4: a grant approval is fetched again right before the write (after reopening and re-reading the pedal); withdrawn or narrowed -> nothing sent, journal `cancelada` ("permiso retirado"). D5: the 50 s budget counts from the call's arrival; the dialog gets what is left, <5 s left -> refused without dialog. D6: socket/dir modes, no grant file. D7: start-time comparison removed. D8: a second app cannot start agent mode while another serves it. Tests (Gateway `AgentGrantTests`: forged files naming this process never skip the dialog, real verifier rejects the test host, rejecting/injected verifier, non-private or symlinked dir, garbage peer, kernel pid/uid, app-host identity, D2-D5; Mac `AgentModeTests`: served grant, D8, repair, stale socket/legacy file). Totals: Mac 501, Core 26, Ai 61, Gateway 201, 0 failures; Mac and Gateway builds 0 warnings. Not yet tried on the real pedal or the running app; the app must run as its apphost for grants to count. Remaining limitation: a same-user program able to rebuild/replace the app binary in place (no code signature).
- **L18** re-verification R3-R6 fixed; R1/R2 accepted until signed .app (user decision). Report `agent-gateway-t4-reverify.md`. User decision 2026-12-30 (after an explanation): agent mode is a convenience guard against accidental agent writes, not a security boundary against a same-user program with shell access (it could impersonate the unsigned app or talk MIDI directly); R1/R2 close later by requiring the Apple code signature (Hardened Runtime, team id via LOCAL_PEERTOKEN + SecCode) when the signed .app is packaged, dev/unsigned builds then fall back to the dialog (open item in `AGENTS.md`). Fixed in `d86f5a6` fix(gateway,mac): audit-token peer check, owner checks. R3: the gateway takes the peer audit token (`LOCAL_PEERTOKEN`), reads the grant, re-reads the token (must be identical) and resolves the executable with `proc_pidpath_audittoken` (fails on a reused pid); the kernel answers the token only while connected, so the app now half-closes after sending and keeps the connection until the gateway closes it (5 s linger, one task per client). R4: `lstat` owner check: directory and socket must be owned by the current uid (socket must be a real socket). R5: server start and startup cleanup take an exclusive flock on `agent/grant.lock` (held while serving) instead of check-then-delete; channel refusals translated via `MacText.T` (catalog pairs in `MacText.Agents.cs`). R6: the grant is served before the pedal is released; a failed start keeps the connection and lock. Threat-model line on the Agentes page ("Evita escrituras por error; no protege contra un programa malicioso en tu Mac."), `Gateway/README.md` safety model, `AGENTS.md`. Test-first: RED observed (Gateway compile RED on the new API; Mac 3 UI tests failing), then GREEN. New tests: Gateway `AgentGrantTests` (kernel audit token + stale pid version rejected, token changing during the read never skips the dialog, verification after the read, foreign owner of dir/socket, lock held -> start refused and socket untouched); Mac `AgentModeTests` (threat line es/en, refused start keeps the pedal and is translated). Totals: Mac 503, Core 26, Ai 61, Gateway 206, 0 failures; Mac and Gateway builds 0 warnings. Not tried on the real pedal or the running app.
