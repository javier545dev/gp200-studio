# Studio: show which presets have Scenes in the preset list

Branch `feat/studio-ai-area`.

## Specs

- **S1** (L1) "debemos mostrar en el listado los presets que tienen escenas": in Presets → "En la GP-200", every row
  whose preset has a Scene bank shows a compact scene badge (icon or "A-H"/count, theme colors, tooltip "N escenas"),
  rows without Scenes show nothing. "En este Mac" rows show it too when the local file carries Scenes (.gpscene/
  bundle), if that information is available without extra cost.
- **S2** The information must come from data the app already reads or from one cheap read (e.g. the per-slot scene
  count/identity table in the MX42 scene snapshot header, `SceneLayout.Identity + slot` / `SceneLayout.Keys`, see
  `Mx42SceneSnapshot.WithPreNone`), never by loading each of the 256 slots on the pedal. It refreshes when the list
  refreshes and after a scene write/creation. If the firmware gives no such table, report it and show badges only
  for slots whose bank the app has already read.
- **S3** Offline / stock firmware without Scenes: no badges, no errors. Strings via MacText.T; tests (headless, fakes).

- **S4** (L5, option 2) A «Buscar escenas» action in the pedal preset list (icon button with tooltip, Spanish label
  via MacText) reads the Scene bank of every non-empty slot on request: it selects each slot, reads its snapshot
  (`Mx42SceneUsb.Read` under the operation gate), updates the badges live with a progress text ("Escenas: 37/256") and
  a Cancel, and returns to the preset that was active at the start. It writes nothing. It refuses to start (clear
  message, nothing changes) while the open preset has unsaved changes or while another device operation runs, and it
  stops cleanly on disconnect. Only when connected with Custom firmware with Scenes.
- **S5** (L5, option 3) Scene counts are remembered on this Mac between sessions: a small file in the app data folder
  (`~/Library/Application Support/GP200 Replica/`, historical name kept) keyed by slot with a fingerprint of that
  slot's preset bytes; on reconnect the badges come back for slots whose preset is unchanged and are dropped for slots
  that changed (detected when the pedal list is read) or after a write the app makes to that slot. Corrupt or missing
  file = start empty, no error.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S3 | gentle-ai-worker (investigate S2 source first) | implemented, tests green, not committed; hardware not exercised | |
| T2 | S4-S5 | gentle-ai-worker (test-first, headless + fakes) | implemented, tests green, not committed; hardware not exercised | |

## Log

- **L1** (user, 2026-12-30): "debemos mostrar en el listado los presets que tienen escenas"
- **L2** (parent): hint from `app/Editor/Source/Model/Mx42SceneUsb.cs:17-19` (`WithPreNone(slot,count)` writes
  `p[SceneLayout.Identity+slot]=count` and `Keys+4*slot`): the snapshot header seems to hold a per-slot scene table.
  Real pedal evidence: 01-A has 8 scenes (created 2026-12-30, gateway-create-scenes L7-L8), other slots none.
