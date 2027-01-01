# GP200 Studio and the MCP gateway on Goaltoday Custom 0.8.5

Branch `firmware/0.8.5` (from `main` 9f59a28). `firmware/0.8.4` stays the stable branch for Custom 0.8.4.

## Specs

- **S1** (L1) Support Goaltoday Custom 0.8.5 in a separate branch while 0.8.4 stays supported: "dejamos la rama aparte
  para 0.8.4 y hacemos la otra rama para 0.8.5 y las dejamos documentadas en el readme".
- **S2** Bring Goaltoday's editor 0.8.5 engine changes into `app/` (upstream GP200_Custom_Editor `b7c6615` (0.8.4, our
  base) -> `726e1f5` (0.8.5, 2026-12-28): one commit, 26 files, ~550 lines; adds `SceneLabels`, `SceneLabelSettings`,
  `FootswitchColors`, `FootswitchColorSettings`, changes `Mx42SceneUsb`, `Mx42PresetTransactions`, `BankService`,
  `Mx42Integration`, `DeviceSession`, `SceneToolbar`, `SceneFootswitchSettings`; ships
  `Protocol/GP200_Custom_0.8.5_Public_Protocol.zip`). Use `git subtree pull` (or a reviewed cherry-pick) on `app/`.
- **S3** Scene names stored on the pedal (0.8.5: "Choose from 31 names or use the Scene letter"): GP200 Studio shows them
  on the scene bar, "En vivo" and practice mode, and lets the user set them; the gateway reads them (read_scenes,
  read_preset) and can set them (write_scene / load_song from the song spec labels when they map to the 31 names).
- **S4** Footswitch ON/OFF colors and the 0.8.5 footswitch layout in the Footswitch area and the gateway
  (read_footswitch / set_footswitch).
- **S5** Firmware detection distinguishes 0.8.4 from 0.8.5 and keeps 0.8.4 working on this branch where possible; when
  a feature needs 0.8.5 the UI says so.
- **S6** Real-pedal check on 0.8.5 (user flashes; agents never flash) before the README table marks the branch tested.

- **S7** (L16) 0.8.5 extras in the app (and MCP where it applies):
  - **S7a** "En vivo" gets a Play View mode mirroring the pedal's: the 8 footswitches with their current assignment
    labels (read_footswitch data), ON/OFF colors on 0.8.5, the active scene and scene names; read-only.
  - **S7b** Scene edits made on the pedal (0.8.5 "Edit and save Scenes directly on the pedal") are picked up: the app
    notices a changed scene bank of the active preset (polling it already does) and refreshes the scene bar/table and
    badges without a manual reload.
  - **S7c** The pedal display view (GLOBAL → Display: Footswitch / Patch / Signal Chain / Play View) in Ajustes and in
    `set_setting`/`read_settings` — only if the 0.8.5 settings protocol exposes it (check upstream DeviceSettings and
    the d82d96c diff); otherwise document that it is pedal-only.
  - **S7d** FX Lab area shows the peak DSP estimate a 0.8.5 SDK 1.2 package carries (read from the .fxlab metadata if
    present) for local packages; installing stays out of agents.
  - **S7e** Firmware guide (Ajustes → Firmware) describes the 0.8.5 path: web installer USB update (V1.0.6 update
    interface only), the "First migration" FX Lab files, and the fallback "Download BIN" + official app; never flashes.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S2 | parent: subtree update of app/ to upstream 726e1f5, resolve conflicts, all suites green | done | d82d96c |
| T2 | S3 S5 | worker | done | 5ce1c03 f80f4ea 972d1d3 |
| T3 | S4 S5 | worker | done | 6914b8c 5ea5781 4e45aca 01db5b6 |
| T4 | S6 | user + parent, on a pedal flashed to 0.8.5 | colors verified; names fixed, pending final pedal check | |
| T5 | S7 | worker | S7a-S7e implemented in Studio, uncommitted (gateway untouched); pending review and the real-pedal check | |

## Log

- **L1** (user, 2026-12-31): "si vamos con eso pero dejamos la rama aparte para 0.8.4 y hacemos la otra rama para 0.8.5 y las dejamos documentadas en el readme"
- **L2** (evidence): upstream compare b7c6615...726e1f5 via the GitHub API (files listed in S2); Custom 0.8.5 README
  facts in `docs/firmware-comparison.md` "Update 2026-12-31".
