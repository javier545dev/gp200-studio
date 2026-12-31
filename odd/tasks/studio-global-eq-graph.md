# Studio: global EQ page uses the EQ graph

Branch `feat/studio-ai-area`.

## Specs

- **S1** (L1) "aca tambien usemos el EQ que habiamos hecho para el efecto solo que con mas bandas, es visualmente mejor
  y facil de entender": Ajustes → EQ global shows the same EQ editor as the EQ block in the inspector
  (`app/Studio/UI/Eq/EqView.cs`, `EqGraphView.cs`, `EqCurve.cs`, `app/odd/tasks/eq-view.md`): response curve with
  draggable band points (Hz/dB, Q by wheel or the existing gesture), per-band numeric fields, plus the global EQ's
  extra controls: ON/OFF, Low Cut and High Cut (19 = off / 20001 = off edges, drawn on the curve as cut slopes) and
  Volumen maestro. Bands = the global EQ's 4 parametric bands (Hz 20-20000, dB -20..20, Q 0.1-10).
- **S2** Values keep today's behaviour: each change is confirmed and verified through the existing global-settings
  write path (DeviceSettings) — dragging writes on release, not on every pixel; Q values display rounded (e.g. 0.70,
  not 0.69999998).
- **S3** Strings via MacText.T; tests (headless, fakes; never MIDI); screenshot regenerated.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S3 | gentle-ai-worker | in progress | |

## Log

- **L1** (user, 2026-12-30, screenshot of Ajustes → EQ global as a list of 17 numeric rows): "aca tambien usemos el EQ que habiamos hecho para el efecto solo que con mas bandas, es visualmente mejor y facil de entender"
