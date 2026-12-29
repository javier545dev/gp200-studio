# EQ block view in the inspector

Branch `feat/macos-port`.

## Specs

- **S1** (L1) "para el modulo de EQ podemos implementar un diseño mas acorde al EQ": when the selected block is an EQ, the
  inspector shows an EQ view instead of generic knob cards.
- **S2** Graphic EQ models: a frequency-response curve (log frequency grid, dB grid, 0 dB line) computed from the band
  gains, and one vertical fader per band (frequency label, value in dB, centred on 0); dragging a curve point or a
  fader changes the band; double-click resets the band to its default. Other parameters of the model (level, etc.)
  stay as compact controls next to it.
- **S3** Parametric EQ model: the curve with one draggable node per band (horizontal = frequency, vertical = gain,
  wheel or field = Q), within the model's ranges.
- **S4** Every change goes through the same parameter path as the knobs today (live edit, undo, unsaved chip, scene
  change table); ranges, steps and defaults from the catalog. Block colour as the curve colour. Artboard 04 language.
- **S5** Other blocks unchanged. Visible strings through MacText.T. Tests for curve values, fader/node edits, reset,
  ranges.

## Tasks

- T1 S1-S5 EQ view (worker in `.worktrees/w-eq`).

## Log

- **L1** (user, 2026-12-29): "para el modulo de EQ podemos implementar un diseño mas acorde al EQ"
- **L2** (user, 2026-12-29): "los controles estan de mas pudiendo usar las mismas ondas". Decision: remove the band faders; the curve points carry the value labels, focus (Tab), keyboard (arrows, Shift, Home) and double-click reset; the scene-changed band is amber; the graph takes the freed height.
- **L3** (user, 2026-12-29): "el controlador de volumen ocupa la altura del EQ grafico". Decision: the non-band parameters (Volume/level) of an EQ become vertical faders as tall as the graph, beside it on the right, instead of small knob cards.
- **L4** (fa8f47d, merged): faders removed; band labels and values on the curve points ("125Hz · 0"), Volume as a vertical fader as tall as the plot. Checked on screen.