- **L3** (T1, worker, investigation of S2, 2026-12-30). **The firmware gives no per-slot scene table**; the L2 hint is wrong:
  1. `SceneLayout.Identity=66 (94 B)`, `Keys=94`, `Ownership=138`, `Order=77` (`app/Editor/Source/Model/Mx42Capabilities.cs:16,18`) are
     indexed by **block 0..10** (module), not by preset slot: `WithPreNone(slot,count)` (`Mx42SceneUsb.cs:17`) is called with a
     module `m` (`LocalSceneFile.cs:41`) and `Ordinal(slot)`/`Key(slot)` (`Mx42SceneUsb.cs:33,38`) are compared against each
     block's effect id (`Mx42Model.cs:215,240`, loops `0..10`). `Identity+slot` for a preset slot would overrun into Order/Keys.
  2. The snapshot is the **foreground preset only**: header `Slot` at 16 and the u16 at 64 are one preset
     (`Mx42SceneUsb.cs:32`; ctor check `U(Slot)==u16@64`), and every caller selects the slot first
     (`Mx42PresetTransactions.Capture`, `Mx42PresetTransactions.cs:86-88`; gateway `read_scenes` = upstream export,
     `Gateway/PedalPort.cs:201`, `GatewayTools.cs:906-912`: "loads the slot, reads its bank and selects the active preset again").
     So one snapshot read yields the count (`HasScenes` = `Presence@24` in {15,255}; 4 = A-D, 8 = wide A-H, `Mx42SceneSnapshot.Count`)
     of **one** slot, never the 256. Reading another slot means selecting it on the pedal (audible, loses unsaved edits): rejected.
  3. The pedal list (`BankService.ReadLibraryAsync`, `BankService.cs:60`, 256 x `ReadAsync` = `SavedPreset`) returns plain
     `PresetDocument`s. [INFERENCIA] they carry no scene flag: `diario/000035` (create_scenes 01-A on 2026-12-30) `antes.prst` vs
     `despues.prst` differ in 12 bytes only (controller/EXP floats at 1127..1212 step 12, plus the checksum), and `nuevo.prst`
     is byte-identical to `antes.prst`. The bank is stored apart (SC10) and a plain write clears it (`app/AGENTS.md`).
  4. What the app already reads: the 2 s status poll (`EditorWindow.RefreshSceneToolbarAsync`, `SceneMailbox.Command` cmd 0) reads
     only the **head** of the active preset's wide snapshot and returns a status (`SceneMailbox.cs:127`, Mode 3 -> scene letter, else 4);
     status 5 = BASE for banks AND for presets without a bank, so it cannot tell "has scenes". Full snapshots are read only by
     scene commands (`SceneMailbox.UniversalCommand`) and by the gateway/exports.
  **Decision (S2 fallback)**: badges for the slots whose bank the app has read. Source = one `Mx42SceneUsb.Read()` of the active
  preset (CRC-checked upstream transaction, under `DeviceMidi.OperationGate`), taken when the active slot changes, after a scene
  command, and after each full list read; kept per slot in `SceneBadgeStore`; forgotten on pedal writes (`AfterPedalWriteAsync`),
  on "pedal changed on its own" (`memory.Stale`), connect and disconnect. Consequence: right after connecting only the active preset
  can show a badge; other slots gain it as they are opened, until a write/stale/reconnect forgets them. A scan of all 256 slots
  (select + read each) would give a full picture but is intrusive; it is NOT implemented and needs the user's decision.
  "En este Mac": `.gpscene` entries show the badge from the file's own snapshot (`SceneBadgeStore.CountInFile`, no device needed).
- **L4** (T1, worker, RED/GREEN, 2026-12-30). Tests `Studio.Tests/SceneBadgeTests.cs` (13). RED: first run did not compile
  (`SceneBadgeStore`, `ILibraryHost.SceneCounts`, `LibraryPanel.RefreshSceneBadges`, `LocalPreset.Scenes`, `EditorWindow.SceneBadgesForTest`
  missing); with behaviorless stubs: `dotnet test Studio.Tests --filter SceneBadgeTests` exit 1, **Failed 12, Passed 1, Total 13**
  (the one pass is the stock/offline test, trivially true on the stub). GREEN: same filter exit 0, **Passed 13/13**; full
  `dotnet test Studio.Tests` exit 0, **Passed 595/595**; `dotnet build Studio` exit 0, 0 warnings, 0 errors.
  Files: `Studio/Device/SceneBadgeStore.cs` (store, `CountOf`, `CountInFile`, real read), `Studio/UI/EditorWindow.SceneBadges.cs`
  (wiring, `SceneBadgeRead` seam), `Studio/UI/EditorWindow.cs` (poll hook, MarkDirty after scene commands, Forget on write/connect/
  disconnect, `LocalSceneCount`), `Studio/UI/Library/LibraryPanel.cs` (`ILibraryHost.SceneCounts`/`PedalListRead` default members,
  badge column on pedal and Mac rows, `RefreshSceneBadges`, `LocalPreset.Scenes`), `Studio/UI/Library/LibraryLook.cs` (`SceneBadge`),
  `Studio/UI/Icons.cs` (`Scenes` layers icon), `Studio/Infrastructure/Text/MacText.Library.cs` (`escenas` -> `scenes`).
  Not exercised: the real snapshot read on hardware (tests use the `SceneBadgeRead` fake; no MIDI opened).
