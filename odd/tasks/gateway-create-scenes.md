# Gateway: create a scene bank on a preset that has none

New MCP gateway tool so an agent can create the first scene bank of a preset (today `write_scene` refuses:
"El preset de X no tiene escenas; créalas primero en la pedalera o en la app."). Branch `feat/gateway-create-scenes`.

## Specs

- **S1** User request (L1-L2): the agent must be able to create scenes itself ("pero no puedes crear escenas tu mismo?"
  -> "agregalos"), through a new gateway tool, accepted proposal: "añadir una herramienta (por ejemplo `create_scenes`)
  que cree el banco con los parámetros que guarda cada escena; incluir el respaldo y el diálogo de aprobación de macOS;
  verificar releyendo y poder deshacer, igual que las demás escrituras; añadir pruebas con un pedal simulado."
- **S2** Tool `create_scenes { slot }` (MCP name `create_scenes`, Spanish description like the other tools): on a preset
  whose scene bank is empty, creates the bank the same way GP200 Studio does on its first capture (every scene A..H is
  a copy of BASE, scene count from the detected firmware: 8 on Custom 0.8.4). After it, `write_scene` can edit A..H.
- **S3** Same protected write as `write_scene`: firmware/scene capability check, journal with `.gpscene`, macOS approval
  (rejection writes nothing), revalidation before writing, readback verification of the bank, `undo_last_write` support.
- **S4** Refusals write nothing and end with the usual "nothing sent" text: preset that already has scenes (point to
  `write_scene`), firmware without scenes, estimated scene memory over the 380-byte limit (same check as the app).
- **S5** `undo_last_write` after `create_scenes` returns the preset to "no scenes" (bank removed), verified by readback.
- **S6** Docs: `app/Gateway/README.md` tool table, `app/AGENTS.md` gateway table and tool count, MCP tool-list test.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S6 | gentle-ai-worker, test-first in `app/Gateway` + `app/Gateway.Tests` | done | (this commit) |
| T2 | S2-S5 | parent: verify (fake tests, build), native review, then real-pedal check on 01-A with user approval | done | real pedal L7-L8; undo verified 2026-12-30 (000041/000042) |

## Log

- **L1** (user, 2026-12-30): "pero no puedes crear escenas tu mismo?"
- **L2** (user, 2026-12-30): "agregalos" (answer to the proposal quoted in S1).
- **L3** (evidence): `write_scene` on 01-A refused, nothing written; full backup
  `~/Documents/GP200 Respaldos/agente/2026-12-30 13-41-34` (256 presets). `read_scenes 01-A`: 0 scenes, BASE present.
- **L4** (explore map): app creation path = `SceneToolbar` right-click -> `SceneMailbox.UniversalCommand` (no scenes:
  needs active slot == preset, mode 3, `HasBase`; `Seed().Capture(i)` copies BASE into all scenes and LIVE into the
  captured one; rejects when `Sc10Capacity.WideSize` > 380) -> `Mx42SceneUsb.ApplyBank` (`Restore` services 2/7,
  BEGIN/chunks/COMMIT, readback `SameBank`). Gateway: `GatewayTools.WriteSceneAsync` (~l.513) + `GuardedWriteAsync`
  (~l.660-860), `IPedalScenes` in `Gateway/PedalPort.cs:78`, fakes `Gateway.Tests/Fakes.cs` (`FakeScenes`), model
  test `EditToolsTests.WriteSceneEditsOneSceneWithTheGuardedFlow` (~l.303), tool list `McpServerTests.cs:44`.
  Risks: undo has no "no scenes before" branch; LIVE must equal stored (EXP1 -> VOL staging, 5570107); a plain preset
  write drops the bank (`WithoutScenes`, handled with `Rebase`); `Seed/Capture/WithoutScenes` are `internal` in Editor.
