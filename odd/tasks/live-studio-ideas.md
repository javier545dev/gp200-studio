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

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S2 | worker (Live area) | in progress | |
| T2 | S1 | worker (leveler) | in progress | |
| T3 | S3, S4 | explore + research (read-only) | in progress | |

## Log

- **L1** (user, 2027-01-01): "Hay algo llamado gpforge revisalo a ver que hace y si estamos a la altura o podemos tomar algo de eso
  para mejorar lo nuestro"; then "Investiga cuanto vale ese gp forge", "Donde consigo ese firmware ya que es muy sonado".
- **L2** (user): "Ok vamos con eso. Dejamos documentado lo de gpforge para luego" — go with the ideas (leveler, stage lock,
  `.nam` -> SnapTone, tags / block copy / EXP); GP Forge documented in docs/firmware-comparison.md.
