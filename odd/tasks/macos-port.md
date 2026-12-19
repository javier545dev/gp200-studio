# macOS port of GP200 Custom Editor

Fork of Goaltoday/GP200_Custom_Editor (upstream `aac84f9`, 0.8.1) ported to macOS (Apple Silicon) without rewriting it.
Branch `feat/macos-port` from local `develop`; `upstream` remote = Goaltoday. Workers read until `## Log`.

## Specs

- **S1** Port, do not rewrite: "no no queremos rehacer todo, vamos por la portabilidad a macos". Reuse upstream C# (Model, Services, Transport, Infrastructure) and C++ (Native) as-is wherever it does not depend on Windows; upstream source files stay in place and change only where a platform seam is required, so future upstream releases can be merged.
- **S2** Goal: "para nosotros tener ese panel custom que ellos usan" on macOS, i.e. the upstream feature list:
  - "Live effect editing, parameters, bypass, insert-based block ordering, Undo/Redo and double-click reset."
  - "Preset library, Save and Save As, import/export, backup and verified device readback."
  - "Manage signal chain."
  - "Scenes A–D, BASE, recall/capture, pending changes and supported footswitch assignments."
  - "Native NAM loading to 32 stored slots, maximum one selected NAM block per preset, including bypassed blocks."
  - "NAM→CLO SnapTone conversion with Tone Match, optional corrective IR and Convert only."
  - "IR loading."
  - Upstream exclusion kept: "Firmware updates and factory reset are excluded".
- **S3** Runs natively on macOS arm64: MIDI through CoreMIDI instead of `winmm.dll`; native helpers (`r8brain-gp200`, `GP200ConversionWorker`) built for macOS with CMake; UI with Avalonia (closest API to WPF).
- **S4** The Windows build keeps working: the WPF project still builds from the same shared sources.
- **S5** Every device-facing phase is checked against the user's real GP-200; nothing is reported as working on hardware without that check.

## Tasks

| ID | Specs | Task | Route | Commit |
| --- | --- | --- | --- | --- |
| T1 | S1 S3 S4 | Toolchain (.NET 10 via mise) + `Gp200.Core` library linking upstream non-WPF sources, building on macOS; test project | inline | done (this commit) |
| T2 | S1 S3 S5 | MIDI backend seam: CoreMIDI implementation of the `ReadOnlyMidi` low-level layer; `gp200-cli` (list ports, identity, read active preset) for hardware smoke tests | inline/worker | |
| T3 | S3 | Native: CMake for macOS (clang), `libr8brain-gp200.dylib` + `GP200ConversionWorker`, platform-aware loading | worker | |
| T4 | S2 S3 | Avalonia app shell: main window, preset library, editor workspace, effect editing | worker | |
| T5 | S2 S3 | Remaining windows: scenes toolbar + footswitch settings, chain FX, NAM/SnapTone, IR, drum grid, settings, dialogs | worker | |
| T6 | S3 S5 | `.app` bundle script, macOS README, hardware checklist | inline | |

## Log

- **L1** (user, original request): "no no queremos rehacer todo, vamos por la portabilidad a macos"
- **L2** (user, goal, earlier): "aja pero para nosotros tener ese panel custom que ellos usan"
- **L3** (evidence, 2026-12-19): upstream is WPF `net10.0-windows`, UI code-behind only (0 XAML). Source bytes: UI 261 KB (25/27 files use WPF), Services 149 KB (2 WPF files), Model 98 KB (0), Transport 51 KB (only `ReadOnlyMidi.cs` P/Invokes `winmm.dll`), Infrastructure 19 KB (2). Native CMake hard-requires MSVC/Win64. No upstream tests.
- **L4** (decision): shared sources are linked by glob from their upstream paths into new projects instead of moved, to keep upstream merges clean. Delivery strategy: feature-branch-chain (no human available for the ask-on-risk question).
- **L5** (user): "porque lo metiste en otro directorio teniendo todo en este espacio" -> moved the fork to `gp-200-presets/editor-macos/` as a nested repo (own `.git` for upstream merges), ignored by the presets repo.
- **L6** (T1 evidence): `Core/Gp200.Core.csproj` (net10.0) links Model/Transport/Services/Infrastructure + `Editor/Data`; seams extracted verbatim from UI files: `AppPreferences` (HelpWindow.cs), `LibraryEntry` (EditorWindow.cs), `ChainFx` (ChainFxWindow.cs), `UiDialogs` (UiText.cs -> UI/UiDialogs.cs). `dotnet build Core` OK 0 warnings; `dotnet test Core.Tests` 6/6; WPF `dotnet build Editor -p:EnableWindowsTargeting=true --source nuget.org` OK (root NuGet.Config clears sources, pristine upstream fails identically without `--source`).
