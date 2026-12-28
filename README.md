# GP-200 presets

Song presets for the Valeton GP-200, generated as real `.prst` files from a JSON spec.

- `presets/the-1975/` - 12 presets for The 1975 plus a guide with every block setting and
  the scene plan for each song.
- `docs/custom-firmware.md` - community firmwares (Scenes, NAM, Dual Chain) and how to use them.

## Load a preset

Open the `.prst` file in the Valeton GP-200 editor or in Preset Forge
(<https://preset-forge.com>) and write it to a free slot. The settings are starting points:
adjust gain, EQ and the VOL level to your guitar and monitoring.

## Build

Requires Node.js 22 or newer, no dependencies.

```sh
npm run build   # node tools/build.mjs songs/the-1975.json -> presets/the-1975/
npm test        # node --test
```

`node tools/build.mjs <spec.json> [--out <dir>]` validates every effect, parameter name and
range against the GP-200 effect catalog before writing anything; an invalid spec exits with
code 1 and a message such as `error: 02-The-Sound: AMP J-120 CL: Gain=150 outside 0..100`.

Spec format: each song names a `.prst` `file`, a patch `name` (1-16 ASCII characters) and all
11 `blocks` (`PRE WAH DST AMP NR CAB EQ MOD DLY RVB VOL`), each with `effect`, `on` and optional
`params` by display name. Unset params use the device defaults.

## Credits

The `.prst` layout, the effect catalog (`tools/data/effects.json`, generated from Valeton's
`algorithm.xml`) and the device-written template (`tools/data/template.prst`) come from
Preset Forge by Manuel Rödig (<https://github.com/phash/gp200editor>, GPL-3.0, commit
`c06057d`). This repository is therefore distributed under GPL-3.0 as well.
