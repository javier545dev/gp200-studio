# Documentation screenshots

Renders GP200 Studio offscreen and writes one PNG per rail area and per Settings page
(`odd/tasks/docs-screenshots-mcp.md` S1).

```sh
cd app && dotnet run --project tools/Screenshots -- ../docs/screenshots            # Spanish UI (default)
cd app && dotnet run --project tools/Screenshots -- /tmp/shots-en --lang en      # English UI
```

Optional: `--preset <file.prst>` (default `presets/the-1975/01-Chocolate.prst`, found by walking up from the working
directory).

## Output

- `area-<key>.png` for every rail entry (`area-editor`, `area-nam`, `area-ir`, `area-snaptone`, `area-fx-lab`,
  `area-footswitch`, `area-bateria`, `area-efectos`, `area-ia`, `area-perfil`, `area-ajustes`).
- `area-historial-diario.png`: the History area on its Diario (journal) tab, next to `area-historial.png` (Respaldos).
- `area-editor-compacto.png`: the editor in a short 1440x700 window (the window's 760 px minimum is lifted for this one
  capture), where the rail moves what does not fit into the "…" button (`odd/tasks/studio-rail-overflow.md` S1).
- `settings-<page>.png` for every enabled row of the Ajustes navigation (`settings-general`, `settings-firmware`, ...).

The block, inspector and effect-list pictures (`odd/tasks/studio-effect-artwork.md` S4) come from this tool's own build output
(`Data/OfficialImages` next to `Gp200.Screenshots.dll`, copied from `Editor/Data` by the Core project); the tool refuses to run when that
folder is missing, and its own-images-folder preference lives in the sandbox.

Both lists come from the app itself (the rail buttons and the `SettingsNav` rows), so a new or moved area or page is
captured on the next run; the key is the Spanish label without accents, lower case, `-` between words. Existing files
are overwritten; delete the ones that no longer exist.

## How it stays offline and private

- Avalonia.Headless with real Skia drawing (`UseSkia()`, `UseHeadlessDrawing = false`), 1440x900 window (the compact
  capture uses 1440x700), the app's own dark theme.
- The editor is created without auto-connect: no MIDI, no pedal. Ajustes is the real view over a fake connected host
  (fixed default settings, Global EQ switched on), so its device pages show data instead of the "read the pedal" empty
  state; its header chip therefore says "GP-200 conectada" while the main header says "desconectada".
- No network: the update check and the firmware assistant use stubs; the AI area never reads an API key.
- **Sandbox**: the tool runs itself a second time inside `/tmp/gp200-demo` (deleted at the end) with `HOME`,
  `CFFIXED_USER_HOME` and the XDG folders pointing there. This matters: .NET resolves Documents and Application Support
  from the real home once at process start, so setting `HOME` from inside the running process does **not** redirect them
  (older versions of this tool read and showed the user's real `~/Documents/GP200 Respaldos` and SnapTone library path).
  On top of that every seam is set explicitly: `HistoryStore.DefaultRoot`, `SyncQueue.DefaultRoot`,
  `SceneBadgeFile.DefaultPath`, `RailLayoutStore.DefaultPath`, `PedalLock.DefaultPath`, `AgentMode.DefaultJournal`,
  `ConnectionLog.Path`, the audio preferences and the update cache. The child refuses to start (exit 2) if the app data
  folder, Documents or the home folder are not inside the sandbox.
- **Privacy guard**: before each PNG is written, the text of the whole window (TextBlocks, TextBoxes, button contents,
  tooltips, automation names) is checked for the real home path and the real user name; a match prints
  `error: <file>: ... not written`, marks the image `LEAK` and the run exits 1.

## Demo data (`Demo.cs`)

Built from `presets/the-1975` and `presets/songs/the-1975.json`, the same on every run:

- **Editor**: `01-Chocolate` with its song spec (scene names, per-scene table). The tool waits for the spec lookup, which
  runs off the UI thread, before capturing.
- **En vivo**: the editor's own live state (song, caption, notes) with scene A playing, so Now = A Dry rhythm and
  Next = B Lead line (a fake `ILiveHost`; no pedal, no practice panel).
- **Historial**: four full backups (app, agent, before-firmware, older app; the newest selected with its slot list) and
  three journal entries with before/after presets (`area-historial-diario.png`).
- **Sincronizar**: three queued changes (a preset for 02-A, an IR from an agent, Global EQ on), unchecked because there
  is no pedal. They are removed again after the capture so the "pending changes" badge shows only there.
- **IA**: song "Chocolate - The 1975" and a finished draft (the repository's own Chocolate spec, shown as a model would
  return it; its saved-to path is the display string `~/Documents/GP200 AI drafts/...`, no file exists).

## Checks

For each PNG the tool prints size, bytes, distinct colors and the luma standard deviation, and exits 1 if any image
is flat (fewer than 51 colors or a deviation of 1 or less) or if no frame is produced.

The assembly is named `Gp200.Screenshots`, which Studio grants `InternalsVisibleTo` (`Studio/Properties/AssemblyInfo.cs`); the
editor's offline hooks (`UpdateCheckerForTest`, `AreaFactoryForTest`, `ConnectionLog.Path`, ...) are internal. It is not a
test project and is not run by `dotnet test Studio.Tests`.
