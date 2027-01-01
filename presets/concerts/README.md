# Concerts

A concert is an ordered list of existing songs (each with its preset and scenes), the pedal slot each one goes to, stage notes and the
order of scenes to play. It never copies preset data: every entry points at a song of a songs file in `presets/songs/`
(`odd/tasks/concert-mode.md`, S2). One concert per `.json` file; `example.json` is a working one (The 1975 songs).

```json
{
  "name": "The 1975 example set",
  "firstSlot": "20-A",
  "songs": [
    {
      "songsFile": "presets/songs/the-1975.json",
      "song": "01-Chocolate",
      "notes": "Opener. Start dry and open the delay on the lead line.",
      "sections": [ { "label": "Intro", "scene": "BASE" }, { "label": "Verse", "scene": "A" }, { "label": "Chorus", "scene": "C" } ]
    },
    { "songsFile": "presets/songs/the-1975.json", "song": "02-The-Sound" },
    { "songsFile": "presets/songs/the-1975.json", "song": "15-Oh-Caroline", "slot": 81 }
  ]
}
```

## Fields

| Field | Required | Rules |
|---|---|---|
| `name` | yes | text, 1-64 characters (outer spaces are trimmed) |
| `songs` | yes | 1-100 entries, in play order; the same song may appear twice (in two slots) |
| `firstSlot` | when any song has no `slot` | first position for the songs without `slot` |

Each entry of `songs`:

| Field | Required | Rules |
|---|---|---|
| `songsFile` | yes | repository-relative path with `/`: a `.json` file inside `presets/songs/` (no `..`, `.`, empty segments, backslashes or absolute paths; a symlink that leads out of `presets/songs/` is refused too) |
| `song` | yes | the song's `file`; if none matches, its patch `name`; if none, its `song` title (ignoring case and outer spaces). More than one match is an error: use `file` |
| `slot` | no | pedal position: `"01-A"` … `"64-D"` (bank 1-64, letter A-D, case and the dash optional) or the index 0-255 (`"01-A"` = 0, `"10-A"` = 36, `"64-D"` = 255), as the gateway takes them |
| `notes` | no | stage text, up to 500 characters |
| `sections` | no | 1-32 steps `{ "label": 1-40 characters, "scene": "BASE" or a scene letter A-H }`; the scene must exist in that song. A scene may repeat (a chorus that returns) |

## Rules

- **Slot assignment**: a song without `slot` takes the next position of a cursor that starts at `firstSlot` and moves one step for each song that
  needs it (explicit slots do not move the cursor). The cursor may not pass `64-D`.
- **No repeated slot**, whether explicit or assigned (`slot 10-A is already used by songs[0]`).
- **Sections** default, when absent, to the song's own scenes in letter order with the scene labels (one `BASE` section when the song has none).
- A concert only checks its own shape, the songs and their scenes. The songs themselves are validated when they are built
  (`node tools/build.mjs`, gateway `load_song`).
- Errors name the entry that fails (`songs[2]: song "X" not found in "presets/songs/the-1975.json"`); the first error stops the validation.

## Code

- JS: `tools/lib/concert.mjs` (`resolveConcert`, `loadConcertFile`, `parseSlot`); tests `tools/test/concert.test.mjs`.
- C#: `app/Ai/Concert/ConcertFile.cs` (same rules and error texts); tests `app/Ai.Tests/ConcertContractTests.cs`.
- Golden vectors shared by both: `fixtures/ai/concerts.json` (`node tools/dev/make-contract.mjs concerts`).

Resolved, each entry is `{ slot, position, songsFile, song, title, notes, sections }` (`song` is the song's `file`, `title` its `song` title).
