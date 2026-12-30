# GP-200 agent gateway (MCP)

An MCP server over stdio that lets an agent (Pi, Claude Code, Claude Desktop…) read the GP-200 on your desk and write
presets to it **only after you approve each write** in a native macOS dialog. Spec: `odd/tasks/agent-gateway.md`.

It reuses the editor's own code: the same connection and firmware detection as the app (`Mac/Device/PedalDevice`),
the same bank write path (`BankPedal` → upstream `BankService`, which also keeps its own backup before every write),
and the same full backup (`FullBackup.WriteAllAsync`). It does not implement MIDI.

## Build

```sh
eval "$(mise env -s bash)"
dotnet build Gateway -c Release
```

The server is `Gateway/bin/Release/net10.0/Gp200.Gateway.dll`, started with `dotnet` (find its absolute path with
`mise which dotnet`). It takes no options; stdout carries only MCP messages.

## Register it

Use absolute paths. `<repo>` is this checkout.

**Claude Code** (user scope):

```sh
claude mcp add gp200 --scope user -- "$(mise which dotnet)" "<repo>/Gateway/bin/Release/net10.0/Gp200.Gateway.dll"
```

**Pi / Claude Desktop / any client with an `mcpServers` JSON config** (for example Pi's MCP config or
`~/Library/Application Support/Claude/claude_desktop_config.json`):

```json
{
  "mcpServers": {
    "gp200": {
      "command": "/absolute/path/to/dotnet",
      "args": ["<repo>/Gateway/bin/Release/net10.0/Gp200.Gateway.dll"]
    }
  }
}
```

**Tool timeout: longer than 120 s.** `write_preset` and `undo_last_write` wait up to 120 s for your answer in the
dialog. Set the client's tool/request timeout for this server above that (for example 180 s); with a shorter one the
client gives up while the dialog is still open. If the client sends `notifications/cancelled` for that call, the
gateway writes nothing even if you press Aplicar afterwards; a client that times out without cancelling cannot be
told apart from a slow human, so a late Aplicar would still write. A cancel that arrives after Aplicar, while the
gateway reconnects and re-reads the slot, still stops the call; once the write itself has started it is committed and
finishes. If the client closes the server's stdin (it quit), every call still waiting for you is cancelled: the dialog
closes and nothing is written. Answers report an agent cancel as "El agente canceló", never as your "no".

**Paths.** `prstPath` and `folder` are used as given: `~` is not expanded and a relative path is resolved against the
gateway's working directory (the one the MCP client starts it in), so pass absolute paths. `prstPath` must be a
regular `.prst` file (a FIFO or device is refused). `folder` must be inside your home folder after resolving symbolic
links.

**Close the editor app while an agent works.** The app auto-connects every few seconds whenever the pedal is free, and
the gateway only holds the pedal during each tool call, so with the app open an agent's next call may be refused with
"La app GP200 está conectada".

## Tools

| Tool | What it does | Touches the pedal |
| --- | --- | --- |
| `pedal_status` | Connected?, firmware detected (`Custom` or `Stock (Custom no detectado)`) and its capabilities, catalog in use (`MX42`/`Stock`), active slot and name. | read |
| `list_slots` | The 256 positions (`01-A` … `64-D`) with names and whether each is empty. | read |
| `read_slot(slot, folder?)` | One preset: saved as `<pos> <name>.prst` in `folder` (only inside your home folder; never overwrites, it adds `-2`, `-3`…), or returned as base64. | read |
| `inventory` | IR (20) and SnapTone (10) slots: occupied, name, IR sum. The audio cannot be downloaded. | read |
| `backup_full` | Same contents as the app's full backup (256 `.prst`, identity, global settings, footswitch, IR/SnapTone inventory, manifest) into `~/Documents/GP200 Respaldos/agente/<yyyy-MM-dd HH-mm-ss>`. | read |
| `write_preset(slot, prstPath)` | Guarded write (below). | write, after approval |
| `undo_last_write` | Restores the slot of the newest agent write that may have changed it (`aplicado`, `sin-verificar`, `verificacion-fallida` or `fallo`) from the journal, with the same approval and readback; the dialog warns when the slot no longer holds what the agent wrote. | write, after approval |

