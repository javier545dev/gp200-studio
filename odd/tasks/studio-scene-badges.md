# Studio: show which presets have Scenes in the preset list

Branch `feat/studio-ai-area`.

## Specs

- **S1** (L1) "debemos mostrar en el listado los presets que tienen escenas": in Presets → "En la GP-200", every row
  whose preset has a Scene bank shows a compact scene badge (icon or "A-H"/count, theme colors, tooltip "N escenas"),
  rows without Scenes show nothing. "En este Mac" rows show it too when the local file carries Scenes (.gpscene/
  bundle), if that information is available without extra cost.
- **S2** The information must come from data the app already reads or from one cheap read (e.g. the per-slot scene
  count/identity table in the MX42 scene snapshot header, `SceneLayout.Identity + slot` / `SceneLayout.Keys`, see
  `Mx42SceneSnapshot.WithPreNone`), never by loading each of the 256 slots on the pedal. It refreshes when the list
  refreshes and after a scene write/creation. If the firmware gives no such table, report it and show badges only
  for slots whose bank the app has already read.
- **S3** Offline / stock firmware without Scenes: no badges, no errors. Strings via MacText.T; tests (headless, fakes).

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S3 | gentle-ai-worker (investigate S2 source first) | in progress | |

## Log

- **L1** (user, 2026-12-30): "debemos mostrar en el listado los presets que tienen escenas"
- **L2** (parent): hint from `app/Editor/Source/Model/Mx42SceneUsb.cs:17-19` (`WithPreNone(slot,count)` writes
  `p[SceneLayout.Identity+slot]=count` and `Keys+4*slot`): the snapshot header seems to hold a per-slot scene table.
  Real pedal evidence: 01-A has 8 scenes (created 2026-12-30, gateway-create-scenes L7-L8), other slots none.
