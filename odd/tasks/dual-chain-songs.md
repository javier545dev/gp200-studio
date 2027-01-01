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
| T1 | S1 | gentle-ai-explore: how Dual Chain is encoded | in progress | |
| T2 | S1-S3 | worker, after the scene-name fix | pending | |
| T3 | S4-S5 | worker | pending | |
| T4 | S5 | user + parent on the real pedal | pending | |

## Log

- **L1** (user, 2026-12-31): "no vi efectos con doble cadena hechos"
- **L2** (user choice): "Soporte completo + presets de ejemplo". Only `presets/the-1975/13-Dual-Chain-Demo.prst`
  (04-A "Dual Demo", built by app/tools/dual-preset) exists; specs/build/load_song/AI have no Dual Chain support.
