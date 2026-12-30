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

## Tools

| Tool | What it does | Touches the pedal |
| --- | --- | --- |
| `pedal_status` | Connected?, firmware detected (`Custom` or `Stock (Custom no detectado)`) and its capabilities, catalog in use (`MX42`/`Stock`), active slot and name. | read |
| `list_slots` | The 256 positions (`01-A` … `64-D`) with names and whether each is empty. | read |
| `read_slot(slot, folder?)` | One preset: saved as `<pos> <name>.prst` in `folder`, or returned as base64. | read |
| `inventory` | IR (20) and SnapTone (10) slots: occupied, name, IR sum. The audio cannot be downloaded. | read |
| `backup_full` | Same contents as the app's full backup (256 `.prst`, identity, global settings, footswitch, IR/SnapTone inventory, manifest) into `~/Documents/GP200 Respaldos/agente/<yyyy-MM-dd HH-mm-ss>`. | read |
| `write_preset(slot, prstPath)` | Guarded write (below). | write, after approval |
| `undo_last_write` | Restores the slot of the newest applied agent write from the journal, with the same approval and readback. | write, after approval |

`slot` is a position string (`"01-A"` … `"64-D"`, `"1A"` also works) or an index 0-255 (0 = 01-A).

## Safety model

- **You approve every write.** `write_preset` and `undo_last_write` show a macOS dialog naming the slot, the current
  name → the new name, and the journal folder. Only **Aplicar** writes. **Cancelar**, closing the dialog or no answer
  in 120 s writes nothing.
- **Validation before anything is asked:** `.prst` extension, size (44 B – 64 KiB), checksum, it decodes as a complete
  preset (same record counts the bank write requires), and every module's model exists in the catalog of the firmware
  the pedal answered as. A Custom (MX42) catalog on a pedal that does not answer Custom, or the Stock catalog on a
  Custom pedal, is refused (the write could not work).
- **Journal:** before the dialog, the slot as it is now is saved in
  `~/Documents/GP200 Respaldos/agente/diario/<time>-<write|undo>-<pos>/` (`antes.prst`, `nuevo.prst`, then
  `despues.prst` read back, and `entrada.json` with the outcome: `pendiente`, `aplicado`, `cancelado`, `fallo`,
  `verificacion-fallida`).
- **Readback:** after writing, the slot is read again and compared (name, the 11 effects, every parameter). A
  difference is reported as an error and journaled.
- **One program at a time (pedal lock):** `~/Library/Application Support/GP200 Replica/pedal.lock` holds the pid of
  whoever is connected. The gateway takes it only for the duration of each tool call. While the editor app is
  connected, every tool is refused with a clear message (disconnect in the app first). While the gateway holds it, the
  app does not connect or auto-connect and shows "Pedal en uso por un agente". A lock whose pid is dead is ignored.
- **Refusals change nothing** and return their reason to the agent. Errors, refusals and writes go to the connection
  log `~/Library/Logs/GP200 Editor/conexion.log` (lines starting with `gateway`).
- **Not available to agents in this version:** raw MIDI/SysEx, firmware flashing, FX Lab, renaming/moving/clearing
  slots or bank operations.

## Tests

`dotnet test Gateway.Tests` runs everything with fakes: no MIDI is opened, no dialog is shown, and the connection log
and the pedal lock are redirected to a temp folder.
