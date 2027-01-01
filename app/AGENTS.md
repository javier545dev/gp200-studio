# AGENTS.md: app (GP200 Studio)

**GP200 Studio**: an Avalonia 11.3 port of Goaltoday's Windows `GP200_Custom_Editor` (forked at 0.8.1; macOS first,
not macOS-only), plus an MCP gateway for agents. It lives in `app/` of the one project repository (whole-project
rules: `../AGENTS.md`); its history was added with `git subtree` from the former separate `editor-macos` repo.
Siblings of `app/`: `../presets` (`.prst` and `../presets/songs`), `../tools`, `../fixtures`.

- Branches follow the root repo (features from `develop`). Upstream = https://github.com/Goaltoday/GP200_Custom_Editor
  (pull upstream changes with `git subtree pull --prefix app ...`).
- Upstream macOS request (issue #4) was closed by Goaltoday: "I don't have a Mac to test" (`odd/tasks/macos-port.md` L11).

## Build and test

```sh
eval "$(mise env -s bash)"        # dotnet 10.0.405 from mise.toml; global.json pins SDK 10.0.100 rollForward latestFeature
dotnet build Studio               # app, AssemblyName/executable "GP200 Studio"
dotnet build Gateway -c Release   # MCP server -> Gateway/bin/Release/net10.0/Gp200.Gateway.dll
dotnet test Core.Tests
dotnet test Studio.Tests
dotnet test Ai.Tests
dotnet test Gateway.Tests
```

- Build and test one project at a time; `Editor/` targets `net10.0-windows` (WPF upstream) and is not built on macOS.
- `dotnet` output on this machine may be **localized (Spanish)**: judge by the exit code and the
  passed/failed/total counts, not by English keywords.
- Last recorded totals (`odd/tasks/agent-gateway.md` L4): Mac (now Studio) 481, Core 16, Ai 61, Gateway 74, 0 failures.
- Tests never open MIDI or show dialogs: fakes everywhere; `Studio.Tests/TestAssembly.cs` redirects the connection log
  (`ConnectionLog.Path` setter, then `GP200_CONNECTION_LOG`, then default); Gateway tests redirect log and lock to temp.
- Do not launch the app or the gateway against the real pedal unless the user asked for a hardware session.

## Layout

| Project | csproj | Owner | Notes |
|---|---|---|---|
| `Editor/` | `Gp200.Replica.csproj` (net10.0-windows) | **upstream** | WPF app, `Editor/Source/{Transport,Services,Model,...}`, `Editor/Data` |
| `Core/` | `Gp200.Core.csproj` (net10.0) | **upstream** | links Editor Model/Transport/Services/Infrastructure + Data |
| `Native/` | CMake | **upstream** | `Converter/`, `IR/`, `vendor/` |
| `Cli/` | `Gp200.Cli.csproj` -> `gp200-cli` | **upstream** | read-only queries (`ports`, `identity`, `read-active`) |
| `Studio/` | `Gp200.Studio.csproj` (Avalonia, WinExe, AssemblyName "GP200 Studio") | ours | the GP200 Studio app (formerly `Mac/`, "GP200 Mac"); C# namespace stays `Gp200.Replica` |
| `Ai/` | `Gp200.Ai.csproj` | ours | C# port of `../tools/suggest.mjs`: `Song/`, `Audio/`, `Providers/` |
| `Gateway/` | `Gp200.Gateway.csproj` (Exe) | ours | MCP server; references `Studio` (InternalsVisibleTo in `Studio/Properties/AssemblyInfo.cs`) |
| `*.Tests/` | xunit 2.9 | ours | `Core.Tests`, `Studio.Tests`, `Ai.Tests`, `Gateway.Tests` |

### Upstream rule

`Editor/`, `Core/`, `Native/`, `Cli/` are Goaltoday upstream and stay **untouched** (repeated as a spec in
`ai-port.md` S4, `usb-fixes.md` S7, `firmware-detection.md`, `agent-gateway.md`). Call them; put new code in `Studio/`,
`Ai/`, `Gateway/`. Only documented hardware fixes are allowed, each with a `Core.Tests` regression:

| Fix | Commit | File |
|---|---|---|
| CoreMIDI packet lists use Apple's `pack(4)` layout (first real reply crashed) | `032aa1a` | `Editor/Source/Transport/CoreMidiBackend.cs` |
| One shared CoreMIDI client per process (MIDIServer was stopped between queries) | `6260cfc` | same |
| Hot-plug: client created on a background thread running `CFRunLoopRun`, kept-alive notify callback | `73c2d5e` (merge `655fe14`) | same + `Studio/Infrastructure/ConnectionLog.cs` |
| Stage EXP and tempo BASE values before STORE in `WritePlain` | `5570107` (merge `6356392`) | `Editor/Source/Services/Mx42PresetTransactions.cs` |

## Where Studio features live

- `Studio/UI/EditorWindow*.cs`, `ModernWorkspace.cs`, `Flow/`, `Library/`, `Scenes/`: main window (artboard
  `../design/editor-signal-flow/04-signal-flow-pro.html`).
- `Studio/UI/Areas/<Area>/`: rail areas `Nam`, `Ir`, `SnapTone`, `FxLab`, `Footswitch`, `Drum`, `Settings`, `Profile`,
  `Effects`, each `EditorWindow.<Area>.cs` + `<Area>AreaWindow.cs`; shared kit `Areas/AreaKit.cs`.
- AI draft = rail area **IA** (`odd/tasks/studio-ai-area.md` S1; it was the header button "Preset con IA"): the view is
  `Studio/Ai/AiAreaView.cs` (an `AreaView`, rail key still `AiDraftWindow`, compatibility alias class `AiDraftWindow`; form, draft and running generation live in `AiAreaSession`, owned by `EditorWindow.Ai.cs`, memory only), hosted by
  `Studio/UI/Areas/Ai/EditorWindow.Ai.cs`. It sits last of the top rail group (after Efectos, before Perfil/Ajustes)
  and is Cmd+9 (the rail order; Perfil and Ajustes have no number). "Abrir en el editor" adds the draft (`AddAiDraft`),
  returns to the editor and renders it. Tests: `AiAreaTests`, `AiDraftWindowTests`.
- Header (`EditorWindow.BuildHeader`, `odd/tasks/studio-header-polish.md`): left = slot chip, title, save
  chip (no logo, no Presets button); right = connection group (`ConnectButton`, Reiniciar ahora) | `HeaderSeparator` | document group (Guardar with
  a 16 px save icon, "…" = `MoreMenu`). `ConnectButton` is ONE control (status dot `ConnectionDot` + plug icon + label;
  `EditorWindow.Connection.cs`, `HeaderConnectionState`): disconnected = primary "Conectar" with a gray dot; connecting =
  disabled "Conectando…"; connected = quiet button, glowing green dot, "GP-200 conectada" that reads "Desconectar" while
  hovered (label width reserved, no jump). The click always runs `ToggleLiveAsync`; a refusal (pedal held by an agent,
  profile blocks connect) or a connect error only reaches the status bar and leaves the disconnected look. No
  `ConnectionChip`/`ConnectionPill` any more. Seam: `PaintConnectionForTest(state)` (never opens MIDI). The "…" opens `Studio/UI/Controls/HeaderMenu.cs`, a themed `Popup` (not a
  native `MenuFlyout`: Escape, outside click, item click, Up/Down/Home/End/Enter). There is **no language switch in the
  header**: language changes only in Ajustes → Idioma (`SettingsAreaHost.SetLanguage` -> `SwitchLanguage`, live).
  Test seams: `ImportOverrideForTest`, `SavePathForTest`, `SettingsReadForTest`, `PersistLanguageChoice`.
- Library visibility and rail logo (`odd/tasks/studio-header-polish.md` S7/S8): there is **no `LibraryToggle` in the header**. The
  visibility is the `libraryOpen` bool (`SetLibraryOpen`/`ApplyLibraryVisibility` in `EditorWindow.cs`): it collapses from the
  panel's « (`LibraryPanel.CollapseRequested`), reopens from `LibraryExpand` (Presets icon, "Mostrar la lista de presets") in
  `LibraryStrip`, a 40 px strip (`EditorWindow.LibraryStripWidth`) in the aside's column that shows only while collapsed in the
  editor; it auto-collapses on `Opened` below `UiTheme.LibraryAutoHideWidth`; areas hide both column and strip. There is no
  keyboard shortcut for the library (Cmd+1..9 are areas). The cable logo (`AppLogo`, 22 px, 20 px narrow) is the first child
  of the rail (`RailLogo`, 36 px block, centred); at 900 px height the rail is full, at the 930 px default it keeps ~30 px of slack.
- Rail overflow, pins and order (`odd/tasks/studio-rail-overflow.md`): the rail is built in `Studio/UI/Rail/EditorWindow.Rail.cs`
  (`Areas`, `BottomAreas`, `RuleAfter` stay in `EditorWindow.cs`). `RailLayoutPlanner.Plan` (pure) splits the top group into visible /
  overflow from the host height (pinned never overflow, the "…" button takes its 50 px first, the first area that does not fit starts
  the overflow); `ApplyRailLayout` re-plans on `SizeChanged`, on navigation (the selected marker moves to "…" when its area is
  hidden) and on every layout change, rebuilding only when the plan changes. The "…" menu is the header's `HeaderMenu`
  (generalized: `placement`, `IconViewBox`, `Selected`, `Enabled`, `Tooltip`; firmware-gated hidden areas are disabled rows).
  Right-click (`ContextRequested`) on a top-group item: Fijar/Quitar fijación, Subir, Bajar, Personalizar barra… ;
  `RailCustomizePanel` is a light-dismiss popup (pin, up, down per area, "Restablecer orden" = default order **and** no pins).
  Order and pins persist in `AppPaths.Root/rail-layout.json` (`RailLayoutStore`; missing/corrupt = default, unknown ids ignored,
  new areas appended); ids are the window key ("Editor" for the editor). **Cmd+1..9 stay bound to areas** (default `Areas`
  index), never to rail positions. Tests: `RailLayoutTests` (pure), `RailOverflowTests` (headless; set `MinHeight = 0` to
  simulate a short screen, the window's own minimum is 760). `TestAssembly` points `RailLayoutStore.DefaultPath` at a temp
  file, and each rail test uses its own. Screenshots add `area-editor-compacto.png` (1440x700).
- Scene badges in the pedal list (`odd/tasks/studio-scene-badges.md`): the firmware has **no per-slot scene table**
  (`SceneLayout.Identity/Keys` are per block, the snapshot is the active preset only), so `Studio/Device/SceneBadgeStore.cs` keeps
  one count per slot the app has read (active preset: on change, after scene commands and list reads via `SceneBadgeRead`),
  forgets on writes/pedal-side changes/(re)connect; `ILibraryHost.SceneCounts` feeds `LibraryPanel` rows, `.gpscene` rows read
  their own snapshot. Tests: `SceneBadgeTests` (no MIDI).
  "Buscar escenas" (T2, S4): `LibraryScanScenes` button -> `ILibraryHost.ScanScenesAsync` -> `Studio/Device/SceneScan.cs` (select each non-empty slot with
  `BankService.SelectAsync`, read via `SceneBadgeRead`, return to the original slot in every outcome; holds `liveBusy`; refuses when dirty/busy). S5: counts
  are remembered in `scene-counts.json` under `AppPaths.Root` (`Studio/Device/SceneBadgeFile.cs`) with a SHA-256 fingerprint of each slot's preset bytes;
  restored at connect only for slots the list read confirms unchanged, dropped on change and after app writes (`PedalSlotsWritten`). Tests: `SceneScanTests`
  (its `[ModuleInitializer]` points `SceneBadgeFile.DefaultPath` at a temp folder for the whole test assembly).
- Scene names on the pedal (Custom 0.8.5, `odd/tasks/firmware-0.8.5.md` T2, S3/S5). **Detection** = upstream's own: `FirmwareDetector` asks MXE1 7/8
  right after a universal 7/7 and sets `DetectedFirmware.SceneNames` (`true` = valid "SN01" reply parsed by `SceneLabels.Parse`; `false` = status 2 with
  no payload, i.e. 0.8.4; `null` = not asked or inconclusive, treated as unsupported; `SupportsSceneNames`); `FirmwareSession.SceneNames` is the gate
  (Scenes gate + names, reason "Los nombres de escena necesitan el firmware Custom 0.8.5.") and `Summary` adds "nombres de escena". There is no
  version number in the protocol: the capability is the version. `Studio/Device/SceneNames.cs`: `SceneNameCatalog` (the 31 names = `SceneLabels.Words[1..]`,
  `TryParse`, `ForSpecLabel` = exact case-insensitive match of the label's short name), `PedalSceneNames`, `ISceneNamesDevice`/`UsbSceneNamesDevice`
  (upstream `SceneLabels.Read/Set` under `DeviceMidi.OperationGate`), `SceneRename.RunAsync` (read fresh, refuse no bank / other preset / Scene beyond the
  bank, ask once, write once, never retry). **UI**: `SceneToolbar.SetPedalNames` shows a pedal name next to the letter, taking priority over the song
  spec label (a letter-only Scene keeps the spec label, else the bare letter); `NamesSupported` turns the right-click on a Scene from "capture" into a
  menu (Capturar escena X / Nombre de escena… -> `HeaderMenu` picker with "Solo la letra" and the 31 names, `maxHeight` scrolls); on 0.8.4 right-click
  still captures. `EditorWindow.SceneNames.cs` polls the names with the scene status (first read, another preset/Scene, or every 10 s) and `RenameSceneAsync`
  runs the confirmed write (`LibraryDialogs.ConfirmAsync`; seams `SceneNamesFactory`, `ConfirmSceneNameForTest`, `RenameSceneForTestAsync`). The write is
  **RAM only**: "Guarda el preset para conservarlo" (upstream: "Name edits apply in RAM"). `LiveState.SceneNames` feeds "En vivo" (current/next label, scene
  buttons, tooltips; navigation order still follows the spec's stored scenes) and practice labels (`LiveStageView.LabelAt`: a derived section label becomes the
  pedal name, an authored one gets " · name" appended). Tests: `SceneNamesDetectionTests`, `SceneNamesTests`, `SceneNameBarTests`, `LiveSceneNamesTests`, `SceneNamesWindowTests`.
- Footswitch ON/OFF colors and the 0.8.5 layout (Custom 0.8.5, `odd/tasks/firmware-0.8.5.md` T3, S4/S5). **Detection** = upstream's own, asked where upstream
  asks it, not at connect: `UI/FootswitchColorSettings.cs:28` (`ReadLedColors`) reads colors only on a Custom pedal with universal scenes whose Scene FS table is
  ready with 22 assignments, then `FootswitchColors.ReadAsync()` decides: `null` (`Model/FootswitchColors.cs:40-44`, the legacy SFU2 assignment error, status 1 or 2) =
  assignment-only firmware (0.8.4) = no color UI and nothing sent; status 0 = colors; another status = "LED Colors is open on the pedal" notice, no pickers; a
  malformed reply throws (`InvalidDataException`, shown as "could not be read"). It is not an MXE1 probe, so `FirmwareDetector`/`DetectedFirmware` are unchanged and the
  capability is not in `pedal_status`. `Studio/Device/FootswitchLedColors.cs`: `FootswitchColorCatalog` (upstream's palette, `UI/FootswitchColorSettings.cs:46-48`: 0 Default,
  1 Off, 2 Red, 3 Green, 4 Yellow, 5 Blue, 6 Magenta, 7 Cyan, 8 White, 9 Auto = OFF only, kept where it is, never chosen; ES names too), `PedalFootswitchColors` (8 pair
  bytes, ON = low nibble, OFF = high nibble, `With` refuses what `FootswitchColors.Request` refuses), `IFootswitchColorsDevice`/`UsbFootswitchColorsDevice` (upstream
  `FootswitchColors` under the app's gate; `ReadWhenSupportedAsync` = the whole upstream rule for the gateway, which has no Scene FS table at hand). The write is upstream's
  `FootswitchColors.ApplyAsync`: re-read, backup under `Backups/…-led-colors-*`, ONE send (never retried), acknowledgement, fresh readback; the colors are **persistent and
  shared by every footswitch mode**. Studio: `FootswitchAreaWindow` adds ON/OFF swatch pickers (`Led<n>On`/`Led<n>Off`) to each FS tile in every template, one confirmed
  write per change (`Color ON de FS 3: Azul`), no draft/Apply bar like upstream's WPF window; after a failed write the area asks to read again (like every write there).
  **Layout**: upstream 0.8.5 no longer writes "Inherit" (63; `SceneFootswitchProtocol.Request` refuses it), so the Scene pickers do not offer "Heredar" any more and a stored 63 is
  displayed as "Usuario · action" (User template slot, or "EXT · action" for slots 20-21) and sends nothing (`SceneFootswitchSettings.cs`, d82d96c). Tests:
  `FootswitchColorsTests` (palette, nibbles, upstream's reply semantics with hand-built replies), `FootswitchAreaTests` (colors and inherited display).
- Custom 0.8.5 extras in the app (`odd/tasks/firmware-0.8.5.md` T5, S7a-S7e; gateway untouched). **S7a Play View** = a mode of "En vivo" (`LivePlayView` header button, `LiveStageView.PlayView.cs`):
  replaces the stage and the recall buttons by eight footswitch tiles (TAP/HOLD labels, ON/OFF LED dots where the firmware has colors, the tile that recalls the active Scene marked), the
  active Scene with its name and a chip per Scene name; read-only (one control, "Actualizar"). Data = `PlayViewReader.ReadAsync(IFootswitchHost)` (`Studio/UI/Areas/Live/PlayView.cs`),
  the Footswitch area's own read path (settings, Scene FS table, colors only after a ready 22-action table, scene status -> `FootswitchAreaWindow.TemplateFor`), reached through
  `ILiveHost.ReadPlayViewAsync` -> `EditorWindow.ReadPlayViewAsync` (`new FootswitchAreaHost(this)`; seam `PlayViewSourceForTest`; null when not connected or busy). Read on switching the mode on, on
  connect, after the active Scene changes, when the area is shown again, on "Actualizar" and every 10 s (`PlayViewInterval`, `PlayViewMinGap` 1 s); a failed read is text, not repeated per tick.
  **S7b** = `SceneBankWatch` (`Studio/Device/SceneBanks.cs`): `SceneToolbar.SetPedalNames` compares (slot, bank generation, Scene count) of the names read the app already makes
  (`PedalSceneNames.Source.Generation`; seam `SceneToolbar.GenerationOf`) and raises `BankChanged`; `EditorWindow.RefreshSceneBankFromPedal` marks the list badge stale, rebuilds the scene summary
  and the inspector's scene table and says so in the status line. Not while the bar is paused (window sending) or the active Scene has uncaptured edits (`SceneToolbar.Editing`); the change waits for
  the next idle read. Names read during the app's own rename are a baseline, not news. The per-scene table (`SceneSet`) still comes from the song spec, not the pedal. **S7c**: the display view (GLOBAL →
  Display, selector 40) already has "Play View" as a 4th choice in upstream `DeviceSettings.Globals` on 0.8.5 (`DeviceSession.SupportsPlayView`), so Ajustes → General "Pantalla del equipo" and the gateway's
  `read_settings`/`set_setting` offer it with the existing confirmed write; Ajustes adds `DisplayHint` where it is missing. **S7d**: `FxLabReport` reads the SDK's `report.json` (or `<name>.report.json`) next
  to a local `.fxlab` (`peakPct`, only when its `sha256` is the package's own; the FXL1 envelope itself carries no DSP field) and the FX Lab area shows "DSP estimado: pico N %" or "no indicado". **S7e**:
  Ajustes → Firmware has a "Ruta con Custom 0.8.5" card (web installer USB needs the V1.0.6 update interface, "First migration" .fxlab files, fallback "Download BIN" + Valeton's app, backup first, never flashes).
  Tests: `PlayViewTests`, `SceneRefreshTests`, `FxLabAreaTests`, `SettingsAreaTests`, `FirmwareWindowTests`.
- `Studio/Device/`: `PedalDevice` (connect/detect/release), `FirmwareDetection`, `FirmwareSession`, `PedalListWatch`,
  `PedalLock` (shared with the gateway), `NamInventory` (installed NAM names with the occupied flag, read like upstream
  `ReadNamNames`; used by the gateway's `inventory` / `read_preset`), `NamLoader` (the app's NAM check and upload for the gateway's
  `upload_nam`: `A2LiteModel.ParseWeights` on the bytes and `Mx42NamService.Upload`; nothing reimplemented).
- `Studio/Songs/SongLibrary.cs` (roadmap-songs-live T1/S1, UI-free core of "song to pedal"): `SongsFile` reads a `presets/songs/*.json` spec and finds a song by `file`, patch `name` or
  title; `SongBuilds.Build` builds one song with `Ai/Song/SongBuilder` (the C# port of `tools/build.mjs`, errors prefixed by the song file as `build.mjs` prints them) and lists its
  scenes A-H as changes relative to BASE. Nothing there touches the pedal; the gateway's `load_song` (`Gateway/GatewayTools.Songs.cs`) and the app's "Cargar canción…" (next bullet) use it. Tests:
  `Studio.Tests/SongLibraryTests`, `Gateway.Tests/LoadSongTests`. `Studio/Songs/SongsFileLocator.cs` finds the default `presets/songs/the-1975.json` (walking up from the app folder or the working directory).
- "Cargar canción…" / "Cargar setlist…" (roadmap T15, S11; `odd/tasks/roadmap-songs-live.md` L15): the gateway's `load_song` / `load_setlist` logic inside the app, with the app's own
  confirmation and backup rules. `Studio/Device/SongWriter*.cs` (UI-free): `SongWriter` (`Prepare` decides from the songs file alone: unknown / ambiguous / repeated song, range past 64-D,
  invalid spec, no scenes; `RunAsync` reads the pedal, refuses, builds the ONE confirmation, takes a full backup for a setlist, rechecks the slots, writes and reports), `SongWriter.Scenes.cs`
  (`SongScenePlanner`: the bank preview and the phase-2 seed, scenes A-D on the words the pedal's Scenes own, Dual Chain blend/align/inverted on VOL words 13/14, 0.8.5 names only when the label is one of the 31),
  `SongWriter.Device.cs` (`ISongDevice` = the seam: `BankPedal` -> upstream `BankService` for the plain write, `Mx42PresetTransactions` export / import for the bank, `SceneNamePersistence` for 0.8.5 names, upstream
  `DeviceSettings` for the drums; `ISongWriterHost` = what the window lends: connection, busy, the confirmation, the backup; `SongReadback` = the gateway's `PresetValidator.SameContent` rule). **Two phases per slot**:
  plain preset write + readback, then the bank the pedal reports NOW seeds the first bank (a bank seeded from the slot's previous one is refused by the firmware, L11), scenes A-D are filled, imported, names persisted
  only when they change (`NeedsNamePersist`), preset and bank read back. The first song's drums go last, only after everything verified (a run that stopped never touches them); a setlist ignores later songs' drums and says so.
  A failure stops the run and `Stopped` says which slots were written, unwritten or unknown. Not applied and reported as such: the live pan of a Dual Chain song, the 0.8.5 names of scenes whose label is not one of the 31.
  UI: `Studio/UI/Areas/Songs/SongLoadDialog.cs` (songs file box + picker, song list or ordered setlist list, first slot, scenes / drums switches; returns `SongLoadChoice`), `EditorWindow.Songs.cs` (`LoadSongAsync` /
  `LoadSetlistAsync`, `SongHost`: `liveBusy` while it runs like the scene scan, `SyncBackup.RunAsync` for the backup, `LibraryDialogs.ConfirmListAsync` / `InfoAsync` for the confirmation and the result). The entries are
  two small buttons `LibraryLoadSong` / `LibraryLoadSetlist` under the search row of the library's pedal list (`ILibraryHost.LoadSongAsync/LoadSetlistAsync`; disabled offline with a tooltip). They are NOT in the header "…"
  menu: `ShellLayoutTests` and `HeaderPolishTests` pin its seven rows. Seams: `SongHostForTest`, `SongChoiceForTest`, `SongConfirmForTest`, `SongResultForTest`, `SongsFileForTest`. Strings: `MacText.Songs.cs`.
  Tests: `SongWriterTests` (fake device and host: order of the two phases, names, drums, Dual Chain bytes, refusals with nothing written, backup first, stop reporting), `LoadSongUiTests`, `LibraryPanelTests`.
  Not verified on a real pedal.
- Concert mode (`odd/tasks/concert-mode.md`, S2-S5): concert files `presets/concerts/*.json` (format in `presets/concerts/README.md`,
  validated by `app/Ai/Concert/ConcertFile.cs`, mirror of `tools/lib/concert.mjs`, vectors `fixtures/ai/concerts.json`).
  - Load: `SongWriteRequest.ForConcert` (explicit slot per song, `SongWriter.Concerts.cs`) and `EditorWindow.LoadConcertAsync(path)`
    (`UI/Areas/Songs/EditorWindow.Concerts.cs`), same confirmation / full backup / result dialogs as the setlist. The gateway twin is
    `load_concert` (`GatewayTools.Concerts.cs`, shared `WriteSongRunAsync` with `load_setlist`; never in an agent-mode group).
  - "Conciertos" area (`UI/Areas/Concerts/`, UI-free store in `Studio/Concerts/`): list, create, rename (moves the file, refuses a taken
    name), delete, edit songs / slot / notes / sections, drag or Alt+Up/Down to reorder, validate with `ConcertFile` on every change,
    "Cargar en la GP-200" via `IConcertsHost`. Rail: 15 areas, after "Sincronizar"; rail tests that need every area visible use a
    1000 px window (`RailOverflowTests.FullHeight`). Test seams: `ConcertsRepoRootForTest`, `ConcertLocator.RepoRootOverride`.
  - Show mode in Live (`UI/Areas/Live/ConcertShow.cs` model, `LiveStageView.Concert.cs` view): song / section navigation
    (Right or Space, Left, Down/N/PageDown, Up/P/PageUp), song change = `SelectPedalSlotAsync` (the preset-click path, never a write),
    section = `RecallAsync`; on open it reads the 256 slot names and warns per mismatch ("10-B no tiene 75 Chocolate: ¿cargar el
    concierto?"); offline it is a read-only rehearsal. Mutually exclusive with Play View; hides the practice panel.
  - The show follows the pedal (S6, option A; no MIDI input of its own): `LiveStageView.Refresh` (400 ms) feeds `ConcertShow.Follow(position, slot, scene)`
    (pure) with `LiveState.DeviceSlot` and the scene status (`Active`; scene only when scenes are on). A slot of another concert song moves to that song
    (next matching after the current, wrapping); a scene moves to the first section with it after the current, else the closest before; BASE = the BASE
    section or before the first scene. Hints (`LiveConcertFollowHint`): slot not in the concert ("La GP-200 está en 12-C, que no es parte del concierto"),
    scene not in the song. Read-only: a follow never calls `SelectSlotAsync`/`RecallAsync`. It reacts to a *change* of the (slot, scene) observation;
    a move the show sent counts as seen, and nothing follows while a move is in flight, so a stale status never echoes. Opening the show does not
    jump to the pedal's song. While the show is open and the view attached, `ILiveHost.SetConcertFollowing` makes `EditorWindow.SceneStatusInterval`
    500 ms instead of 2 s (the `refreshTimer` ticks every 150 ms). "Conciertos" warns (`ConcertOrder`, amber `ConcertOrderWarning`, never blocks saving)
    when the resolved slots are not each the previous one + 1: "Patch + no recorrerá el concierto en orden: 20-B -> 21-D."
  - Pedal presets in a concert (S7, T8; `{ "pedalSlot", "slot"?, ... }` entries, `ConcertSong.Kind == Pedal`): `SongPlacement.FromPedal(source, slot, scenes)` goes
    through the same `SongWriter` run as songs (`PlanPedalAsync`): every source preset + Scene bank is read with the rest of the pedal reads, before the one
    confirmation and any write ("45-B «Name» → 20-B (reemplaza «Old»)", in place "· se usa en su sitio"), then in list order the plain preset write and the
    same phase 2 as songs with `SongScenePlanner.SeedCopy` (bank the pedal reports for the new preset, seeded like create_scenes, then each source Scene's
    switches / owned words and, on 0.8.5, its names; names persisted only when they change). In place = `SongSlotState.InPlace`, nothing written (no backup
    when nothing is written); sources are never written and are reread after the confirmation. Refused before anything is sent: empty source, FX Lab /
    Drop Tune (`0xeb…`, `0x0400f084`, `0xe9000020`) or a model the catalog lacks, a section scene (A-H) beyond the source bank, a source an earlier entry
    overwrites. The drums are the first SONG's. "Conciertos": "Añadir preset de la GP-200" (`ConcertPedalPicker`: the pedal's slot names when connected via
    `IConcertsHost.ReadPedalSlotsAsync`, a typed position offline); rows read "45-B «Name» → 20-B" / "· en su sitio" with a red `PedalState` line when the
    source is empty or unreadable (names read once per connection); sections offer BASE and A-H (`DraftSong.PedalSlot`). The show titles a pedal entry with
    the name the pedal has at its TARGET slot (`ConcertShow.WithPedalNames`, after the slot read of `ConcertCheckAsync`), its position offline.
- `Studio/UI/Eq/` (EQ curve, points, level fader) and `GlobalEqView` (studio-global-eq-graph T1: Ajustes → EQ global reuses `EqGraphView`/`EqBand` with 4 parametric bands, Hz/dB/Q fields and Low/High Cut slopes (19/20001 = off); drags commit on release, wheel/keys after a 700 ms pause, all as one confirmed `RequestAll` write; slope shape is a drawing aid, not measured), `Studio/UI/Picker/EffectPicker.cs`.
- Effect artwork (`odd/tasks/studio-effect-artwork.md` S1-S8): the per-model pictures already in the repo (`Editor/Data/OfficialImages/effects_bg/<MODULE>/<ResourceName>.png`,
  NAM as `NAM/NAM_<ResourceName>.png`, 323 files, 1148x580, all with transparent margins (291 RGBA, 32 palette+tRNS; the upstream PRE pictures are themselves cut at the
  picture's edge); they reach every output folder through Core's `Content Include="../Editor/Data/**/*"`, so Studio, Studio.Tests and `tools/Screenshots` need no csproj
  item) are shown **whole, never cropped** (S6, S8): Uniform ("contain"), on the chain block cards (in an image area of their own, a grid row between the
  caption/name and the ON/OFF row), as the inspector's blurred background (S8: a layer behind the whole panel, the device centred and as large as the panel allows, Avalonia
  `BlurEffect` radius 20, opacity 0.30, a radial `OpacityMask` that is transparent at the stage edge so no hard edge or file-edge cut shows; the knob cards, labels and scene
  row stay unchanged and opaque on top, no overlay; the S6 inspector tile was rejected by the user) and as a
  thumbnail at the left of the picker / Efectos rows (column reserved on every row so the names line up). `Studio/UI/Artwork/EffectArtwork.cs` (service: upstream's path
  rules, own folder first, `Bitmap.DecodeToWidth/Height`, LRU bounded by entries and pixel bytes, thread-safe, a missing/corrupt file gives null, never throws;
  `ContentOf(path|model)` = the content box of a file, decoded and measured once and cached until the own folder changes; `EffectArtwork.Shared` is what the UI reads and
  tests swap with `ArtworkScope`), `ArtworkContent.cs` (content box: transparent and near-white margins ignored, white-background files flagged; `Measure` is a pure
  function on 32-bit pixels), `ArtworkImage.cs` (the control: draws the content box Uniform in its area with `DrawImage(source, sourceRect, placement)`, so nothing is
  cropped; decoded at one of `Steps` 192..1148 px for its area and display scale and decoded again only on a large change; a white-background file gets a neutral rounded
  tile), `ArtworkBackdrop.cs` (`AttachThumb` for list rows) and `ArtworkPanelLayer.cs` (the inspector background layer; both files keep the names they had in S1-S5, when the picture
  was a shaded backdrop), `Studio/UI/Artwork/EffectArtworkPreferences.cs` (own folder in `AppPaths.Root/effect-artwork.json`, `DefaultPath` seam like
  `RailLayoutStore`). Models without a file keep the old look. `ChainBlock(.., model)` exposes `Artwork`, the workspace `InspectorArtLayer` / `InspectorArtwork`, the picker and the Efectos
  list `ArtworkOf(model)`; list rows get their picture lazily (only rows near the viewport), so opening the 73-amp list does not decode 73 PNGs. The inspector layer (`InspectorArtLayer` > `InspectorArtBackground` stage > `InspectorArt`) sits in a grid behind
  `InspectorBox`, measures to nothing (the box lays out exactly as without it, a test compares every card rectangle) and takes no clicks; the stage is the largest rectangle of
  the device's aspect that fits the panel (`ArtworkPanelLayer.StageIn`, centred), the device is its inner 80 % (10 % fade margin per side); it is built again only when the block
  or its model changes, and the image decodes again only on a large panel resize (decode steps as above). Ajustes → App →
  «Imágenes» (`SettingsAreaWindow.Artwork.cs`, row `ImagesRow`, last of «App») chooses/clears the own folder (`ArtworkFolderChoose/Clear/Path/Status`; the picker is
  injectable). Never commit third-party images; the own folder is referenced by path only. Tests: `EffectArtworkTests` (resolver, cache, coverage report S3),
  `ArtworkContentTests` (content box on synthetic pixels and real Skia decodes, Uniform placement, decode steps), `EffectArtworkLayoutTests` (image areas do not overlap text), `InspectorBackgroundTests` (no tile, blur/opacity/mask, contain and centred, cards keep their positions), `EffectArtworkDecodeTests` (real Skia session: sizes, corrupt files), `EffectArtworkUiTests`. The default headless test platform decodes anything as a
  blank bitmap of the requested width; real decoding needs `HeadlessUnitTestSession.StartNew(typeof(SkiaApp))`.
- `Studio/Updates/`: `UpdateFeed.cs` (firmware/app release checks, max once per 24 h, switchable) and
  `FirmwareWindow.cs` (install assistant; never writes firmware; download/install disabled until a full backup).
  It is **not** a rail area: it is the last page of Ajustes → Pedalera (after Ritmos), hosted by `SettingsAreaWindow`
  (`FirmwareRow`, created on first visit, status messages forwarded via `FirmwareWindow.Embed`, which hides the firmware's own title bar and moves «Buscar ahora» into the page body); the status-bar update
  button opens it through `EditorWindow.OpenFirmwareAsync` (`odd/tasks/studio-settings-firmware.md`). Every Settings
  page item has a 16 px line icon (`Icons.Small`, section titles stay text-only).
- `Studio/Tags/TagStore.cs` + `UI/Library/LibraryPanel.Tags.cs`, `TagChips.cs` (live-studio-ideas T6, S7): preset tags in the library. Predefined Clean, Crunch, Lead,
  Metal, Ambient, Favorito are stored by stable id (`clean` … `favorite`, shown via `MacText`), custom ones as `u:<name>`. ONE side index
  `AppPaths.Root/tags.json` (never inside a `.prst`; `TagStore.DefaultPath` seam, redirected for all tests in `TagStoreTests.cs`): pedal slots keyed
  by SLOT with the preset name at tagging time (name differs = stale: chip dimmed, "¿sigue siendo este preset?", menu offers confirm/drop and
  refuses new tags until then; a stale tag never answers the filter), library files keyed by full path (`LibraryPanel.LocalTagKey`; only real
  files of `LibraryEntry`, none for pedal reads or unsaved drafts). Corrupt/oversized/newer/unreadable index = empty + copy kept as `tags.json.bak`,
  a failed save is only logged. The panel gets the store from `ILibraryHost.Tags` (default `TagStore.Shared`); row menu "Etiquetas…" is a
  `HeaderMenu`, chips are at most 2 + "+N", the tag-icon button next to the search is a multi-select filter (AND, menu reopens after each pick).
- `Studio/Infrastructure/`: `ConnectionLog.cs`, `MacText.cs` + `Text/MacText.<Area>.cs` catalogs.
- UI text: `MacText.T("<Spanish>")`, Spanish -> English pair in the area catalog (layered over upstream `UiText.T`).
  Every visible string goes through it.

## Hardware learnings

- **CoreMIDI**: the three upstream fixes above; without them replies crash, sessions drop, or a pedal plugged in
  after launch is invisible.
- **Custom detection = MXE1 HELLO 0/0** (500 ms, one retry): valid -> Custom (MX42 layout, flags); timeout ->
  "Custom no detectado", native features only. Also 7/7 (8 scenes) and 6/9 (FX Lab). Upstream discards the Probe
  result, so the Mac layer (`FirmwareDetection`) decides; a NotDetected profile is never persisted (`343f755`).
- **Identity `0x2001` is four opaque bytes**: `01 00 02 00` on stock 1.7.4 and 1.8.2. Not a version; log it as a
  fingerprint only.
- **EXP at STORE** (`odd/tasks/exp-store-investigation.md`): native STORE saves LIVE; selecting the slot applies the
  physical EXP position to the assigned param (EXP1 -> VOL Volume in most presets), so readback mismatched. Fixed by
  staging EXP/tempo BASE values before STORE (`5570107`).
- **Custom 0.8.5 Scene names** (`odd/tasks/firmware-0.8.5.md` T2; upstream sources, no `Public_Protocol.zip` ships in the 0.8.5 tree we merged): MXE1 7/8 reads
  `SN01` + slot + generation + Scene count (0/4/8) + 8 name IDs (24-byte payload, CRC in the revision), 7/9 writes them (`SceneLabels.cs:12-39`); IDs 0 = letter
  only, 1-31 = the names (`SceneLabels.Words`, line 5); support = 7/8 answered (status 2 + empty = no, `SceneLabels.cs:22-27`, run from
  `Mx42Integration.Probe` only when 7/7 is universal, `Mx42Integration.cs:23-28`); writes are RAM until the preset is saved; `.gpscene` v2 carries `NameIds`
  (`Mx42PresetTransactions.cs:11-26`) and the import restores them after the preset and verifies them after the reload (`:191`, `:206`). A Universal pedal
  whose 7/8 was inconclusive refuses every bundle write (`:176`). Not verified on a real 0.8.5 pedal (T4).
- **CHAIN words normalization**: on Custom, STORE upgrades legacy Stock CHAIN metadata to MX42 VOL words 13/14.
  Gateway readback accepts it only when the expected preset has no saved CHAIN config (`90e5aaa`, merge `e05c330`,
  fixtures in `Gateway.Tests/Fixtures/`).
- **Scene bank is cleared by a plain preset write** (upstream `WritePlain`). The gateway saves
  and restores the bank around plain writes when the blocks are unchanged.
- **IR sum reads 0** in the IR inventory on the user's pedal (backups from stock 1.7.4 onward): not a content check.
- IR/SnapTone audio cannot be read back from the pedal; the full backup stores only the slot inventory.
- 1.7.4 -> 1.8.2 backups: 256 presets decode identical; diffs only in padding and volatile global records.
- Log: `~/Library/Logs/GP200 Editor/conexion.log` (gateway lines start with `gateway`).
- Data folder names are historical and kept on purpose (existing preferences, `pedal.lock`, agent socket, backups):
  `~/Library/Application Support/GP200 Replica/`, `~/Library/Logs/GP200 Editor/`, `~/Documents/GP200 Respaldos/`.
  The rename to GP200 Studio does not move them.

## MCP gateway (`Gateway/`, spec `odd/tasks/agent-gateway.md`)

- Hand-written MCP JSON-RPC over stdio; reuses `PedalDevice`, `BankPedal` -> upstream `BankService`,
  `FullBackup.WriteAllAsync`. No own MIDI. Docs: `Gateway/README.md`.
- Registered in `~/.pi/agent/mcp.json` as `gp200`: command `~/.local/share/mise/dotnet-root/dotnet`, arg
  `<repo>/app/Gateway/bin/Release/net10.0/Gp200.Gateway.dll`. Rebuild Release and restart Pi after gateway changes.
  Client tool timeout must exceed 55 s (50 s approval budget per call, `Approval.cs`).

| Tool | Pedal | Branch |
|---|---|---|
| `pedal_status`, `list_slots`, `read_slot(slot, folder?)`, `inventory`, `backup_full` | read | `feat/macos-port` |
| `read_preset(slot)` (structured preset: blocks, models, parameters, CAB user IR / AMP NAM-SnapTone slot and name, Scene summary; `inventory` also lists the 32 NAM slots when the firmware reports `NamNames`) | read (Scene part = the `read_scenes` export round trip, no file saved; no approval) | `feat/studio-ai-area` (`odd/tasks/gateway-presets-resources.md` S1, S2) |
| `write_preset(slot, prstPath)`, `undo_last_write` | write after approval | `feat/macos-port` |
| `edit_preset(slot, changes)`, `reorder_chain(slot, order?, dual?)`, `write_scene(slot, scene, changes?, name?)` (`name` = one of the 31 Scene names or `"letter"`, Custom 0.8.5 only: 0.8.4 refuses it before anything is journaled; `changes` may be omitted when only the name changes; the name travels in the .gpscene v2 bundle through the same import, and every Scene-bank transformation in `Studio/Device/SceneBanks.cs` carries `NameIds`) | write after approval | merged `d83bc37` (S8-S10); names `firmware/0.8.5` (T2) |
| `set_block_model(slot, module, model)`, `set_block_resource(slot, module, ir \| snaptone \| nam)` (change a block's model from the catalog's picker list, or put an occupied user IR / SnapTone / NAM in it: all are the block's model code; parameters go to the new model's factory defaults, assignments of the block restart, **Scenes are cleared** because the upstream bundle check ties each Scene key and mask to the block's model, undo restores everything; agent-mode group `edit`, but any Scene or assignment loss is a warning, so the dialog still shows) | write after approval | `feat/studio-ai-area` (`odd/tasks/gateway-presets-resources.md` S3, S4, S6) |
| `upload_nam(slot, file, name?)` (NAM model to NAM slot 1-32 through `Studio/Device/NamLoader` -> upstream `Mx42NamService.Upload`; the file is checked first with upstream `A2LiteModel` (A2 Lite WaveNet 48 kHz); needs `NamUpload`+`NamRecovery`+`NamNames`; cannot be undone, so always the dialog; agent-mode group `resources`) | write after approval | `feat/studio-ai-area` (`odd/tasks/gateway-presets-resources.md` S5, S6) |
| `create_scenes(slot)` | write after approval (first Scene bank, every Scene = BASE; undo removes it; agent-mode group `edit`) | `feat/gateway-create-scenes` (`odd/tasks/gateway-create-scenes.md` S2-S6) |
| `load_song(songsFile, song, slot, scenes?)` (song of a `presets/songs/*.json` spec file to a slot in one guarded write and one dialog: preset + first Scene bank + Scenes A-D from the spec's `scenes`; core in `Studio/Songs/SongLibrary.cs` over `Ai/Song/SongBuilder`; a non-empty slot always shows the overwritten name; undo restores preset and bank; agent-mode group `write`) | write after approval | `feat/studio-ai-area` (`odd/tasks/roadmap-songs-live.md` T1/S1) |
| `load_setlist(songsFile, songs, firstSlot, scenes?)` (songs to consecutive slots in one guarded multi-slot bank operation and one dialog listing every slot, song and overwritten name; per-slot preset + bank backups, readback, undo restores the range; stops and reports written/unwritten slots on a mid-way failure; song texts in dialogs sanitized by `SongText.Clean`; agent-mode group `write`, overwrites always ask) | write after approval | `feat/studio-ai-area` (`odd/tasks/roadmap-songs-live.md` T2/S2) |
| `read_scenes(slot)` | read (Custom 0.8.5: each Scene A-H also carries its `name`, `"letter"` = none; `sceneNames` says whether the firmware has them) | merged `d83bc37` (S10) |
| `live_set(changes)`, `live_revert` | live only, not saved | merged `d83bc37` (S11) |
| `read_drums`, `build_drum_pattern`, `audition_drums`, `drums_revert`, `save_drum_pattern` | read / live / write after approval | merged `b7ad0d7` (S12) |
| `rename_preset`, `swap_presets`, `move_preset` | write after approval, both slots journaled | merged `b7ad0d7` (S13) |
| `upload_ir`, `upload_snaptone` | write after approval, inventory before/after | merged `b7ad0d7` (S14) |
| `read_footswitch`, `set_footswitch`, `read_settings`, `set_setting` | read / write after approval (Custom 0.8.5: `read_footswitch` also reports `colors`, `set_footswitch` takes `{footswitch, onColor, offColor}`; 0.8.4 refuses colors with nothing sent) | merged `b7ad0d7` (S15) |
- 35 tools in total. Each batch (S1-S7, S8-S11, S12-S15) was independently verified and its defects fixed: `odd/tasks/agent-gateway-verify.md`, `-reverify.md`, `-t2-verify.md`, `-t3-verify.md`. Pi caches the tool list at connect: restart Pi (or reconnect the MCP server) after rebuilding the gateway.
- Safety model: validation before asking (file, size 44 B-64 KiB, checksum, decodes, models exist in the detected
  firmware's catalog); native macOS dialog per write (only "Aplicar" writes; 50 s budget per call = no write); pedal released
  while the user decides, slot re-read after approval (`posicion-cambiada`); journal in
  `~/Documents/GP200 Respaldos/agente/diario/<seq>-<time>-<write|undo>-<pos>/`; record-by-record readback; undo
  re-validated like a write; refusals change nothing.
- Pedal lock: `flock` on `~/Library/Application Support/GP200 Replica/pedal.lock` (+ `.owner`), held per tool call;
  app shows "Pedal en uso por un agente"; both refuse if the lock is unavailable.
- Agent mode (S16): the app serves an in-memory grant on `agent/grant.sock` (dir 0700 + socket, both owned by the
  user, `agent/grant.lock` held while serving); the gateway verifies the peer by audit token (`LOCAL_PEERTOKEN`,
  re-read after the grant, `proc_pidpath_audittoken`) and the app-host path (`Studio/Device/AgentGrantChannel.cs`).
  **Threat model: a convenience guard against accidental agent writes, not a security boundary** against a same-user
  program (it can impersonate the unsigned app or talk MIDI directly; re-verification R1/R2 accepted by the user,
  `odd/tasks/agent-gateway.md` L18).
- Not exposed: raw MIDI/SysEx, firmware flashing, FX Lab (also not as a `set_block_model` target), rename/move/clear, bank operations, NAM delete.

## ODD workflow here

- Feature documents in `odd/tasks/<feature>.md`: header, `## Specs` (S#, verbatim user quotes), `## Tasks`
  (ID, specs, route, `Risk: item N`), `## Log` (L1 = request; evidence, commits, reviews). Investigations and
  verifier reports get their own files (`*-investigation.md`, `*-verify.md`, `*-reverify.md`, `usb-audit.md`).
- Test-first: RED test per spec, then GREEN; UI behavior tested headless in `Studio.Tests`.
- Work-unit commits (Conventional Commits) on worker branches, merged into the feature branch with `merge: ...`
  commits; ODD doc updates as `docs(odd): ...`.
- Parallel writers run as detached Pi workers in worktrees under `.worktrees/<name>` (e.g. `w-gateway`,
  `w-gwedit`, `w-nav`, `w-eq`, `w-fx`) with disjoint edit surfaces.
- Risky writes (pedal writes, lock/concurrency) get an independent verifier; defects are fixed and re-verified
  (`agent-gateway-verify.md` D1-D10, `agent-gateway-reverify.md` N1-N11).
- Hardware checks happen only in user-run sessions; record results in the Log with backup folder names.

## Open items

- **Native review blocked by reviewer model config**: review `review-8885cca2bb71ae34` (`.worktrees/t6`) is stuck;
  the reliability lens reviewer is pinned to unsupported `openai-codex/gpt-5.6-sol`. Needs the user (change the
  profile or abandon) (`visual-close.md`). Worker model lives in `~/.pi/agent/subagents.json`.
- Confirm the T2/T3 gateway tools on the real pedal (needs a Pi restart to load the 33-tool list).
- Require Apple code signature for agent grants when the signed .app is packaged (Hardened Runtime, team id via the
  audit token + SecCode, startup hooks disabled); unsigned/dev builds then fall back to the dialog
  (`odd/tasks/agent-gateway-t4-reverify.md` R1/R2, `agent-gateway.md` L18).
- Song-integration tasks blocked on hardware (`../odd/tasks/song-integration.md` T3-T6, T8-T11, T17).
- Cross-platform build (Windows, macOS, Linux) requested by the user: no feature document yet.
- `.app` bundle packaging: not done; the app is run from `dotnet` builds.
- License check before sharing the port with Goaltoday (upstream is GPL-3.0; see `LICENSE`,
  `THIRD_PARTY_NOTICES.md`).
- "En vivo" rail area (`Studio/UI/Areas/Live/`, key `LiveWindow`, no Cmd+number): stage view (current/next scene,
  BASE + A-H buttons via the scene toolbar's CC80 path, section notes from a matching song spec, F11 full screen).
  Its arrow shortcuts are registered tunnel-phase in `OnLiveKey`, not in `OnNavigationKey`. Tests: `LiveViewTests`.
- Launch scripts (`app/scripts/README.md`): `run-studio.sh` builds if needed and starts `GP200 Studio` as its own
  executable with `DOTNET_ROOT` resolved (mise or system); `make-app.sh` assembles an unsigned local `app/bin/GP200 Studio.app`.
- "Historial" rail area (`Studio/History/` + `Studio/UI/Areas/History/`, key `HistoryWindow`, no Cmd+number, after
  "En vivo"): Respaldos (full backups newest first, 256 slot names, open as local document, "Restaurar en la GP-200"
  through `LibraryPanel.SendToPedalAsync` with the slot answered once by `HistorySlotAnswer`) and Diario (agent journal
  entries by sequence, "Comparar A/B" opens antes/despues as local documents with the header `AbSwitch`). Restore is a
  plain preset write, so it clears that slot's Scenes (no .gpscene restore yet). Seams: `HistoryRootForTest`,
  `HistoryStore.DefaultRoot`, `HistorySlotAnswerForTest`. Tests: `HistoryAreaTests`.
- Song drums (roadmap T8): song specs accept optional `drums: { pattern, bpm }` (stock name or 1-100; bpm 40-250,
  defaults to the song bpm), validated identically in `tools/lib/song.mjs` and `app/Ai/Song/SongBuilder.cs`
  (`ResolveDrums`, shared `tools/data/drum-patterns.json`). `load_song`/`load_setlist` apply them after verifying the
  preset(s) via the global drum settings (`GatewayTools.SongDrums.cs`, journal `antes/despues-bateria.json`), always
  with the dialog; undo restores them only if the drum stage was sent (`bateria-enviada.json` marker) and still restores presets when the drum state cannot be read; a setlist applies only the first song's drums; `drums: false` skips. The preset tempo
  and DLY Sync are not touched. Not verified on the real pedal yet.
- IR and SnapTone areas read their slots on arrival when connected and cache the last full read per connection
  (`AreaKit.SessionSlots<T>`, invalidated on reconnect, failed/partial reads and any write from those areas); icon-only
  reload button in the header; SnapTone shows its 10 slots as a list like IR (`AreaKit.SlotPane/SlotList/SlotRow`),
  the selected row is the upload target. NAM does the same with its 32 slots (`EditorWindow.Nam.cs` cache, dropped on every pedal state change in `ApplyPedalStateAsync`). Tests: `IrAreaTests`, `SnapToneAreaTests`, `NamAreaTests`.
- Audio monitor (roadmap T14): Ajustes → App → «Audio» (`Studio/Audio/AudioMonitor.cs`, owned by `EditorWindow`,
  survives language rebuilds, stops on disconnect/close). Engine: one `ffmpeg -f avfoundation` → `audiotoolbox` process
  (`FfmpegAudioMonitorEngine.cs`, channels 1-2 of "GP-200 Audio", live volume via `cvolume@mon`, latency Baja/Normal/
  Segura = 256/512/1024 frames, estimated 55-190 ms, not measured end to end). Refuses when the Mac output is the
  GP-200 (feedback). Switch never persisted (always off at start); volume/latency in `audio-monitor.json`. Tests:
  `AudioMonitorTests`.
- "Sincronizar" rail area (roadmap T12, key `SyncWindow`, after Historial, no Cmd+number): local queue in
  `AppPaths.Root/sync-queue/` (one `<id>.json` + `.payload`/`.scenes` per item; format documented at the top of
  `Studio/Sync/SyncQueue.cs`, so the gateway can append items later), `SyncPlanner` (ready / conflict / invalid /
  unchecked), `SyncRunner` (rereads, one confirmation, full backup via `SyncBackup` (FullBackup over ILibraryHost, independent of the library panel), sends in queue order;
  conflicts need "Sobrescribir igual"), `PedalSyncHost` (preset via BankService, NAM via NamLoader, IR via IrService,
  settings via DeviceSettings; MIDI calls behind `PedalSyncDevice`; IR import must confirm or the item stays queued; a failed IR/NAM/settings/preset-list read only marks that kind via `PedalSnapshot.Unreadable`). `SyncBadge` ("N cambios pendientes") sits in the header's left panel. Queue from "En
  este Mac" → "Enviar a la GP-200 al conectar…". Open items: drums/SnapTone/scene banks from the queue are listed as
  invalid (no send path yet; `SongWriter` is the app's scene-bank write, not wired to the queue); header "…" item not added. Seams: `SyncQueue.DefaultRoot`, `UseSyncQueueForTest`,
  `SyncSlotAnswerForTest`, `SyncSlotReadForTest`, `LocalActionsForTest`. Tests: `Sync*Tests`.
- "Nivelar volumen" (`odd/tasks/live-studio-ideas.md` T2, S1; UI-free core in `Studio/Leveler/`): one row per preset of a bank (library bank menu, `ILibraryHost.LevelBankAsync`,
  4 slots) or of a concert ("Conciertos" list and editor buttons `ConcertListLevel` / `ConcertLevel`, `IConcertsHost.LevelConcertAsync`, every slot of the saved file), with a
  slider, "Escuchar" (`SelectPedalSlotAsync`, never a write), optional "Medir" and "Aplicar". **Level = the preset's own volume** (`PresetDocument.Volume`, "Volumen del
  preset", 0-100, header record): it exists in every preset, is not moved by the EXP1 -> VOL template mapping and no Scene owns it; the VOL block's "Volume" is NOT used.
  Empty / unreadable / unnamable presets are skipped with the reason. `LevelSession` = the run order of the song writer: connected? not busy? -> reread each changed preset
  NOW (one changed on the pedal is left out) -> ONE confirmation ("20-A «Name»: 70 -> 64") -> full backup (`SyncBackup`) -> one guarded write per preset and a readback
  (`SongReadback.SameContent` + the level) -> journal `AppPaths.Root/leveler-journal/*.json` -> "Deshacer nivelado" = the same run with the journal's previous levels (only slots
  still holding the written level). Production write (`UsbLevelDevice`): Custom with Scenes = upstream `Mx42PresetTransactions` export + `LevelEdit.WithLevel(bundle)` + import
  (Scenes, words and names stay: a plain `ReplaceManyAsync` on MX42 clears the Scene bank), else `BankService` plain write. "Medir" = `UsbLevelMeter` over `UsbAudioMeter`
  (4 s, PEAK of the USB audio, not a loudness; the audio monitor itself only routes audio); "Sugerir niveles" scales the ORIGINAL level by the dB gap to the quietest (or
  loudest) measured preset, assuming amplitude proportional to the level (approximate; writes nothing). Host glue `UI/Library/EditorWindow.Leveler.cs` (`LevelHost`, seams
  `LevelHostForTest`, `LevelShowForTest`). Tests: `LevelerSessionTests`, `LevelerEditTests`, `LevelerDialogTests`, `LevelerWindowTests`, `ConcertsAreaLevelTests`, `LibraryPanelTests`.
  Not verified on a real pedal.
- Practice mode (roadmap T9) inside "En vivo": `Studio/Practice/` (PracticePlan, PracticeTiming, PracticeSession with
  `IPracticeClock`/`IPracticeDrums`/`IPracticeScenes`, PracticeSongLookup) + `LiveStageView.Practice.cs`. Sections from
  the spec's optional `sections: [{label, scene, bars}]` and `meter: "N/4"` (read-only here, not validated by tools/ or
  SongBuilder yet), otherwise one 8-bar section per scene; 1-bar count-in with the pedal drums (`LiveDrums` over
  DrumLive/DeviceSettings), scene recall per section boundary, loop, stop returns to BASE. Not verified on the pedal.
  Tests: `PracticeTests`.
- Drum library (roadmap T11): `presets/drums/*.json` (format in `presets/drums/README.md`, same fields as
  `build_drum_pattern`), validated by `tools/lib/drums.mjs` and `app/Ai/Drums/DrumLibrary.cs` (contract
  `fixtures/ai/drums.json`); `node tools/suggest-drums.mjs` writes AI drafts to `presets/drums/ai/`. Gateway:
  `list_drum_library` (read-only, `GatewayTools.DrumLibrary.cs`) and optional `drumsFile` for build/audition/save drum
  tools (default folder `presets/drums` is relative to the gateway's working directory; pass `folder` otherwise).
- EXP assignments (`odd/tasks/live-studio-ideas.md` S6): right-click the preset name in the header or Cmd+Shift+E
  (`UI/EditorWindow.Expression.cs`) opens `UI/Expression/ExpressionWindow`: EXP 1 Mode A, Mode B and EXP 2 (3 targets each), block +
  parameter (or none), min/max within `ParameterInfo.Bounds` or the Switch/Menu options. UI-free logic in
  `Device/ExpressionAssignments.cs` (upstream `PresetDocument.SetDestination` / `SetExpression`, checks like `PatchSettingsWindow`).
  "Aplicar" sends ONE change through `Edit` (live: queued by `LiveEditing`; local: undo step + unsaved mark); offline edits the local preset.
