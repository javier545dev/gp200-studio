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
| T1 | S1 S3 S4 | Toolchain (.NET 10 via mise) + `Gp200.Core` library linking upstream non-WPF sources, building on macOS; test project | inline | 870c17d |
| T2 | S1 S3 S5 | MIDI backend seam: CoreMIDI implementation of the `ReadOnlyMidi` low-level layer; `gp200-cli` (list ports, identity, read active preset) for hardware smoke tests | inline/worker | 78f2c1d (hardware check pending, S5) |
| T3 | S3 | Native: CMake for macOS (clang), `libr8brain-gp200.dylib` + `GP200ConversionWorker`, platform-aware loading | worker | a36fe10 |
| T4 | S1 S2 S3 | `Mac/Gp200.Mac.csproj` (Avalonia 11) + translated shell: Program/App, EditorWindow, EditorWorkspace, ModernWorkspace (+styles), WorkspaceControls, RotaryKnob, EffectArtwork, EqGraph, ChainControls, ChainDragFeedback, SceneToolbar, UiDialogs, CompactDialogs, ParallelChainRibbon; headless smoke tests | worker | |
| T5 | S2 S3 | Remaining windows: scenes toolbar + footswitch settings, chain FX, NAM/SnapTone, IR, drum grid, settings, dialogs | worker | |
| T6 | S3 S5 | `.app` bundle script, macOS README, hardware checklist | inline | |

## Log

