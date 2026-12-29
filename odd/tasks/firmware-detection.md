# Detect the pedal's firmware and adapt the app

Branch `feat/macos-port`. Evidence: `odd/tasks/firmware-detection-investigation.md` (read-only investigation, path:line).

## Specs

- **S1** (L1) Detect on connect whether the pedal answers the Custom (MX42) interface: Mac-side HELLO 0/0 through the
  existing `Mx42Integration.Request` (allowed with Capabilities 0), 500 ms, one idle retry; when valid also 7/7 (8
  scenes) and 6/9 (FX Lab). Result: Custom (flags, chunk, scenes 4/8, FX Lab yes/no, EQ 6/7/unknown) or "Custom no
  detectado" (never claimed as proven stock). Identity bytes kept as a fingerprint. No firmware version number is shown
  (none exists in the protocol).
- **S2** Profile "Automático" (new default, stored by the Mac app) plus manual Stock / Custom overrides. When the
  detected kind differs from the catalog profile in use, save it to AppPreferences and offer "Reiniciar ahora" (the
  upstream catalog is built once per process); until then Custom features stay off and the scene polling does not run.
- **S3** UI by real capabilities: status and chip texts from the detection (never from the manual profile alone); scene
  bar and polling only with SceneSnapshot; "Mover banco" and Custom bank writes only with the flags their service
  requires; FX Lab only with a valid 6/9 profile; drum live with DrumLive; NAM with its flags; footswitch scene part
  with the detection; disabled entries show why. Native features (live edit, IR, SnapTone, settings, dual chain, FX
  loop, save) keep working on any firmware.
- **S4** Effect picker marks the source: device (FX Lab installed, NAM names), catalog, or "no verificado" (EQ ordinals
  6/7 while the EQ count is unknown; anything on a pedal where Custom was not detected is catalog-only and says so);
  unverified entries are read-only unless the block already holds them.
- **S5** Perfil view: tabs Automático / Stock / Custom, a "Detectado" card (kind, functions, scenes, FX Lab, EQ count,
  identity bytes) and "Se aplica al reconectar". Upstream files (Editor/, Core/, Native/, Cli/) untouched.
- **S6** Tests with simulated HELLO replies (valid, timeout, invalid, retry), gating per capability, picker marks,
  mismatch prompt. Hardware confirmation listed in D.5 of the investigation stays open.

## Tasks

- T1 S1-S6 (worker `.worktrees/w-fw`, after the EQ view merges because both touch EditorWorkspace.cs).

## Log

- **L1** (user, 2026-12-29): "que pasa si alguien con el firmware original usa el app nuestra? adaptamos nuestro app
  para que detecte el firmware y adapte el app para que funcione con sus limitaciones? detectamos tambien los efectos
  que tiene incorporado el multifecto? para poder listar elementos reales y no suposiciones dentro del multiefectos"
- **L2** (user): "ok correcto pero investiga antes de hacerlo y cerramos todo". Investigation done (see evidence file);
  design kept Mac-side because upstream files are untouchable.
