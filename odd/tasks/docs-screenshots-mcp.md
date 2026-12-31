# Docs: screenshots of every section, MCP documentation

Branch `feat/studio-ai-area`.

## Specs

- **S1** (L1) "agregamos las capturas de pantallas de todas las secciones para la documentacion y para el readme":
  a reproducible screenshot generator (no clicks on the user's screen, no MIDI, no pedal: fake/offline data) renders
  GP200 Studio offscreen and writes one PNG per rail area and per Settings page to `docs/screenshots/` (stable file
  names, e.g. `area-<key>.png`, `settings-<page>.png`, fixed window size, Spanish UI). Command documented.
- **S2** The screenshots appear in the documentation: root `README.md` (a short gallery of the main ones) and
  `app/README.md` (all sections, each with a one-line caption).
- **S3** (L1) "tambien documentamos lo del mcp": `docs/mcp.md` explains the GP-200 MCP gateway for users: what it is,
  build and register it (Pi `~/.pi/agent/mcp.json` and generic MCP clients), the tools (read vs write, 28 tools incl.
  `create_scenes`), safety model (backup, journal, macOS approval dialog, readback, undo, app/gateway pedal lock,
  agent mode grant groups and how to enable it, DOTNET_ROOT note for launching the app), typical workflows (read a
  slot, write a preset, create and edit scenes, undo), troubleshooting. Root `README.md` gets an "MCP gateway" section
  linking to it and to `app/Gateway/README.md` (technical reference).

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1 | gentle-ai-worker (screenshot tool) | done | docs: screenshots |
| T2 | S3 | gentle-ai-worker (MCP docs) | done | docs: MCP gateway guide |
| T3 | S2 | parent, after studio-settings-firmware T1: run the tool, add images to the READMEs | done | docs: screenshots |

## Log

- **L1** (user, 2026-12-30): "agregamos las capturas de pantallas de todas las secciones para la documentacion y para el readme y tambien documentamos lo del mcp"
- **L2** (parent): AGENTS.md forbids clicking or typing on the user's screen, so captures are rendered offscreen
  (Avalonia headless with Skia drawing) instead of grabbing the live window.
- **L3** (T1/T3): `app/tools/Screenshots` (Avalonia headless + Skia, temp HOME, autoConnect off, stubbed update checks;
  own assembly `Gp200.Screenshots` with `InternalsVisibleTo` in Studio). Run exit 0: 19 PNG (10 rail areas, 9 Settings
  pages; `area-ajustes.png` dropped as identical to `settings-general.png`), every PNG checked non-flat (colors 810-3533,
  luma stddev 17-33). `app/README.md` is Goaltoday's upstream README, so the full gallery is `docs/screenshots/README.md`
  and the root README gets a short gallery. Known: Settings captures show "GP-200 conectada" (fake host) in the
  Settings chip while the main header says "desconectada".
