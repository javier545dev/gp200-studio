# Community firmware for the Valeton GP-200

Research snapshot from 2026-12-19, updated 2026-12-26. For a side-by-side comparison of
every mod found and which one to pick, see [firmware-comparison.md](firmware-comparison.md).
 None of these projects is official or endorsed by Valeton.
Flashing modified firmware is at your own risk: back up every preset first
(Valeton editor or Preset Forge) and keep the stock BIN at hand to roll back.

## 1. GP-200 Custom Firmware (Jesús Serra / Goaltoday) - the one with Scenes

- Repo: <https://github.com/Goaltoday/GP-200-FIRMWARE-MODS> (latest: **Custom 0.8.4**, 2026-12-25)
- Built by a browser page (`Custom0.8.1.html`) that patches a **stock 1.8.0 or 1.8.2** BIN you
  download from Valeton, then you install the generated BIN like an official update.
- **GP-200 only**: GP-200JR and GP-200LT are not supported.
- Features:
  - **Scenes**: the saved preset is the BASE sound plus four captured variations A-D
    (five sounds per preset). Footswitch mode `GLOBAL > Footswitch > Scenes`; default
    layout FS4 hold = Capture, FS5-FS8 tap = Scene A-D. To capture: change the sound,
    hold FS4 for 2 s, tap the scene switch, release FS4. Tap the active scene again to
    return to BASE. Guide: `docs/scenes.md` in the repo.
  - Native **NAM A2 Lite** models (up to 32, 48 kHz) in a NAM block.
  - **Universal blocks**: choose the effect family per block (e.g. two delays, two amps).
  - **Dual Chain** with independent panning, usable together with the FX Loop.
  - Trails in scene and patch mode (with limits), reduced gap between presets,
    DSP load indicator, custom footswitch LED colors.
  - 0.8.1: improved looper (bar/beat sync, undo/redo, auto BPM) and a drum pattern editor.
  - 0.8.2: lighter NAM engine with EQ, true-stereo chorus and parametric EQ, smoother switching.
  - 0.8.4: **8 scenes + BASE** with MIDI control, FX Lab (install your own effects), Drop Tune,
    NAM knob control, DSP meter with overload limit at 95%, better stereo delays and trails.
    Before updating, select a stock patch (no chains, scenes or universal blocks).
- Companion Windows editor with a "Custom" device profile:
  <https://github.com/Goaltoday/GP200_Custom_Editor> (new functions only with the custom firmware).
- Tip from the author: set up the block families before capturing scenes; replacing a
  block later can change its parameters across scenes.

## 2. GP-200 Patcher (tntexplosivesltd)

- Repo: <https://github.com/tntexplosivesltd/gp200-patcher> (write-up: <https://gp200-reversing.hashnode.dev/>)
- Offline browser tool that applies individual mods to the stock firmware; supports GP-200 and GP-200LT.
- No scenes. Mods: strobe tuner and footswitch LED tuner, carry-over tap tempo, global
  output balance, footswitch labels showing patch/block names, fast patch change
  (113 ms -> 9 ms fade-in), unlock all display languages, Brazilian Portuguese UI.

## Editors that work with presets

- Preset Forge (browser, open source): <https://preset-forge.com> / <https://github.com/phash/gp200editor>
  - documents the `.prst` format this repo writes; targets stock firmware 1.8.0.
- VLTN Tone Studio: support for the custom firmwares is planned, no timeline yet
  (<https://github.com/grzmol/VLTN-Tone-Studio/discussions/111>).

## How this affects the presets in this repo

The `.prst` files here use the stock format, so they load on stock and on custom
firmware. Scene captures are stored by the custom firmware in a way that is not
publicly documented, so this repo does not write them. Custom 0.8.4 supports up
to eight scenes (A-H) plus BASE; each song guide lists only the research-documented
A-D variations to capture on the pedal after loading the preset, leaving E-H free
for your own variations.
