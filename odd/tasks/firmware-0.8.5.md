# GP200 Studio and the MCP gateway on Goaltoday Custom 0.8.5

Branch `firmware/0.8.5` (from `main` 9f59a28). `firmware/0.8.4` stays the stable branch for Custom 0.8.4.

## Specs

- **S1** (L1) Support Goaltoday Custom 0.8.5 in a separate branch while 0.8.4 stays supported: "dejamos la rama aparte
  para 0.8.4 y hacemos la otra rama para 0.8.5 y las dejamos documentadas en el readme".
- **S2** Bring Goaltoday's editor 0.8.5 engine changes into `app/` (upstream GP200_Custom_Editor `b7c6615` (0.8.4, our
  base) -> `726e1f5` (0.8.5, 2026-12-28): one commit, 26 files, ~550 lines; adds `SceneLabels`, `SceneLabelSettings`,
  `FootswitchColors`, `FootswitchColorSettings`, changes `Mx42SceneUsb`, `Mx42PresetTransactions`, `BankService`,
  `Mx42Integration`, `DeviceSession`, `SceneToolbar`, `SceneFootswitchSettings`; ships
  `Protocol/GP200_Custom_0.8.5_Public_Protocol.zip`). Use `git subtree pull` (or a reviewed cherry-pick) on `app/`.
- **S3** Scene names stored on the pedal (0.8.5: "Choose from 31 names or use the Scene letter"): GP200 Studio shows them
  on the scene bar, "En vivo" and practice mode, and lets the user set them; the gateway reads them (read_scenes,
  read_preset) and can set them (write_scene / load_song from the song spec labels when they map to the 31 names).
- **S4** Footswitch ON/OFF colors and the 0.8.5 footswitch layout in the Footswitch area and the gateway
  (read_footswitch / set_footswitch).
- **S5** Firmware detection distinguishes 0.8.4 from 0.8.5 and keeps 0.8.4 working on this branch where possible; when
  a feature needs 0.8.5 the UI says so.
- **S6** Real-pedal check on 0.8.5 (user flashes; agents never flash) before the README table marks the branch tested.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S2 | parent: subtree update of app/ to upstream 726e1f5, resolve conflicts, all suites green | pending | |
| T2 | S3 S5 | worker | pending | |
| T3 | S4 | worker | pending | |
| T4 | S6 | user + parent, on a pedal flashed to 0.8.5 | blocked | |

## Log

- **L1** (user, 2026-12-31): "si vamos con eso pero dejamos la rama aparte para 0.8.4 y hacemos la otra rama para 0.8.5 y las dejamos documentadas en el readme"
- **L2** (evidence): upstream compare b7c6615...726e1f5 via the GitHub API (files listed in S2); Custom 0.8.5 README
  facts in `docs/firmware-comparison.md` "Update 2026-12-31".
