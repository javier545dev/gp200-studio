# AI generator contract

Golden vectors that both implementations must satisfy:

- `songs.json`: song spec -> `.prst` bytes (base64) and SC10 scene-memory estimate, or the exact error.
- `drafts.json`: model answer text -> song spec, or the exact error.
- `audio.json`: ffmpeg test tones -> measured features, within `tolerance`.
- `prompts.json`: the exact prompt texts (plain, measured, YouTube section, repair, refine) and the JSON schemas sent to the models.

JS: `tools/test/contract.test.mjs` (`node --test`). C#: `editor-macos/Ai.Tests` (`dotnet test`).
Regenerate only when a rule changes on purpose: `node tools/dev/make-contract.mjs`, then make
both implementations pass again.
