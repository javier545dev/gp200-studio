# Fixes from the USB audit (real pedal, old firmware)

Branch `feat/macos-port`. Evidence: `odd/tasks/usb-audit.md` (sections 1-7).

## Specs

- **S1** (audit 7.1) When the detection says "Custom no detectado" while the Custom (MX42) catalog is loaded, show a
  clear banner in the library and in Perfil, with "Pasar a Stock y reiniciar" (confirmation, guarded restart path
  already in Mac/Device). Bank operations refused by the Custom path show a Spanish explanation with that action
  instead of the technical English message.
- **S2** (7.2) FX Lab writes (service 6, ops 1-6) are refused in the Mac host unless a valid FX Lab profile (6/9) was
  detected, independently of the rail being disabled.
- **S3** (7.3) A live edit refused because the pedal changed since the last read reloads the pedal state and keeps
  the session, with the message "El preset cambió en la pedalera; se recargó. Vuelve a aplicar tu cambio." instead
  of dropping the connection.
- **S4** (7.4) The 256-preset list is re-read (debounced) when the polling sees the pedal save, rename or move a
  preset (active preset name/slot change or a saved-state change), and before any bank confirmation that names a slot.
- **S5** (7.5) The backup before updating firmware also saves global settings, identity bytes and footswitch settings
  readable on the connected firmware (each in its own file next to the 256 .prst, and a manifest), and a backup made
  from the firmware assistant goes into a separate "antes de actualizar" folder.
- **S6** (7.6) Restore lets the user choose which full backup to restore (dated list, newest first), with the same
  confirmation and checks as today.
- **S7** Every visible string through MacText.T; tests for each spec; upstream files untouched.

## Tasks

- T1 S1-S7 (worker `.worktrees/w-usbfix`).

## Log

- **L1** (user, 2026-12-29): "Ok sigue" after the proposal of the six fixes.
- **L2** (merged): S1-S6 implemented with tests (UsbFixesTests: 17); Mac 451/451, Ai 61/61, Core 15/15. The worker backgrounded its checks and exited; the parent ran build/tests and committed. Needs the pedal: the "Pasar a Stock y reiniciar" flow, conflict reload, list refresh after saving on the pedal, full backup contents on this firmware.