- **L1** (user, original request): "no no queremos rehacer todo, vamos por la portabilidad a macos"
- **L2** (user, goal, earlier): "aja pero para nosotros tener ese panel custom que ellos usan"
- **L3** (evidence, 2026-12-19): upstream is WPF `net10.0-windows`, UI code-behind only (0 XAML). Source bytes: UI 261 KB (25/27 files use WPF), Services 149 KB (2 WPF files), Model 98 KB (0), Transport 51 KB (only `ReadOnlyMidi.cs` P/Invokes `winmm.dll`), Infrastructure 19 KB (2). Native CMake hard-requires MSVC/Win64. No upstream tests.
- **L4** (decision): shared sources are linked by glob from their upstream paths into new projects instead of moved, to keep upstream merges clean. Delivery strategy: feature-branch-chain (no human available for the ask-on-risk question).
- **L5** (user): "porque lo metiste en otro directorio teniendo todo en este espacio" -> moved the fork to `gp-200-presets/editor-macos/` as a nested repo (own `.git` for upstream merges), ignored by the presets repo.
- **L6** (T1 evidence): `Core/Gp200.Core.csproj` (net10.0) links Model/Transport/Services/Infrastructure + `Editor/Data`; seams extracted verbatim from UI files: `AppPreferences` (HelpWindow.cs), `LibraryEntry` (EditorWindow.cs), `ChainFx` (ChainFxWindow.cs), `UiDialogs` (UiText.cs -> UI/UiDialogs.cs). `dotnet build Core` OK 0 warnings; `dotnet test Core.Tests` 6/6; WPF `dotnet build Editor -p:EnableWindowsTargeting=true --source nuget.org` OK (root NuGet.Config clears sources, pristine upstream fails identically without `--source`).
- **L7** (T4/T5 decision, from read-only WPF inventory): strategy A — compile the same upstream UI files against Avalonia 11 through a compatibility shim (global usings/aliases/adapters for System.Windows.* names), rewriting only what has no equivalent: custom drawing (`EqGraph`, `RotaryKnob`, `ChainDragFeedback` OnRender/StreamGeometry/FormattedText/VisualBrush), `EffectArtwork` imaging, the embedded WPF `ResourceDictionary` XAML in `ModernWorkspace.cs:96`, `RenderTargetBitmap` snapshots (IrImport, Settings, SnapToneImport, PatchSettings), sync->async seams (ShowDialog, Microsoft.Win32 file/folder dialogs -> StorageProvider, DragDrop.DoDragDrop), Preview*/CaptureMouse -> pointer events, Visibility -> IsVisible, Dispatcher/DispatcherTimer. No DependencyProperty/INotifyPropertyChanged/ObservableCollection in UI. App data paths use Environment.SpecialFolder (portable; land under ~/Library and ~/Documents on macOS). Inventory counts were partial (truncated searches): T4 starts with a full per-file compile-error census against the shim.
- **L7** (T3 blocker, decision): AppleClang rejects `Native/vendor/r8brain/r8bbase.h:402` (inner `template<class T>` shadows class template `T`; MSVC accepts). Minimal vendor patch: rename inner param to `Tp` (3 lines, commented). Same fix as upstream r8brain later releases. `clang++ -fsyntax-only` OK for both r8brain headers. Vendor edits allowed only for such compiler-compat fixes, each logged here.
- **L8** (T2 evidence, 78f2c1d): CoreMidiBackend + SysExReassembler; Core.Tests 11/11 in an isolated worktree (T3 files excluded); `gp200-cli` no-arg/unknown exit 2 usage, `ports` exit 0 (no ports on this Mac), `identity` exit 1 "No main GP-200 MIDI input port found. Available ports: ". WPF build OK (worker). Pending S5: real pedal.
- **L9** (T3 evidence, a36fe10): `scripts/build-native-macos.sh` -> `artifacts/native-macos/` libr8brain-gp200.dylib + GP200ConversionWorker, both Mach-O arm64; worker no-args exit 2 "Usage: GP200ConversionWorker request.json"; Core.Tests 12/12 incl. NativeResamplerTests (not skipped); WPF build OK. Only vendor change: L7. Pending: real NAM conversion (needs a .nam file) and packaging into Data/ + Converter/ (T6).
- **L10** (T4 decision, evidence): UI inventory over 31 files / 270,760 bytes / 3,669 lines: ControlTemplate 49 (ModernWorkspace 47, built with FrameworkElementFactory), WPF XAML styles parsed at runtime via `XamlReader.Parse(ModernStyles)` (ModernWorkspace.cs:89), Style/Setter/Trigger 31 (EditorWindow 26), sync `ShowDialog` 19 in 11 files, Win32 file dialogs 13 in 9 files, OnRender/DrawingContext 12 in 4 files, DragDrop 9, CaptureMouse 11, Preview* events 18, DockPanel 34, WrapPanel 22, Brushes 73, `UiDialogs.Show` 32 (sync result). A compile-the-same-files shim (strategy A) cannot cover templates, triggers, WPF XAML styles or sync dialogs, so it would edit most upstream UI lines anyway. Decision: strategy B — translated copies in `Mac/UI/*.cs`, same file names, class names and structure as upstream, each starting with `// Ported from Editor/Source/UI/<File>.cs @ aac84f9` so upstream UI diffs can be replayed file by file; upstream UI files stay untouched; Core (Model/Transport/Services/Infrastructure, 55% of code) stays shared. Sync dialogs become async in the Mac copies only. `Microsoft.Win32` usings in AppPreferences/LibraryEntry/AppPaths are unused (no Registry/dialog/Process use).
- **L11** (research, 2026-12-19): upstream issue Goaltoday/GP200_Custom_Editor#4 "macOS support (Apple Silicon / ARM64)" closed by Goaltoday 2026-12-13: "Sorry I don't have a Mac to test. You can try https://rudywidmer.github.io/GP200-Studio/". GP200 Studio (rudywidmer/GP200-Studio, web app, Chrome/Edge Web MIDI SysEx, v0.70.4 updated 2026-12-19, no license file) has a Custom-firmware mode built on Goaltoday catalog: scenes (read, Base and scene-owned settings editable since v0.48, .gpscene write v0.44), Dual Chain view + live pan A/B (fw 0.8), Custom write engine (v0.70.2), drums (fw 0.8.1), User IR names, NAM inventory read, AI preset generation. Tested by its author on Jesús Serra's and Rudy's pedals. Impact: may cover the macOS need without this port; pending user decision.
- **L12** (user decision, 2026-12-26): "el goaltoday es el camino tiene todo lo que necesitamos". Context: docs/firmware-comparison.md (presets repo) compared Goaltoday Custom 0.8.4, GP-Snap 1.0.0, GP Forge v21, gp200-patcher, tap-tempo-global and the English patch. Goaltoday is the target firmware. Upstream editor is now 0.8.4 (5 commits after aac84f9: 0.8.2 support, parametric EQ detection, 0.8.4, SceneToolbar); this port is still based on 0.8.1.
