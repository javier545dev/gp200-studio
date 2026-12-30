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

## Tasks

- T1 S1-S7 (worker `.worktrees/w-gateway`). Risk: item 1 (writes to the pedal), item 4 (lock/concurrency).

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