- **L5** (user choice to "¿Cómo quieres que la lista sepa qué presets tienen escenas?" with options «Así está bien» / «Botón "Buscar escenas"» / «Recordar entre sesiones»): "2 y 3 quedan bien"
- **L6** (T2, worker, 2026-12-30, S4-S5). Design: `Studio/Device/SceneScan.cs` (`SceneScan.RunAsync`, `Refusal`, `SceneScanResult/Outcome/State`)
  does the loop with injected `select`/`read`/`connected`/`cancel`; the window wires it (`EditorWindow.SceneBadges.cs`, `ILibraryHost.ScanScenesAsync`).
  S4: selects each non-empty slot of the list in order with `BankService.SelectAsync` (the call `SelectPedalSlotAsync` makes; seam `SceneScanSelect`),
  reads with the existing `SceneBadgeRead` (`Mx42SceneUsb.Read` under `DeviceMidi.OperationGate`), `SceneBadgeStore.Observe` per slot (badges repaint
  live via `Changed`), progress "Escenas: n/total" + Cancel in `SceneScanBar` under the search row, button `LibraryScanScenes` (icon `Icons.Scenes`,
  tooltip "Buscar escenas", visible only on the pedal list when `ILibraryHost.SceneScanAvailable` = connected + Custom with Scenes). The window holds
  `liveBusy` for the whole scan; it returns to the original slot after done / cancel / read or select failure (no extra select when the last slot read was
  already it) and then `AcceptSnapshot` + `ApplyPedalStateAsync` like a click on a row. Refuses (message in the status bar, nothing sent) when the open
  preset is dirty, `liveBusy`/poll/scene poll/edit/area busy, or not connected on Scenes firmware. A snapshot of another slot than the selected one, or no
  snapshot service, is a failure; a failure after the pedal went away is `Disconnected` (no return attempt; `HandleLiveFailure` moves the UI to offline).
  S5: `Studio/Device/SceneBadgeFile.cs` writes `scene-counts.json` in `AppPaths.Root` (the `GP200 Replica` folder, same helper as `device-profile-mode.json`),
  `{version, slots:{"<slot>":{fingerprint,count}}}`, atomic temp+move, <= 256 KiB, invalid entries skipped, corrupt/missing = empty, save errors only logged.
  Fingerprint = SHA-256 hex of the slot's preset bytes (`PedalSlot.Fingerprint`, computed in `BankPedal.ReadAllAsync`). `SceneBadgeStore.Restore()` at connect
  loads the file but shows nothing; `ListRead(slots)` (called from `PedalListRead` on every list read) restores unchanged slots and drops (also in the file)
  changed, now-empty or missing ones; `Wrote(slots)` (`ILibraryHost.PedalSlotsWritten`, called by `LibraryPanel.Run` before every list write with the slots it
  touches) drops them even when the bytes are identical. A count learned with no fingerprint (before any list read) is shown but never remembered.
  Tests redirect the file with a `[ModuleInitializer]` in `SceneScanTests` (`SceneBadgeFile.DefaultPath`), so no test window can write the real folder.
  RED: first build failed to compile (new types missing, expected); with behaviorless stubs `dotnet test Studio.Tests --filter SceneScanTests` (3 UI tests that
  wait on the stubbed panel excluded to avoid a hang) exit 1, **Failed 34, Passed 4, Total 38** (the 4 passes are trivially true on stubs).
  GREEN: same filter exit 0, **Passed 41/41** (42 after adding the panel-write test); full `dotnet test Studio.Tests` exit 0, **Passed 637/637** (was 595);
  `dotnet test Gateway.Tests` exit 0, **Passed 228/228**; `dotnet build Studio` exit 0, 0 warnings, 0 errors. No `app/Editor/**` change.
  Files: `Studio/Device/{SceneScan,SceneBadgeFile,SceneBadgeStore}.cs`, `Studio/UI/{EditorWindow,EditorWindow.SceneBadges,EditorWindow.Firmware}.cs`,
  `Studio/UI/Library/LibraryPanel.cs`, `Studio/Infrastructure/Text/MacText.Library.cs`, `Studio.Tests/SceneScanTests.cs`.
  Not exercised: a real scan on hardware (select + snapshot read of up to 256 slots is audible on the pedal and loses unsaved edits made on the pedal itself,
  which `BankService.SelectAsync` backs up like a row click); no MIDI opened by tests.
  Known limits: a bank created or removed by another tool (gateway, pedal buttons) without changing the slot's preset bytes keeps its remembered count until
  that slot is the active preset (the active probe corrects it) or a scan runs; the file is per Mac, not per pedal (fingerprints guard a swapped pedal).
