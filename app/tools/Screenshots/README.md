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
- `area-editor-compacto.png`: the editor in a short 1440x700 window (the window's 760 px minimum is lifted for this one
  capture), where the rail moves what does not fit into the "…" button (`odd/tasks/studio-rail-overflow.md` S1).
- `settings-<page>.png` for every enabled row of the Ajustes navigation (`settings-general`, `settings-firmware`, ...).

Both lists come from the app itself (the rail buttons and the `SettingsNav` rows), so a new or moved area or page is
captured on the next run; the key is the Spanish label without accents, lower case, `-` between words. Existing files
are overwritten; delete the ones that no longer exist.

## How it stays offline

- Avalonia.Headless with real Skia drawing (`UseSkia()`, `UseHeadlessDrawing = false`), 1440x900 window (the compact
  capture uses 1440x700), Spanish UI, the app's own dark theme.
- The editor is created without auto-connect: no MIDI, no pedal. Ajustes is the real view over a fake connected host
  (fixed default settings), so its device pages show data instead of the "read the pedal" empty state; its header chip
  therefore says "GP-200 conectada" while the main header says "desconectada".
- No network: the update check and the firmware assistant use stubs.
- `HOME` (and the XDG folders) point to a temp folder that is deleted at the end, so the user's preferences, backups,
  connection log, pedal lock and agent journal are never read or written.

## Checks

For each PNG the tool prints size, bytes, distinct colors and the luma standard deviation, and exits 1 if any image
is flat (fewer than 51 colors or a deviation of 1 or less) or if no frame is produced.

The project is named `Gp200.Studio.Tests` because Studio only grants `InternalsVisibleTo` to that name and to the
gateway assemblies (`Studio/Properties/AssemblyInfo.cs`); the editor's offline hooks (`UpdateCheckerForTest`,
`AreaFactoryForTest`, `ConnectionLog.Path`, ...) are internal. It is not a test project and is not run by
`dotnet test Studio.Tests`.
