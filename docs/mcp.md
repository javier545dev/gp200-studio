# GP-200 MCP gateway

How to let an AI agent (Pi, Claude Code, Claude Desktop, any MCP client) read your Valeton GP-200 and, only with
your approval, write to it. This page is the user guide; the technical reference (every argument, journal file and
edge case) is [`app/Gateway/README.md`](../app/Gateway/README.md).

## What it is

An [MCP](https://modelcontextprotocol.io) server over stdio, built from this repository (`app/Gateway`). It exposes
38 tools to the agent: read the pedal, change presets (parameters, block models, IR/NAM/SnapTone choices), Scenes, drums,
IR/SnapTone/NAM uploads, footswitches and global settings, concerts (lists of songs with their slots), back everything up, and undo the last agent write.

- It reuses GP200 Studio's own code (same connection and firmware detection, same bank write path, same full
  backup). It has no MIDI implementation of its own.
- **Every write needs your approval** in a native macOS dialog (or inside a grant you gave in the app, see
  [Agent mode](#agent-mode)). Nothing is written without a journal copy of what was there before.
- macOS only (the approval dialog and the agent-mode channel use macOS APIs).

## Build

```sh
cd app && dotnet build Gateway -c Release
```

If .NET comes from mise, run `eval "$(mise env -s bash)"` first. The server is
`app/Gateway/bin/Release/net10.0/Gp200.Gateway.dll`, started with `dotnet`; it takes no options, and its stdout
carries only MCP messages.

## Register it

Use absolute paths. `<repo>` is your checkout of this repository.

### Pi

Add a `gp200` entry to `~/.pi/agent/mcp.json`, next to your other servers:

```json
{
  "mcpServers": {
    "gp200": {
      "command": "/Users/<you>/.local/share/mise/dotnet-root/dotnet",
      "args": [
        "<repo>/app/Gateway/bin/Release/net10.0/Gp200.Gateway.dll"
      ]
    }
  }
}
```

`command` is the absolute path of your `dotnet` (`mise which dotnet` prints it; with mise it is
`~/.local/share/mise/dotnet-root/dotnet`, written out in full because JSON does not expand `~`).

### Claude Code

```sh
claude mcp add gp200 --scope user -- "$(mise which dotnet)" "<repo>/app/Gateway/bin/Release/net10.0/Gp200.Gateway.dll"
```

### Any other client (stdio)

Claude Desktop (`~/Library/Application Support/Claude/claude_desktop_config.json`) and any client with an
`mcpServers` JSON config use the same shape:

```json
{
  "mcpServers": {
    "gp200": {
      "command": "/absolute/path/to/dotnet",
      "args": ["<repo>/app/Gateway/bin/Release/net10.0/Gp200.Gateway.dll"]
    }
  }
}
```

### Restart the connection after rebuilding

Clients cache the tool list when they connect and keep the old process running. After every
`dotnet build Gateway -c Release`, restart the client (or reconnect its MCP server) so it starts the new build.

### Tool timeout

Set the client's tool/request timeout **above 55 s**. A guarded write waits up to 50 s for your answer in the dialog
(`GP200_APPROVAL_SECONDS` in the server's environment changes it, a whole number from 5 to 300; if you raise it, raise
the client timeout too). With a shorter client timeout the client gives up while the dialog is still open.

## Tools

`slot` is a position string (`"01-A"` … `"64-D"`; `"1A"` also works) or an index 0-255 (0 = 01-A). Paths
(`prstPath`, `folder`, `wavPath`, `cloPath`, `patternFile`) must be absolute; files must be inside your home folder.
Arguments a tool does not declare are refused.

### Read (and tools that touch no saved data)

| Tool | What it does |
| --- | --- |
| `pedal_status` | Connected?, detected firmware (`Custom` or `Stock (Custom no detectado)`), its capabilities, catalog in use and the active slot. `sceneNames` is `true` only when the firmware answers the 7/8 Scene-names service (Custom 0.8.5, found like upstream `SceneLabels.Discover` after the 7/7 universal-scenes probe); on 0.8.4 or an inconclusive 7/8 it is `false`. |
| `list_slots` | Names of the 256 positions (`01-A` … `64-D`) and which are empty. |
| `read_slot(slot, folder?)` | Reads one preset: saves it as `<pos> <name>.prst` in `folder` (never overwrites) or returns it as base64. |
| `read_preset(slot)` | One preset, structured: name, author, chain order and routing (Dual Chain with its branches) and, per block, the model name (the detected firmware's catalog), on/off and every parameter by name with its value and range (or the selected option). A CAB that uses a user IR and an AMP that uses a NAM or SnapTone say which slot (and its name). On firmware with Scenes it adds the Scene summary: count, active Scene and what each Scene A-H changes from BASE. The Scene part is the same brief round trip as `read_scenes` (the pedal loads that slot and returns to the active preset with its unsaved edits) but saves no file. The Scene summary carries `sceneNames` and, on Custom 0.8.5, each Scene's `name` (`"letter"` = none). |
| `inventory` | IR (20) and SnapTone (10) slots: occupied, name, IR sum; and, when the firmware reports NAM names (`NamNames`), the 32 NAM slots (occupied, name). The audio cannot be downloaded. |
| `backup_full` | Full backup like the app's (256 presets, identity, global settings, footswitch, IR/SnapTone inventory, manifest) into `~/Documents/GP200 Respaldos/agente/<date>`. |
| `read_scenes(slot)` | Reads a preset's Scene bank (BASE + A-H) and saves it as `.gpscene` in `~/Documents/GP200 Respaldos/agente/escenas/`. Needs Custom with Scenes. On Custom 0.8.5 (`sceneNames: true`) each Scene A-H also has a `name`: one of the firmware's 31 names or `"letter"` (no name, the letter alone), the word `write_scene` takes back. |
| `read_drums` | Custom with Drum Live: drum tempo, active pattern and, with Drum Bank, the 100 stored patterns (saved as `.gpdrums` in `agente/ritmos/`). |
| `read_footswitch` | Active footswitch template (`Preset`, `Stomp`, `User`, or `Escenas` = index 3, the Custom firmware's Scenes template, read-only: `set_footswitch` refuses it, the app selects it), mode and every template's assignments. `colors` = the ON/OFF color of FS1-FS8 (shared by every footswitch mode) and the palette on Custom 0.8.5; `colors.supported` is `false` on 0.8.4 and Stock, and `colors.available` is `false` while LED Colors is open on the pedal. `off` may read `Auto` (the pedal's automatic OFF color). |
| `read_settings` | Global settings the app edits, with value, range and options. |
| `build_drum_pattern(name, steps, meter?, bars?, bpm?)` or `build_drum_pattern(drumsFile, bpm?)` | Builds a drum pattern file (`.gpdrum` in `agente/ritmos/`) **without the pedal**, from `name`/`steps` or from a [library](#drum-pattern-library) pattern (`drumsFile`). |
| `list_drum_library(folder?)` | Lists the drum pattern [library](#drum-pattern-library) (`presets/drums/*.json` and `presets/drums/ai/*.json`): file, name, meter, bars, BPM hint, genre tags, source and size, and the files that are not valid with the reason. Needs no pedal and no approval. |
| `list_concerts(folder?)` | Lists the concert files of `folder` (default `presets/concerts`): name, number of entries, the pedal positions they take, the entries that use a preset already in the pedal (`pedalEntries`: source -> target, in place or not) and whether the file is valid (an invalid one is listed with `valid: false` and the exact validation error). No pedal needed. |
| `read_concert(concert, folder?)` | Reads one concert (a `.json` path, or a name looked up in `folder`) and returns the resolved list: per entry its position, songs file, song, title, stage notes and scene order; a "use the preset that is in 45-B" entry (`pedalSlot`) shows source -> target, whether it stays in place and, when the pedal is connected and free, the source preset's name (otherwise without names and with a `pedalNote`). An invalid concert is refused with the exact validation error (`Concierto no válido: songs[1]: slot 02-B is already used by songs[0]`). No pedal needed. |

### Drum pattern library

`presets/drums/*.json` holds drum patterns for reuse and versioning, one pattern per file (format and rules in
[`presets/drums/README.md`](../presets/drums/README.md)); AI drafts from `node tools/suggest-drums.mjs` go to
`presets/drums/ai/`. The file is the argument set of `build_drum_pattern` (`name`, `meter`, `bars`, `bpm`, `steps`) plus
`genre` tags and a `source` (`ai-draft` or `user`).

1. `list_drum_library` shows what is there (it needs no pedal; files that do not validate are listed apart, with the reason).
2. `audition_drums { drumsFile: <path of the pattern> }` plays it in drum RAM, `drums_revert` puts the pedal back.
   The file's `bpm` is only a hint: the tempo changes only if you pass `bpm`.
3. `save_drum_pattern { slot, drumsFile }` stores it in the Drum Bank with the usual journal, dialog, readback and `undo_last_write`.

`drumsFile` must be a `.json` file inside your home folder (links are resolved) and is validated before anything is sent:
`Ritmo no válido` problems are refused with the validator's text (for example `Kick: character "z" is not valid in the grid`)
and `No se escribió nada.`

### Audition (live, nothing is saved)

These change the pedal's memory only, need no approval, and are discarded by changing preset on the pedal. Each has
a matching revert in the [undo](#undo) group.

| Tool | What it does |
| --- | --- |
| `live_set(changes)` | Applies parameter or block on/off changes to the active preset **without saving**, to audition. Reads back and reports `verified`. |
| `audition_drums(patternFile or drumsFile, slot?, bpm?, play?)` | Loads a built pattern (or a library pattern, `drumsFile`) into drum RAM and plays it. Nothing goes to the bank. |

### Write (needs approval)

| Tool | What it does |
| --- | --- |
| `write_preset(slot, prstPath)` | Writes a `.prst` file to a position. Validates the file and its models against the detected firmware. |
| `edit_preset(slot, changes)` | Changes parameters by block and name (checked against the catalog ranges) and turns blocks on/off in the preset read from the pedal, then writes. Keeps Scenes. |
| `reorder_chain(slot, order?, dual?)` | Reorders the signal chain and, on Custom with the Chain capability, sets or clears Dual Chain (`{pre, a, b, post}`). |
| `write_scene(slot, scene, changes?, name?)` | Edits one Scene (`A` … `H`): owned parameter values and block on/off. `name` (Custom 0.8.5 only) sets the Scene's name on the pedal: one of the 31 names (`Clean`, `Crunch`, `Drive`, `Lead`, `Rhythm`, `Worship`, `Ambient`, `High Gain`, `Boost`, `Acoustic`, `Dotted`, `Swell`, `Intro`, `Verse`, `Chorus`, `Bridge`, `Outro`, `Dry`, `PreChor`, `Distortion`, `Fuzz`, `Octave`, `Build Up`, `Drop`, `Wah`, `Phaser`, `Shimmer`, `Delay`, `Pad`, `Reverb`, `Tremolo`; exact, case-insensitive) or `"letter"` for no name; `changes` may be omitted when only the name changes. The name goes in through the same Scene import as any Scene write (same dialog, journal and readback, names verified after the reload) and survives `edit_preset` rewrites. On Custom 0.8.4 a `name` is refused and nothing is sent. |
| `set_block_model(slot, module, model)` | Changes the model of one block (for example AMP `Tweedy` → another amp), as picking it in the app does. The model is checked against the detected firmware's catalog (the ones the app's picker offers for that block); the block's parameters go to the **factory defaults of the new model** (the dialog says so and lists `AMP J-120 CL -> …`), and expression/quick assignments pointing at that block are restarted (listed, and a warning). **Scenes are kept**: the preset is written and verified first, then the bank the pedal reports for the new models is rebuilt from the previous one (other blocks keep each Scene's values and on/off; the changed block keeps only its on/off per Scene and loses the Scene values it owned, which return to the new model's factory defaults; Scene names stay). The dialog states exactly what is lost, and a lost value forces the dialog even with an agent grant. If the bank cannot be rebuilt after the preset was written the call reports `preset escrito, escenas no: <reason>`; `undo_last_write` brings the preset and its Scenes back in every case. Refused, writing nothing, for an unknown model (the refusal lists the block's models), the model it already has, NONE (switch the block off with `edit_preset`), FX Lab / Drop Tune, and user IR / SnapTone / NAM (use `set_block_resource`). |
| `set_block_resource(slot, module, ir \| snaptone \| nam)` | Assigns an occupied user IR to the CAB block (`ir` 1-20), a SnapTone to AMP (`snaptone` 1-5) or DST (6-10), or a NAM to AMP (`nam` 1-32). On the pedal these are the block's model, so it is the same edit, dialog, Scene rule (Scenes kept), readback and undo as `set_block_model`. The slot must exist and be occupied according to `inventory` (empty or unknown slots are refused, nothing written); a NAM also needs Custom with the NAM-names capability. |
| `create_scenes(slot)` | Creates the first Scene bank of a preset that has none: every Scene starts as a copy of BASE, the stored preset does not change. Refused if Scenes already exist, the firmware offers none, or the 380-byte Scene memory would be exceeded. |
| `load_song(songsFile, song, slot, scenes?, drums?)` | **Song to pedal** in one guarded write with one dialog: builds the song's preset from a song spec file (`presets/songs/*.json`, the same validation as `tools/build.mjs`), writes it to the slot, creates its Scene bank like `create_scenes` and fills Scenes `A` … `D` from the spec's structured `scenes` (changes relative to BASE, the same mapping `write_scene` uses), then reads the preset and the bank back. `song` is the spec's `file` (`01-Chocolate`), patch `name` (`75 Chocolate`) or title (`Chocolate`). The dialog lists the preset, every scene change and the scene memory; a non-empty slot always shows the name it overwrites (and its Scene count). The journal keeps the previous preset and bank, so `undo_last_write` restores both. Refused, writing nothing, for an unknown or ambiguous song, an invalid spec (the exact build error, e.g. `Canción no válida: 01-Chocolate: AMP J-120 CL: Gain=150 outside 0..100.`), a song without scenes, scene memory over 380 bytes, a scene parameter the pedal's Scenes do not store, or firmware without Scenes (then pass `scenes: false` to write only the preset). **Drums**: if the song defines `drums` (`{ "pattern": "Pop 1" | 1-100, "bpm": 40-250 }`, `bpm` defaulting to the song's own), after the preset is verified the pedal is left on that stock pattern and tempo (the global drum settings of the app's Settings → Batería page), as one more line of the same dialog and journal (`antes-bateria.json`, `despues-bateria.json`); the drum state is global, so a drum change **always shows the dialog**, even with an agent-mode `write` grant. `undo_last_write` restores the previous pattern and tempo. `drums: false` skips it. The tempo is not written to the preset's own tempo or to a DLY Sync. On Custom 0.8.5 the dialog also lists, per Scene, whether the spec label maps to a Scene name: the label's short name (the text before `:`) must equal one of the 31 names exactly (ignoring case), otherwise the Scene keeps its letter and the dialog says so. 0.8.4 sets no names and says nothing about them. **Dual Chain**: if the song defines `routing` (`{ "mode": "dual", "pre", "a", "b", "post", "blend"?, "align"?, "inverted"?, "pan"? }`, see `AGENTS.md`), the preset carries the chain order, the mode and the Send/Return points and the CHAIN/BLEND words, and the dialog adds one line with both paths (`Cadena doble: A = AMP, CAB · B = MOD, DLY · mezcla 50`, plus the alignment and phase when they are not the defaults). Scenes of such a song may change only `blend`, `align` and `inverted` (`changes.routing`, VOL words 13/14, which the Scene owns; each change is a dialog line such as `Escena B: cadena doble mezcla 50 -> 80`); a scene that changes the topology is refused with the build error. A song with `routing` is refused, writing nothing, on firmware without the Chain capability. `pan` (`{ a, b }`, -100..100) is live only and not part of the preset (the pedal's branch pan belongs to the **active** preset: Mx42Integration 1/2 read, 1/3 write). `load_song` applies it **after** the verified write (preset and Scenes, before the drums) only when the firmware has the `BranchPan` capability and the written slot is the preset active on the pedal; that is decided before anything is sent and the dialog has one line that says so (`Pan en vivo: A -30, B 30 (se aplica después de verificar el preset; …)` or `(no se aplicará: <reason>)`). Right before the first send it reads the pan the pedal holds and journals it (`antes-pan.json`); a failed read only leaves the pan out of the write (the preset and Scenes are still written). Before the first pan send it writes the marker `pan-enviado.json`, then sets A and B, each confirmed by the pedal's own reread (`despues-pan.json`); a pedal that does not confirm is reported, not fatal: the result's `routing.pan` is `{ a, b, applied, reason?, previousA?, previousB? }` (`applied: false` + `reason` when it was not applied). `undo_last_write` puts the previous pan back when the write had sent it (its dialog line is `Pan en vivo (se restaura): A 10, B -10`) and reports it in a `pan` object (`restored`, `a`, `b`, `reason?`); if the current pan cannot be read, or the slot is no longer the active preset, or the previous preset had no readable pan, the presets and Scene banks are restored anyway and `pan.restored: false` says why. `load_setlist` never applies a pan (`routing.pan.applied: false`, `reason: "usa load_song para aplicar el pan"`; one slot's pan cannot be set for a whole setlist). The gateway binds to Core's internal `LiveEditing.ReadBranchPanAsync` / `SetBranchPanAsync` by name (`LivePan` in `app/Gateway/PedalPort.cs`); real-pedal behaviour is unverified. The result has a `routing` object (`mode`, `pre`, `a`, `b`, `post`, `blend`, `align`, `inverted`, `pan?`) for a Dual Chain song and none otherwise. |
| `load_setlist(songsFile, songs, firstSlot, scenes?, drums?)` | **Setlist**: writes the listed songs (each by `file`, patch name or title) to consecutive slots from `firstSlot` (`"02-B"` or an index), each as `load_song` does (preset + Scene bank + Scenes A-D), in ONE guarded multi-slot operation with ONE dialog listing every slot, its song and the name being overwritten. The journal keeps the preset and Scene bank of every touched slot before anything is sent, every slot is read back, and `undo_last_write` restores all of them. Refuses, writing nothing: empty or repeated list, unknown/ambiguous or invalid song (the exact build error, naming the song), a range past `64-D`, scene memory over the limit, firmware without Scenes (use `scenes: false`). If a slot fails half way it stops, rereads the failed slot, says which slots were written, which were not and which are in an unknown state (`estado desconocido`: the reread differs from what it held, or failed too; `sin escribir` only when the reread proves it unchanged), journals `verificacion-fallida`, and undo restores the whole range. Drums: only the **first** song's `drums` are applied (the pedal has one drum state; later songs' drums are named in the dialog and ignored), after every slot was verified, with the same dialog line, journal files, forced dialog and undo as `load_song`; `drums: false` skips them. Dialog text taken from the songs file is sanitized and capped at 60 characters. Agent-mode group `write`; any non-empty slot forces the dialog. Each Dual Chain song adds its `Cadena doble: …` line to the dialog (prefixed with its slot) and a `routing` object to its entry in `songs`; the firmware must offer the Chain capability, otherwise nothing is written. | write, after approval |
| `load_concert(concert, folder?, scenes?, drums?)` | **Concert**: writes every song of a concert file to **its own slot** (the concert's, not consecutive; songs may come from several songs files and the same song may go to two slots) with exactly the guarded write of `load_setlist`: ONE dialog listing every slot, song and overwritten preset name, the preset and Scene bank of every touched slot kept in the journal before anything is sent, two phases and a readback per slot, `undo_last_write` restoring all of them, and a stop with the written / not written / unknown report if a slot fails. A concert entry that uses a preset already in the pedal (`{ "pedalSlot": "45-B" }`) is **copied with its Scene bank and scene names** to its slot inside the same run (same dialog, journal, readback and undo; the dialog says `45-B «Name» -> 20-B (reemplaza «Old»)`); the original is never modified, and an entry whose source is its own slot is used in place (read only, written nowhere). Dual Chain, Scene names and drums work as in `load_setlist` (only the first song's drums are applied). Refuses, writing nothing: an empty source, a source with FX Lab, Drop Tune or unknown models, a section naming a scene the source lacks, an invalid or unreadable concert (with the exact validation error, e.g. a repeated slot), an unknown or invalid song, a song without scenes, scene memory over the limit, a Dual Chain song without the Chain capability, firmware without Scenes (use `scenes: false`), and more than 32 written entries on non-consecutive slots. The concert's `sections` and `notes` are not written to the pedal. Not part of any agent-mode group: the dialog is always shown. | write, after approval |
| `rename_preset(slot, name)` | Renames a preset (1-16 printable ASCII). |
| `swap_presets(first, second)` | Swaps two presets (Scene banks travel with them). |
| `move_preset(source, destination)` | Moves a preset; the source ends empty. |
| `save_drum_pattern(slot, patternFile or drumsFile)` | Stores a built pattern (or a library pattern, `drumsFile`) in drum pattern slot 1-100. |
| `upload_ir(slot, wavPath, name?)` | Uploads a WAV into USER IR slot 1-20. |
| `upload_snaptone(slot, cloPath, name)` | Loads a final GP-200 `.clo` into SnapTone slot 1-10. Cannot be undone. |
| `upload_nam(slot, file, name?)` | Uploads a NAM model (`.nam`, WaveNet A2 Lite at 48 kHz) to NAM slot 1-32 through the app's own NAM loader (its preflight, recovery folder and physical readback). The file is validated first with the app's NAM check and refused, sending nothing, if it is not a valid A2 Lite model; only files inside your home folder are read. Needs Custom with the NamUpload, NamRecovery and NamNames capabilities, and is refused when the active preset uses that slot. **Cannot be undone**: it always shows the dialog (occupied or empty slot, agent mode or not) and warns when it overwrites. |
| `set_footswitch(changes)` | Changes footswitch assignments, the active template or the mode. On Custom 0.8.5 an item `{footswitch, onColor?, offColor?}` sets a footswitch's ON/OFF color (`footswitch` 1-8; colors `Default, Off, Red, Green, Yellow, Blue, Magenta, Cyan, White`, English or Spanish names; `Auto` can be kept but not chosen). Colors are persistent and shared by every mode; all the colors of a call are one write, with the same journal, approval, readback and `undo_last_write` as assignments. Custom 0.8.4 and Stock refuse a color item before anything is journaled, asked or sent. |
| `set_setting(setting, value)` | Changes one global or global-EQ setting by its `read_settings` name. |

### Undo

| Tool | What it does |
| --- | --- |
| `undo_last_write` | Undoes the newest agent write that may have changed something, restoring the journal copy, with the same approval and readback. Refuses (and says why) when that write cannot be undone, such as an IR, SnapTone or NAM upload. |
| `live_revert` | Puts the active preset back as it was read before the first `live_set`. |
| `drums_revert` | Undoes `audition_drums`: restores the previous pattern, its RAM content, tempo and play state. |

`changes` (for `edit_preset`, `write_scene`, `live_set`) is a list of `{"module": "DLY", "parameter": "Mix",
"value": 30}` and/or `{"module": "DLY", "enabled": true}`. `module` is a block name (`PRE`, `WAH`, `DST`, `AMP`,
`NR`, `CAB`, `EQ`, `MOD`, `DLY`, `RVB`, `VOL`), the model it holds, or its index 0-10.

## Safety model

Details of each point are in the [technical reference](../app/Gateway/README.md#safety-model).

- **Back up first.** Ask the agent to run `backup_full` (or use the app's full backup) before a session that writes.
  It lands in `~/Documents/GP200 Respaldos/agente/<date>`. IR/SnapTone audio cannot be exported from the pedal: keep
  your original files.
- **Journal.** Before any dialog, what is on the pedal is saved in
  `~/Documents/GP200 Respaldos/agente/diario/<sequence>-<time>-<write|undo>-<pos>/` (`antes.prst`, `nuevo.prst`,
  then `despues.prst` read back, and `entrada.json` with the outcome: `pendiente`, `escribiendo`, `aplicado`,
  `cancelado`, `posicion-cambiada`, `fallo`, `verificacion-fallida`, `sin-verificar`).
- **Approval dialog.** A native macOS dialog names the slot, the current name → new name and the journal folder, and
  lists every change. Only **Aplicar** writes. **Cancelar**, closing the dialog, no answer in **50 s**, or a dialog
  that cannot be shown writes nothing. If the agent cancels the call, nothing is written either.
- **The pedal is closed while you decide.** The gateway reads the slot, releases the USB session, shows the dialog,
  and after Aplicar reconnects and re-reads the slot. If it changed meanwhile it refuses (`posicion-cambiada`).
- **Readback.** After writing, the slot is read again and compared record by record. A difference is reported and
  journaled (`verificacion-fallida`); a readback that fails is `sin-verificar`. Both can be undone.
- **Undo.** `undo_last_write` restores the journal copy of the newest agent write, with the same approval and
  readback. It does not skip a newer write that cannot be undone.
- **One program at a time (pedal lock).** The app and the gateway never share the pedal: whoever is connected holds an
  exclusive lock on `~/Library/Application Support/GP200 Replica/pedal.lock`. The system drops it when the program
  exits or crashes. The gateway holds it only during each tool call.
- **What agents cannot do:** raw MIDI/SysEx, firmware flashing, FX Lab, clearing slots, whole-bank copy/move/swap,
  Scene footswitch assignments, IR/SnapTone/NAM rename or delete, NAM conversion, changing a block's model through
  `edit_preset` (use `set_block_model` / `set_block_resource`), editing BASE through `write_scene` (use `edit_preset`).
- Errors, refusals and writes are logged in `~/Library/Logs/GP200 Editor/conexion.log` (lines starting with
  `gateway`).

### Agent mode

By default every write shows the dialog. **Agent mode** lets you pre-approve a limited set of actions so the agent
does not trigger a dialog for each one.

1. Open GP200 Studio → **Ajustes → Agentes** → **Modo agente**.
2. Pick the allowed action groups and the allowed positions (default `01-A..64-D`; format `01-A..64-D`, separated by
   commas, for example `01-A..10-D, 20-B`).
3. Turn it on. The app releases the pedal ("Pedal en uso por un agente"), shows the banner "Agente con permiso" with
   the agent's actions and a **Terminar modo agente** button.

| Group | Tools covered |
| --- | --- |
| `edit` | `edit_preset`, `reorder_chain`, `write_scene`, `create_scenes`, `set_block_model`, `set_block_resource` |
| `write` | `write_preset`, `rename_preset`, `load_song`, `load_setlist` |
| `bank` | `swap_presets`, `move_preset`, `save_drum_pattern` |
| `resources` | `upload_ir` into an empty slot, `upload_nam` (see below), `set_setting`, `set_footswitch` |

**Always the dialog, with or without a grant:** overwriting an occupied IR slot, `upload_snaptone`, every
`upload_nam` (no NAM upload can be undone, the editor can neither read nor delete a NAM, so even an empty slot asks),
`undo_last_write`, anything that cannot be undone, and any write whose plan carries a warning (for example Scenes
that will be cleared, or Scene values a `set_block_model` / `set_block_resource` loses on the changed block, or
assignments that are restarted). Validation, journal, readback and undo are unchanged; `entrada.json` records whether the write
was `aprobado por permiso` or `aprobado en el diálogo`.

The grant lives in memory in the app and ends when you press **Terminar modo agente**, turn the mode off or close the
app. If you end it between the approval and the write, nothing is sent. Any write outside the allowed groups or
positions gets the normal dialog.

Agent mode prevents writes by mistake; it is **not** a security boundary against a malicious program running as your
user. Turn it on only for agents you trust and end it when you are done.

#### Launching GP200 Studio for agent mode

The gateway only accepts a grant from the app when the app runs **as its own executable** (`GP200 Studio`, the built
app host in `app/Studio/bin/…`, or `/Applications/GP200 Studio.app`). Started as `dotnet "GP200 Studio.dll"` the
process is the shared `dotnet` host and every write asks in the dialog.

When .NET comes from mise, that executable does not find the runtime by itself; point it at the mise .NET root:

```sh
cd app && dotnet build Studio
DOTNET_ROOT=~/.local/share/mise/dotnet-root "<repo>/app/Studio/bin/Debug/net10.0/GP200 Studio"
```

`dotnet run --project Studio` (from `app/`, with mise's environment loaded) also runs it from the repository build
output.

## Typical workflows

Ask the agent in plain language; these are the tool sequences behind it.

**Check the pedal and read a preset**
1. Close GP200 Studio's pedal connection (or quit the app).
2. `pedal_status`, then `list_slots`.
3. `read_preset(slot)` to see its blocks, models, parameters, IR/NAM/SnapTone choices and Scene summary, `read_slot` with
   `folder` to save the `.prst`, or `read_scenes` to save the Scene bank. `inventory` lists the IR, SnapTone and (with
   `NamNames`) NAM slots those choices point to.

**Write a preset**
1. `backup_full`.
2. `write_preset(slot, prstPath)` for a ready `.prst` (for example from `presets/the-1975/`), or `edit_preset(slot,
   changes)` for small changes to what is already there. To hear a change first, use `live_set` and then
   `live_revert`.
3. Check the dialog (slot, old → new name, each change) and press **Aplicar**. The result reports the readback.

**Change a block's model, or use an IR / SnapTone / NAM**
1. `read_preset(slot)` and `inventory` to see the block and which IR, SnapTone and NAM slots are occupied.
2. `set_block_model(slot, module, model)` for another amp, cab, effect…; or upload the file first (`upload_ir`,
   `upload_snaptone`, `upload_nam`) and then `set_block_resource(slot, module, ir | snaptone | nam)` to put it in
   the block. The block's parameters go to the new model's factory defaults and a preset with Scenes loses them
   (both are in the dialog); `undo_last_write` brings everything back.

**Create and edit Scenes** (Custom firmware with Scenes)
1. `read_scenes(slot)` to see whether the preset already has a bank.
2. `create_scenes(slot)` when it has none (every Scene starts as a copy of BASE).
3. `write_scene(slot, scene, changes)` for each Scene `A` … `H` you want to change.

**Load a song from a spec file** (Custom firmware with Scenes; presets and scenes from `presets/songs/*.json`)
1. `backup_full`.
2. `load_song(songsFile, song, slot)`: one dialog lists the preset, the new Scene bank and each scene's changes; a non-empty slot
   shows the preset it overwrites. Without Scenes firmware, `load_song(..., scenes: false)` writes only the preset.
   A song with `drums` in its spec also adds a line `Batería: patrón 48 «Pop 1» a 100 BPM (ahora: …)`; that always shows the dialog
   (the drum state is global), and `drums: false` skips it.
3. Check the readback in the result (`drums` has the pattern, tempo and whether the pedal confirmed them); `undo_last_write`
   restores the previous preset, Scene bank, drum pattern and tempo.

**Load a setlist** (several songs of one spec file into consecutive slots)
1. `backup_full`.
2. `load_setlist(songsFile, songs: ["01-Chocolate", "02-The-Sound", ...], firstSlot: "02-B")`: ONE dialog lists every target slot,
   the song going there and the name being overwritten; with any non-empty slot it starts with
   `Atención: se sobrescriben N presets: …`, which always forces the dialog (even in agent mode). Each song is written as
   `load_song` does (preset + Scenes A-D); `scenes: false` writes only the presets.
3. Every slot is read back. The journal keeps the preset and Scene bank of every touched slot before anything is sent, and
   `undo_last_write` restores all of them. If a slot fails half way the run stops and the error says which slots were written
   (`se detuvo en 02-C: …; escritas: 02-B; sin escribir: 02-C, 02-D`); the failed slot is reread first and reported as
   `estado desconocido: 02-C (…)` unless the reread proves it unchanged. Undo restores the whole range. Only the first song's
   drums are applied, and only after every slot was verified.

**Concerts** (`presets/concerts/*.json`: an ordered list of songs of the songs files, each with its pedal slot, notes and scene order)
1. `list_concerts` shows the files and whether each is valid; `read_concert(concert)` shows the resolved list (slots included; entries that use a preset already in the pedal show source -> target and the preset's name when the pedal is connected).
2. `backup_full`, then `load_concert(concert)`: the write, dialog, journal, readback, stop report and undo are those of
   `load_setlist`, but every song goes to **its own** slot. A repeated slot or any invalid entry refuses before anything is sent,
   quoting the concert validation error. A "use the preset in 45-B" entry is copied, with its scenes, to its slot in the same write (the original is
   untouched; an entry already at its slot is used in place and not written). Every call shows the dialog (no agent-mode group covers `load_concert`).
3. `undo_last_write` restores every slot the concert touched. The app's "Conciertos" area and "En vivo" show mode use the same
   concert files.

**Undo**
- `undo_last_write` restores the newest agent write (preset and Scene bank, library operation, saved drum pattern,
  IR into a previously empty slot, settings, a block's model or resource) from the journal, with the same dialog and readback.
- `live_revert` after `live_set`, `drums_revert` after `audition_drums`.

## Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| A call is refused with "La app GP200 está conectada" | GP200 Studio holds the pedal lock. The app auto-connects every few seconds when the pedal is free, so close the app or disconnect it, or turn on agent mode (the app then releases the pedal). |
| The app shows "Pedal en uso por un agente" and does not connect | The gateway (or agent mode) holds the pedal. It frees up when the call ends or you press **Terminar modo agente**. |
| "Bloqueo de la pedalera no disponible" | The lock file cannot be taken (file locking disabled, a filesystem without `flock`, a folder that cannot be written). Both programs refuse rather than run unprotected. |
| New tools or fixes do not show up after a rebuild | The client is still running the old process and cached tool list. Restart the client or reconnect its MCP server. |
| The dialog closes on its own, or the client reports a timeout while the dialog is open | The 50 s approval budget ran out (nothing was written), or the client's timeout is shorter than the dialog. Raise the client tool timeout above 55 s and answer faster, or set `GP200_APPROVAL_SECONDS`. |
| Agent mode is on but the dialog still appears | The write is outside the allowed groups or positions, carries a warning, or is one of the always-ask actions. The app may also have been started as `dotnet "GP200 Studio.dll"` instead of its own executable. |
| Starting `GP200 Studio` prints "You must install .NET to run this application … Download the .NET runtime" | The executable cannot find the runtime. Set `DOTNET_ROOT` to your .NET root, for mise `DOTNET_ROOT=~/.local/share/mise/dotnet-root` (see above). |
| `load_concert` refuses | An invalid or unreadable concert (the refusal quotes the validation error: a repeated slot, a song missing from its songs file, …), an unknown name or a file outside your home, an invalid song, a song without scenes, scene memory over the limit, a Dual Chain song without the Chain capability, firmware without Scenes (use `scenes: false`), more than 32 written entries on non-consecutive slots, or a pedal entry whose source is empty, has FX Lab / Drop Tune / unknown models or whose sections name a scene the source lacks. Nothing is written, and nothing is journaled. |
| `load_setlist` refuses | An empty or repeated `songs` list, an unknown or ambiguous song, an invalid song (the refusal quotes the build error and names the song), a range past `64-D`, scene memory over the limit for one song, firmware without Scenes (use `scenes: false`), or a Dual Chain song on firmware without the Chain capability. Nothing is written, and nothing is journaled. |
| `load_song` refuses | Unknown or ambiguous `song`, an invalid spec (the refusal quotes the build error, e.g. `01-Chocolate: drums: pattern 101 outside 1..100`), scene memory over 380 bytes, a scene parameter the pedal's Scenes do not store, an unreadable drum state (`No se pudo leer la batería de la pedalera`; use `drums: false`), a Dual Chain `routing` that is invalid (the build error, e.g. `01-Chocolate: routing: blend 101 outside 0..100`) or changed by a scene (`scene A: routing: "pre" changes the Dual Chain topology; …`), a Dual Chain song on firmware without the Chain capability, or firmware without Scenes (use `scenes: false`). Nothing is written. |
| `read_scenes`, `write_scene` or `create_scenes` refuse | The firmware offers no Scenes (they need Custom with Scenes), or, for `create_scenes`, the preset already has Scenes. |
| `set_block_resource` or `upload_nam` refuse a NAM | The firmware must be Custom and report the NAM names (`NamNames`); `upload_nam` also needs `NamUpload` and `NamRecovery`, a valid WaveNet A2 Lite file at 48 kHz, and a slot the active preset does not use. Nothing is sent when they refuse. |
| A path is refused | Use absolute paths: `~` is not expanded and relative paths resolve against the gateway's working directory. Files and `folder` must be inside your home folder. |

For anything else check `~/Library/Logs/GP200 Editor/conexion.log`.