- **L5** (T1, worker): `create_scenes` in `GatewayTools.CreateScenesAsync`, `IPedalScenes.CreateFirst` (`UsbScenes`, 8 scenes
  only; 4-scene firmware refused), `SceneBanks.FirstBank` (Rebase LIVE=BASE=stored, `Seed().Capture(0).AtBase()`,
  `Sc10Capacity.WideSize` vs 380). Undo: plain preset write drops the bank; `WritePlan.ExpectNoScenes` rereads and fails
  with Mismatch if scenes remain. Not in any AgentActions grant group: always asks. RED: 15 failing (11 CreateScenesTests,
  3 SceneBanksTests.FirstBank*, McpServerTests tool list). GREEN (parent rerun): Gateway.Tests 221/221, Studio.Tests
  503/503, Core.Tests 26/26, Gateway Release and Studio builds 0 errors. Real `UsbScenes` path untested until T2.
- **L6** (T1, worker, verifier + native review fixes): (1) S3 gap: `GuardedWriteAsync` post-approval revalidation now rereads the
  bank when the slot had none and the write is scene-only (`create_scenes`); if it has scenes now it stops with
  `WriteJournal.Changed` ("Las escenas de {position} cambiaron mientras se pedía la aprobación…"), nothing sent. (2) R3-001/R4-002:
  `removesBank` in `UndoAsync` also requires `entry.Tool == "create_scenes"`. RED (2 failing, intended reasons):
  `CreateScenesTests.CreateScenesStopsWhenScenesAppearOnThePedalWhileTheDialogIsOpen` (no error, the bank was overwritten) and
  `CreateScenesTests.UndoOfAnotherToolsEntryWithoutABeforeBankDoesNotDemandTheSceneServiceToRemoveOne` (refused with "creó las
  escenas"; entry written with `WriteJournal.Begin` tool `write_scene` + `NewScenesFile`, no realistic public-tool path). The
  call-order assertion in `CreateScenesBuildsTheBankWithTheGuardedFlow` gained the extra pre-write `read 2`. GREEN: Gateway.Tests
  223/223 (exit 0), `dotnet build Gateway -c Release` 0 warnings, 0 errors (exit 0). Fake only; real pedal untouched.
- **L7** (T2, real pedal, 2026-12-30): gateway restarted on 699fd0b. Backup `agente/2026-12-30 14-07-55` (256 presets).
  `create_scenes 01-A` approved by the user: verified true, 8 scenes, active BASE, journal `diario/000035-...-write-01-A`.
  `read_scenes 01-A`: 8 scenes, A-H each equal to BASE. Follow-up `write_scene 01-A A` (MOD off, DLY Mix 8) was not
  approved (Cancel or no answer within 50 s), nothing written (journal 000036). Undo on hardware not exercised yet.
- **L8** (T2, real pedal): retry of `write_scene 01-A A` approved: verified true, journal 000037. Readback: A MOD off,
  DLY Mix 8; BASE and B unchanged (MOD on, DLY Mix 15). Scene template for song-integration T3 now exists on 01-A.
- **L9** (user, 2026-12-30): answer to "¿Agrego create_scenes al grupo de permisos «Editar parámetros, cadena y escenas», para que el
  modo agente también la apruebe sin diálogo?": "Sí, al grupo edit". Supersedes the "no agent-mode group" note in L5/S3 docs.
  `AgentActions.Groups["create_scenes"] = Edit` (`Studio/Device/AgentGrant.cs`); `undo_last_write` stays in no group (always asks).
  RED (observed before the change, 3 failing): `AgentGrantTests.Create_scenes_is_in_the_edit_group_and_undo_is_in_none`,
  `AgentGrantTests.Create_scenes_on_a_preset_without_scenes_is_approved_by_an_edit_grant_without_the_dialog`,
  `AgentGrantTests.Undo_after_create_scenes_by_grant_still_asks_the_dialog` (dialog-fallback cases `Create_scenes_without_an_edit_grant_covering_the_slot_still_shows_the_dialog`
  x2 passed already: guard tests). Studio `AgentModeTests.An_edit_grant_covers_create_scenes_inside_its_slots_and_nothing_else_does`
  seen RED by temporarily commenting the mapping. GREEN: Gateway.Tests 228/228 (exit 0), Studio.Tests 504/504 (exit 0), `dotnet build Studio`
  and `dotnet build Gateway -c Release` 0 warnings, 0 errors (exit 0). Docs: `Gateway/README.md` (tool row, `edit` group list), `AGENTS.md`
  table row. Fakes only; no MIDI, pedal untouched.
