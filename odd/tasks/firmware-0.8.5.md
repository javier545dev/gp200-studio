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
| T1 | S2 | parent: subtree update of app/ to upstream 726e1f5, resolve conflicts, all suites green | done | d82d96c |
| T2 | S3 S5 | worker | done | 5ce1c03 f80f4ea 972d1d3 |
| T3 | S4 | worker | pending | |
| T4 | S6 | user + parent, on a pedal flashed to 0.8.5 | blocked | |

## Log

- **L1** (user, 2026-12-31): "si vamos con eso pero dejamos la rama aparte para 0.8.4 y hacemos la otra rama para 0.8.5 y las dejamos documentadas en el readme"
- **L2** (evidence): upstream compare b7c6615...726e1f5 via the GitHub API (files listed in S2); Custom 0.8.5 README
  facts in `docs/firmware-comparison.md` "Update 2026-12-31".
- **L3** (T1): `git subtree pull --prefix=app https://github.com/Goaltoday/GP200_Custom_Editor.git 0.8.5` merged with no
  conflicts as d82d96c (upstream also removed the 0.8.2-0.8.4 protocol zips, AUTHORS.md, CONTRIBUTING.md, SECURITY.md).
  Gate after the merge: npm 309/309, Core 26/26, Ai 156/156, Gateway 492/492, Studio 1085/1085, Studio and Gateway
  builds 0 errors. The new upstream sources compile; GP200 Studio does not use them yet (T2/T3).
- **L4** (T2, worker, uncommitted): scene names stored on the pedal. Upstream facts used (`app/Editor/Source`): `Services/SceneLabels.cs:5` (32 words, 0 = letter
  only), `:6` (`Supported` = `DeviceSession.NamesSupported == true`), `:12-20` (7/8 reply "SN01", 24 bytes, CRC in the revision), `:22-27` (`Discover`: status 2 + empty
  payload = unsupported), `:29-30` (`Read`, `Set` = 7/9 revision-checked, verified by a fresh read); `Transport/Mx42Integration.cs:23-28` (7/8 asked only after a
  universal 7/7), `Transport/DeviceSession.cs:19` (`NamesSupported`), `Transport/DeviceOperationKind.cs:14-15,31-32` (7/8 query, 7/9 volatile),
  `Services/Mx42PresetTransactions.cs:11-26,176,191,206` (`.gpscene` v2 `NameIds`, restore after the preset, verify after the reload, refusal when 7/8 was
  inconclusive on a Universal pedal), `UI/SceneLabelSettings.cs` (upstream's own rename row: the name lives in RAM until SAVE), `docs/LIMITATIONS.md:14`.
  `Protocol/GP200_Custom_0.8.5_Public_Protocol.zip` is NOT in the merged tree (the upstream commit `726e1f5` only deletes the 0.8.2-0.8.4 zips), so the 7/8 and 7/9
  layout comes from the sources, not from a protocol document. **There is no version number in the protocol**: the capability (7/8 answered) is the version.
  - S5: `FirmwareDetector` asks 7/8 after a universal 7/7 and sets `DetectedFirmware.SceneNames` (`true` 0.8.5, `false` 0.8.4 = status 2 + no payload, `null` = not asked
    or inconclusive, counted as unsupported); `FirmwareSession.SceneNames` gate; connection summary says "nombres de escena" only on 0.8.5; `pedal_status.sceneNames`.
    0.8.4 behaves as before (the one existing test that listed the probe's requests now lists 7/8 too).
  - S3 Studio: scene bar, "En vivo" and practice show the pedal name (priority over the spec label; a letter-only Scene keeps the spec label, else the letter);
    right-click on a Scene opens "Capturar escena X / Nombre de escena…" **only where the firmware has names** (on 0.8.4 right-click still captures at once); the
    picker lists "Solo la letra" + the 31 names; the write is `SceneRename` (fresh read, confirmation, `SceneLabels.Set`, no retry) and stays in RAM until the user saves.
  - S3 gateway: `read_scenes`/`read_preset` report names (`sceneNames` + per-Scene `name`, `"letter"` = none); `write_scene` takes `name` (one of the 31 or `"letter"`,
    `changes` optional then), 0.8.4 refuses it before journaling anything; `load_song`/`load_setlist` map a spec label to a name only when its short name (text before `:`)
    equals one of the 31 names ignoring case, and the dialog lists, per Scene, the name set or "queda la letra". Every Scene-bank transformation
    (`WithScene`, `Rebase`, `SameBank`, view) now carries `NameIds`; before this a `write_scene` or a plain-write restore would have silently dropped names on 0.8.5.
  - Decisions to review: (1) right-click now opens a menu on 0.8.5 (capture is one click further); (2) "exact match" for `load_song` is on the label's short name, because
    the whole shipped labels ("Chorus: MOD on.") never equal a name (none of the four `01-Chocolate` labels maps, `03-Robbers` A "Chorus" and B "Outro" do);
    (3) `load_setlist` shares `FillSongScenes`, so it maps names the same way (not asked for, consistent).
  - Evidence (from `app/`, exit 0 each): `dotnet test Studio.Tests` 1141/1141 (was 1085, +56), `dotnet test Gateway.Tests` 524/524 (was 492, +32), `dotnet test Core.Tests` 26/26,
    `dotnet build Studio` 0 warnings 0 errors, `dotnet build Gateway -c Release` 0 warnings 0 errors. Not run on a real pedal (T4).

- **L5** (parent, T2 commits): split for native review into 5ce1c03 (detection + scene banks keep NameIds, approved
  review-9104d576a504e39d), f80f4ea (Studio display/rename, approved review-bff215b71dfdc999) and 972d1d3 (gateway,
  same patch approved as review-10f95526700b3572). Final tree identical to the gated one (npm 309, Core 26, Ai 156,
  Gateway 524, Studio 1141, builds 0 errors). Advisory follow-ups: an unknown stored name id reads as "no name" in
  read_scenes; detection and rename read the 0.8.5 capability from different places (no test ties them); rename paths
  in the window and RefreshSceneNamesAsync caching are lightly tested.
