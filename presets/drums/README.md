# Drum pattern library

Drum patterns for the GP-200's drum machine, one pattern per `.json` file, kept in the repo for reuse and versioning
(roadmap-songs-live S8d). `ai/` holds the drafts that `node tools/suggest-drums.mjs` writes.

A file is the argument set of the gateway's `build_drum_pattern` (`name`, `meter`, `bars`, `bpm`, `steps`) plus library
metadata, so an agent can audition and save it as is: `list_drum_library`, then `audition_drums` / `save_drum_pattern` /
`build_drum_pattern` with `drumsFile: <path of the file>` (`app/Gateway/README.md`).

```json
{
  "format": 1,
  "name": "Rock 8ths",
  "description": "Straight eighth-note rock groove.",
  "meter": "4/4",
  "bars": 1,
  "bpm": 110,
  "genre": ["rock", "pop-rock"],
  "source": "ai-draft",
  "steps": {
    "Kick": "x.......x.x.....",
    "Snare": "....x.......x...",
    "Closed Hi-Hat": "X.x.x.x.X.x.x.x."
  }
}
```

| Field | Rule |
|---|---|
| `format` | optional, `1` |
| `name` | required, 1-40 printable ASCII characters (unique in the library by convention) |
| `description` | optional, up to 200 characters |
| `meter` | required, `"<beats>/4"` or `"<beats>/8"`, 1-12 beats (`4/4`, `3/4`, `6/8`, `12/8`…) |
| `bars` | required, whole number 1-16: the loop length |
| `bpm` | required, whole number 40-250: a tempo **hint**; loading a pattern never changes the pedal's tempo unless asked |
| `genre` | required, 1-5 unique tags: lowercase letters, digits and hyphens, up to 24 characters |
| `source` | required, `"ai-draft"` (unverified, check by ear) or `"user"` |
| `request`, `provider`, `model` | optional text (up to 200): where an AI draft came from |
| `steps` | required: instrument -> row. Instruments: `E-Kick`, `Kick`, `Rim / Snare`, `E-Snare`, `Clap`, `Snare`, `Closed Hi-Hat`, `Open Hi-Hat`, `Ride` (case and outer spaces ignored, each once) |

A row is a **sixteenth grid** (one character per sixteenth from the start of the loop: `X` 127, `x` 100, `o` 60, `.` or `-`
silence; spaces and `|` are ignored), a **list of steps** (0 = first sixteenth, velocity 100) or a list of
`{ "step": n, "velocity": 1-127 }`. A bar has 4 sixteenths per beat in `/4` and 2 in `/8` (`4/4` = 16, `6/8` = 12), so the
loop has `sixteenths per bar x bars` steps; a grid may be shorter (silence to the end) but not longer. At most four
instruments on one step, at least one hit, and at most 400 bytes on the pedal (2 per hit, 2 per distinct step after the
first, 6 fixed: about 99 hits).

Validation: `tools/lib/drums.mjs` (`checkDrumPattern`), mirrored by `app/Ai/Drums/DrumLibrary.cs` with the same error
texts; the shared vectors are `fixtures/ai/drums.json` (regenerate only that file with
`node tools/dev/make-contract.mjs drums`). `npm test` validates every `.json` in this folder and below.

The four starter patterns are generic textbook grooves written by an AI assistant and not checked by ear, so they are
marked `"source": "ai-draft"`.

```sh
node tools/suggest-drums.mjs "Chocolate - The 1975" --bpm 100 --provider claude     # -> presets/drums/ai/<name>.json
node tools/suggest-drums.mjs "bossa nova" --meter 4/4 --bars 2 --provider prompt   # prints the prompt, no network
```
