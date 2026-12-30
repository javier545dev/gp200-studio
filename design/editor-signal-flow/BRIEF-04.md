# Brief for artboard 04: consolidated signal-flow editor

You are designing the main window of a macOS editor for the Valeton GP-200 guitar multi-effects pedal
running Goaltoday Custom firmware 0.8.4. Produce ONE new artboard: `04-signal-flow-pro.html` in this folder,
and add its entry to `design.json` (keep entries 01-03 unchanged). Do not edit 01-03.

## Read first
- `01-pedalboard.html`, `02-signal-rack.html`, `03-studio-graph.html` (existing directions) and `design.json`.
- Screenshots of how they render: `/tmp/gp200-shots/01-pedalboard.png`, `02-signal-rack.png`, `03-studio-graph.png` (open them with the read tool).
- Real song data: `../../songs/the-1975.json` (song "Chocolate": blocks with effects and params, scenes A-D with `label` and structured `changes`).
- Effect catalog (real param names, ranges, which params are switches/combos vs knobs): `../../tools/data/effects.json` (`type: "knob"` has min/max; other types have `options`).

## The user's request (Spanish, verbatim)
"necesito que revises todo el diseño porque se ve mal y no se ven los secuencia de preset como entra y sale el audio pasando por cada componente y deberiamos pensar en diseñarlo bien y con buen acabado"
Then: "crees que podamos mejorar esas propuestas? que mas podemos hacerle evalualo bien"

## Hard constraints (the pedal's real model, do not invent features)
- 11 blocks in order: PRE WAH DST AMP NR CAB EQ MOD DLY RVB VOL. Each block is on/off (bypassed audio passes through) and has one effect model.
- Dual Chain (Custom firmware): the chain is split into 4 groups by Start/Split/End: IN (common) -> lane A and lane B in parallel -> OUT (common). Mix controls: BLEND 0-100 (0 = only A, 100 = only B), ALIGN -32..32 samples, PHASE B invert, pan per lane -100..100. Dual Chain can be OFF (then it is a single serial chain); show that this is a toggle.
- FX loop: SEND and RETURN endpoints placed between blocks, mode Series or Parallel, to external pedals.
- Scenes: BASE + A-H (8). A scene only toggles blocks and changes params of blocks already in the chain.
- There is NO DSP meter, NO input/output level meter, NO tuner in the editor. Do not draw meters.
- Other editor areas that exist and need an entry point (not designed in detail): NAM models (32 slots), IR loading, SnapTone, FX Lab, footswitch settings, drum/rhythm, global settings, device profile.
- Text is Spanish (the app also has English via an ES/EN switch).

## Evaluation of 01-03 (what to fix and what to keep)
Keep:
- 01: horizontal left-to-right cables from ENTRADA to SALIDA, pedal-like tiles with a colored category stripe and LED, dashed tile when bypassed (cable still passes), library grouped by bank.
- 02: the scene "what changes" diff table (BASE vs A-D, changed cells highlighted), model chips for the block, Bright as a switch not a knob, explicit "Mezcla A/B" box between lanes and OUT.
- 03: the FX loop drawn as a real detour SEND -> external pedals -> RETURN; the routing summary panel.
Fix (observed in the screenshots):
1. Overlaps in 01: the "B · pan +30" lane label collides with the "Encendido" toggle and gets cut; the "SEND ▸ loop" badge is clipped and covers the DLY tile; the BLEND box sits on top of a cable; "Guitar EQ 1" wraps badly.
2. 03 clips "SALIDA" at the right edge; the FX loop wires look broken around NR/CAB.
3. Big empty areas: under the knobs in 01, under the sliders in 02, the left column of 03. Density must fit the 1440x900 window without dead zones.
4. Switch/combo params drawn as knobs or faders (Bright = 1 or 100). Use the catalog types: knob -> knob/slider, switch -> toggle, combo -> segmented control or select.
5. Scenes are disconnected from the chain. Biggest missing idea: when a scene is selected, the chain must show it (blocks the scene turns on/off and params it changes get a clear marker, values show the scene value with the BASE value nearby). Selecting BASE shows the saved preset.
6. No state coverage. Include, in the same artboard, a small state switcher (buttons that toggle classes via JS) for: disconnected (default), connected live (values sent to the pedal), unsaved changes, scene being edited (pending capture), Dual Chain OFF (single serial chain).
7. No entry points for NAM, IR, FX Lab, footswitches, drums, settings.
8. 01 has no in-app explanation of what the routing means for a non-technical player; keep it short (legend), no tutorial.

## Content
Use 75 Chocolate from the songs JSON as the preset. Its real data has no Dual Chain and no FX loop. Make the default view the REAL routing (single serial chain, Dual Chain OFF), and use the state switcher to show a clearly labelled example with Dual Chain ON (lane A = MOD, lane B = DLY + RVB, BLEND 50, pan −30/+30) and an FX loop (series, between NR and CAB). Label it "Ejemplo de cadena doble" so it is not mistaken for the song's data. Scenes A-D come from the JSON (labels and changes).

## Quality bar
- Self-contained HTML, inline CSS/JS/SVG, system fonts, no external URLs. 1440x900 viewport, must also stay usable at 1080x760 (check with a media query or flexible layout).
- Accessible: semantic landmarks, buttons with accessible names, visible focus, WCAG AA contrast, prefers-reduced-motion respected.
- A polished, professional finish: consistent spacing scale, one accent color plus category colors for blocks, clear hierarchy (preset name and the signal flow lead; secondary chrome is quieter).
- Choose the theme you judge best (dark is the current app). Explain the choice.

## Verify before you finish
Render your artboard with:
`/Users/javier/Library/Caches/ms-playwright/chromium_headless_shell-1255/chrome-headless-shell-mac-arm64/chrome-headless-shell --disable-gpu --hide-scrollbars --window-size=1440,900 --screenshot=/tmp/gp200-shots/04.png "file://<absolute path>/04-signal-flow-pro.html"`
and also at `--window-size=1080,760` to `/tmp/gp200-shots/04-small.png`. Open both PNGs with the read tool, look for overlaps, clipping, empty zones and unreadable text, fix them, and re-render until clean. Also run `node -e` with `new Function(...)` over the inline script to check syntax.

## Output
When done, write `/Users/javier/Documents/gp-200-presets/design/editor-signal-flow/REPORT-04.md` (in Spanish) with: the design decisions and why, what you took from 01-03, how each of the 8 fixes was addressed, the checks you actually ran (renders at both sizes, syntax), and anything you could not resolve.
