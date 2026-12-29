# Polish the area windows to the artboard 04 look

Branch `feat/macos-port`. The 9 secondary windows (NAM, IR, SnapTone, FX Lab, Footswitch, Batería, Firmware, Perfil,
Ajustes) work but look like plain Fluent dialogs. Give them the visual language of the approved prototype
`design/editor-signal-flow/04-signal-flow-pro.html` through one shared kit.

## Specs

- **S1** (L1) "necesito que pulas todas esas vistas viendo lo que hicimos en la preview que me distes del prototipo":
  every area window follows the artboard 04 language.
- **S2** Shared chrome (`Mac/UI/Areas/AreaKit.cs`): no grey macOS title bar; a header like the main window's (title,
  subtitle, connection chip, header actions) under the traffic lights; body on `bg`; a status bar at the bottom like
  the main window's (`s1`, top line, 11.5 px, polite live region).
- **S3** Components with the prototype's measures: buttons 30 px high, radius 8, border `line2`, `s2` background,
  12.5 px semibold, hover `s3`; primary amber with `acc-ink` text; danger outlined in `danger`; disabled dimmed. Text
  boxes and combo boxes 30 px, radius 8, `bg` background, `line2` border. Panels: `line` border, radius 10. Section
  titles uppercase, small, `tx3`. Chips 24 px, radius 12. Tabs and segments: `line2` border, selected `s3` with a
  2 px underline.
- **S4** Behaviour, control names, tests and texts stay as they are; layout changes only (grouping, order, spacing,
  alignment). Every visible string still goes through `MacText.T`.
- **S5** Each window is checked on screen in the running app after the change.

## Tasks

- T1 S2-S3 kit + reference window (Perfil). Route: inline (parent).
- T2 S1, S4 NAM + FX Lab. Route: worker.
- T3 S1, S4 IR + SnapTone. Route: worker.
- T4 S1, S4 Batería. Route: worker.
- T5 S1, S4 Ajustes + Footswitch + Firmware. Route: worker.
- T6 S5 merge, screenshots of all 9, fixes. Route: inline.

## Log

- **L1** (user, 2026-12-28): "necesito que pulas todas esas vistas viendo lo que hicimos en la preview que me distes
  del prototipo"
- **L2** (T1 89449ac; T2 2180ae0, T3 f270944, T4 f8fc6bf, T5 27e4128; merged up to c690a63): all 9 area windows derive
  from `AreaWindow` and use `AreaKit` (header with chip and header actions, capital sections in cards, captions,
  primary/danger buttons, empty-state texts, status bar). Each worker added one structural test per window seen
  failing first; no existing test changed except LanguageTests' same-in-both list ("Footswitches"). The T5 worker's
  process ended before its tests finished (it backgrounded them), leaving the work uncommitted: the parent ran the
  build/tests, fixed the missing translation and committed. Screenshots of all 9 windows taken in the running app
  (S5). Mac.Tests 189/189, 0 warnings.
