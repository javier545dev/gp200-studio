# Ideas taken from Live Studio / Preset Forge

Features seen in other GP-200 editors (docs/firmware-comparison.md, "Update 2027-01-01") that fit GP200 Studio. GP Forge
itself is documented for later and not supported.

## Specs

- **S1** Volume leveler (Live Studio "Nivelador de Banco (emparejá el volumen de los 4 slots A–D en vivo)"): level the output of
  the presets of a bank and of a concert so no song is louder than another: one row per preset with its level (the preset's own
  volume: VOL block / patch volume as the editor exposes it), audition (select the slot, never a write), adjust, and write all
  changes in one guarded write (backup, one confirmation, journal/undo). A measured loudness (the existing audio monitor, when
  available) may suggest levels; manual adjustment always works.
- **S2** Stage lock in the Live concert show (Live Studio "Candado de Escenario para evitar toques accidentales"): a lock that
  ignores clicks and keys in the show until unlocked by a deliberate action (e.g. long press or a key combination), clearly shown.
  Following the pedal (S6 of concert-mode) keeps working while locked.
- **S3** Investigate `.nam` -> SnapTone (`.clo`) offline conversion (optionally with a cab IR), as Live Studio offers: feasibility,
  format evidence, licences. Read-only research first.
- **S4** Inventory first, then decide: preset tags in the library, block copy/paste between presets, EXP 1 A/B / EXP 2
  assignment editing (min/max) — what GP200 Studio already has.
- **S5** Block copy/paste: "Copiar bloque" on a block of the open preset keeps its effect + 15 parameters in an in-app clipboard;
  "Pegar bloque" on the same module of another (or the same) preset applies it through the app's normal edit path (live edit +
  the existing save/transaction flow), refusing a different module type and FX Lab/Drop Tune like the model change rules.
- **S6** EXP assignments in Studio: edit EXP 1 Mode A/B and EXP 2 (target parameter, min/max within the parameter bounds) for the
  current preset, reusing the upstream logic (`app/Editor/Source/UI/PatchSettingsWindow.cs` SetExpression + bounds) moved or
  shared, not copied.
- **S7** Preset tags in the library: tags (predefined Clean, Crunch, Lead, Metal, Ambient, Favorito + custom) per pedal slot and per
  library file, stored in a side index (never inside the .prst), filter by tag in the library panel.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S2 | worker (Live area) | done | 17c0b70 |
| T2 | S1 | worker (leveler) | done | 14c4c26 |
| T3 | S3, S4 | explore + research (read-only) | done (L3) | |
| T4 | S5 | worker | done | 762ca64 |
| T5 | S6 | worker | done | 31186f0 |
| T6 | S7 | worker (after T2, shares Library) | done | (tags commit) |

## Log

- **L1** (user, 2027-01-01): "Hay algo llamado gpforge revisalo a ver que hace y si estamos a la altura o podemos tomar algo de eso
  para mejorar lo nuestro"; then "Investiga cuanto vale ese gp forge", "Donde consigo ese firmware ya que es muy sonado".
- **L2** (user): "Ok vamos con eso. Dejamos documentado lo de gpforge para luego" — go with the ideas (leveler, stage lock,
  `.nam` -> SnapTone, tags / block copy / EXP); GP Forge documented in docs/firmware-comparison.md.
- **L3** (parent, T3): `.nam` -> SnapTone already exists (`app/Editor/Source/Services/SnapToneLibrary.cs` ConvertAsync via the MIT
  `GP200ConversionWorker` binary; `.clo` = 8840 B VTSI filter block, CloDocument; Studio SnapTone area "Solo convertir" / "Cargar",
  gateway `upload_snaptone`): no new converter; verify it on the real pedal. S4 inventory: no tags, no block copy/paste (only
  whole-preset duplicate), EXP editing only in upstream PatchSettingsWindow -> S5-S7 added (user asked to go with these ideas).
- **L4** (parent): T1, T2, T4-T6 done with fakes/headless; full Studio.Tests 1744/1744. Leveler volume = the preset volume (header), not the VOL block; measuring = USB audio peaks (approximate). Not yet on the real pedal.
