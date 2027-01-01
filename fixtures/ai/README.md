# AI generator contract

Golden vectors that both implementations must satisfy:

- `songs.json`: song spec -> `.prst` bytes (base64) and SC10 scene-memory estimate, plus the resolved `drums` (`{ pattern, name, bpm }`) when the song has them and the resolved Dual Chain `routing` (`{ pre, a, b, post, start, split, end, blend, align, inverted, pan? }`, T2 of `odd/tasks/dual-chain-songs.md`) when it has one, or the exact error (including the `drums: …` and `routing: …` / `scene X: routing: …` ones).
- `drafts.json`: model answer text -> song spec, or the exact error (including the optional Dual Chain `routing`: null, valid, and every rejection with the build's `routing: …` text).
- `audio.json`: ffmpeg test tones -> measured features, within `tolerance`.
- `prompts.json`: the exact prompt texts (plain, measured, YouTube section, repair, refine, refine of a Dual Chain song) and the JSON schemas sent to the models.
- `drums.json`: drum pattern library file (`presets/drums/*.json`, S8d) -> normalized pattern (`{ name, meter, beats, unit, bars, bpm, genre, source, stepsPerBar, steps, hits, bytes }`), or the exact validator error. Regenerate only this file with `node tools/dev/make-contract.mjs drums`.
- `concerts.json`: concert file (`presets/concerts/*.json`, concert-mode S2) + the songs files it points at (`files`: repository-relative path -> parsed songs file; a missing path does not exist) -> the resolved concert (`{ name, songs: [{ slot, position, songsFile, song, title, notes, sections }] }`), or the exact validator error. Regenerate only this file with `node tools/dev/make-contract.mjs concerts`.

JS: `tools/test/contract.test.mjs` (`node --test`; `tools/test/drums-library.test.mjs` pins the same messages by hand). C#: `app/Ai.Tests` (`dotnet test`).
Regenerate only when a rule changes on purpose: `node tools/dev/make-contract.mjs`, then make
both implementations pass again.