- **L3** (T1): `git subtree pull --prefix=app https://github.com/Goaltoday/GP200_Custom_Editor.git 0.8.5` merged with no
  conflicts as d82d96c (upstream also removed the 0.8.2-0.8.4 protocol zips, AUTHORS.md, CONTRIBUTING.md, SECURITY.md).
  Gate after the merge: npm 309/309, Core 26/26, Ai 156/156, Gateway 492/492, Studio 1085/1085, Studio and Gateway
  builds 0 errors. The new upstream sources compile; GP200 Studio does not use them yet (T2/T3).
- **L4** (T2, worker, uncommitted): scene names stored on the pedal. Upstream facts used (`app/Editor/Source`): `Services/SceneLabels.cs:5` (32 words, 0 = letter
  only), `:6` (`Supported` = `DeviceSession.NamesSupported == true`), `:12-20` (7/8 reply "SN01", 24 bytes, CRC in the revision), `:22-27` (`Discover`: status 2 + empty
  payload = unsupported), `:29-30` (`Read`, `Set` = 7/9 revision-checked, verified by a fresh read); `Transport/Mx42Integration.cs:23-28` (7/8 asked only after a
  universal 7/7), `Transport/DeviceSession.cs:19` (`NamesSupported`), `Transport/DeviceOperationKind.cs:14-15,31-32` (7/8 query, 7/9 volatile),
  `Services/Mx42PresetTransactions.cs:11-26,176,191,206` (`.gpscene` v2 `NameIds`, restore after the preset, verify after the reload, refusal when 7/8 was
  inconclusive on a Universal pedal), `UI/SceneLabelSettings.cs` (upstream's own rename row: the name lives in RAM until SAVE), `docs/LIMITATIONS.md:14`.
  `Protocol/GP200_Custom_0.8.5_Public_Protocol.zip` is NOT in the merged tree (the upstream commit `726e1f5` only deletes the 0.8.2-0.8.4 zips), so the 7/8 and 7/9
  layout comes from the sources, not from a protocol document. **There is no version number in the protocol**: the capability (7/8 answered) is the version.
  - S5: `FirmwareDetector` asks 7/8 after a universal 7/7 and sets `DetectedFirmware.SceneNames` (`true` 0.8.5, `false` 0.8.4 = status 2 + no payload, `null` = not asked
    or inconclusive, counted as unsupported); `FirmwareSession.SceneNames` gate; connection summary says "nombres de escena" only on 0.8.5; `pedal_status.sceneNames`.
    0.8.4 behaves as before (the one existing test that listed the probe's requests now lists 7/8 too).
  - S3 Studio: scene bar, "En vivo" and practice show the pedal name (priority over the spec label; a letter-only Scene keeps the spec label, else the letter);
    right-click on a Scene opens "Capturar escena X / Nombre de escena…" **only where the firmware has names** (on 0.8.4 right-click still captures at once); the
    picker lists "Solo la letra" + the 31 names; the write is `SceneRename` (fresh read, confirmation, `SceneLabels.Set`, no retry) and stays in RAM until the user saves.
  - S3 gateway: `read_scenes`/`read_preset` report names (`sceneNames` + per-Scene `name`, `"letter"` = none); `write_scene` takes `name` (one of the 31 or `"letter"`,
    `changes` optional then), 0.8.4 refuses it before journaling anything; `load_song`/`load_setlist` map a spec label to a name only when its short name (text before `:`)
    equals one of the 31 names ignoring case, and the dialog lists, per Scene, the name set or "queda la letra". Every Scene-bank transformation
    (`WithScene`, `Rebase`, `SameBank`, view) now carries `NameIds`; before this a `write_scene` or a plain-write restore would have silently dropped names on 0.8.5.
  - Decisions to review: (1) right-click now opens a menu on 0.8.5 (capture is one click further); (2) "exact match" for `load_song` is on the label's short name, because
    the whole shipped labels ("Chorus: MOD on.") never equal a name (none of the four `01-Chocolate` labels maps, `03-Robbers` A "Chorus" and B "Outro" do);
    (3) `load_setlist` shares `FillSongScenes`, so it maps names the same way (not asked for, consistent).
  - Evidence (from `app/`, exit 0 each): `dotnet test Studio.Tests` 1141/1141 (was 1085, +56), `dotnet test Gateway.Tests` 524/524 (was 492, +32), `dotnet test Core.Tests` 26/26,
    `dotnet build Studio` 0 warnings 0 errors, `dotnet build Gateway -c Release` 0 warnings 0 errors. Not run on a real pedal (T4).

- **L5** (parent, T2 commits): split for native review into 5ce1c03 (detection + scene banks keep NameIds, approved
  review-9104d576a504e39d), f80f4ea (Studio display/rename, approved review-bff215b71dfdc999) and 972d1d3 (gateway,
  same patch approved as review-10f95526700b3572). Final tree identical to the gated one (npm 309, Core 26, Ai 156,
  Gateway 524, Studio 1141, builds 0 errors). Advisory follow-ups: an unknown stored name id reads as "no name" in
  read_scenes; detection and rename read the 0.8.5 capability from different places (no test ties them); rename paths
  in the window and RefreshSceneNamesAsync caching are lightly tested.

- **L6** (T3, worker, uncommitted): footswitch ON/OFF colors and the 0.8.5 layout. Upstream facts used (`app/Editor/Source`): `Model/FootswitchColors.cs:8` (8 pairs),
  `:11` (`Valid`: ON 0-8, OFF 0-9), `:13-31` (SFU2 request: op 2 read, 3 write, revision CRC at 16, pairs at 20), `:27-28` (Auto OFF only where it already is),
  `:33-51` (`Decode`, legacy check at `:40-44`: a legacy assignment reply with 22 actions and status 1 or 2 = `null` = no colors; status 0 = colors; anything malformed throws),
  `:53-69` (`Exchange`/`ReadAsync`) and `:72-97` (`ApplyAsync`: re-read, backup `…-led-colors-*`, one send never repeated, ack, fresh readback), `UI/FootswitchColorSettings.cs:28` (`ReadLedColors`:
  asked only after a ready 22-action Scene FS table on a universal Custom pedal), `:35-37` (not-ready status notice), `:46-48` (palette: Default, Off, Red, Green,
  Yellow, Blue, Magenta, Cyan, White, Auto = OFF only; ES names; swatch RGBs), `:92` (ON = low nibble, OFF = high nibble), `UI/SceneFootswitchSettings.cs` +
  `Model/SceneFootswitchProtocol.cs:11` (d82d96c: "Inherit" 63 no longer written, a stored 63 shown as "User · action"/"EXT · action"). Colors are persistent and shared by
  every footswitch mode. `Protocol/GP200_Custom_0.8.5_Public_Protocol.zip` is still not in the tree: the 0.8.4 reply to the color read (status 1/2 with 22 actions) is inferred from
  upstream's own comment and `Decode`, not seen on a pedal.
  - S5: detection is upstream's own rule, asked where upstream asks it (the Footswitch read), not an MXE1 probe at connect; `FirmwareDetector`/`DetectedFirmware`/`pedal_status` unchanged.
    `null` = 0.8.4 = no color UI, gateway refuses color writes before journaling/asking/sending. Shared layer: `Studio/Device/FootswitchLedColors.cs`.
  - S4 Studio: ON/OFF swatch pickers on every FS tile in every template; each change = confirmation (`¿Enviar a la GP-200: Color ON de FS 3: Azul?`) + upstream write + readback shown
    ("Verificado: …"); after a failed write the area asks to read again. No upstream-style draft/Apply/Reset bar (one confirmed write per change, like the area's other writes). Layout:
    "Heredar" is no longer offered, a stored 63 is displayed as the inherited assignment and sends nothing.
  - S4 gateway: `read_footswitch.colors` (`supported`/`available`/`footswitches`/`palette`); `set_footswitch` item `{footswitch 1-8, onColor?, offColor?}` (no `template/press/action` in the same
    item; English or Spanish names; Auto refused as a choice); journal `leds-antes.json`/`leds-despues.json`, one approval listing `Color FS3 ON: Default -> Blue`, all colors of the call in one
    upstream write, readback check, undo (same flow; refuses with nothing sent if the firmware has no colors by then).
  - Decisions to review: (1) per-change confirmation instead of upstream's Apply bar; (2) no "Reset to default" button; (3) capability is read at the Footswitch read / gateway call, not at connect;
    (4) removing "Heredar" also on 0.8.4 (the shared upstream `Request` refuses 63 on any firmware).
  - Evidence (from `app/`, exit 0 each): `dotnet test Studio.Tests` 1175/1175 (was 1141, +34), `dotnet test Gateway.Tests` 551/551 (was 524, +27), `dotnet test Core.Tests` 26/26,
    `dotnet build Studio` 0 warnings 0 errors, `dotnet build Gateway -c Release` 0 warnings 0 errors. Not run on a real pedal (T4).

- **L7** (T3 gateway fixes after native review review-f84dbb91537e34d1, worker, uncommitted; only `app/Gateway`, `app/Gateway.Tests`): test first (RED 9 failures in `FootswitchColorsToolsTests`, then GREEN).
  - R3-001/R4-004 `read_footswitch`: the color query is isolated; any exception (not only I/O, timeout, malformed) gives `colors: { supported: null, available: false, reason }` and the assignments are returned as before; the 0.8.4 answer is now `{ supported: false, available: false, reason }` (no error, one asking, no retry). The log gets the failure. A query that hangs without throwing is still bounded only by upstream's own exchange timeout.
  - R1-001/R4-001 `set_footswitch`: a call mixing color items with assignments, `activeTemplate` or `mode` is refused whole ("Cambia asignaciones y colores en llamadas separadas…") before the pedal is touched, journaled, asked or sent; `Gateway/README.md` and the tool description say so. The old test "assignments and colors in one call = one approval" became the refusal test; separate calls and their undo are tested.
  - R4-001 tail (undo warning): characterization tests only, no code change: undo of a color-only entry with nothing changed afterwards already shows no "algún ajuste cambió…" warning (the warning compares the live color with what the agent wrote); the mixed entry that could have confused it can no longer be created.
  - R3-002..R4-003: the review text was not available to the worker, so lines ~300-377 were re-read. Real bug fixed: replacing an `Auto` OFF color cannot be undone (upstream `With` refuses choosing Auto, Model/FootswitchColors.cs:27-28), yet the write promised "undo_last_write lo deshace" and the undo failed with "Valor fuera de rango"; now that entry is declared `NoUndo` before the dialog (and undo explains it). Judged non-issues: a failed colors re-read after a write already says "no se pudo verificar" without "No se escribió nada" (`GatewayTools.Guarded.cs` strips it for refusals in the verify step); the ready/null checks in the re-read before writing are refusals with nothing sent (the journal is cancelled); each color edit is range-checked on its own against the original pairs (ON/OFF of one LED are independent nibbles); duplicate ON/OFF of the same LED is already refused; `Same` uses float compare on small integers. Not fixed, pre-existing and outside the color commit: two assignment items for the same template/slot in one call write both and then report "no se confirman" for the first.
  - Evidence (from `app/`): `dotnet test Gateway.Tests` exit 0, 566/566 (was 551, +15); `dotnet build Gateway -c Release` exit 0, 0 warnings 0 errors. Never opened MIDI (fakes only).
- **L8** (user, 2026-12-31): kept both branches active ("Mantener las dos ramas activas"), then: "ok pero si tenemos retro
  compatibilidad deberiamos ir pasando a develop o main" -> plan: merge firmware/0.8.5 into develop by PR (gated), run a
  0.8.4 regression on the real pedal with that build, then promote to main; firmware/0.8.4 and firmware/0.8.5 stay
  active. T3 fix 01db5b6 approved (review-fe7b4204f3ef9ecb).
- **L9** (real pedal on Custom 0.8.4, develop 2691e3f gateway build, agent mode on, 2026-12-31): pedal_status Custom,
  8 scenes, `sceneNames: false`; read_scenes 01-A unchanged (8 scenes, A MOD off / DLY Mix 8, B DST on, C Depth 65,
  D VOL 95); read_footswitch returns assignments with `colors {supported: false, available: false}`; write_scene with
  `name` and set_footswitch with `onColor` refused with "No se escribió nada."; write_scene 01-A E DLY Mix 15 -> 16
  verified ("aprobado por permiso", journal 000054) and undo verified back to 15, other scenes unchanged. No 0.8.4
  regression found.
- **L10** (2026-12-31, before the user flashes 0.8.5): full backup through the gateway
  `~/Documents/GP200 Respaldos/agente/2026-12-31 20-04-42` (256 presets); inventory: NAM 0/32 occupied, IR 9, SnapTone
  10 occupied; active 01-A 75 Chocolate. GP200 Studio closed. The user flashes (agents never flash).
- **L11** (T4, real pedal on Custom 0.8.5, 2026-12-31): user flashed 0.8.5 with the official app (the web installer's
  USB path refused: "Unsupported update interface. Expected GP-200 V1.0.6 with 180-byte packets. No firmware data
  sent"; BIN `GP200_Custom_0.8.5_Modern_NAM_0.bin` sha256 0564803e…bb96). After update: pedal_status sceneNames true,
  footswitch colors supported; backup 20-55-19 vs 20-04-42: all 256 presets identical in names, routing order and all
  block words (only the routing byte 11 varies between reads, non-semantic); Chocolate scenes intact; IR 9, SnapTone
  10, NAM 0 as before. read_scenes names: all "letter". **Footswitch colors OK**: set FS1 ON Blue verified, undo
  verified (journal 000060). **Scene names DEFECT**: write_scene 01-A A name "Dry" approved but readback still
  "letter" -> `verificacion-fallida` (journal 000056: nuevo.gpscene vs despues.gpscene). A following value write +
  undo kept working. Active preset at the time was 06-B, not 01-A.
- **L12** (T4 defect of L11, worker, uncommitted, branch `feat/effect-artwork`; only `app/Gateway`, `app/Gateway.Tests`, `app/Studio`, `app/Studio.Tests`, this file):
  scene names written to a non-active slot were lost. Evidence read from `/private/tmp/t4-evidence`, the write's backup folder
  (`Backups/…-mx42-gateway-scenes-write-…`) and `conexion.log`: `nuevo.gpscene` is v2 with `NameIds [18,0,0,0,0,0,0,0]` ("Dry"), `despues.gpscene` is v1 without
  names, the Scene bank is otherwise identical (only the generation 0xa -> 0x1a and the revision CRC differ), the stored preset only differs in the EXP records the
  pedal rewrites; the write folder shows the whole upstream import ran (preset replacement, ONE STORE of slot 0 "75 Chocolate" = `0004-native.json` type 0x2003,
  tail back to 06-B) and ended without an exception, so the defect is not a failed import: the gateway's own readback (`GatewayTools.cs:1003`, `SameScenes`) is what
  found the names gone, 10 s later.
  - **Root cause** (our path + upstream, **inferred from code and those artifacts, not observed on the pedal**): 7/9 is a volatile operation
    (`Editor/Source/Transport/DeviceOperationKind.cs:32`; `UI/SceneLabelSettings.cs` "Name edits apply in RAM", `docs/LIMITATIONS.md`). Our only path for a name on
    another slot, `UsbScenes.WriteAsync` (`Gateway/PedalPort.cs:263`) = upstream `Mx42PresetTransactions.ImportAsync`, sets the names at
    `Services/Mx42PresetTransactions.cs:191`, then live-applies the EXP/tempo staging (`:195-197`, always needed on our presets: EXP1 -> VOL template caveat) and only then
    STOREs (`:202`); its check (`:204-206`) reloads by selecting the neighbour slot and back, which the pedal can answer from RAM, so it passed while the next transactional
    read (after the pedal had gone to 06-B, `Transaction` tail `:223`) returned "letter". The gateway never followed the import with a persisting step of its own
    (`GatewayTools.cs:911,948,967`, `GatewayTools.Library.cs:244`, `GatewayTools.Songs.cs:458` all called `WriteAsync` only), and Studio's rename
    (`Studio/Device/SceneNames.cs` `SceneRename`, `UI/EditorWindow.SceneNames.cs`) stopped at the 7/9 too ("Guarda el preset": Studio has no pedal STORE of the live preset,
    so the name was lost on the next load unless the user pressed SAVE on the pedal). The order the app's own Save uses is name (7/9) then STORE at once
    (`BankService.cs:181-216`); that order was never run for a name.
  - **Fix**: `IPedalScenes.PersistNamesAsync` + `GatewayTools.WriteBankAsync` (import, then the persisting step when the bank carries names or replaces one that did, only
    on firmware with names; 5 call sites: write_scene, load_song seed, plain-write restore, library undo, load_setlist); production `Studio/Device/SceneNamePersistence.cs`
    (select the slot if needed, refuse when the active preset has unsaved edits, stage the stored EXP/tempo, 7/9, `BankService.SaveActiveAsync` at once, re-read the names,
    return to the original preset; the STORE is never repeated). Studio rename: `ISceneNamesDevice.PersistAsync` after `SetAsync`; with unsaved edits it keeps the RAM-only
    name and says so (storing would save the user's live edits with it). ES/EN texts and `Gateway/README.md` updated.
  - **RED** (fakes now reproduce the rule: `FakeScenes.VolatileNames` keeps an import's names in RAM and the next `ReadAsync` drops them unless `PersistNamesAsync` ran;
    `FakeNamesDevice.Reload`): `dotnet test Gateway.Tests` exit 1, 7 failed / 559 passed / 566 (`WriteSceneSetsAScenesNameThroughTheGuardedFlow`, `TheApprovalDialogListsTheNameChange`,
    `LetterRemovesAName`, `ANameAndParameterChangesGoInOneWrite`, `UndoRestoresThePreviousSceneNames`, `LoadSongMapsSpecLabelsToNamesOnlyOnAnExactMatchAndSaysSo`,
    `D10UndoAfterWriteSceneRestoresTheBankWithoutWarning` (a fake artifact fixed in the fake: it rebuilt the bank object when no name was involved)), failing like the pedal:
    "Se escribió en 01-C pero las escenas leídas después no coinciden con las enviadas" (journal `verificacion-fallida`); `dotnet test Studio.Tests --filter SceneNames`
    exit 1, 5 failed / 49.
  - **GREEN** (from `app/`): `dotnet test Gateway.Tests` exit 0, 574/574 (was 566, +8 new: persisted on a non-active slot and survives the read, fake loses it without the step, persist
    failure = `fallo` never repeated, removing a name, undo, name-free write and 0.8.4 send nothing extra, load_song); `dotnet test Studio.Tests` exit 0, 1301/1301 (+4 new);
    `dotnet build Gateway -c Release` exit 0, 0 warnings 0 errors; `dotnet build Studio` exit 0, 0 warnings 0 errors. MIDI never opened (fakes only).
  - **Not verified on a pedal (T4 stays open)**: the real persisting step is new blind hardware code. If the STORE itself does not keep names on 0.8.5 (names persisted only by
    the pedal's own Scene SAVE), `SceneNamePersistence` ends with "Los nombres no se conservaron al guardar el preset" (it re-reads the names after the STORE) and the gateway
    journals a failed write, it does not report success; then the next step is the `.gpscene`/SAVE route upstream documents ("confirm SAVE on the pedal").

- **L13** (parent, review of the name-persistence fix 770435f..9dabd66): review-d55ebfc5c7ac1233 required a correction
  (R4-001: persisting step refused after the import when the active preset has unsaved edits); correction 8ccf915
  rejected by the targeted validator (baseline value-only writes must not need the step) -> escalated. New hypothesis
  ba56860 (persist only when names change; plain writes restore names against "no names") -> fresh
  review-3b83280d4cd8613d required a correction (SceneSeed pre-check over-refused; bank undo kept persisted names);
  correction 9dabd66 (SeedHasNames, undo passes the held bank) validated as resolving both claims but the lineage
  escalated again (native_stop_required). Remaining open item from the validator: load_setlist and the multi-slot
  library undo check persistability per slot after earlier slots/presets were written, then refuse saying "No se
  escribió nada"; they need a pre-check before the first send. Other follow-ups: Studio rename UI desync when the
  persisting step fails after 7/9, duplicate active-preset checks (3 reads, TOCTOU), swallowed select-back failure.
  Gateway.Tests 579/579, Studio.Tests 1301/1301. Not verified on the pedal yet.

- **L14** (T4 open item of L13, worker, uncommitted, branch `feat/effect-artwork`; only `app/Gateway`, `app/Gateway.Tests`, this file):
  `load_setlist` and the multi-slot library undo checked persistability per slot inside `WriteBankAsync`, after earlier slots were written, and the
  library undo then failed with "… No se escribió nada." although slots were restored.
  - **Fix**: one up-front check per multi-slot operation. `BankOperationAsync` takes `namesNeedPersisting` (slot or null) and, in its recheck after the approval
    (after the re-reads, before `MarkWriting`), calls `RequireNamesPersistableAsync` once when it returns a slot on a firmware with names; a refusal is
    "…No se escribió nada." + journal `cancelada`, nothing sent. `load_setlist` plans it with the SeedHasNames rule (first slot whose planned bank has names, checked
    against "no names" because the plain write clears them); the undo with `NeedsNamePersist(parsed bank, bank held now)` for each slot that gets a bank back.
    `WriteBankAsync` no longer re-checks (the single-slot `GuardedWriteAsync` pre-check before `MarkWriting` stays); a persisting step that still fails mid-way is
    reported as a failure after a write: setlist "se detuvo en …; escritas: …; sin escribir: …" + `verificacion-fallida`, undo `fallo` ("La escritura … falló"), both undoable.
  - **RED** (`dotnet test Gateway.Tests`): exit 1, 3 failed / 581 passed / 584 (setlist refused up front, multi-slot undo refused up front, undo failing half way
    claimed "No se escribió nada"). **GREEN**: exit 0, 584/584 (579 + 5 new; `FakeScenes.PersistNamesAsync` now refuses on unsaved edits like production and has `OnPersist`);
    `dotnet build Gateway -c Release` exit 0, 0 warnings 0 errors. MIDI never opened. Not verified on the pedal.

- **L15** (parent): fresh review of 770435f..9ff107c approved (review-8f56f728338ceb48). Advisory follow-ups: narrow window
  between the unsaved-edits check and the select (R1-001); a failed STORE plus failed select-back leaves another preset
  active without saying so (R4-001); Studio rename UI state when persisting fails (R4-002). Next: real-pedal check.
- **L16** (user, 2027-01-01): "Ataca todos lo pendientes uno detrás del otro" (the extras proposed after "dime que trae de nuevo esta version 0.8.5 para integrar eso y exponerlo en el app y por el mcp"); "La verificación la hacemos de ultimo".
- **L17** (T5, S7a-S7e, worker, uncommitted, branch `feat/effect-artwork`; only `app/Studio`, `app/Studio.Tests`, `app/AGENTS.md`, this file): test first, RED then GREEN per item; nothing opens MIDI (fakes and seams).
  - **S7a Play View** ("En vivo" header button `LivePlayView`; `LiveStageView.PlayView.cs`, `PlayView.cs`): eight footswitch tiles with TAP/HOLD, ON/OFF LED dots (only where the firmware has colors), the tile that
    recalls the active Scene marked, the active Scene + name, a chip per Scene name; replaces the stage and the recall buttons while on (the keyboard shortcuts still recall); read-only (its only control re-reads). It reuses the
    Footswitch area's read path through `IFootswitchHost` (`PlayViewReader`: settings, Scene FS table, colors only after a ready 22-action table, scene status, `FootswitchAreaWindow.TemplateFor`; the label mapping of
    `ScenePicker` is duplicated in `PlayViewReader.SceneAction` because the Footswitch area files are outside this task's surface). Read on switching on, on connect, after the active Scene changes, when the area is shown
    again (covers edits made in the Footswitch area), on "Actualizar" and every 10 s (the pedal's own footswitches can change it); a failed read shows its message and is not retried per tick; no read when offline/busy.
    Play View is gated only by the scene bar's link (`LiveLink`), so on a stock pedal it says "Conecta la GP-200 con firmware Custom 0.8.5".
  - **S7b** `SceneBankWatch` (`Studio/Device/SceneBanks.cs`) + `SceneToolbar.SetPedalNames/BankChanged/Editing`: the names read the app already makes every 10 s / on preset or Scene change reports the bank's generation and Scene
    count (`SceneLabels.Generation`, the same value `.gpscene` v2 and L12's 0xa -> 0x1a show); a change for the same preset refreshes the list badge (marked stale, read at the next poll), the scene summary and the inspector's scene
    table, and sets the status line "Escenas actualizadas desde la GP-200.". Deferred, not lost, while the bar is paused (the window is sending) or the active Scene has uncaptured edits; names read by the app's own rename are a baseline.
    **Inferred, not observed on a pedal**: that saving a Scene on the pedal bumps the generation (only our own write+STORE was seen to, L12). The per-scene table is the song spec's `SceneSet`, not pedal data, so what it "refreshes" is its
    redraw for the shown Scene; the pedal's bank reaches the UI only as count (badge) and names.
  - **S7c** finding: **yes**. Upstream `DeviceSettings.cs` (d82d96c) adds `PlayViewGlobals`: selector 40 "Device Display" (offset 57, 0-2 Footswitch/Patch/Signal Chain) gets a 4th choice "Play View" (max 3), and `DeviceSettings.Globals`
    returns it when `DeviceSession.SupportsPlayView` (= `EightScenes && Catalog.IsMx42 && (NamesSupported == true || PlayViewObserved)`; `PlayViewObserved` is set by upstream's Scene FS read when the stored value is already 3). Ajustes → General →
    "Pantalla del equipo" renders `DeviceSettings.Globals`, so the choice and the confirmed write (`SetGlobal(40, 3)`) already work on 0.8.5 with no app change; the gateway's `read_settings` / `set_setting` also use `DeviceSettings.Globals`
    (`GatewayTools.Settings.cs:141,180`), so "Device Display" = "Play View" is settable by name on 0.8.5 with no gateway change needed. Added only `SettingsAreaWindow.DisplayHint` ("Play View ... necesita el firmware Custom 0.8.5.") where it is absent.
  - **S7d** finding: the `.fxlab` (FXL1 envelope, `FxPackage`) carries **no** DSP field: upstream reads only name, size, format word, CRC. The estimate is in the SDK's `report.json` next to it (`fxlab/DropTune/report.json`: `sdk "1.0"`,
    `profile "GP-200 Custom 0.8.4 / FXL1"`, `sha256` = the package's SHA-256 (checked equal), `peakMode "changes"`, `peakPct 2.84`, `dsp.<mode>.peakPct`, `settings.maxDsp 8`). No SDK 1.2 package or report was available locally, so the 1.2
    layout is not verified; `FxLabReport` reads top-level `peakPct` only when the report's `sha256` is the package file's and the report is `<name>.report.json` or `report.json` in the same folder, else "DSP estimado: no indicado".
  - **S7e** Ajustes → Firmware: card "Ruta con Custom 0.8.5" (USB update from the web installer only with the V1.0.6 update interface, "Unsupported update interface" = nothing sent (L11), "First migration" .fxlab files, fallback "Download BIN" + Valeton's
    app in update mode, backup first, the app never flashes); the four steps are unchanged. The exact meaning of "First migration" is taken from the spec text (no upstream doc available here): the note says to keep those files and load them in FX Lab after updating.
  - **RED** (from `app/`): `FirmwareWindowTests.The_guide_describes...` failed (no `Firmware085Notes`); `FxLabAreaTests` 5 failed / 16; `SettingsAreaTests` 2 failed / 26 (display hint); `SceneRefreshTests` 5 failed, 1 guard passed / 6 (stub watch);
    `PlayViewTests` 12 failed / 12 (reader stubbed to throw, view not built; the reader was written before its tests, so its RED was observed with a temporary throwing stub, then restored).
  - **GREEN** (from `app/`): `dotnet test Studio.Tests` exit 0, 1350/1350 (was 1301 at L12 plus the other workers' tests); `dotnet build Studio` exit 0, 0 warnings 0 errors. Not run on a real pedal (T4/verification last, L16).
- **L18** (T4 correction of L12's root cause, worker, uncommitted, branch `fix/scene-name-readback` from `develop`; only `app/Core.Tests`, `app/Gateway.Tests`, `app/Studio.Tests`,
  `app/Studio/Device/SceneNamePersistence.cs`, `app/Editor/Source/Services/Mx42PresetTransactions.cs`, this file, `research/scene-names-0.8.5.md`): the names were never lost by the
  pedal, our read path dropped them. **Correction of L12** (evidence: `research/scene-names-0.8.5.md` §1, §4, §5.1): raw captures made before our post-processing
  (`Backups/*/…-before.gpscene`) carry `NameIds [18,0,…]` for 19 h, across select-away/back reloads and gateway restarts, while the same read as the gateway sees it (`despues.gpscene`,
  same generation and BASE) is v1 without names. L12's "7/9 is volatile, the next transactional read returned letter" was the local `WithStoredBase` patch
  (`Mx42PresetTransactions.cs:105-111`, `Backup` -> `WithStoredBase`): whenever LIVE differs from the stored preset in the EXP-controlled words or the tempo (always with the template
  EXP1 -> VOL) it rebuilt the bundle with `Mx42PresetBundle.Create(corrected, snapshot)` without `NameIds`, so every export dropped them: `UsbScenes.ReadAsync`, `read_scenes`, the journal's `antes.gpscene`
  and the write verification `SameScenes` (`verificacion-fallida`, journals `000056`, `000068`). L12's fake (`FakeScenes.VolatileNames`) encoded that wrong explanation: a read that "drops names
  that were only in RAM"; the pedal's RAM-vs-stored distinction is still unobserved (hypothesis 3 of the research: only a power cycle settles it).
  - **Fix**: `WithStoredBase` passes `bundle.NameIds` through (`Create(corrected, snapshot, bundle.NameIds)`; all zero / null stays v1). The persisting step of L12 stays (it is the documented order:
    names, then STORE) but its check is now real: after `SaveActiveAsync` it selects another slot (`slot == 0 ? 1 : 0`) and back, as upstream `Write` reloads (`:205-206`), before the 7/8 read, and throws
    "Los nombres no se conservaron" if they are not there.
  - **RED**: `Core.Tests` `BankBackupBaseTests.KeepsTheSceneNamesWhenTheExpCorrectionRebuildsTheBundle` (`NameIds` null, expected `[18,0,…]`) and `Gateway.Tests` `SceneNameReadbackTests.ANamedBankReadThroughTheExpCorrectionKeepsItsNamesSoTheWriteVerificationPasses`
    (same, through `SceneBanks.View`/`SameNames`/`SameBank`, the comparison `SameScenes` makes; it reaches the internal `WithStoredBase` by reflection because the gateway fakes sit above the export transaction);
    `Studio.Tests` `SceneNamePersistenceTests` 4 failed of 19 with the reload removed (`Names_only_in_RAM_after_the_STORE_are_caught_by_the_reload_before_the_read`, the reload order test and the two call-sequence tests).
  - **GREEN** (from `app/`): `dotnet test Core.Tests` 28/28, `Gateway.Tests` 676/676, `Studio.Tests` 1747/1747, `Ai.Tests` 360/360, all exit 0; `dotnet build Gateway -c Release` exit 0, 0 warnings 0 errors.
    MIDI never opened. **Not verified on the pedal**: the research's §7 checks (0-write `read_scenes` 01-A / 21-D must now report "Dry" / "Verse" as v2, power-cycle, one `write_scene` + `undo_last_write`) are still to do.