`slot` is a position string (`"01-A"` … `"64-D"`, `"1A"` also works) or an index 0-255 (0 = 01-A). Arguments a tool
does not declare are refused (the schemas say `additionalProperties: false`). A `tools/call` sent without an `id`
(a notification) is ignored and runs nothing.

## Safety model

- **You approve every write.** `write_preset` and `undo_last_write` show a macOS dialog naming the slot, the current
  name → the new name, and the journal folder. Only **Aplicar** writes. **Cancelar**, closing the dialog, no answer
  in 120 s or a dialog that cannot be shown writes nothing.
- **The pedal is closed while you decide.** The gateway reads the slot, closes the USB session (keeping the pedal
  lock) and only then shows the dialog. After Aplicar it reconnects, reads the slot again and refuses
  (`posicion-cambiada`, nothing written) if it changed on the pedal meanwhile.
- **Validation before anything is asked:** a regular `.prst` file, size (44 B – 64 KiB), checksum, it decodes as a complete
  preset (same record counts the bank write requires), and every module's model exists in the catalog of the firmware
  the pedal answered as. A Custom (MX42) catalog on a pedal that does not answer Custom, or the Stock catalog on a
  Custom pedal, is refused (the write could not work).
- **Journal:** before the dialog, the slot as it is now is saved in
  `~/Documents/GP200 Respaldos/agente/diario/<sequence>-<local time>-<write|undo>-<pos>/` (`antes.prst`, `nuevo.prst`,
  then `despues.prst` read back, and `entrada.json` with the outcome: `pendiente`, `escribiendo`, `aplicado`,
  `cancelado`, `posicion-cambiada`, `fallo`, `verificacion-fallida`, `sin-verificar`). Right before the write starts
  the entry says `escribiendo`: if the gateway is killed mid-write it stays that way and `undo_last_write` treats it
  as possibly written; an entry still `pendiente` never wrote. The sequence number orders the entries, so the newest
  write is found even when the clock goes back (DST).
- **Undo is checked like a write:** the restored `antes.prst` must decode and every model must exist in the catalog of
  the firmware the pedal answers as now (the firmware may have changed since, and journal files can be edited).
- **Readback:** after writing, the slot is read again and compared record by record (header and name, chain, the 11
  effects, EXP, quick and CTRL assignments), with the editor's own comparison; only what the pedal sets itself (the
  slot index, CTRL padding, known padding bytes) is ignored. A difference is reported as an error and journaled; a
  readback that fails is journaled `sin-verificar`. Both can be undone with `undo_last_write`.
- **One program at a time (pedal lock):** whoever is connected keeps
  `~/Library/Application Support/GP200 Replica/pedal.lock` open with an exclusive lock (`flock`): taking it is atomic,
  and the system drops it when that program exits or crashes, so a crash never blocks the pedal. `pedal.lock.owner`
  says who holds it (app or gateway, pid), only to explain a refusal. The gateway takes the lock only for the duration
  of each tool call. While the editor app is connected, every tool is refused with a clear message (disconnect in the
  app first). While the gateway holds it, the app does not connect or auto-connect and shows "Pedal en uso por un
  agente". If the lock cannot be taken at all (file locking disabled with `DOTNET_SYSTEM_IO_DISABLEFILELOCKING`, a
  filesystem without `flock`, a folder that cannot be written), both refuse ("Bloqueo de la pedalera no disponible")
  rather than run unprotected.
- **Refusals change nothing** and return their reason to the agent. Errors, refusals and writes go to the connection
  log `~/Library/Logs/GP200 Editor/conexion.log` (lines starting with `gateway`).
- **Not available to agents in this version:** raw MIDI/SysEx, firmware flashing, FX Lab, renaming/moving/clearing
  slots or bank operations.

## Tests

`dotnet test Gateway.Tests` runs everything with fakes: no MIDI is opened, no dialog is shown, and the connection log
and the pedal lock are redirected to a temp folder.
