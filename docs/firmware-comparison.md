# GP-200 firmware comparison

Snapshot from 2026-12-26, updated 2026-12-31 (see "Update 2026-12-31" below). Every option below is unofficial and not endorsed by Valeton.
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

## Update 2026-12-31: Custom 0.8.5 and AnalogRefactored

Two releases change the picture since the snapshot above. Facts are quoted from each project's own README;
[INFERENCIA] marks our reading.

### Goaltoday Custom 0.8.5: the strongest improvement on the path we already use

"Custom 0.8.5 is the latest stable release of this unofficial firmware. Some configurations remain untested."
Same base and model rules as 0.8.4 (stock **1.8.0 or 1.8.2**, a TNT Patcher 1.0 BIN, or an existing Custom BIN;
GP-200/R/X only, not LT or JR). New in 0.8.5, quoted:

- **Scene names on the pedal:** "Play View and Scene names. See all eight footswitch assignments and the active
  Scene at a glance. Choose from 31 names or use the Scene letter."
- **Edit and save Scenes directly on the pedal.**
- **Screen styles:** "Choose Classic or Modern in the installer. Both styles have the same features." GLOBAL →
  Display switches between Footswitch, Patch, Signal Chain and Play View views.
- **Footswitch view:** "shows preset and Scene names, CTRL assignments and tap tempo." Footswitch ON/OFF colors per
  switch; CTRL LEDs follow Scene changes.
- **Update over USB from the installer** (Chrome/Edge), and "on compatible firmware, you can keep your installed NAM
  models and FX Lab effects." A BIN download for the Valeton updater is still offered.
- **FX Lab Open SDK 1.2**: 13 example projects, seven ready-to-load effects, and a peak DSP estimate per package.

Kept from 0.8.4: 8 Scenes + BASE, 32 NAM A2 Lite slots, universal blocks, Dual Chain, trails, faster preset changes,
DSP load percentage. Warnings: "Use at your own risk", back up presets and drum patterns, keep the original `.nam`
and `.fxlab` files and the stock firmware; "Opening a stock BIN in the Custom installer generates Custom firmware."

[INFERENCIA] Scene names stored on the pedal answer the "scene names" question from 2026-12-30 (the 0.8.4 scene
bank has no name field, see `app/Editor/Source/Model/Mx42Capabilities.cs`). Before upgrading, GP200 Studio and the MCP
gateway must be checked against 0.8.5: capability detection, the scene-bank layout (names may extend it), the
footswitch layout and the USB updater flow. Do not upgrade the pedal used for real-pedal tests until then.

### AnalogRefactored 1.1.3: a full replacement firmware, not a mod

