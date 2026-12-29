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
- **S8** (L5) "debería haber una opción para desactivar y activar esa función": the Firmware window has a switch
  "Buscar versiones nuevas automáticamente (firmware y app)", on by default and remembered; off = no launch request
  and the status-bar button hidden; on = checks right away. "Buscar ahora" always works.
- **S7** All visible text goes through `MacText.T` (ES/EN).

## Tasks

- T1 S4-S6: feed parsing, version comparison, checker with state, throttle and notifications. Route: inline. Commit 847b9f2.
- T2 S1-S3, S7: Firmware assistant window and rail entry, status-bar banner. Route: inline. Commit 146f8a7.

- T3 S8: automatic-check switch. Route: inline.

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
- **L4** (T1 847b9f2, T2 146f8a7): `Mac/Updates/UpdateFeed.cs` (feed parsing, `UpdateChecker` with state in
  `AppPaths.Root/updates.json`, 24 h throttle, notified-once per version) and `Mac/Updates/FirmwareWindow.cs`
  (5 steps; download/install/mark locked until a backup is made in the window or declared; patcher saved to
  `~/Documents/GP200 Firmware/Custom x.y.z/` only if the page is HTML, opened in Chrome with default-browser
  fallback; Valeton app detected in /Applications or its page opened). Rail entry "Firmware", status-bar button and
  one macOS notification per new version; launch check only in the real app (autoConnect). RED: both test files
  failed to compile before the types existed (T2 tests and code were written in one step, then built). Tests:
  UpdateFeedTests 6, FirmwareWindowTests 5, shell banner 1; Mac 81/81, Ai 61/61, Core 12/12, 0 warnings. Live probe
  against GitHub (temporary test, not committed): latest firmware Custom 0.8.4 R1 and editor 0.8.4, so no notice
  today; the 8.8 MB patcher downloads and is HTML. Not verified: the window on screen (the display was off:
  Avalonia RenderTimer -6661 at launch, unrelated to this change), the Valeton app detection on a machine with it,
  and the whole install on hardware.
- **L5** (user, 2026-12-28): "Ok ahora también debería haber una opción para desactivar y activar esa función"
- **L6** (T3 06f9b69): UpdateChecker.AutoCheck persisted in updates.json (default true); off skips launch checks without network, hides the banner; on forces a check. RED: 3 tests failed to compile (missing AutoCheck, AutoCheckChanged, ApplyAutoCheck). Mac 84/84, Ai 61/61, Core 12/12, 0 warnings. Window not seen on screen.
