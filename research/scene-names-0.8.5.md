# Scene names on Custom 0.8.5: why they "are not kept"

Investigation only (2027-01-01, branch `develop`). Nothing was sent to the pedal, no MIDI was opened, no repo file except this one
was edited. Facts are tagged `[HECHO]` (read in a file/artifact) or `[INFERENCIA]`.

## 1. Verdict

**The names are most likely kept by the pedal, and the defect is ours**: the gateway's own read path throws the names away, so every
verification, `despues.gpscene` export and `read_scenes` after a name write shows "no names".

- `[HECHO]` Raw captures made *before* our post-processing show the pedal returning the names. In
  `~/Library/Application Support/GP200 Replica/Backups/*/0001-0-before.gpscene` and `active-working-before.gpscene`, from
  `20270101-015605` UTC (9 s after the `000056` write of "Dry" on 01-A, pedal then on 06-B) through `20270101-210418` UTC (19 h, dozens
  of select-away/back reloads, gateway restarts), **every** capture of slot 0 has `NameIds = [18,0,0,0,0,0,0,0]` (18 = "Dry").
  For the last run (21-D, `load_song`, journal `000068`) `Backups/20270101-212239-222-…-read-…/0001-83-before.gpscene` has
  `NameIds = [14,0,…]` ("Verse"), generation 229, read after the STORE, after the pedal went back to 01-A and after a `Reload(83)`.
- `[HECHO]` The same read, as the gateway sees it, has no names: journal `000068/despues.gpscene` is `gp200-mx42-scene-preset/v1`
  (no `NameIds`), generation 229 (the same 229), same `BasePreset` bytes, and is 29 bytes shorter (12514 vs 12543 = the `NameIds` field).
  `000056/despues.gpscene` is also v1 (gen 26; the raw capture of that generation has `[18,…]`).
- `[HECHO]` Cause, a local patch that is not upstream: `app/Editor/Source/Services/Mx42PresetTransactions.cs:101` `Backup()` does
  `b.Save(...-before.gpscene)` (names still there) and then `return WithStoredBase(b, stored)`; `WithStoredBase` (`:105-111`) rebuilds the
  bundle with `Mx42PresetBundle.Create(corrected, snapshot)` **without the `ids` argument** (`:12`, `ids=null` → v1, no `NameIds`).
  It rebuilds whenever LIVE differs from the stored preset in the EXP-controlled words or the tempo, which is the normal case for our
  presets (EXP1 → VOL template caveat in `AGENTS.md`). The gateway reads through it: `app/Gateway/PedalPort.cs:256`
  `UsbScenes.ReadAsync` → `new Mx42PresetTransactions("gateway-scenes-read").ExportAsync(slot)` → `Backup` → `WithStoredBase`.
- Consequences (all in our code): the write verification `GatewayTools.cs:1026-1033` (`ReadAsync` then `SameScenes`, names compared by
  `SceneBanks.SameNames`) fails with "Se escribió en 21-D pero las escenas leídas después no coinciden con las enviadas"
  (`verificacion-fallida`, journals `000056` and `000068`); `read_scenes`/`read_preset` report `"letter"`; the journal `antes.gpscene`
  has no names, so `undo_last_write` would restore a bank without the previous names.
- This also reopens L12's root cause in `odd/tasks/firmware-0.8.5.md`: "the next transactional read returned letter" was this patch, not
  the pedal dropping a volatile 7/9. The persisting step of L12 may still be worth keeping (see §5) but was not what was missing.

## 2. The pedal screen shows letters: separate question, not explained by the above