<https://github.com/macdonald-davidg/AnalogRefactored> (release
[v1.1.3](https://github.com/macdonald-davidg/AnalogRefactored/releases/tag/v1.1.3)), by David G MacDonald, GPL-3.0 for
the program and CC BY-SA 4.0 for documents and own voices. "It replaces the whole program inside the pedal… none of the
original firmware is in it." Beta: "It has run on one pedal so far, the author's."

- **What it adds:** a redesigned pedal screen ("values as words, processor load before you load an effect, stage view,
  input and output meters, seven color schemes"), circuit-level analog models whose inner parts (capacitors, diodes,
  supply voltage) are knobs, free block order ("every block can stand anywhere"), a looper with up to 180 s, 7 undo
  steps, half speed and reverse, a strobe tuner with 12 tunings, a browser editor (Chrome/Edge), an optional own boot
  loader with USB rescue, and the Blank Board VST3/CLAP plugin (Windows).
- **What you give up:** 4 Scenes per patch (vs 8), 10 NAM slots (vs 32); existing patches "play without those blocks";
  "The maker's editor does not work with it" [INFERENCIA: nor GP200 Studio or our MCP gateway, which speak the same
  protocol].
- **Untested:** other units and hardware revisions, the aux input, a second expression pedal, MIDI jacks with real
  devices, Mac and Linux. Replacing the boot loader is "the riskiest step there is". The base stock version is not
  stated; going back to V1.8.2 was tested.
- SHA-256 from the release page: `AnalogRefactored_1.1.3.bin` `2ac0b840baf77dd7e539a666f9ff84f0cc1049aadd07c08ea1adcf8094dec090`,
  `AnalogRefactored-1.1.3.zip` `3bf287fa84c2d8553c771a2317994fd3705b8bc88e8fabd41bb2d5dc94ae4de5`.

### Updated verdict

| You want | Pick |
|---|---|
| The most features on Valeton's own engine (8 scenes, 32 NAM, scene names on the pedal) | **Goaltoday Custom 0.8.5** (after GP200 Studio is checked against it) |
| A different engine: circuit-level drives, free block order, a big looper, a new screen | **AnalogRefactored** (beta, one pedal tested; give up 8 scenes, 32 NAM and Valeton editors) |
| The rows of the original table above | unchanged |

[INFERENCIA] Editing the Valeton or Custom firmware ourselves is not realistic: it is a closed binary, Goaltoday ships
only a patcher ("Valeton's firmware is not licensed for redistribution"), and new features need reverse engineering of
the DSP and UI code. AnalogRefactored, being GPL with full source (Linux, Python 3.10, Arm GNU toolchain 14.2), can be
forked, but testing needs a second pedal and agents never flash firmware in this repo (`AGENTS.md`).

Naming note: a separate browser editor also called **gp200-studio** (by kabir0st, v1.1.0) is listed on
[reverbose](https://reverbose.com/h/valeton/gp-200); it is unrelated to this repo's GP200 Studio.

## Update 2027-01-01: GP Forge and Live Studio

- [HECHO] "GP Forge (`v53`)" is a GP-200 firmware mod known only from the firmware updater of **Live Studio**
  (copperchain-labs, https://copperchain-labs.github.io/, repo `github.com/copperchain-labs/Live-Studio`: README and
  releases only, "100% Gratis · Software Privativo"). Its card there says: "96 amps, pedales y reverbs (Neural DSP + Strymon
  BigSky + Cory Wong + 32 NAMs con 3-Band EQ), 8 Escenas A–H, 2° Efecto por slot, Split C/D y medición de DSP real".
- [HECHO] No public author, source, license, price or separate download was found (2027-01-01). `gpforge.org` is an unrelated
  PARI/GP math workspace and `github.com/CJX0712/gp-forge` an unrelated Gaussian-process lab; the altstrument GP-200 catalog does
  not list it.
- [INFERENCIA] The brand names suggest unlicensed model names; the image cannot be reviewed; it would replace Goaltoday Custom
  (no FX Lab, Drop Tune, 0.8.5 scene names / footswitch colors), and GP200 Studio and the MCP gateway do not support it.
- Decision (user, 2027-01-01): documented for later; not installed, not supported. If tried: full backup first, keep the stock
  1.8.2 and Custom 0.8.5 BINs for recovery, select a stock patch before updating, and flash it yourself (agents never flash).
- Live Studio itself (Windows, macOS, Linux, Android; stock 1.8.2, Goaltoday 0.8.4, GP Forge, GP-Snap 1.0.0): ideas worth
  taking are tracked in `odd/tasks/live-studio-ideas.md` (bank/concert volume leveler, stage lock, `.nam` -> SnapTone, tags,
  block copy/paste, EXP assignments).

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
- Custom 0.8.5 README (read 2026-12-31): <https://github.com/Goaltoday/GP-200-FIRMWARE-MODS>; catalog entry
  <https://altstrument.org/firmware/valeton-gp-200/gp-200-firmware-mods>
- AnalogRefactored README, user manual and v1.1.3 release (read 2026-12-31):
  <https://github.com/macdonald-davidg/AnalogRefactored>
- Project index: <https://reverbose.com/h/valeton/gp-200>
