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
| T1 | S1-S3 | gentle-ai-worker | in progress | |

## Log

- **L1** (user, 2026-12-30): "lo del firmware lo metemos en settings tambien, dentro de setting a cada apartado le ponemos un icono"
- **L2** (parent decision): Firmware goes in the «Pedalera» section, after Ritmos (it is about the pedal).
