# Brief 04b: second pass on 04-signal-flow-pro.html

Edit ONLY `04-signal-flow-pro.html` (and its entry in `design.json` if the tradeoff changes). Read `BRIEF-04.md` and `REPORT-04.md` first: every constraint there still holds. Append a "Segunda pasada" section to `REPORT-04.md` (in Spanish).

## User requests (Spanish, verbatim)
1. "algo que no vi en ninguna propuesta es para reordenar los preset o renombrar o eliminar o duplicar todo eso es necesario como gestion de presets"
2. About meters, after checking the protocol: the pedal shows DSP load only on its own screen ("The pedal displays DSP load locally" in the 0.8.4 public protocol README); no USB/MIDI read exists. An input/output level meter IS possible from the GP-200 USB audio interface (macOS CoreAudio), independent of the MIDI protocol.

## 1. Preset management (real operations the engine supports)
The pedal has 256 slots: 64 banks × A-D (positions "01-A" … "64-D"). The editor engine (Goaltoday BankService) supports, on the pedal, each with an automatic backup before writing:
- Rename (16 printable ASCII characters max).
- Duplicate / copy a preset to another slot; move a preset to another slot.
- Swap two presets (this is how reordering works).
- Clear a slot (delete → empty preset).
- Copy or move a whole bank (4 presets).
- Replace / import many presets into consecutive slots.
- Read all 256 presets from the pedal.
Local files (.prst on the Mac, AI drafts) need: rename, duplicate, delete file, send to a pedal slot.

Design this inside the library panel (do not open new windows unless it is a confirmation):
- Two sources in the library: "En la GP-200" (the 256 slots by bank, including empty slots) and "En este Mac" (local files and AI drafts). Make the source obvious.
- Reorder by drag and drop of a preset onto another slot (= swap), with a clear drop indicator; and keyboard alternative (move up/down).
- A context menu (right click / "⋯" button) per preset: Renombrar, Duplicar en…, Mover a…, Intercambiar con…, Exportar .prst, Eliminar (vaciar slot). Bank header menu: Copiar banco a…, Mover banco a….
- Inline rename (the name becomes an editable field with the 16-character counter).
- Multi-select (checkboxes or shift-click) for: send several local presets to consecutive slots, export several.
- A confirmation dialog for destructive operations (Eliminar, Mover, overwrite on Duplicar into a used slot) that says a backup is made first and where to restore it. Show one example of this dialog via the state switcher.
- A "Respaldo" entry: back up all 256 presets, restore a backup.
- Disconnected state: the "En la GP-200" section shows the last read with a "sin conexión" note and disables pedal operations with an explanation; local operations still work.

## 2. Meters
- Add an input/output level meter (L/R) fed by the pedal's USB audio, in the header or near ENTRADA/SALIDA in the flow. Mark it as a new feature in the report. It shows a clear "sin audio USB" state when the pedal is not connected.
- Do NOT draw a DSP load meter. If you think it helps, add one short note near the flow such as "Carga de DSP: en la pantalla de la GP-200".

## Verify
Same as BRIEF-04: render at 1440x900 and 1080x760 with the headless shell, read both PNGs, fix overlaps/clipping/empty zones, re-render until clean, and syntax-check the script. Save renders as /tmp/gp200-shots/04b.png and /tmp/gp200-shots/04b-small.png.