`[HECHO]` Upstream says names are shown in **Play View** only. `GP-200-FIRMWARE-MODS/docs/scenes.md` "2. Play View and Scene names"
(commit `1125967`, 2026-12-30): GLOBAL → Display → QUICK 1 = Play View, QUICK 2 = Scene, QUICK 3 = one of the 31 names ("Default restores
the letter"); "Tap FS5 for Clean, then FS1 for Lead. The header shows **E LEAD**". Tiles follow the footswitch Tap assignment, not the Scene
name, and BASE has no name (`11-scene-names.md`: "Free text and BASE renaming are unavailable"). So a letter-only screen is expected when the
Display view is Footswitch/Patch/Signal Chain, or the Scene shown is not the named one (A for both our writes), or BASE is selected.
`[INFERENCIA]` the user looked at a different view or BASE. Unverified: which view the pedal was in (agents must not open MIDI; ask the user).

## 3. Upstream sequence (exact), with sources

Protocol (public package 1.5.3, `GP-200-FIRMWARE-MODS` commit `1eb227e` 2026-12-31,
`GP-200 Custom Firmware USBMIDI Protocol/GP200_Custom_0.8.5_Public_Protocol.zip`; our tree's `726e1f5` carried 1.5.2, removed by `b1438de`
but still in that git history):

| Step | Source | Text |
|---|---|---|
| read | `11-scene-names.md` "Labels for the selected preset" | 7/8, zero revision, zero args, no payload; reply `SN01`, slot u32 @4, generation u32 @8 (= snapshot offset 12), count @12 (0/4/8), 8 ids @16; revision = CRC32 of the 24 payload bytes. Only the selected preset; "query after selecting the preset and again if the bank changes". |
| set | same | 7/9, revision = latest read, arg0 = slot, arg1 = count (4 or 8), payload = all 8 ids in A–H order, zeros for absent; "Never issue a blind retry"; errors 1 unavailable, 2 invalid, 3 stale. |
| persistence | same (1.5.3) | "A successful edit affects RAM. Verify slot, generation, count and all eight IDs with a fresh 7/8. For persistence, follow panel SAVE and USB STORE. Confirm the intended BASE before STORE and verify the IDs again after loading." |
| STORE | `04-scenes-store.md` "Panel SAVE and USB STORE" (new in 1.5.3) | STORE 0x2003 = slot u16 + 2 zero bytes + name[16]; "The source is always the current edit buffer"; "A name edit alone does not change how STORE handles LIVE"; **panel SAVE** (Scenes mode) writes the whole preset *including* the edited Scene while **USB STORE** makes LIVE the BASE and does not capture an edit into the selected Scene. |
| import order | `04-scenes-store.md` Importing with Scenes step 4/5 (1.5.3); `11-scene-names.md` "Files" | "Apply the intended name IDs if supported. Verify active slot, BASE sound, bank and names again. Only then send STORE once." Then read Saved PRST; "leave s and return" (reload); fresh MBS snapshot; "any name IDs via a new 7/8 read". "apply the IDs before STORE". |
| on-pedal edit | `README.md` (mods) and `docs/scenes.md` | QUICK 3 in Display → "Confirm **SAVE** to keep the names with the preset" = the **panel SAVE**. No separate USB "scene bank save/commit" command exists in the package: chapters 01-12 list only 7/8, 7/9 for names and 0x2003 for STORE. `10-universal.md` "Edits made on the pedal" (1.5.3): a pedal Scene switch can create the bank from BASE; after a bank change "discard stale read sessions and read the preset, snapshot and names again". |
| dictionary | `scene-names.json` 1.5.3; `11-scene-names.md` "Dictionary compatibility" | 12 ids changed between builds (8 High Gain/Solo, 18 Dry/Riff, 19 PreChor/Blues, 20 Distortion/Rock, 21 Fuzz/Metal, 22 Octave/Funk, 23 Build Up/Jazz, 24 Drop/Country, 25 Wah/Edge, 26 Phaser/Heavy, 30 Reverb/FX, 31 Tremolo/Mute). Ours (`SceneLabels.cs:5`) = the 1.5.3 names. |

Editor source (`Goaltoday/GP200_Custom_Editor`, `main` = `b1438de`, code = `726e1f5`, 2026-12-28; the only other branch
`fix/scene-pending-state` is from Nov 2026, older, irrelevant):

- Upstream never persists a *rename* itself: `UI/SceneLabelSettings.cs` → `EditorWindow.RenameActiveScene` does 7/9 in RAM only; upstream
  `Services/BankService.cs` (Save/Save As = STORE) has no `SceneLabels` reference at all, and `docs/LIMITATIONS.md:14` says "Name edits apply in RAM".
- The only upstream place that sets names and stores is the `.gpscene` import, `Mx42PresetTransactions.Write` (upstream `:147-186`):
  `EnsureSceneState` → `Select(other)` → preset replacement → `Select(slot)` → `ApplyBank` → **`SceneLabels.Restore(restored, NameIds)` (7/8 + 7/9, `:165`)**
  → optional `live.ApplyCore(target)` for tempo/EXP (`:173`) → **STORE `Send(BankService.Commit(slot,name))` (`:178`)** → `VerifyStore` → **`Reload(slot)` + 7/8
  `SceneLabels.Restore(persisted, NameIds, verifyOnly:true)` (`:181-182`, throws "Stored Scene names differ")** → `Apply(liveDoc…, NameIds)` (RAM) → tail.

## 4. Difference from ours (line by line)

| Item | Upstream `726e1f5` | Ours | Verdict |
|---|---|---|---|
| 7/8 → 7/9 → 7/8 (`SceneLabels.Set`) | `Services/SceneLabels.cs:30-41` | identical file (diff of `app/Editor` vs upstream: only `Mx42PresetTransactions.cs`, UI/transport files differ) | same bytes, status 0, ack and revision checked |
| Import write | `Write` as in §3 | `Mx42PresetTransactions.cs:173-` same order: names `:191`, stage `:195` (always taken for our presets), STORE `:202`, Reload + verify-only `:205-206`, `Apply` | same; the import's own check passed every time ("import succeeded") |
| STORE record | `0x2003`, slot u16, 2 zero, name16 | `BankService.Commit` (`:72`); artifact `save-in-place-…/operation`: `53 00 00 00 "75 Always Wanna\0"` = slot 83, correct | same |
| Persisting step (ours only) | none | `Studio/Device/SceneNamePersistence.cs:99-122`: stage stored EXP, 7/9 if differs, `SaveActiveAsync` (STORE) at once, 7/8 | order matches the doc ("names, then STORE, nothing between") |
| Post-STORE check | reload then 7/8 (`:181-182`) | `SceneNamePersistence.cs:119-121` reads 7/8 right after STORE (no reload) | ours is weaker: it can be answered from RAM. Add select-away/back |
| Read used for verification | `Capture` (keeps ids, `:98`) | `Backup` → `WithStoredBase` (**drops ids**, `Mx42PresetTransactions.cs:105-111`) | **the defect** |
| EXP staging | only when tempo/EXP differ | `StageForBankStore`/`StageForStore` (local EXP patch) | not related to names; correct per `04-scenes-store.md` |

Checked and ruled out: right slot (`PersistNamesAsync(slot…)` refuses if the active slot differs; 7/9 arg0 = `names.Slot`, checked
`SceneNamePersistence.cs:113`); STORE is issued with the names set and nothing between; the reload after STORE keeps the names (raw captures);
no missing flag/ack (7/9 status 0 and the fresh 7/8 are verified by `SceneLabels.Set:41-42`); the 7/x messages are not written to
`*-native.json` (only WireRecords are), so the 7/9 bytes themselves cannot be diffed from artifacts, only the STORE record.

## 5. Ranked hypotheses

1. **(~95 %, evidence above)** `WithStoredBase` drops `NameIds`; pedal state is fine. Explains `verificacion-fallida` (000056, 000068), `NameIds` null in
   the export, letters in `read_scenes`.
2. **(likely, for the screen)** The screen was not in Play View / the Scene or BASE selected was not the named one (§2). Needs the user's eyes, zero writes.
3. **(open)** The names are in the pedal's RAM or in a per-slot cache that survives select-away/back but not a power cycle; STORE is documented to persist
   them but no flash persistence was observed. Only a power-cycle test settles it.
4. (low) Old 0.8.5 build dictionary (id 18 would read "Riff"): would show a wrong word, not a letter. Ignore unless a word appears.
5. (low) Generation binding: 7/9 is refused with a stale revision/generation (`Check` in `Set`); the fresh reads at gen 229 show otherwise.

## 6. Proposed fix

1. `Mx42PresetTransactions.cs:110`: `Mx42PresetBundle.Create(corrected, snapshot, bundle.NameIds)` (names survive the EXP correction; `Create` validates
   them against the snapshot). RED first: a `Core.Tests` case next to `BankBackupBaseTests.cs` (`WithStoredBase` on a named bundle with differing EXP/tempo keeps
   `NameIds`; today it returns v1). Add a Gateway test that `ReadAsync` → `SameScenes` accepts a named bank through the patched path.
2. Keep L12's persisting step, but make its check real: after `SaveActiveAsync`, select the other slot and back (`IScenePersistenceDevice.SelectAsync`)
   then 7/8; error "Los nombres no se conservaron" otherwise. Document in `odd/tasks/firmware-0.8.5.md` that L12's "volatile 7/9 lost the names" was this bug.
3. Re-check that no other caller of `ExportAsync` relies on the unnamed bundle (Studio export/copy/swap/rename keep names: upstream spec "Preserve labels in copies, swaps and renames").

## 7. Verification on the pedal with minimal writes

1. **0 writes**: on the pedal GLOBAL → Display → Play View; go to 01-A, tap the Scene A switch: header should read `A DRY`; 21-D, Scene A: `A VERSE`.
   QUICK 3 in that screen also shows the stored name. (If letters still show here, hypothesis 1 is not the whole story.)
2. **0 writes**, after fix 1: gateway `read_scenes 01-A` and `21-D` must report A = "Dry" / "Verse", and the new journal capture must be v2.
3. **0 writes**: power-cycle the pedal, repeat step 2 (settles hypothesis 3: flash persistence).
4. **1 write**: `write_scene` 01-A, scene B name "Clean" (one approval). Expect: no `verificacion-fallida`, `read_scenes` A "Dry" + B "Clean", `undo_last_write`
   returns B to letter and keeps A (tests that `antes.gpscene` now carries names).
