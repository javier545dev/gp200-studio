# Studio: Firmware inside Settings, icons in the Settings menu

Branch `feat/studio-ai-area` (UI polish continues there).

## Specs

- **S1** (L1) "lo del firmware lo metemos en settings tambien": the "Firmware" rail item leaves the area rail; the same
  firmware assistant (`FirmwareArea`, `app/Studio/Updates/FirmwareWindow.cs`) opens as a page of Ajustes, in the
  «Pedalera» section, as its last item (after Ritmos). Behavior unchanged (it only guides; never writes firmware,
  app/odd/tasks/firmware-updates.md S2). Every entry point that opened the Firmware area (rail, menus, banners,
  restart/profile flows) now opens Ajustes on the Firmware page.
- **S2** (L1) "dentro de setting a cada apartado le ponemos un icono": every Settings menu item (General, EXP /
  Footswitch externo, EQ global, MIDI, Lista MIDI, Ritmos, Firmware, Idioma, Agentes) shows a line icon before its label,
  same style as the rail icons (`Icons`, smaller size, e.g. 16 px), aligned; section titles stay text-only.
- **S3** Strings via `MacText.T`; tests updated (rail lists, settings nav indexes, Cmd+number shortcuts stay coherent).

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S3 | gentle-ai-worker | implemented, not committed | |

## Log

- **L1** (user, 2026-12-30): "lo del firmware lo metemos en settings tambien, dentro de setting a cada apartado le ponemos un icono"
- **L2** (parent decision): Firmware goes in the «Pedalera» section, after Ritmos (it is about the pedal).
- **L3** (T1, implementation, 2026-12-30): Firmware left the rail (`Areas` in `EditorWindow.cs`, `FirmwareArea` removed) and is
  `SettingsAreaWindow` row/page 7 (`FirmwareRow`), last of «Pedalera»; «App» title is row 8, Idioma 9, Agentes 10
  (`AgentsRow` follows `Language`). The same `FirmwareWindow` is built lazily on first visit (it checks releases when
  created), kept across page rebuilds and rebuilt after a language change; `FirmwareWindow.Embed` hides its own status bar and
  forwards its messages to the Settings one (behavior and safety rules untouched: it still only guides, never writes
  firmware). The status-bar update button calls `EditorWindow.OpenFirmwareAsync` (Ajustes → Firmware, also when Ajustes is
  already open); no other entry point referenced the old area (grep `FirmwareArea`/`OpenFirmware`: rail, `CreateArea`, update
  button only). Every Settings page item = 16 px line icon (`Icons.Small`; new `Eq`, `Midi`, `MidiList`, `Language`, `Agent`; reused
  `Settings`, `Footswitch`, `Drums`, `Firmware`) + label, titles text-only, accessible name = label.
  **Decision to confirm**: Cmd+number follows the rail order, so Cmd+9 (was Firmware) is now IA; Perfil/Ajustes have no number.
  - RED (before implementing, `dotnet test Studio.Tests`): Failed 19, Passed 522, Total 541 (rail list still had Firmware,
    nav without Firmware/icons, update button not redirecting, Cmd+9 order, agents nav labels); new tests in
    `SettingsAreaTests`, `SettingsFirmwareTests`, updated `EffectsAreaTests`, `ShellLayoutTests`, `AiAreaTests`,
    `AreaNavigationTests`, `AgentModeTests`.
  - GREEN: `dotnet test Studio.Tests` Passed 541, Failed 0, exit 0; `dotnet test Ai.Tests` Passed 61, Failed 0, exit 0;
    `dotnet build Studio` 0 warnings, 0 errors, exit 0. No MIDI opened (fakes: `SettingsReadForTest`, `UpdateCheckerForTest`).
