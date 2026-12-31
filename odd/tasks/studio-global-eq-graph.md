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
| T1 | S1-S3 | gentle-ai-worker | done | feat(studio) global EQ graph |

## Log

- **L1** (user, 2026-12-30, screenshot of Ajustes → EQ global as a list of 17 numeric rows): "aca tambien usemos el EQ que habiamos hecho para el efecto solo que con mas bandas, es visualmente mejor y facil de entender"
- **L2** (T1, 2026-12-31, gentle-ai-worker): Ajustes → EQ global now hosts `GlobalEqView` (`app/Studio/UI/Eq/GlobalEqView.cs`): `EqGraphView` in parametric mode (±20 dB) with the 4 bands as draggable nodes, Hz/dB/Q fields per band (Q shown `0.00`), Low Cut/High Cut fields drawn as slopes plus dashed markers (19 / 20001 stay the off edges, shown as OFF), then the ON/OFF and Volumen maestro rows. `EqGraphView` gained `LowCut`/`HighCut` and a `DragEnded` event (inspector unchanged); `EqCurve` gained `CutDb`/`LowCutOn`/`HighCutOn`. Writes: drag → on release; fields and reset → at once; wheel/arrows → after a 700 ms pause; one gesture = one confirmation (`SettingsAreaWindow.RequestAll`, each setting written and verified in turn, single-setting path unchanged). Cut slope shape (2nd-order Butterworth, 12 dB/oct) is [INFERENCIA]: a drawing aid, the pedal's real slope is unmeasured. Tests: `Studio.Tests/GlobalEqTests` (15). Screenshot `settings-eq-global.png` regenerated; the screenshot tool's fake host seeds all-zero EQ, so it shows clamped edge values (all bands 20 Hz, Q 0.10, High Cut 20 ON) until that fake gets realistic values.
- **L3** (user): "es de 4bandas? o mas? revisa eso" -> checked: 4 parametric bands + Low/High Cut (Valeton manual 1.5.0/1.7.4:
  "Low Cut / High Cut, and 4 bands of parametric EQ. Every frequency band can be freely turned on/off… total 6";
  upstream DeviceSettings.cs:52-57 selectors 8/12/16/20 use words +0 Hz, +1 Q, +2 dB; +3 unused). User "ok" to probe
  per-band on/off: read_settings now lists every EQ record word (`eqWords`, read-only) to diff before/after toggling a
  band on the pedal.
