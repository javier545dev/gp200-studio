# GP-200 agent gateway (MCP)

An MCP server over stdio that lets an agent (Pi, Claude Code, Claude Desktop…) read the GP-200 on your desk and write
presets to it **only after you approve each write** in a native macOS dialog. Spec: `odd/tasks/agent-gateway.md`.

It reuses GP200 Studio's own code: the same connection and firmware detection as the app (`Studio/Device/PedalDevice`),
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
claude mcp add gp200 --scope user -- "$(mise which dotnet)" "<repo>/app/Gateway/bin/Release/net10.0/Gp200.Gateway.dll"
```

**Pi / Claude Desktop / any client with an `mcpServers` JSON config** (for example Pi's MCP config or
`~/Library/Application Support/Claude/claude_desktop_config.json`):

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

**Tool timeout: longer than 55 s.** Every guarded write waits up to **50 s**, counted from the call's arrival, for
your answer in the dialog
(`OsascriptApprover.DefaultSeconds`; set `GP200_APPROVAL_SECONDS` in the server's environment to a whole number from 5
to 300 to change it) and kills a stuck `osascript` 5 s later. 50 s keeps the dialog shorter than Pi's 60 s MCP tool
timeout (S17). If you raise it, raise the client's tool/request timeout above it; with a shorter one the client gives
up while the dialog is still open. If the client sends `notifications/cancelled` for that call, the
gateway writes nothing even if you press Aplicar afterwards; a client that times out without cancelling cannot be
told apart from a slow human, so a late Aplicar would still write. A cancel that arrives after Aplicar, while the
gateway reconnects and re-reads the slot, still stops the call; once the write itself has started it is committed and
finishes. If the client closes the server's stdin (it quit), every call still waiting for you is cancelled: the dialog
closes and nothing is written. Answers report an agent cancel as "El agente canceló", never as your "no".

**Paths.** `prstPath` and `folder` are used as given: `~` is not expanded and a relative path is resolved against the
gateway's working directory (the one the MCP client starts it in), so pass absolute paths. `prstPath` must be a
regular `.prst` file (a FIFO or device is refused). `folder` must be inside your home folder after resolving symbolic
links.

**Close GP200 Studio while an agent works.** The app auto-connects every few seconds whenever the pedal is free, and
the gateway only holds the pedal during each tool call, so with the app open an agent's next call may be refused with
"La app GP200 está conectada".

## Tools

| Tool | What it does | Touches the pedal |
| --- | --- | --- |
| `pedal_status` | Connected?, firmware detected (`Custom` or `Stock (Custom no detectado)`) and its capabilities, catalog in use (`MX42`/`Stock`), active slot and name. | read `sceneNames` is `true` only when the firmware answers the 7/8 Scene-names service (Custom 0.8.5, found like upstream `SceneLabels.Discover` after the 7/7 universal-scenes probe); on 0.8.4 or an inconclusive 7/8 it is `false`. |
| `list_slots` | The 256 positions (`01-A` … `64-D`) with names and whether each is empty. | read |
| `read_slot(slot, folder?)` | One preset: saved as `<pos> <name>.prst` in `folder` (only inside your home folder; never overwrites, it adds `-2`, `-3`…), or returned as base64. | read |
| `read_preset(slot)` | One stored preset, structured (S1 of `odd/tasks/gateway-presets-resources.md`): `name`, `author`, `tempo`, `catalog`, `chain` (the 11 blocks in order), `routing` (`dualChain`, `send`, `return`, `loopMode` and, with Dual Chain, `branches` `pre`/`a`/`b`/`post`) and `blocks`: per block `index`, `module`, `model` (name from the catalog of the detected firmware, `null` when the catalog does not know the code), `code`, `enabled` and `parameters` by display name (`value` plus `min`/`max`/`unit`, or the selected `option` for selectors). A CAB holding a user IR adds `userIr {slot 1-20, occupied, name}`; an AMP/DST holding a SnapTone adds `snapTone {slot 1-10, …}`; a block holding a NAM model adds `nam {slot 1-32, …}` (`name` is `null` with a `note` when the firmware lacks `NamNames` or the names could not be read: the rest still answers). `scenes`: `{available, count, active, owned, scenes:[{scene, changes}]}` where each change is `{module, parameter, base, value}` or `{module, enabled}` (the shape `write_scene` takes), only what differs from BASE; `{available:false, note}` without Scenes on the firmware, `count: 0` when the preset has no bank. `warning` appears when the catalog in use is not the detected firmware's (names may be wrong). A bad slot is refused before the pedal is opened, and the app holding the pedal refuses like every tool. **What it reads from the pedal:** the preset (bank read), the Scene bank only on a Scene-capable pedal (the same export transaction as `read_scenes`: the pedal loads that slot briefly and goes back to the active preset with its unsaved edits; a failure names the active preset to check), and the IR / SnapTone / NAM name catalogs only when the preset uses one. It saves no file (`read_scenes` saves the `.gpscene`). The resource is found by the block's wire code in its native form (`0x0a100000 + n`, `0x0f000000 + n`, `0xea0b0000 | (k-1)`) or the universal one the catalog resolves by family and ordinal (`0xe9 \| family << 16 \| ordinal`; user IR family 5 ordinals 70-89, SnapTone family 3 ordinals 71-75 / family 2 ordinals 38-42, NAM family 11), so the number is given whichever form the pedal reports (roadmap-songs-live L11: the pedal showed `model: "User IR"` with no number). | read The Scene summary carries `sceneNames` and, on Custom 0.8.5, each Scene's `name` (`"letter"` = none). |
| `inventory` | IR (20) and SnapTone (10) slots: occupied, name, IR sum, and `nam`: when the firmware reports `NamNames`, the 32 NAM slots `{slot 1-32, occupied, name}` (`{available: true, error}` if they could not be read; `{available: false, note}` without the capability, and then the pedal is not asked). The audio cannot be downloaded. | read |
| `backup_full` | Same contents as the app's full backup (256 `.prst`, identity, global settings, footswitch, IR/SnapTone inventory, manifest) into `~/Documents/GP200 Respaldos/agente/<yyyy-MM-dd HH-mm-ss>`. | read |
| `write_preset(slot, prstPath)` | Guarded write (below). | write, after approval |
| `edit_preset(slot, changes)` | Starts from the preset read from the pedal, changes parameters by block and name (validated against the catalog ranges of the detected firmware: number in range, or a selector option by name or value) and turns blocks on/off with the editor's own setters, then the guarded write. The dialog lists every change (`DLY Mix 25 -> 30`, `DLY apagado -> encendido`). | write, after approval |
| `reorder_chain(slot, order?, dual?)` | `order`: the 11 blocks in their new order. `dual` (Custom with the Chain capability and the MX42 catalog only): `{pre, a, b, post}` with the 11 blocks split into Dual Chain branches, or `false` to go back to a serial chain. `dual:false` on a preset that is already serial only reorders (with `order`; without it, refused) and never touches its routing. Any routing change (Dual Chain on/off, Send/Return, loop mode) needs the Chain capability and the MX42 catalog (upstream `Mx42Policy.RequireScenes`) and is listed in the dialog (`Send/Return 2/7 -> 11/11`). Guarded write; the dialog shows `Cadena: … -> …` and the branches. | write, after approval |
| `read_scenes(slot)` | The preset's Scene bank: count, active Scene, which parameters the Scenes own, and BASE + A-H (block on/off and owned values). Saved as `.gpscene` (the app's own Scene bundle) in `~/Documents/GP200 Respaldos/agente/escenas/`. Needs Custom with Scenes (snapshot, restore, preset admission). | read (selects the slot and returns to the active preset, as the app's export does) On Custom 0.8.5 (`sceneNames: true`) each Scene A-H also has a `name`: one of the firmware's 31 names or `"letter"` (no name, the letter alone), the word `write_scene` takes back. |
| `write_scene(slot, scene, changes?, name?)` | Edits one Scene (`A` … `H`): owned parameter values and block on/off. A parameter the Scenes do not own is refused. Guarded write through the app's Scene import (preset and bank together). The import stores the bank's BASE as the slot: if that differs from the stored preset, the dialog lists each difference as `Preset guardado: …`. | write, after approval `name` (Custom 0.8.5 only) sets the Scene's name on the pedal: one of the 31 names (`Clean`, `Crunch`, `Drive`, `Lead`, `Rhythm`, `Worship`, `Ambient`, `High Gain`, `Boost`, `Acoustic`, `Dotted`, `Swell`, `Intro`, `Verse`, `Chorus`, `Bridge`, `Outro`, `Dry`, `PreChor`, `Distortion`, `Fuzz`, `Octave`, `Build Up`, `Drop`, `Wah`, `Phaser`, `Shimmer`, `Delay`, `Pad`, `Reverb`, `Tremolo`; exact, case-insensitive) or `"letter"` for no name; `changes` may be omitted when only the name changes. The name goes in through the same Scene import as any Scene write (same dialog, journal and readback, names verified after the reload) and survives `edit_preset` rewrites. On Custom 0.8.4 a `name` is refused and nothing is sent. |
| `load_song(songsFile, song, slot, scenes?, drums?)` | Song to pedal (`odd/tasks/roadmap-songs-live.md` T1/S1): reads a song spec file (`presets/songs/*.json`; `Studio/Songs/SongLibrary.cs` over the C# port in `app/Ai`, the same rules as `tools/build.mjs`), builds the preset of one song (`song` = the spec's `file`, patch `name` or title) and, in ONE guarded write with ONE dialog, writes it to the slot, creates the Scene bank like `create_scenes` (`IPedalScenes.CreateFresh`: the old Scenes of an overwritten slot are dropped, the journal keeps them) and fills Scenes `A` … `D` from the spec's `scenes` with the `write_scene` mapping (`PlanScene`: catalog name and range, ownership of the word, block on/off). It travels through the Scene import (preset and bank together) and is read back (preset content and every owned Scene word); the journal keeps `antes.prst` and `antes.gpscene`, so `undo_last_write` restores both (or removes the bank it created and checks it is gone). The dialog lists the preset, each scene change and the scene memory (`Memoria de escenas: N de 380 bytes`); a non-empty slot always carries the warning `Atención: se sobrescribe «<name>» en <position>.`, which forces the dialog even with a grant. Refused, writing nothing: unknown or ambiguous song, invalid spec (`Canción no válida: <file>: <exact build error>.`), a song without `scenes` (unless `scenes: false`), SC10 estimate over 380 (build error) or the pedal's own estimate over its limit, a Scene change the pedal's Scenes do not store (`Escena B: Las escenas no guardan «Feedback» de DLY; …`), firmware without Scenes (the refusal offers `scenes: false`, which writes only the preset through the plain write path). Title, artist, scene labels and the overwritten name shown in the dialog are sanitized (control characters become spaces, capped at 60 characters with `…`: a crafted songs file cannot fake dialog lines); an unreadable or invalid songs file path is refused with the usual closing `No se escribió nada.`. Agent-mode group `write` (like `write_preset`); its `undo_last_write` always shows the dialog. **Drums (S8a, `odd/tasks/roadmap-songs-live.md` T8):** if the song defines `drums` (`{ "pattern": <stock name such as "Pop 1" or a number 1-100>, "bpm": <40-250, default the song's own `bpm`> }`; validated at build time by `tools/lib/song.mjs` and `app/Ai` `SongBuilder.ResolveDrums`, same error texts), the tool, **after the preset write was verified**, leaves the pedal on that pattern and tempo with the two global drum settings the app's Settings → Batería page edits (`DeviceSettings.SetDrum` 0 = pattern, 2 = tempo; the settings service reads the records back and refuses unless the pedal confirms). It is one more line of the same dialog (`Batería: patrón 48 «Pop 1» a 100 BPM (ahora: patrón 1 «Classic Rock 1», 120 BPM)`, or `… ya está en el patrón …; sin cambios` when nothing differs) and of the same journal: `antes-bateria.json` (state before, only when it changes) before anything is sent and `despues-bateria.json` (state read after); the result has a `drums` object (`pattern`, `name`, `bpm`, `previousPattern`, `previousBpm`, `changed`, `verified`). The pedal's drum state is **global, not per slot**, so a drum change **always shows the dialog**, even with an agent-mode `write` grant. `undo_last_write` puts the previous pattern and tempo back **only when the drum stage was actually started**: `antes-bateria.json` is journaled before anything is sent, so the journal also gets `bateria-enviada.json` right before the first drum record is sent; a run that stopped earlier (preset write failed or did not verify, a setlist that stopped half way) leaves the drums alone and its undo dialog and result never mention them (a line `Batería (se restaura): …` in the dialog otherwise, a warning if they moved since the agent's write). If the pedal's current drums cannot be read while planning the undo, the undo does **not** refuse: it restores the preset(s) and scene bank(s) and skips the drums, with the dialog warning `Atención: la batería NO se restaura (antes era el patrón …): <reason>…` and `drums: { restored: false, reason, previousPattern, previousBpm }` in the result (no `drums: false` argument: the drums stay as they are and can be fixed in Settings → Batería). If the preset verifies but the drums do not, the entry is `verificacion-fallida` (`Se escribió y verificó el preset en <pos>, pero la batería no quedó como pide la canción: …`) and undo restores both. `drums: false` loads the preset without touching the drums; an unreadable drum state refuses before anything is sent. The tempo is **not** written to the preset's own tempo or to a DLY Sync: nothing in the app or gateway ties the drum tempo to a delay's Sync, and the 1975 specs use fixed millisecond times (Sync OFF). **Two phases inside the same approval (L11):** the pedal rejects a Scene bank whose identity keys are not the models of the preset it stores (`Scene identity/order does not match the native preset.`), and a bank seeded from the slot's previous bank carries the old preset's keys. So the preset is written plainly and verified first; then the bank the pedal reports for the slot (now with the new models) is read, the first bank is seeded from it exactly like `create_scenes`, scenes A-D are applied like `write_scene`, imported and verified; then the drums. The dialog's scene lines and size are a preview from the slot's old bank; the masks the pedal reports after the write decide. If the Scenes fail after the preset was written, the error says `preset escrito, escenas no: <reason>`, the journal is `verificacion-fallida` and `undo_last_write` restores the previous preset and bank (or none). | write, after approval On Custom 0.8.5 the dialog also lists, per Scene, whether the spec label maps to a Scene name: the label's short name (the text before `:`) must equal one of the 31 names exactly (ignoring case), otherwise the Scene keeps its letter and the dialog says so. 0.8.4 sets no names and says nothing about them. |
| `load_setlist(songsFile, songs, firstSlot, scenes?, drums?)` | Setlist (`odd/tasks/roadmap-songs-live.md` T2/S2): `songs` is an ordered list of songs of one spec file (each by `file`, patch `name` or title, like `load_song`); song *i* goes to slot `firstSlot + i` (`"02-B"` or an index), preset **and** Scenes `A` … `D` exactly as `load_song` builds them (`PlanSongScenes`, shared). It is ONE guarded multi-slot operation (`BankOperationAsync`, the library's flow) with ONE dialog (`GP-200 · Cargar setlist del agente`) that lists every target slot, the song going there and the name being overwritten (`01-B: «Preset 1» -> «75 The Sound» (The Sound; escenas A, B, C, D)`); every touched slot's preset and Scene bank go into the journal before anything is sent (`antes-<pos>.prst`, `antes-<pos>.gpscene`, an entry of kind `write` with the slot list), every slot is read back (preset content and Scene content, `despues-<pos>.*`), and `undo_last_write` restores all of them (slots that had Scenes get their bank back, the others lose the bank the setlist created and that is checked). A run of three or more slots is named by its ends in the journal folder (`…-write-01-A..15-D`). If one slot fails half way the run stops: the error says `se detuvo en <pos>: <error>; escritas: …; sin escribir: …[; estado desconocido: <pos> (…)]`, the journal entry is `verificacion-fallida` and `undo_last_write` restores every slot of the run. Refused, writing nothing (no journal, no dialog): empty or non-list `songs`, an unknown or ambiguous song (as `load_song`), a song listed twice, an invalid song (`Canción no válida: <file>: <exact build error>.`), a range past `64-D` (`No caben N canciones desde <pos>: …`), a song without `scenes` (unless `scenes: false`), scene memory over the pedal's limit or a Scene word the pedal does not store (both name the song and slot), firmware without Scenes (offers `scenes: false`, which writes only the presets). Any text of the songs file shown in the dialog (title, artist, scene labels) and the names of the overwritten presets are sanitized: control characters become spaces and each is capped at 60 characters with `…` (review R1-dialog-untrusted-text). Agent-mode group **`write`** (same as `load_song`: it writes presets built from a spec, the `bank` group is for rearranging presets that already exist; the grant's slot ranges already have to cover **every** slot of the run); any non-empty slot adds `Atención: se sobrescriben N presets: <pos> «<name>», …`, which forces the dialog even with a grant. Its `undo_last_write` always shows the dialog. **Half-way failure (L5 follow-up):** the slot whose write threw is reread best effort (preset and Scene bank against what it held before the run): it is `sin escribir` only when the reread proves it unchanged; otherwise it is reported as `estado desconocido: <pos> (la relectura difiere del estado anterior)` and, if the reread fails too, `estado desconocido: <pos> (no se pudo releer: <error>)`; the slots after it were never sent and stay `sin escribir`. **Drums:** the pedal has ONE drum state, so a setlist leaves it on the **first song's** `drums` (same stage, dialog line `Batería de «Chocolate» (primera canción): …`, journal files and `undo_last_write` as `load_song`; `drums: false` skips it); the drums of later songs are named in the dialog (`La batería de «The Sound» no se aplica: …`) and ignored. They are applied only after every slot was read back, so a run that stopped half way never touches them. **Two phases per slot (L11),** as `load_song`: each slot's preset is written and verified, then its bank is built from what the pedal reports for that slot; a slot whose Scenes fail after its preset was written is named `preset escrito, escenas no: <reason>` (and `preset escrito sin escenas: <pos>`), the run stops there, and undo restores every slot of the run. | write, after approval |
| `create_scenes(slot)` | Creates the first Scene bank of a preset that has none, the way GP200 Studio does on its first capture: every Scene `A` … `H` (8 on Custom with Scenes Universal) starts as a copy of BASE, and the stored preset does not change. Afterwards `write_scene` edits them. Same guarded write as `write_scene` (journal with `.gpscene`, macOS dialog, readback of the bank); `undo_last_write` removes the bank and checks the preset is back to no Scenes. Refused, writing nothing, when the preset already has Scenes (use `write_scene`), the firmware offers no Scenes, or the estimated Scene memory exceeds the 380-byte limit (the app's own check). Covered by the agent-mode `edit` group like `write_scene` (no dialog when the grant includes the slot); its `undo_last_write` always shows the dialog. | write, after approval |
| `set_block_model(slot, module, model)` | Changes the model of one block of a stored preset (S3 of `odd/tasks/gateway-presets-resources.md`), the edit the app does when you pick a model: `model` is the name (any case) or the `0x…` code of one of the models the app's picker offers for that block on the detected firmware (`Catalog.ForModule`; the refusal lists them), the block's parameters go to the **factory defaults of the new model** through the editor's own `PresetDocument.SetAlgorithm` (what is lost is stated in the dialog), and the expression and quick assignments that pointed at that block are restarted by the same call (each one is listed and the plan carries a warning, so a grant never skips the dialog). The dialog lists `AMP J-120 CL -> Tweedy`. Same guarded write as `edit_preset` (journal `antes.prst`/`nuevo.prst`, macOS dialog, record-by-record readback) and `undo_last_write` restores it. **Scenes:** a Scene bank cannot follow a block whose model changes (the upstream bundle check ties each block's Scene key and ownership mask to its model: `Mx42PresetBundle.Validate`, "Scene effective family/algorithm does not match PRST"), so the plan follows `write_preset` with other blocks: the bank is saved in the journal (`antes.gpscene`), cleared by the write, the dialog warns "las escenas se borrarán" and undo brings preset and bank back. Refused, writing nothing: unknown model, the model the block already has, NONE (switch the block off with `edit_preset`), FX Lab / Drop Tune, and user IR / SnapTone / NAM models (use `set_block_resource`). | write, after approval |
| `set_block_resource(slot, module, ir \| snaptone \| nam)` | Puts a user IR, a SnapTone or a NAM in a block (S4). On the pedal they are the block's model code, not parameter words: CAB `0x0a100000 + n` = USER IR n+1 (`ir` 1-20, only CAB), `0x0f000000 + n` = SnapTone n+1 (`snaptone` 1-5 in AMP, 6-10 in DST, numbered as in `inventory`/`upload_snaptone`), `0xea0b0000 \| (k-1)` = NAM k (`nam` 1-32, only AMP, Custom catalog). The slot must exist and be **occupied** in the inventory the pedal reports now (IR catalog state, SnapTone catalog state, the NAM names of `inventory`; a NAM needs the `NamNames` capability to know); an empty, unknown, wrong-block or already-used slot is refused with nothing written. Then exactly the flow, dialog, Scene rule, readback and undo of `set_block_model`: `CAB SUP ZEP -> USER IR 02 «Mesa 2»`. | write, after approval |
| `live_set(changes)` | Same `changes` as `edit_preset`, applied to the active preset through the editor's live-edit path **without saving** (to audition). No approval: nothing persists; changing preset on the pedal discards it. The live readback is compared with what was sent: `verified:false` plus `differences` (sent -> read) when the pedal did not take everything. | live only |
| `live_revert` | Sends back the active preset as read before the first `live_set`. Refused when there is nothing to revert or the active preset changed meanwhile. Checked against the live readback; an unverified revert (`verified:false`) keeps the baseline so it can be retried. | live only |
| `undo_last_write` | Undoes strictly the newest agent write that may have changed something (bank operations, saved drum pattern, IR into an empty slot and settings included). When that newest write cannot be undone (an IR or SnapTone overwrite: the audio cannot be read back) it refuses and names it; it never skips it to undo an older write, which could revert or delete newer work. For a preset it restores the slot of the newest agent write that may have changed it (`aplicado`, `sin-verificar`, `verificacion-fallida`, `fallo` or `escenas-no-restauradas`) from the journal, and its Scene bank when the journal holds one, with the same approval and readback; the dialog warns when the slot no longer holds what the agent wrote. | write, after approval |
| `read_drums` | Custom with Drum Live: drum tempo, the active pattern (style, meter, bars, hits and a sixteenth grid per instrument) and, with Drum Bank, the 100 stored patterns (style, meter, bars, hits, retimed, changed from factory). The bank is saved as `.gpdrums` (the drum grid's import/export format) in `~/Documents/GP200 Respaldos/agente/ritmos/`. | read |
| `build_drum_pattern(name, steps, meter?, bars?, bpm?)` or `build_drum_pattern(drumsFile, bpm?)` | Builds a pattern in the drum grid's format **without the pedal**: `steps` per instrument (`E-Kick`, `Kick`, `Rim / Snare`, `E-Snare`, `Clap`, `Snare`, `Closed Hi-Hat`, `Open Hi-Hat`, `Ride`) as a sixteenth grid (`X` 127, `x` 100, `o` 60, `.`/`-` rest; spaces and `\|` ignored) or a list of 0-based steps / `{step, velocity}`. Meter 1-12 quarters or eighths (`4/4`, `6/8`…), 1-16 bars; at most four instruments at once and 400 bytes (Drum Live limits). Saved as `.gpdrum` (JSON with the encoded pattern) in `agente/ritmos/`. **`drumsFile`** (S8d) takes a [library](../../presets/drums/README.md) pattern instead of `name`/`steps`/`meter`/`bars` (giving both is refused; `bpm` may replace the file's hint): the file is a `.json` inside the user's home, read once, validated by `app/Ai` `DrumLibrary` (the C# port of `tools/lib/drums.mjs`, same texts: refused as `El archivo … no es un ritmo válido de la biblioteca: <text>. No se escribió nada.`) and built with the same encoder, so the `.gpdrum` is byte-for-byte what the equivalent `steps` would give. | none |
| `list_drum_library(folder?)` | Read-only (no pedal, no approval, no grant): lists the drum pattern library, `folder` (default `presets/drums` relative to the gateway's working directory; must be inside the user's home, links resolved) and its sub-folders (3 levels, e.g. `ai/`). Per valid pattern `{ file (relative), path, name, meter, bars, bpm (hint), genre, source, hits, bytes, description }`; files that do not validate (or are over 64 KB or unreadable) go to `invalid: [{ file, error }]` with the validator text instead of failing the call. Links are neither followed nor listed; at most 500 files (`truncated`). Pass a pattern's `path` as `drumsFile`. | none |
| `audition_drums(patternFile or drumsFile, slot?, bpm?, play?)` | Loads the pattern into the RAM of the active drum pattern (or of pattern `slot` 1-100, selected like the grid does) and plays it. Nothing goes to the bank and no approval is asked; choosing another pattern discards it. `bpm` changes the drum tempo like the grid's tempo box does (the result gives `previousBpm`). The selected pattern and the tempo are global records the pedal may keep across a power cycle: `drums_revert` puts them back. Exactly one of `patternFile` and `drumsFile` (a library pattern, see `build_drum_pattern`) is required; a library file's `bpm` is only a hint named in `note`, the tempo changes only with `bpm`. | live only (drum RAM, selection, tempo) |
| `drums_revert` | Undoes `audition_drums`: selects the pattern that was active before the first audition, puts its RAM content back, restores the drum tempo and whether it was playing, then reads them back (`verified`). Nothing is stored. A `save_drum_pattern` of that pattern in between is kept. | live only |
| `save_drum_pattern(slot, patternFile or drumsFile)` | Stores the pattern in drum pattern `slot` (1-100) through the grid's Drum Bank upload: the whole bank before and after goes to the journal (`antes.gpdrums`, `nuevo.gpdrums`, `despues.gpdrums`), the dialog lists `Patrón 07 «Hard Rock 1»: 4/4, 1 compás, 32 golpes -> …`, the bank is re-read before writing (refused if it changed), the upload is confirmed for exactly one changed pattern and the bank is read back. A retimed pattern needs Drum Length (refused before asking). With `drumsFile` the journal's `source` is the library file's path (the encoded pattern is what is journaled and sent); exactly one of `patternFile` and `drumsFile`. Stop the drums and the looper first. | write, after approval |
| `rename_preset(slot, name)` | The library's rename (1-16 printable ASCII). Guarded bank operation (below). | write, after approval |
| `swap_presets(first, second)` | The library's swap; Scene banks travel with their presets (MX42 transactions). Guarded bank operation. | write, after approval |
| `move_preset(source, destination)` | The library's move: the source ends empty; when the destination holds a preset the dialog says `se reemplaza «…»`. Guarded bank operation. | write, after approval |

Bank-operation readback also reads the Scene bank of every slot expected *without* Scenes and fails (`verificacion-fallida`) when stale Scenes are left there. Input files (`wavPath`, `cloPath`, `patternFile`) must be regular files inside your home folder after resolving symbolic links, like `read_slot`'s folder.
| `upload_ir(slot, wavPath, name?)` | The IR area's import (`IrService.ReadWav`, stereo PCM24 uses the left channel) into USER IR `slot` (1-20). The inventory before/after and the WAV go to the journal; the dialog lists `USER IR 03: vacía -> «V30»` and the samples kept/dropped, and says `sobrescribe «…»` when the slot is occupied. The catalog read back must confirm the name with every other slot unchanged. A slot counts as empty only when the catalog says so (state 1); a stored IR without a name is occupied. Undo deletes it only when the slot was empty before. The WAV is read once: those bytes are converted, journaled and sent. | write, after approval |
| `upload_snaptone(slot, cloPath, name)` | The SnapTone area's load of a final GP-200 `.clo` (`.nam` files are converted in the app) into slot 1-10 (1-5 AMP, 6-10 DST), with the same inventory journal, overwrite warning and catalog check. The validated bytes are uploaded from a private copy, never by re-reading your file after you approve. Cannot be undone. | write, after approval |
| `upload_nam(slot, file, name?)` | Uploads a NAM model (`.nam`) to NAM slot 1-32 (S5) through the app's own loader (`Mx42NamService.Upload`: its preflight, the previous record kept in a recovery folder under the app's backups, begin / chunks / commit and a full physical readback, no automatic retry). Before anything is asked the file is validated with the app's NAM check (`A2LiteModel`, what the NAM area's `CheckModel` runs: WaveNet A2 Lite, 48 kHz, 1871 finite weights, `head_scale` equal to the last weight): anything else (another NAM architecture, not JSON, > 8 MiB) is refused, nothing sent (other `.nam` files are converted to SnapTone in the app). The file is read once, only inside your home folder after resolving links (same rule as `upload_ir`), and the upload uses a private copy of those validated bytes. `name` (1-16 letters, digits, space, `_`, `-`) defaults to the file name. Needs Custom with `NamUpload`, `NamRecovery` (the app refuses without it) and `NamNames` (to know whether the slot is occupied); refused when the active preset uses that NAM. The dialog lists `NAM 02: vacía -> «Mi amp»` and `ATENCIÓN: sobrescribe «…»` for an occupied slot; the inventory before/after and the file go to the journal and the catalog read back must confirm the name with every other slot unchanged. **Cannot be undone** (the editor can neither read back nor delete a NAM), so it always shows the dialog, an empty slot and agent mode included. | write, after approval |
| `read_footswitch` | Active footswitch template (`Preset`, `Stomp`, `User`), mode (`Wait`/`Initial`) and every template's 20 assignments (FS1-FS8 TAP/HOLD, the four combinations TAP). Scene FS assignments stay in the app. | read |
| `set_footswitch(changes)` | `changes`: `{template, footswitch (1-8 or "FS1 + FS5"…), press (TAP/HOLD), action}`, `{activeTemplate}` or `{mode}`, sent with upstream `DeviceSettings` (each change verified by the state read after it). Guarded settings write (below). | write, after approval |
| `read_settings` | The global settings the app edits (input/output, USB audio, MIDI, display, Auto CAB Match, EXT FS, global EQ) with value, range and options. | read |
| `set_setting(setting, value)` | One global or global-EQ setting by its `read_settings` name; a number in range or an option name. Guarded settings write. | write, after approval |

`changes` is a list of `{"module": "DLY", "parameter": "Mix", "value": 30}` and/or `{"module": "DLY", "enabled": true}`.
`module` is the block name (`PRE`, `WAH`, `DST`, `AMP`, `NR`, `CAB`, `EQ`, `MOD`, `DLY`, `RVB`, `VOL`), the name of the
model it holds, or its index 0-10; `parameter` is the name shown in the app. Values are the catalog's raw values (the
range in the refusal message). A change list that changes nothing is refused.

`slot` is a position string (`"01-A"` … `"64-D"`, `"1A"` also works) or an index 0-255 (0 = 01-A). Arguments a tool
does not declare are refused (the schemas say `additionalProperties: false`). A `tools/call` sent without an `id`
(a notification) is ignored and runs nothing.

## Safety model

- **You approve every write.** `write_preset`, `edit_preset`, `set_block_model`, `set_block_resource`, `reorder_chain`, `write_scene`, `create_scenes`, `load_song`, `load_setlist`, the T3 writes below and `undo_last_write` show a macOS dialog naming the slot, the current
  name → the new name, and the journal folder. Only **Aplicar** writes. **Cancelar**, closing the dialog, no answer
  in 50 s (configurable, see above) or a dialog that cannot be shown writes nothing. A call the agent cancelled never
  writes.
- **Agent mode (S16) replaces the dialog only inside what you allowed.** In the app, Ajustes → Agentes → **Modo
  agente** releases the pedal (the app shows "Pedal en uso por un agente" and does not connect), shows the banner
  "Agente con permiso" with **Terminar modo agente** and the agent's actions, and keeps the grant **in memory**: the
  allowed groups (`edit`: `edit_preset`, `reorder_chain`, `write_scene`, `create_scenes`, `set_block_model`, `set_block_resource`; `write`: `write_preset`, `rename_preset`, `load_song`, `load_setlist` (a non-empty slot always shows the dialog with the overwritten name);
  `bank`: `swap_presets`, `move_preset`, `save_drum_pattern`; `resources`: `upload_ir` into an empty slot, `upload_nam` (no NAM upload can be undone, so it is always the dialog in practice),
  `set_setting`, `set_footswitch`) and the allowed preset positions (default `01-A..64-D`).
- **The grant is authenticated, never read from a file (T4 D1).** While the mode is on, the app serves the grant over a
  Unix domain socket `agent/grant.sock` next to `pedal.lock` (`~/Library/Application Support/GP200 Replica/agent/`,
  directory created by the app with mode 0700 and repaired if not, socket 0600; the app holds an exclusive lock on
  `agent/grant.lock` while serving, so two apps never delete each other's socket). For **every** guarded write the
  gateway checks that the directory is a real 0700 directory (not a link) and the socket a real socket, **both owned by
  your user**, connects, takes the peer's **audit token** from the kernel (`getsockopt(SOL_LOCAL, LOCAL_PEERTOKEN)`:
  uid, pid and pid version), reads the grant, takes the token again (must be identical; the app keeps the connection
  open until the gateway closes it) and only then resolves the executable with `proc_pidpath_audittoken`, which fails
  when the pid now belongs to another process (no pid-reuse race, T4 re-verification R3). The peer is the GP200 app only when that executable is the app host `GP200 Studio`, has
  `GP200 Studio.dll` next to it, and lives in a known app location: this repository's `Studio/bin/…` build output (the
  repository is found by walking up from the gateway's own folder to the one holding `Studio/Gp200.Studio.csproj`) or
  `/Applications/GP200 Studio.app/Contents/MacOS/` / `~/Applications/GP200 Studio.app/Contents/MacOS/`
  (`Studio/Device/AgentGrantChannel.cs`, `AppHostIdentity`). Run the app as its own executable (`dotnet run --project Studio`
  or the built `GP200 Studio`); started as `dotnet "GP200 Studio.dll"` its executable is the shared `dotnet` host and the
  dialog always asks. Only the grant read from that verified socket counts. Mode off, app closed or crashed, no
  socket, a socket served by any other program, another user, a timeout (2 s), bad JSON, an action or a preset slot
  (both slots of a bank operation) outside the grant: the normal dialog (fail closed). An `agent-grant.json` left by
  the first version is ignored and deleted when the app starts. A second app window/instance cannot start agent mode
  while another one serves it.
- **Always the dialog**, with or without a grant: IR overwrite of an occupied slot, `upload_snaptone`, every `upload_nam`,
  `undo_last_write`, anything that cannot be undone (including a `write_preset` that would clear Scenes the firmware
  cannot read, T4 D2) and **any write whose plan carries a warning** (Scenes that will be cleared, Scenes that cannot
  be checked, drum or settings warnings, T4 D3), so you always read the warning. Validation, journal, re-read, readback
  and undo are unchanged. The journal's `entrada.json` says who approved: `"Approval": "aprobado por permiso"` or
  `"aprobado en el diálogo"`.
- **A grant approval is checked again right before the write (T4 D4).** After the pedal is reopened and re-read, the
  gateway asks the app again; if you pressed **Terminar modo agente** or narrowed the grant meanwhile, nothing is sent
  and the journal entry is `cancelada` ("permiso retirado").
- **The 50 s budget counts per call (T4 D5).** It starts when the call arrives (including waiting for the previous
  call); the dialog gets only what is left, and with less than 5 s left no dialog is shown and nothing is written.
- **Threat model: agent mode prevents writes by mistake; it is not a security boundary** (user decision 2026-12-30,
  `odd/tasks/agent-gateway.md` L18). It stops an agent from writing outside what you allowed through the gateway. It does
  **not** protect against a malicious program running as your user: such a program can impersonate the unsigned app
  (a renamed binary in an accepted folder, `DOTNET_STARTUP_HOOKS`, a replaced `GP200 Studio.dll`; re-verification R1/R2)
  or skip the gateway and talk MIDI to the pedal directly. Turn agent mode on only for agents you trust and end it when
  done. Planned: once the signed `.app` (Hardened Runtime) is packaged, grants will count only from a peer whose audit
  token passes the Apple code-signature check (team id via SecCode); unsigned/dev builds will then always get the dialog.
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
  of each tool call. While GP200 Studio is connected, every tool is refused with a clear message (disconnect in the
  app first). While the gateway holds it, the app does not connect or auto-connect and shows "Pedal en uso por un
  agente". If the lock cannot be taken at all (file locking disabled with `DOTNET_SYSTEM_IO_DISABLEFILELOCKING`, a
  filesystem without `flock`, a folder that cannot be written), both refuse ("Bloqueo de la pedalera no disponible")
  rather than run unprotected.
- **Scenes are kept (S10).** On Custom with Scenes, every write first reads the slot's Scene bank (the app's
  export). The app's plain preset write clears the bank, so when the preset keeps the same blocks (same model in each
  of the 11 blocks and the same routing; the order may change) the gateway saves the bank (`antes.gpscene`), writes
  the preset exactly as before, then puts the bank back around what the pedal stored (`nuevo.gpscene`, through the
  app's Scene import: BASE = the stored preset, Scenes A-H keep their own values, BASE recalled) and reads both back
  (`despues.gpscene`). When the blocks change, the dialog warns that the Scenes will be cleared. If the preset was
  written and verified but the bank could not be put back, the entry is `escenas-no-restauradas` and
  `undo_last_write` restores preset and Scenes. `write_preset` still writes the file exactly as before (no new
  conversion); the bank step only runs after it. The Scene readback compares ownership masks, active Scene, block
  switches and owned values; after a kept bank the pedal plays BASE (the dialog says which Scene was active, the
  result has `activeScene`). On firmware that reports Scenes without the full service (snapshot, restore and preset
  admission), the dialog warns that the Scenes cannot be kept (`scenesUnknown: true`). `undo_last_write` also warns
  when the Scenes changed on the pedal after the agent's write.
- **Scene reads switch presets briefly.** Reading a bank is the app's export transaction: it loads the slot, reads
  the bank, then selects the active preset again and re-applies its unsaved edits (and the footswitch mode). So
  `read_scenes` and every guarded write on a Scene-capable pedal do one such round trip to plan, one more after the
  approval only when the preset has Scenes, and the import plus one read when the bank is kept. Nothing is stored by
  a read; if one fails mid-way the error names the preset that was active, so you can check what the pedal is on.
- **Live edits are not writes.** `live_set`/`live_revert` change the active preset in the pedal's memory only,
  validated like `edit_preset`; any agent write to that slot forgets the pending revert.
- **Refusals change nothing** and return their reason to the agent. Errors, refusals and writes go to the connection
  log `~/Library/Logs/GP200 Editor/conexion.log` (lines starting with `gateway`).
- **T3 writes keep the same flow** (`rename_preset`, `swap_presets`, `move_preset`, `save_drum_pattern`, `upload_ir`,
  `upload_snaptone`, `upload_nam`, `set_footswitch`, `set_setting`, and their undo): a journal folder per call
  (`diario/<seq>-<time>-<write|undo>-<target>/`) with every touched slot (`antes-01-A.prst`, `antes-01-A.gpscene`), the
  drum bank, the IR/SnapTone inventory (`inventario-antes.json`) or the state records (`ajustes-antes.json`,
  `cambios.json`) before anything is asked; a dialog listing each change; the pedal released while you decide; a fresh
  read refused when the target changed (`posicion-cambiada`); the app's own write path; a readback (`despues-…`,
  `inventario-despues.json`, `ajustes-despues.json`) that must confirm it. Bank operations read the Scene bank of each
  touched slot (the pedal loads the slot for a moment, as `read_scenes`); on the Custom catalog they need the full
  Scene service, as the app does.
- **Cannot be undone:** an IR or SnapTone upload that overwrites a slot (the pedal cannot return the audio) and every NAM upload (the editor cannot read back or delete a NAM): the result's
  `undo` field and the dialog say so; keep the original files.
- **Not available to agents in this version:** raw MIDI/SysEx, firmware flashing, FX Lab, clearing slots and whole-bank
  copy/move/swap, Scene FS assignments, IR/SnapTone/NAM rename or delete (except undoing an IR upload into an empty slot),
  NAM conversion, changing a block's model through `edit_preset` (use `set_block_model` / `set_block_resource`), editing BASE through `write_scene` (use `edit_preset`).

## Tests

`dotnet test Gateway.Tests` runs everything with fakes: no MIDI is opened, no dialog is shown, and the connection log
and the pedal lock are redirected to a temp folder.
