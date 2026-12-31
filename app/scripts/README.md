# app/scripts

Local helpers for GP200 Studio (macOS). Nothing here signs, notarizes or publishes anything.

| Script | What |
|---|---|
| `run-studio.sh` | Builds Studio when its sources are newer than the build (or it is missing) and starts `Studio/bin/Debug/net10.0/GP200 Studio` as its own detached process (`nohup`, own log, no terminal needed). |
| `make-app.sh` | Assembles an unsigned `app/bin/GP200 Studio.app` (git-ignored) for double-clicking from Finder. It does not start the app. |
| `studio-common.sh` | Shared helpers (resolve `DOTNET_ROOT`, "needs build?", build); sourced by the two above. |
| `build-native-macos.sh`, `build-native.ps1`, `build-app.ps1` | Existing native/Windows build scripts. |

## DOTNET_ROOT

The apphost `GP200 Studio` finds the .NET runtime through `DOTNET_ROOT`, and a shell started by Finder or an agent often
has none. Both scripts resolve it in this order: `DOTNET_ROOT` when it already holds `dotnet`, the mise install of this
repo (`mise where dotnet`, 10.0.405 from `mise.toml`), the `dotnet` on `PATH` (symlinks followed), then
`/usr/local/share/dotnet` and `/opt/homebrew/opt/dotnet/libexec`.

## run-studio.sh

```sh
app/scripts/run-studio.sh              # build if needed, then start
app/scripts/run-studio.sh --no-build   # start the existing build
app/scripts/run-studio.sh --build      # always build first
app/scripts/run-studio.sh --dry-run    # print DOTNET_ROOT, apphost, whether it would build; start nothing
CONFIG=Release app/scripts/run-studio.sh
```

Output goes to `~/Library/Logs/GP200 Editor/studio-launcher.log`. Starting the app does not open MIDI until you press
Conectar, but only run it when you want a session with the pedal (close the MCP gateway first: they share one pedal lock).

## make-app.sh

```sh
app/scripts/make-app.sh                 # build if needed, assemble app/bin/GP200 Studio.app
app/scripts/make-app.sh --replace       # rebuild an existing bundle (otherwise it refuses)
app/scripts/make-app.sh --icon art.icns # CFBundleIconFile (default: first .icns in Studio/Assets, Studio/Resources, ../design/app-logo)
app/scripts/make-app.sh --out <dir>     # put the bundle elsewhere
```

Layout: `Contents/Info.plist`, `Contents/MacOS/GP200 Studio` (a shell launcher that sets `DOTNET_ROOT` and `exec`s the
apphost), `Contents/Resources/app/` (a copy of the build output) and the icon when there is one. The launcher tries
`GP200_DOTNET_ROOT`, `DOTNET_ROOT`, the folder found while assembling, the mise installs, then the system install, so the
bundle starts from Finder without a shell profile.

Limits: unsigned (build it on the Mac that runs it; a copy sent elsewhere is quarantined by Gatekeeper), it needs the .NET
runtime installed on that Mac (it is not self-contained), and it is a copy: rerun with `--replace` after changing the code.
Today no `.icns` exists in the repo, so the bundle has the generic icon.
