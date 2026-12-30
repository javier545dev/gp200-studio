# Agent features on top of the gateway: song builder, setlists, USB listening, action history

Branch `feat/macos-port`. Builds on `odd/tasks/agent-gateway.md` (27 tools, agent mode S16) and the song tooling
(`../tools/suggest.mjs`, `Ai/`). Every persistent change keeps the gateway safety model (validation, journal,
approval or agent-mode grant, readback, undo).

## Specs

- **S1 Song builder** ("Arma la canción de punta a punta: Preset + escenas + IR + ritmo para una canción, con
  preview en vivo antes de guardar."): from a song name or audio, build the preset with the existing AI draft, the
  scenes (verse/chorus/solo as A-D), a matching user IR choice and a drum pattern at the song tempo; audition live
  (live_set / audition_drums) and store only after approval, into a chosen slot.
- **S2 Setlists and rehearsal** ("Setlists y modo ensayo: Canciones en bancos consecutivos, respaldo por setlist y
  vista de escena actual/siguiente."): a setlist file (ordered songs -> slots), placing them in consecutive banks
  through the gateway, backup and restore per setlist, and an app rehearsal view showing the current song, the
  current scene and the next one, following the pedal.
- **S3 USB listening and level matching** ("Escuchar por USB y nivelar volumen: Grabar la salida del pedal para
  comparar con la referencia e igualar volúmenes."): record the pedal's USB audio output for a short take, measure
  loudness/brightness against a reference (song audio or another preset), and propose per-preset volume changes so a
  bank or setlist plays at the same level; changes go through the guarded edit flow.
- **S4 Action history** ("Historial con deshacer por entrada: Lista de acciones del agente en la app, deshacer
  cualquiera, comparar respaldos."): an app view of the gateway journal with undo for any entry (with conflict
  warnings when later entries touched the same slot) and a diff between two full backups (presets, IR/SnapTone,
  settings, footswitch).

## Tasks

- T1 S4 (history) — smallest, uses the journal that already exists.
- T2 S2 (setlists + rehearsal).
- T3 S1 (song builder) — depends on scenes/drums tools.
- T4 S3 (USB listening) — needs CoreAudio capture; verify on hardware.

## Log

- **L1** (user, 2026-12-30): "perfecto, que mas sugieres que le agreguemos para mejorarla? aprovechando todo lo que podemos hacer?"
- **L2** (user choice): "Arma la canción de punta a punta, Setlists y modo ensayo, Escuchar por USB y nivelar volumen, Historial con deshacer por entrada"
- **L3** (user, 2026-12-30): asked to expand the in-app AI integration; answer: "nada de eso es necesario teniendo el mcp" and no API key for now. Decision: AI capabilities come from the agent driving the gateway; the in-app AI panel and tools/suggest.mjs stay as they are (no new AI specs, real-API test not planned).
