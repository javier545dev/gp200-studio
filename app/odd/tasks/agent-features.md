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

- **S5 Song analysis with the audio model** (user: "tus sugerencias estan buenas pero usando un modelo para audio no es
  necesario instalaciones adicionales porque ya lo usan"): the audio-capable model already used by the generator
  (Gemini with an audio file or YouTube URL; no Demucs or other local install) listens to the song and returns a
  structured analysis focused on the GUITAR, not the mix: tempo (BPM) and key; sections with start/end times
  (intro, verse, chorus, solo...); per section the guitar's gain amount, EQ tendency, and effects detected with
  values (delay time in ms and note value, feedback, mix; reverb type and decay; modulation type and rate;
  stereo width); and a confidence per item. The local measurement (audio.mjs / AudioAnalysis.cs) stays as a
  cross-check. Delay times and drum tempo are computed from the detected BPM. The analysis is validated against a
  JSON schema (same contract style as fixtures/ai) and exposed as a gateway MCP tool `analyze_song(source, sections?)`
  so an agent maps it to pedal parameters, scenes (one per section) and a drum pattern; using it needs the model's API
  key at call time (never stored or printed).

- **S6 Choose what to apply** (user: "claro agregamos todos los parametros para que el usuario pueda elegir lo que
  quiera"): every item of the S5 analysis is offered as a selectable proposal, never applied in bulk: tempo/key,
  each section -> scene, gain, EQ, each detected effect with its values (delay time/feedback/mix, reverb type/decay,
  modulation type/rate, stereo width), drum pattern at the detected tempo. In the app: a panel listing every
  proposal with its current pedal value -> proposed value and confidence, a checkbox per item (all / none / only
  high confidence), editable values before applying, audition of the selection live (live_set / audition_drums),
  then "Aplicar seleccionados" through the guarded write. In the gateway: `analyze_song` returns the proposals with
  stable ids and `apply_analysis(slot, ids, overrides?)` applies only the chosen ones (same guarded flow, one dialog
  listing them).

- **S7 Ask only for what you need** (user: "de esa forma si necesitamos algo puntual como el ritmo de la bateria se
  solicita y no arroja un monton de output inncesarios"): `analyze_song(source, want?, sections?)` takes the aspects
  to analyze (`tempo`, `key`, `sections`, `gain`, `eq`, `delay`, `reverb`, `modulation`, `width`, `drums`); the model is
  asked only for those and the tool returns only those proposals, compact (no raw transcript, no repeated context).
  Example: `want: ["drums"]` returns the tempo and one drum-pattern proposal only. Omitting `want` returns all. The
  app panel offers the same filter as chips before analyzing.

- **S8 One shared core for app, MCP and future AI front ends** (user: "deberia ser transversal tanto por mcp como por
  el mismo app poder hacerlo" / "asi si a futuro queremos que la seccion con AI ahora incluya un composer o chat AI no
  se rompe"): a UI-free operations core (C# library) holding every pedal operation once, as a registry of typed
  operation descriptors (name, parameter schema, read/live/write kind, guard requirements, undo support) with the
  validation, journal, readback and undo implemented there. Adapters only: the MCP gateway publishes the registry as
  tools; the app calls the same operations from its UI (the user's click is the approval, with the app's existing
  confirmations); a future in-app chat or composer is another adapter over the same registry (no new pedal code).
  The app and agents share one journal/history (S4) and one undo. The AI provider key is stored once in the macOS
  Keychain from the app's settings and read by app and gateway (never in files, logs or env exports). Parity: a
  table "MCP tool <-> app action" in AGENTS.md and a test that fails when an operation lacks an adapter on either side
  (explicit opt-outs listed).

## Tasks

- T0 S8 shared operations core (registry, journal, undo) + gateway as adapter + Keychain key; then S4 history on it.
- T5 S5-S7 song analysis with proposals, built on the core (app panel + MCP tools at once).
- T2 S2 setlists + rehearsal, on the core.
- T3 S1 song builder, on the core.
- T4 S3 USB listening + level matching (CoreAudio capture; verify on hardware).

## Log

- **L1** (user, 2026-12-30): "perfecto, que mas sugieres que le agreguemos para mejorarla? aprovechando todo lo que podemos hacer?"
- **L2** (user choice): "Arma la canción de punta a punta, Setlists y modo ensayo, Escuchar por USB y nivelar volumen, Historial con deshacer por entrada"
- **L3** (user, 2026-12-30): asked to expand the in-app AI integration; answer: "nada de eso es necesario teniendo el mcp" and no API key for now. Decision: AI capabilities come from the agent driving the gateway; the in-app AI panel and tools/suggest.mjs stay as they are (no new AI specs, real-API test not planned).
- **L4** (user, 2026-12-30): "cuando hablaba de la integracion con AI era con respecto al analisis de una cancion enviada para sacar los parametros" / "usando un modelo para audio no es necesario instalaciones adicionales porque ya lo usan".
- **L5** (user, 2026-12-30): "claro agregamos todos los parametros para que el usuario pueda elegir lo que quiera".
- **L6** (user, 2026-12-30): "perfecto de esa forma si necesitamos algo puntual como el ritmo de la bateria se solicita y no arroja un monton de output inncesarios".
- **L7** (user, 2026-12-30): "deberia ser transversal tanto por mcp como por el mismo app poder hacerlo" / "perfecto asi si a futuro queremos que la seccion con AI ahora incluya un composer o chat AI no se rompe". Order: core first.
