# Firmware install assistant and update notices

Mac editor feature (branch `feat/macos-port`): guide the Goaltoday Custom firmware install from the app and
notify when a new Custom firmware or a new editor version is published. New code lives in `Mac/Updates/**`.

## Specs

- **S1** (L1) "usar esta App para instalar el firmaré custom": a Firmware area opens an assistant that walks the
  official procedure: state, backup, stock Valeton BIN, download and open the Goaltoday HTML patcher, install with
  the official Valeton software, mark the installed version.
- **S2** The app never writes firmware itself: the update protocol is Valeton's and untested here, so a mistake
  could brick the pedal. Flashing stays with the official Valeton software; the assistant says so.
- **S3** The download and install steps stay disabled until a full backup was made in the assistant or the user
  states they already have one.
- **S4** (L1) "notificar cuando exista un nuevo firmaré": the app checks
  `github.com/Goaltoday/GP-200-FIRMWARE-MODS` (root files named `GP200_Custom_<version>[_R<n>].html`) and reports a
  version newer than the installed one (default: Custom 0.8.4 R1, the one this port targets).
- **S5** (L1) "o una nueva versión del app": the app checks the releases of
  `github.com/Goaltoday/GP200_Custom_Editor` (drafts and pre-releases ignored) and reports a release newer than the
  upstream version this port is built on (0.8.4).
- **S6** Checks run at launch at most once every 24 h (plus "Buscar ahora"), never block the UI, and fail silently
  except for a status line. A new version shows a status-bar button and one macOS notification per version.
- **S7** All visible text goes through `MacText.T` (ES/EN).

## Tasks

- T1 S4-S6: feed parsing, version comparison, checker with state, throttle and notifications. Route: inline.
- T2 S1-S3, S7: Firmware assistant window and rail entry, status-bar banner. Route: inline.

## Log

- **L1** (user, 2026-12-28): "Aprovechemos también para usar esta App para instalar el firmaré custom y notificar
  cuando exista un nuevo firmaré o una nueva versión del app"
- **L2** Research: the Custom BIN is produced by the user in the browser from a stock Valeton 1.8.0/1.8.2 BIN with
  Goaltoday's HTML patcher (no prebuilt BINs, no GitHub releases for firmware; version = HTML file name). It is
  installed like an official update: firmware update mode (USB connected, power off, hold the two upper middle
  footswitches + PARA, power on) and the official Valeton GP-200 software, or option > firmware update with a stock
  patch selected. The editor has GitHub releases (0.8.1, 0.8.2, 0.8.4). The pedal does not report its firmware
  version over MIDI; the app only knows whether the Custom (MX42) profile answers.
- **L3** Decision (agent, safety): no direct flashing (S2). Workers unavailable (gentle-ai-worker pinned to an
  unsupported model), so the work runs inline.
