# GP-200 firmware comparison

Snapshot from 2026-12-26. Every option below is unofficial and not endorsed by Valeton.
Before flashing any of them: back up all presets, keep the stock BIN to roll back, and
build the file yourself from Valeton's own download.

## Verdict

**Best overall: Goaltoday GP-200 Custom Firmware 0.8.4.** It is the only one with
8 scenes per preset, native NAM, universal blocks, dual chain and user-made effects (FX Lab),
it is updated weekly, and it has its own editor. Pick something else only if:

| You want | Pick |
|---|---|
| The most features, scenes, NAM | **Goaltoday Custom 0.8.4** |
| Only scenes, with the most verifiable build (byte-for-byte check, readable patch) | **GP-Snap 1.0.0** |
| Stock behavior plus small fixes (strobe tuner, fast patch change, tap tempo) | **gp200-patcher v1.0** |
| Only a global tap tempo | **gp200-tap-tempo-global v1.3.0** |
| An English UI on a Chinese-only unit | **valeton-gp200-english-patch** |

Each mod patches a **stock** BIN, and none of them documents being stackable with another,
so you pick one; Goaltoday already borrows ideas from the others (fast switching, DSP meter).

## Feature matrix

| | Goaltoday Custom 0.8.4 | GP-Snap 1.0.0 | GP Forge v21 | gp200-patcher v1.0 | Tap tempo global v1.3.0 | English patch |
|---|---|---|---|---|---|---|
| Author | Jesús Serra (Goaltoday) | Groove Gurus | matechnology24 (BR) | tntexplosivesltd | dkzT | lshug |
| Last release | 2026-12-25 | 2026-12-18 | unknown | 2026-10-02 | 2026-11-26 | 2026-08-20 (commit) |
| Base stock | 1.8.0 or 1.8.2 | 1.8.2 (sha256 checked) | unknown | 1.8.0 / 1.8.2; LT 1.8.0 | 1.8.2 | 1.8.0 tested |
| Models | GP-200 (also R, X) | GP-200; LT alpha (untested on hardware) | GP-200 | GP-200, GP-200LT | GP-200 | GP-200 / LT / JR |
| Scenes | **8 + BASE**, MIDI control, mixed Patch/Stomp/User layout | 4 (A-D) + BASE, 4 CTRLs per scene | 4 (A-D) | no | no | no |
| Native NAM A2 Lite | yes, 32 slots, knob control, NAM EQ | no | yes, 32 slots | no | no | no |
| Extra effects | FX Lab (your own effects), Drop Tune, true-stereo chorus/PEQ | no | 93 "Neural-style" amps/pedals + 12 BigSky-style reverbs | no | no | no |
| Universal blocks / dual chain | yes / yes (with FX Loop) | "guest blocks" | unknown | no | no | no |
| Trails, faster switching | yes | no | unknown | fast patch change (113 → 9 ms) | no | no |
| DSP meter | yes, colored, overload limit at 95% | stereo VU | yes | no | no | no |
| Other | improved looper, drum pattern editor, custom LED colors | GP-200LT scenes over MIDI | — | strobe/LED tuner, carry-over tap tempo, output balance, FS labels, all languages | BPM kept across patches and power-off | English strings |
| Source | patcher only, GPL-3.0 | GPL-3.0, patch files public | closed, donation download | patcher only, no license | MIT | GPL-3.0 |
| Editor | GP200_Custom_Editor (Windows), Live Studio | Live Studio | Live Studio | stock editors | stock editors | stock editors |

"unknown" means no primary source was found: GP Forge for the GP-200 is described only by
the Live Studio README. Its author's public page is for the **GP-100** version (v0.11,
pay-what-you-want via Mercado Pago, Discord support), so treat the GP-200 claims as unverified.

## Editors that understand the mods

| Editor | Platforms | Supports | Notes |
|---|---|---|---|
| [GP200_Custom_Editor](https://github.com/Goaltoday/GP200_Custom_Editor) 0.8.4 | Windows | stock + Goaltoday | Official companion of the Custom firmware; our port, GP200 Studio in `app/`, started from 0.8.1 |
| [Live Studio](https://github.com/copperchain-labs/Live-Studio) v2.1.0 | Windows, **macOS**, Linux, Android | stock, Goaltoday (listed as 0.8.2), GP Forge, GP-Snap | Experimental; one-click flashing, backups, NAM → SnapTone converter |
| [Preset Forge](https://preset-forge.com) | browser | stock `.prst` | The `.prst` format this repo writes |
| [VLTN Tone Studio](https://github.com/grzmol/VLTN-Tone-Studio) | desktop | stock | Custom-firmware support planned |

## Impact on this repo

- The generated `.prst` files use the stock format, so they load on every option above.
- With Goaltoday 0.8.4 each song can use up to 8 scenes instead of the A-D plan in the guides.
- Live Studio already runs on macOS and supports the Custom firmware; test it before
  investing more in the `app/` port (GP200 Studio), which is now three releases behind.

## Sources

- Goaltoday firmware: <https://github.com/Goaltoday/GP-200-FIRMWARE-MODS> (README "What's New")
- GP-Snap: <https://github.com/GrooveGurus/gp-snap>, builder <https://groovegurus.github.io/gp-snap/>
- GP Forge: Live Studio README; GP-100 page <https://github.com/matechnology24-design/GP-FORGE---MOD-VALETON-GP-100>
- gp200-patcher: <https://github.com/tntexplosivesltd/gp200-patcher>
- Tap tempo global: <https://github.com/dkzT/gp200-tap-tempo-global>
- English patch: <https://github.com/lshug/valeton-gp200-english-patch>
- Community catalog: <https://github.com/philmillman/altstrument> (`src/content/firmwares/valeton-gp-200`)
