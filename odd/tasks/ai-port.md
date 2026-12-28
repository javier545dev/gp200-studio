# C# port of the AI song generator

Port of `gp-200-presets/tools/{lib/prst,lib/scenes,lib/song,lib/draft,lib/audio,suggest}.mjs` into `Ai/` (Gp200.Ai) for the macOS editor panel.
The full feature document is `../odd/tasks/song-integration.md` (T13, T18-T21, S9-S11, L12-L21). Workers read this file until `## Log`.

## Specs

- **S1** User decision: "Portar el generador a C#" ("El editor queda autónomo, sin Node, pero duplica la validación y el análisis de audio en dos lenguajes.").
- **S2** The C# port must satisfy the golden vectors in `../fixtures/ai` (`songs.json`, `drafts.json`, `audio.json`, see `../fixtures/ai/README.md`), exactly as `../test/contract.test.mjs` checks the JS side: same `.prst` bytes, same SC10 sizes, same error messages (verbatim), and audio features within the stated tolerance.
- **S3** Reference behavior is the JS source in `../tools/`. Do not change it; if a vector seems wrong, report it instead of working around it.
- **S4** Goaltoday upstream files (Editor/, Core/, Native/, Cli/) stay untouched.

## Tasks

| ID | Specs | Task | Route | Commit |
| --- | --- | --- | --- | --- |
| T19 | S1-S4 | `Ai/Song/**`: preset builder/decoder (port of prst.mjs over embedded effects.json/template.prst), song validation (buildSong/checkScene), SC10 estimate (scenes.mjs), draft conversion (draft.mjs); `Ai.Tests/SongContractTests.cs` + `DraftContractTests.cs` green on songs.json and drafts.json | inline | 24ce11c |
| T20 | S1-S4 | `Ai/Audio/**`: ffmpeg decode (+section), FFT features, describeFeatures text (port of audio.mjs); `Ai.Tests/AudioContractTests.cs` green on audio.json | inline | 345e820 |
| T21 | S1-S4 | `Ai/Providers/**`: gemini/claude/openai/prompt clients, repair loop, refine, safe writes and key handling as suggest.mjs | inline | c451255 ec7d5a3 |

## Log

- **L1** (user): "ya terminaste la interfaz visual para esto ultimo de que hicimos?" -> "Portar el generador a C#".
- **L2** (T19, 24ce11c): The worker route failed 3 times ('gpt-5.6-terra'); a Pi reload rewrote ~/.pi/agent/subagents.json back to terra, so the work was done inline. Ai/Song/{Prst,SongBuilder,Draft}.cs ports prst/song/scenes/draft.mjs; Js.Number/Js.Text reproduce JS template-literal formatting so messages match. Ai.Tests: 23 song vectors (exact .prst base64 and SC10 bytes or the exact error) and 12 draft vectors (JsonNode.DeepEquals), all green on the first run; 36/36 including the smoke test.
- **L3** (T20, 345e820): Ai/Audio/AudioAnalysis.cs ports audio.mjs: ffmpeg process with the same args, the same FFT/Hann/1500-frame cap, JS Math.round semantics (floor(x+0.5)), and the same messages. Ai.Tests/AudioContractTests: 4 audio vectors within tolerance, ParseSection outputs and errors, silence and missing-file messages, and DescribeFeatures equal to the JS output (literal captured from node). Ai.Tests 43/43.
- **L4** (T21, c451255 + ec7d5a3): Ai/Providers/Prompts.cs ports prompt.mjs (catalog text, base/repair/refine prompts, draft and Claude schemas, toDraft). JSON.stringify parity uses UnsafeRelaxedJsonEscaping. Contract: fixtures/ai/prompts.json (presets 6632f30) has 6 tests, all equal. Ai/Providers/AiDraftService.cs ports suggest.mjs without the CLI: DraftRequest/DraftResult; the same validation messages; loopback-only GP200_AI_ENDPOINT; no auto-redirect; 180 s timeout; fixed network-error wording; Claude/OpenAI/Gemini request and response shapes; 3 attempts with repair; refine with next free -rN; output via FileMode.CreateNew; key from DraftRequest.ApiKey or env, never written. Ai.Tests/AiDraftServiceTests runs 8 tests against an HttpListener fake provider (happy path, repair, 3 invalid, missing key, existing out, foreign endpoint, 401 without the key, OpenAI/Gemini shapes, refine r1/r2, option combinations). Ai.Tests 57/57. Not RED-first: the tests were written with the code, and the contract vectors predate it. Risk: item 2 (API keys).
- **L5** (T13 panel, 744e91a): Mac/Ai/AiDraftWindow.cs is our own module, not a Goaltoday port. It has request, provider, model, API key (password box; otherwise env), audio file + section, YouTube, prompt-mode answer box with Copy prompt, Generate/Refine (feedback), a preview of blocks/scenes/notes, and 'Open in editor', which builds the .prst with SongBuilder and adds it to the library through EditorWindow.AddImportedBytes. Drafts go to ~/Documents/GP200 AI drafts/ai/. Errors show only SongException messages. The editor header has a 'Preset con IA' button. Mac.Tests/AiDraftWindowTests (headless, prompt mode, no network): generate+save+preview, open in editor gives a valid 1224-byte TSRP, invalid options show the message and write nothing, the copyable prompt. Mac.Tests 23/23, Core.Tests 12/12, launch smoke 7 s. Sending to the pedal is not part of the panel: it goes through the editor, after the hardware check.
