# Dual Chain in song specs, tools, gateway and AI, plus example presets

Branch: new feature branch from develop after the scene-name fix lands.

## Specs

- **S1** (L1-L2) Song specs can describe a Dual Chain preset: which blocks go on path A and path B, their order, the
  split/merge points, per-path pan and the A/B blend (whatever the GP-200 Custom Dual Chain actually stores — find it in
  upstream: BranchPan capability, routing bytes 0x94.., LiveEditing branch pan, app/tools/dual-preset/Program.cs,
  the Dual Chain flow view). Single-chain specs stay valid and unchanged.
- **S2** `tools/build.mjs` (JS) and `app/Ai` SongBuilder (C#) build and validate Dual Chain presets with identical
  rules and error texts; contract vectors in fixtures/ai; `tools/import.mjs` imports a Dual Chain preset back to the
  spec (round trip byte-identical for the routing area).
- **S3** `load_song` / `load_setlist` write Dual Chain songs; the approval dialog shows the two paths; scenes keep
  working.
- **S4** The AI preset drafts (`tools/suggest.mjs`, app AI area) may propose Dual Chain when it fits (e.g. stereo
  wide guitars), validated by the same rules.
- **S5** Example presets: 2-3 The 1975 songs where a Dual Chain makes musical sense (e.g. wide stereo/parallel wet-dry),
  added to presets/songs/the-1975.json as new entries (do not change the existing 12), built into presets/the-1975/,
  documented in the guide; real-pedal check of DSP load and sound by the user.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1 | gentle-ai-explore: how Dual Chain is encoded | done | (research) |
| T2 | S1-S3 | worker, after the scene-name fix | implemented, pending review (L4, L5: pan) | |
| T3 | S4-S5 | worker | implemented, pending review (L5) | |
| T4 | S5 | user + parent on the real pedal | pending | |

## Log

- **L1** (user, 2026-12-31): "no vi efectos con doble cadena hechos"
- **L2** (user choice): "Soporte completo + presets de ejemplo". Only `presets/the-1975/13-Dual-Chain-Demo.prst`
  (04-A "Dual Demo", built by app/tools/dual-preset) exists; specs/build/load_song/AI have no Dual Chain support.
- **L3** (T1 explore + parent byte check of 13-Dual-Chain-Demo.prst vs 01-Chocolate.prst): Dual Chain lives in
  (a) the chain permutation at 0x94..0x9E (0x9F is a template leftover, exclude from round trip), (b) the mode byte at
  0x42 = 0x80|Split (demo 0x86; single 0x00), (c) Send/Return at 0x92/0x93 = Start/End in dual (demo 4/8; single 4/4),
  (d) VOL parameter word 13 = packed CHAIN word `0x43400000 | End<<16 | Split<<12 | Start<<8 | Inverted<<7 | (Align+32)`
  (demo 0x43486420) and VOL word 14 = BLEND float 0..100 (demo 50). Groups: [0,Start) PRE, [Start,Split) A,
  [Split,End) B, [End,11) POST. Per-path pan is NOT in the .prst (live only: Mx42Integration 1/2 read, 1/3 write,
  -100..100, capability BranchPan). Scenes may vary BLEND/align/invert but not the topology
  (Mx42PresetTransactions.cs:64). Reusable C#: app/Studio/Device/ChainEdits.cs, Model/ChainRouting.cs, public
  Mx42ChainConfig; app/Ai/Song/Prst.cs and tools/lib/prst.mjs only write the identity chain today. Proposed spec:
  optional `routing: { mode: "dual", pre, a, b, post, blend, align, inverted, pan? }` (validation rules 1-10 in the
  explore report: union of lists = the 11 modules exactly, a and b non-empty, blend 0..100, align -32..32, pan live-only,
  scenes may only change blend/align/inverted).
- **L4** (worker, T2, 2027-01-01, not committed): optional song `routing` block implemented as proposed in L3. Spec, byte layout and error
  texts are in `AGENTS.md` (`Spec routing`); validation in `tools/lib/prst.mjs` (`resolveRouting`, `checkSceneRouting`, `decodeRouting`,
  `packChain`) with `tools/lib/song.mjs`, `scenes.mjs` (SC10 words 13/14 of the scene's routing), `import.mjs` (decodes the routing back) and
  the C# port in `app/Ai/Song` (`Prst.ResolveRouting` / `CheckSceneRouting` / `SceneRouting`, `SongBuilder.ResolveRouting`); 46 new contract
  vectors (`routing …`) in `fixtures/ai/songs.json`, the 40 old ones unchanged. A spec equivalent to `13-Dual-Chain-Demo.prst` (Start 4, Split
  6, End 8, blend 50) reproduces its 0x94..0x9E area, mode 0x86, send/return 4/8 and VOL words 13/14 (`tools/test/routing.test.mjs`); the 12
  built presets stay byte-identical. Decisions: `pre`/`a`/`b`/`post` are all required (empty `pre`/`post` allowed); import refuses modes other
  than 0/1 (single) and 0x80..0x8B (dual). Gateway: `load_song` / `load_setlist` write Dual Chain songs (dialog line, scene routing lines,
  `routing` in the result, refused without the Chain capability, undo as for any song). **Pan is not applied**: `LiveEditing.SetBranchPanAsync`
  exists but `IPedalSession` (`Gateway/PedalPort.cs`, outside T2's edit surface) does not expose it, so the gateway reports
  `routing.pan.applied: false` and the dialog says so; a follow-up could add `SetBranchPan` to `IPedalLive` and apply it after the verified
  write (it needs the written slot to be the active preset). Not done: the build guide (`presets/the-1975/README.md`) does not list the routing,
  and the AI drafts (S4) do not write it.
- **L5** (worker, T2 remainder + T3, 2027-01-01, not committed):
  **S3 pan** — `IPedalLive` gains `ReadBranchPanAsync` / `SetBranchPanAsync` (`Gateway/PedalPort.cs`; `FakeLive` keeps a pan per slot). Core's
  `LiveEditing` methods are `internal` and Core grants `InternalsVisibleTo` to the Studio only, so `UsbLive` binds to them by name (`LivePan`, pinned by
  a test; a follow-up can replace it with `InternalsVisibleTo Include="Gp200.Gateway"` in `Core/Gp200.Core.csproj`). `PanStage` (in
  `GatewayTools.Songs.cs`, like `DrumsStage`): decided at plan time (BranchPan capability and the written slot is the active preset), the dialog line
  says it will be applied or why not; the pan the pedal holds is read right before the first send and journaled (`antes-pan.json`), applied after the
  verified write (before the drums) with the marker `pan-enviado.json` and readback `despues-pan.json`. Not fatal: a failed read or a pedal that does not
  confirm leave the write applied and the result says `routing.pan.applied: false` + `reason`. `undo_last_write` restores the previous pan when the marker
  is there (`pan` object in its result) and restores presets and scenes anyway, saying why, if the pan cannot be read / the slot is no longer active /
  there was no readable pan before. `load_setlist`: `applied: false`, `usa load_song para aplicar el pan`. Not verified on a real pedal: whether
  `SetBranchPan` works right after a bank write (the live session may need to be re-established) is unknown, hence "not fatal".
  **S4** — AI drafts (`tools/lib/prompt.mjs`, `draft.mjs`, C# `Prompts.cs`, `Song/Draft.cs`): required nullable `routing` in the strict schema, a prompt
  rule, `toSong` drops null fields and the build's routing rules validate it (the repair loop gets the `routing: …` error); `--refine` shows the model the
  routing (defaults filled) and leaves a scene's routing change out; the answer may keep or drop it. Vectors: 13 new in `fixtures/ai/drafts.json` (the 13
  old unchanged), `prompts.json` regenerated (`refineDual` added); `make-contract.mjs` now takes several section names.
  **S5** — three unverified tone-design drafts added to `presets/songs/the-1975.json` (the first twelve unchanged): `14-I-Always-Wanna-Die`,
  `15-Oh-Caroline` (drums Pop 2), `16-Fallingforyou`; `npm run build` writes `14-…`/`15-…`/`16-…` `.prst`, the other 13 files are byte-identical, the guide
  (`presets/the-1975/README.md`) lists routing, values, live pan, drums and the unverified marker. Tests that hard-coded 12 songs now use the spec's
  count (`tools/test/build.test.mjs`, `import.test.mjs`, `suggest.test.mjs`); `Gateway.Tests/LoadSetlistTests.cs` (`i < 12`) and
  `Studio.Tests/SongLibraryTests.cs` (`Assert.Equal(12, …)`) still assume 12 and are outside this task's edit surfaces. T4 (real pedal: DSP load, sound,
  pan) is the user's.
