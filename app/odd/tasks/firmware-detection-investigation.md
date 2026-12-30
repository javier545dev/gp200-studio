# GP-200 Mac editor — Stock vs Custom firmware: detection, feature matrix, real effect lists

Read-only investigation. Repo: `/Users/javier/Documents/gp-200-presets/editor-macos`.
Docs: `/tmp/gp200-protocol/0.8.4/GP200_Custom_0.8.4_Public_Protocol_1.4.0_EN/` (abbreviated `DOC/`).
Tags: **[code]** = code-confirmed, **[doc]** = doc-confirmed, **[inferred]** = my reading, needs hardware or more proof.

---

## A) Detection

### A.1 The requests that distinguish stock from Custom

| # | Request | Custom 0.8.4 answer | Stock answer | Timeout in code |
|---|---|---|---|---|
| 1 | Native Identity: `0x11`, empty TLV `0x2001` (hex in DOC/README.md "First connection" step 1) | 0x2001 with 4 opaque bytes | same shape | 3000 ms (ReadOnlyMidi.cs:168 default) |
| 2 | Native State: `0x11`, empty TLV `0x1006` | 0x1007 (72 B, format u16@0, slot u16@4) + 0x1004 (124 B) | same shape | 3000 ms |
| 3 | **MXE1 HELLO 0/0**: `0x11`, one TLV 0x1009 (32-byte MXE1 header, service 0 op 0, fresh nonce) | `0x12` reply, status 0, 32-byte payload `[1, flags, 32, 8, 4144, chunk, 12, 0x3149584D]` | no documented answer | **500 ms** (Mx42Integration.cs:47) |
| 4 | MXE1 7/7 (Scenes Universal discovery) | 20 bytes `[0x3253424D, 6800, 380, var, 8]` | — | 500 ms |
| 5 | MXE1 6/9 (FX Lab profile) | status 0, a=0x52333238, b=124, empty payload | — | 500 ms |

- Identity cannot distinguish: "0x2001, four opaque bytes. Does not identify the Custom revision" **[doc]** DOC/01-transport.md §Initial queries; "A MIDI identity reply alone cannot establish the complete device profile" **[doc]** DOC/README.md line 9.
- HELLO is the discriminator. Layout and flags: **[doc]** DOC/01-transport.md §MXE1 (table + bit table). The 0x3149584D trailer is the "layout id"; "Block dependent writes on a layout mismatch. Renegotiate per connection. A mask such as 0x2FFFF is not a version identifier."
- What stock does with an MXE1 0x1009: **not documented**. The docs only say "A timeout does not establish a firmware type or grant write access" (DOC/01-transport.md §Session ownership item 2) and "A failed discovery is not evidence that a replacement is stock" (DOC/07-integration.md §Delay and installed effect examples). The code assumes legacy devices ignore discovery (comment Mx42Integration.cs:27) **[inferred]**: stock gives no reply, so it times out after 500 ms. Hardware must confirm whether stock is silent, sends an error record, or sends something else.
- Required detection rule (from the docs): *HELLO valid ⇒ Custom (MX42 layout) with the flags it reports*. *HELLO timeout or invalid ⇒ "Custom interface not detected"*. Treat that as stock-compatible: native features only, Custom features off. Do not record it as "proven stock".

### A.2 What the code already does (or nearly does)

- `Mx42Integration.Probe()` **[code]** Editor/Source/Transport/Mx42Integration.cs:12-34:
  - **Returns false immediately when the configured profile is not MX42** (line 14 `if(!CatalogRuntime.Current.IsMx42)return false;`). With the Stock profile, HELLO is never sent.
  - Sends HELLO `Request(0,0)` (line 18). Validates status 0, size 32, version 1, NAM slots 32, footswitches 8, scene bytes 4144, chunk 128 or 1024, families 12 and layout id 0x3149584D (line 19, constants in Editor/Source/Model/Mx42Capabilities.cs:32-36). On success it stores `DeviceSession.Current.Capabilities` and `MaxChunk` (line 20).
  - If `SceneSnapshot` is set, it sends 7/7 and sets `EightScenes` through `Mx42SceneUsb.IsUniversal` (lines 21-28; check in Editor/Source/Model/Mx42SceneUsb.cs:190-194). It swallows IOException and TimeoutException there.
  - A timeout becomes an IOException ("No llegó la respuesta esperada de GP-200.", ReadOnlyMidi.cs:258 on macOS), and `catch(IOException){return false;}` (line 33) turns it into false. So **Probe already works as a detector**. Two things stop it from being one: the IsMx42 precondition and callers that ignore its result.
- `Mx42Integration.Request` **[code]** Mx42Integration.cs:36-58: the capability guard `DeviceOperations.Required` returns 0 for (0,0), (7,7) and (6,≤9) (Editor/Source/Transport/DeviceOperationKind.cs:11). So HELLO, 7/7 and 6/9 can be sent with Capabilities=0. Only `Probe` itself has the IsMx42 early return.
- `Mx42Policy.CheckWire` **[code]** Editor/Source/Transport/Mx42Policy.cs:38-41: with the stock profile it returns early unless `UniversalObserved`, so a 0x1009 HELLO is not blocked on the wire.
- **Passive signal already present** **[code]** Mx42Policy.cs:18-19: `ObserveSnapshot` sets `UniversalObserved` when any type-20 effect ID in Active has prefix 0xE5..0xEB (universal or FX Lab IDs, which only Custom produces). With the Stock profile, CheckWire then refuses edits: "Universal effect IDs were observed. Select the MX42 profile before sending edits." (line 41). This is a strong one-way hint (Custom ⇒ maybe universal IDs) but it is not a detector: a Custom preset may contain only native IDs. Note that `DeviceSession.Reset()` does not clear `UniversalObserved` (DeviceSession.cs:45) **[code]**.
- `DeviceSession` **[code]** Editor/Source/Transport/DeviceSession.cs:
  - holds `Capabilities`, `MaxChunk`, `EightScenes`, `Format` and `Connected` (lines 12-18).
  - **The catalog is a `Lazy<Catalog>` built once from `AppPreferences.Load()`** (lines 10, 26). `Catalog.Configured` calls `ApplyMx42()` only when `DeviceProfile=="MX42"` (Editor/Source/Model/CatalogRuntime.cs:14-19). So the profile is fixed for the process lifetime, which is why the Profile area says "Reinicia el editor" (Mac/UI/Areas/Profile/ProfileAreaWindow.cs:40,60).
- Connect path **[code]**:
  - Mac `ToggleLiveAsync` (Mac/UI/EditorWindow.cs:1394-1450) refuses when `AppPreferences.ProfileSelectionRequired` (1403-1410), then calls `LiveEditing.ConnectAsync()` (1427).
  - `LiveEditing.ConnectAsync` (Editor/Source/Services/LiveEditing.cs:23-41) runs, in order: Identity (28), State (29), and only `if(SharedCatalog.IsMx42)`: `Probe()`, `ReadNamNames()`, `DiscoverFx()` (31). Then Active (32), `Mx42ChainUsb` normalize (34), `ObserveActive` (35), `DiscoverEq` via 4/0 (36).
  - **The `Probe()` result is discarded** (line 31). An MX42 profile connected to a stock pedal continues with Capabilities=0. The Mac status then says "MX42 conectado · edición en vivo y escenas detectadas." (EditorWindow.cs:1434-1436), and the Firmware area says "Conectada · responde el firmware Custom" (EditorWindow.cs:881). Both are based only on `IsMx42`, the manual choice, not on the HELLO answer. That is a false claim today.
  - Auto-connect `TryAutoConnectAsync` (EditorWindow.cs:1383-1392) is also blocked by `ProfileSelectionRequired`.
- `AppPreferences` **[code]** Editor/Source/Infrastructure/AppPreferences.cs:
  - `DeviceProfile` defaults to "MX42" (line 10). Only "Stock" or "MX42" are accepted (line 39).
  - Legacy "Custom" or "Custom5" values and `NeedsProfileSelection` force `ProfileSelectionRequired` (lines 28-30).
- Cli `identity` **[code]** Cli/Program.cs:21-23 only prints the 0x2001 record (`ReadOnlyMidi.QueryAsync(ReadQuery.Identity)`). There is no HELLO or `capabilities` command. It is a useful place for a read-only `hello` command to capture real stock and Custom answers on hardware.

### A.3 Firmware version

- **Stock:** no documented request returns a version string.
  - Identity is "four opaque bytes" **[doc]** (DOC/01-transport.md §Initial queries).
  - `GlobalSnapshot` explicitly does "no inference of firmware version" **[code]** (Editor/Source/Model/DeviceState.cs:5).
  - The 4 identity bytes could serve as a *fingerprint* to log and compare across firmwares **[inferred]**. Hardware must show whether they change between stock versions and Custom.
- **Custom:** no build version either.
  - HELLO: "A mask such as 0x2FFFF is not a version identifier" **[doc]** (DOC/01-transport.md §MXE1).
  - 7/7: "These values identify the supported interface only. Do not infer the installed build from HELLO" **[doc]** (DOC/10-universal.md §Discovery). The variable 4th field is to be ignored.
  - The reference version "1.4.0" identifies the document (DOC/README.md line 7).
  - What *can* be reported: the interface level from the HELLO flags (feature set), chunk, 7/7 (8 Scenes), FX Lab profile (6/9) and its summary generation (6/8, +36), and EQ model count.
  - PRST format: State 0x1007 format u16@0 (LiveEditing.cs:30; DOC/07-integration.md §Complete reference read: "Obtain the file format from State type 0x1007 at +0, independently of the Custom version label").
- Today the Firmware area's "Instalado" value is a manual mark (Mac/Updates/FirmwareWindow.cs:51,97 `MarkInstalled`) **[code]**.

---

## B) Feature matrix — what gates each Mac feature, and what a stock pedal gets

"Stock pedal" assumes the user picked **Stock** (the correct profile). Where it matters, the mis-profile case (MX42 chosen, stock pedal) is noted, because today that is the dangerous one.

| Feature (Mac UI) | Gate in code | Stock pedal (Stock profile) | MX42 profile + stock pedal (today) |
|---|---|---|---|
| Live edit (params, bypass, order) | Native 0x12 writes via `LiveEditing`. MX42-only extras: `Mx42Policy` checks (Mx42Policy.cs:27-34), `Mx42ChainUsb.Available` (Mx42ChainUsb.cs:20) | **Works** [code: no profile gate; status "EN VIVO · …" EditorWindow.cs:1435]. Blocked if universal IDs were seen (Mx42Policy.cs:41) | Partly works with native IDs [inferred]. Per-feature NotSupported errors where `Supports(...)` is needed (LiveEditing.cs:183-184 family change, 204 param 12) |
| Save | Mac `SaveAsync` writes a **local .prst only** (Mac/UI/EditorWindow.cs:1770-1810) | Works (local file) [code] | Works (local) |
| Send to pedal / bank ops (rename, copy, move, swap, clear, replace many) | `BankService` (Editor/Source/Services/BankService.cs). MX42 branches at 156,198,254,270,277,290,303 → `Mx42PresetTransactions.RequireWrite` (Mx42PresetTransactions.cs:76) needs SceneSnapshot+SceneRestore+PresetAdmission. "Mover banco" menu enabled only `IsMx42` (Mac/UI/EditorWindow.cs:893; LibraryPanel.cs:730,749,920) | Native path works [code: non-MX42 branches]. **Move bank disabled** (menu greyed) | **Error**: NotSupportedException "Complete Scene restore and reviewed native preset replacement are not available…" (Mx42PresetTransactions.cs:76). `BankService.cs:30-31` also refuses raw type 2/0x2009 writes |
| Scenes (count) | `sceneToolbar.Session(Catalog.IsMx42, …)` (EditorWindow.cs:1652); polling only if `IsMx42` (1654). E–H need `Mx42SceneUsb.Universal` (=EightScenes from 7/7) (Mac/UI/SceneToolbar.cs:332,370). Snapshot/restore/BASE need flags (Mx42SceneUsb.cs:197,210,239; SceneMailbox.cs:80-84) | **Hidden or inactive** (toolbar told custom=false) [code]. 0 Scenes | **Risk**: polling sends the legacy mailbox `SceneMailbox.Command`, a native 0x12 type-5 write to owner 10, word 15 (SceneMailbox.cs:107-113), to a pedal that does not implement it. Effect unknown [inferred; needs hardware] |
| Scene count on Custom | 4 (A–D) when 7/7 fails or is legacy; 8 (A–H) when 7/7 matches [code Mx42Integration.cs:21-28; doc DOC/10-universal.md §Discovery] | — | — |
| Dual chain / ChainRouting | `IFlowActions.SetDual` edits FxLoopMode with no profile gate (EditorWindow.cs:1321-1330). Live: native routing, or `Mx42ChainUsb` CHAIN 1/0–1/1 when `Supports(Chain)` (LiveEditing.cs:241) | **Works natively** [code: no gate]. Whether stock firmware accepts every routing word is unknown [inferred] | Native path (Chain flag absent) |
| Branch pan A/B | `Supports(BranchPan)` (LiveEditing.cs:83,96; EditorWindow upstream Editor/Source/UI/EditorWindow.cs:196; ChainControls.cs:82) | Hidden or unavailable ("Pan A/B unavailable.") [code] | same |
| FX loop | Part of ChainRouting / FxLoopMode, native PRST [code EditorWindow.cs:1308-1330] | Works [inferred] | Works [inferred] |
| Universal blocks / families | `Catalog.ForModule` → on MX42 `ForFamily(module,module)` (Editor/Source/Model/Catalog.cs:122; Mx42Model.cs:282-287). Cross-family needs `UniversalSlotSix` (LiveEditing.cs:183-184; Mx42Ui.cs:17,36). The Mac picker uses `catalog.ForModule(module)` (Mac/UI/EditorWorkspace.cs:216), so **the Mac picker offers only the block's own family even on Custom** | Native list from algorithms.json | MX42 list shown. A universal choice can fail with NotSupported |
| NAM names | `Supports(NamNames)` (Mx42Integration.cs:95); 3/0 ×32 | Labels "installed name unknown" (Mx42Model.cs:21). NAM family absent from stock catalog [inferred] | Names stay unknown, no error |
| NAM upload | `HasLoader`/`HasRecovery` → `Supports(NamUpload)` / `NamRecovery` (Mac/UI/Areas/Nam/EditorWindow.Nam.cs:21-29; NamWindow.cs:121,136,182,232,240) | Load disabled; "El firmware instalado no tiene cargador NAM USB nativo." [code NamWindow.cs:240] | same message |
| IR bank | `IrService` native 0x100a/0x100c/0x1015 (DeviceMidi.cs:54); **no profile gate** found | **Works** (upstream stock feature) [code: no gate; inferred working] | Works |
| SnapTone (CLO) | `SnapToneImportService` native 0x1012 (DeviceMidi.cs:59); no profile gate | **Works** [inferred] | Works |
| FX Lab | `FxLabService` → `Probe()` + `Supports(PresetAdmission)` (FxLabService.cs:41-42). 6/9 profile check (FxLabService.cs:30,36). `catalog.Fx.SupportsLoad` (45) | **Error**: "Connect a GP-200 with compatible Custom firmware." (Probe returns false on the Stock profile) [code] | Same error after a 500 ms HELLO timeout |
| Drum live | `DrumLive`: `Probe()` + `Supports(DrumLive)` + chunk (DrumLive.cs:55-57) | **Error**: "Select Custom and install the Drum Live firmware." [code] | same |
| Drum bank | `SupportsBank` = DrumBank flag (DrumLiveBank.cs:8,39-41; Mac DrumAreaWindow.cs:447) | Bank controls hidden; error "Check the USB connection, Custom profile and Drum Bank firmware." [code] | same |
| Device settings (global EQ, MIDI, templates) | `DeviceSettings` native 0x1005/0x1008/… (DeviceMidi.cs:49); no profile gate | **Works** [inferred] | Works |
| Footswitch / Scene assignments | Footswitch modes are native. Scene control: `HasSceneControl => host.IsMx42 \|\| table?.Status is 0 or 1` (Mac/UI/Areas/Footswitch/FootswitchAreaWindow.cs:63). Errors "Las escenas requieren el perfil Custom (MX42)." (99) and "El modo Scenes no está verificado para esta generación." (181). SFU1/SFU2 = 0x5346 (DOC/10-universal.md §Scene footswitches; DOC/05-settings-drums.md) | Footswitch template works; Scene parts → error message [code] | SFU read fails or times out [inferred] |
| AI preset build | Ai/Song/Prst.cs:66-80 loads its own embedded `effects.json`. Prompts list that catalog (Ai/Providers/Prompts.cs:14-41,146-154). No profile gate | Builds a local draft (native IDs) [code]. SongBuilder assumes the SC10 Scene capacity (Ai/Song/SongBuilder.cs:8): Scenes are meaningless on stock [inferred] | same |
| USB meter | Mac/UI/Flow/UsbAudioMeter.cs: no catalog or capability reference (grep) | Works (CoreAudio input; needs USB Audio "Normal") [inferred] | Works |
| Auto CAB match | `Mx42Policy.SupportsAutoCab` = AutoCabMatch+UniversalSlotSix (Mx42Policy.cs:7). Stock uses the native AutoCab global (LiveEditing.cs:38,43-50) | Native behaviour [code] | — |
| Param 12 on owner 10 (VOL) | `SlotElevenParameter12` (EditorWindow upstream :416; LiveEditing.cs:204; Mx42Policy.cs:27,85) | n/a | disabled card |

Summary: on the **correct Stock profile** the gates are mostly honest (hidden, disabled, or a clear NotSupported message). The real defects are:
1. The **MX42 profile on a stock pedal** connects "successfully", shows Custom status text, and sends Custom-only writes (the legacy Scene mailbox polling).
2. The **Stock profile on a Custom pedal** never probes, so it shows no Custom features. Edits get blocked once a universal ID is seen.

---

## C) Real effect lists

### C.1 Static data (current source of truth)

- Stock: `Editor/Data/algorithms.json` via `new Catalog(path)` (CatalogRuntime.cs:16; Catalog.cs:64-91) **[code]**. The question's "static Catalog.cs" is the parser; the data is this JSON.
- Custom: `Editor/Data/mx42-catalog.json`, hash-pinned (`MxCatalogHash`, Mx42Model.cs:22-30), schema `gp200-mx42-catalog/v1`. It holds 12 family counts (NAM family 11 = 32) and per-ordinal algorithms with parameters (Mx42Model.cs:32-56) **[code]**.
- Upstream doc catalog: `DOC/catalog.json` (40k lines) plus `fxlab-targets.json` (124 destinations) **[doc]**.
- AI uses a third, separate list: `Ai` resource `effects.json` (Ai/Song/Prst.cs:79) **[code]**.

### C.2 What can be read from the pedal

| Data | How | Code |
|---|---|---|
| **HELLO flags / chunk** | 0/0 | Mx42Integration.cs:18-20 |
| **8 Scenes** | 7/7 | Mx42Integration.cs:21-28 |
| **CAB map** (ordinal → native CAB ID) | 3/1, needs CabMap bit 11. "A 90-entry CAB map needs 360 bytes" | Mx42Integration.cs:83-89 → `ApplyMx42CabMap`; DOC/02-presets.md line 25 |
| **NAM names** (32 slots: occupied, CRC, arch, name) | 3/0 a=slot, bit 7 | Mx42Integration.cs:91-106; DOC/06-resources.md line 7 |
| **FX Lab inventory** | 6/9 profile → 6/8 summary (key 0: 124 destinations, flags, state, generation, installed and disabled bitmaps) → 6/8 per key (family, ordinal, revision, generation, control count, name) → 6/8 parameter pages (min, max, step, default, name) | FxInventory.cs:65-111; DOC/09-fx-lab.md §Detect support, §Read the installed effects |
| **Drop Tune / 32-model PRE** | Set from EightScenes (Mx42Integration.cs:30 → `SetDrop`, Mx42Model.cs:58-67) and from the snapshot (Mx42Model.cs:240) | DOC/10-universal.md §Native Drop Tune |
| **EQ model count** | (a) 4/0 admission of a plan with the native Parametric EQ on owner 6 and typed NONEs elsewhere: exact success ⇒ 7 (ParametricEq.cs:47-60). (b) Otherwise from a Scene snapshot plus an EQ NONE preset: `DetectEq` (ParametricEq.cs:70-88), used in Mx42Model.cs:151,187 | DOC/README.md line 11; DOC/02-presets.md line 80; DOC/04-scenes-store.md lines 69-71; DOC/07-integration.md §Chain EQ example |
| **Delay input layout** | `DiscoverParameterLayouts` from Active (DeviceSession.cs:23; Mx42Model.cs ~270-279) | DOC/02-presets.md#delay-input |
| **Stock** | Only what is in presets (type-20 effect IDs and params) and State/Identity. **No model catalog query exists for stock** [doc: none in DOC/01 §Initial queries]. The stock list must stay static | — |

- **What must stay static:** native model names, parameter names, ranges and menus for every family; the stock catalog entirely; and the Custom base catalog. Only FX Lab replacements (name and parameter pages), NAM names, CAB ordinal mapping, the EQ 6/7 toggle and Drop Tune (31/32 PRE) are device-sourced.
- Device data already flows into the picker. `Catalog.WireCode` substitutes installed FX Lab IDs (`Fx.Code(family,ordinal)`, Mx42Model.cs:291), and `FxInventory` builds `AlgorithmInfo` with `ResourceName="FX Lab"` (FxInventory.cs:103-106). NAM labels come from `AcceptMx42DeviceNames` **[code]**.

### C.3 The 6-vs-7 EQ ambiguity

- Docs: "Both variants can share the same version label. Preserve the original data and disable ambiguous edits until the model count is known" **[doc]** DOC/README.md line 11. With seven models, ordinals 6 and 7 swap for universal EQ IDs (DOC/02-presets.md line 80). In a 6-model file, 0xE9060006 is NONE (DOC/04-scenes-store.md line 71).
- The code already implements this:
  - `EqModels` is 0 (unknown), 6 or 7 (ParametricEq.cs:44,61-67).
  - Unknown blocks Scene restore and import: "EQ catalog not identified. Read an EQ NONE preset on the pedal before…" (Mx42Model.cs:334; LocalSceneFile.cs:45).
  - Conflicts throw "Conflicting EQ identities. Reconnect the pedal." (ParametricEq.cs:85).
  - **Gap:** `DiscoverEq` only ever sets 7 (line 60). A 6-model device stays at 0 until a snapshot proves it.
- Proposal:
  - The picker shows Parametric EQ only when `EqModels==7`. With 0, show EQ ordinals 6 and 7 as "no verificado" and read-only.
  - Never rewrite an existing EQ ID while the count is 0.

---

## D) Minimal design

### D.1 Auto-detect on connect

1. **Profile-independent probe.** Add `Mx42Integration.Detect()`, a copy of `Probe` without the `IsMx42` early return (Mx42Integration.cs:14). It sends HELLO 0/0 (500 ms); if HELLO is valid, also 7/7 and 6/9.
   - It returns `DetectedFirmware { Kind: Custom | NotDetected | Error, Flags, Chunk, EightScenes, FxLab, IdentityBytes }`.
   - Run it in `LiveEditing.ConnectAsync` right after State (LiveEditing.cs:29-31) **regardless of profile**, and **stop discarding the result**.
   - `Request(0,0)` is already allowed with Capabilities=0 (DeviceOperationKind.cs:11) and `CheckWire` lets it pass on Stock (Mx42Policy.cs:40).
2. **Effective profile = override ?? detected.**
   - Extend `AppPreferences.DeviceProfile` to accept `"Auto"` as the new default (AppPreferences.cs:10,39). Keep "Stock" and "MX42" as manual overrides.
   - `ProfileSelectionRequired` no longer blocks connection when Auto (EditorWindow.cs:1385,1403).
3. **Catalog switch without restart.** `DeviceSession.configuredCatalog` is a Lazy built once (DeviceSession.cs:10,26). Give `DeviceSession` an internal `UseProfile(EditorProfile)` that rebuilds the catalog (Stock → `new Catalog(path)`; MX42 → `+ ApplyMx42()`) **before** the Active read and decode (LiveEditing.cs:32-34).
   - Only do this between connections; `Reset()` must not swap it mid-operation.
   - Mac code captured `Catalog` at window level (EditorWindow.cs:1301,1652; EditorWorkspace's `catalog` field) and must re-read it after connect. **Risk:** open documents were decoded with the old catalog; reload or re-render them.
4. **Mismatch handling with a manual override:**
   - Override=MX42 and HELLO not detected: connect read-only native, show "Perfil Custom elegido pero la pedalera no responde a HELLO". Disable Custom features and **do not start Scene polling** (fixes the SceneMailbox write risk).
   - Override=Stock and HELLO valid: warn "La pedalera responde como Custom" and keep stock behaviour.
5. **Status text** must use the detected result, not `IsMx42`:
   - EditorWindow.cs:1434-1436 (connect status), 881 (`FirmwareHost.PedalState`), 1301 (`UpdateStatusRight`).
   - Show "Custom (interfaz MX42, 8 escenas, FX Lab)" from flags. Do not invent a version number (A.3).
6. **Perfil area** (Mac/UI/Areas/Profile/ProfileAreaWindow.cs):
   - Tabs become `["Automático", "Stock", "Custom (MX42)"]` (line 33).
   - Add a read-only "Detectado" card: kind, flag list, chunk, scenes 4/8, FX Lab yes/no, EQ 6/7/unknown, identity bytes hex.
   - The hint "Reinicia el editor…" (40, 60) becomes "Se aplica al reconectar".
   - Extend `IProfileHost` (lines 9-17) with `Detected` and `Reconnect()`.
7. **Cli:** add a read-only `hello` command next to `identity` (Cli/Program.cs:21-23). It prints the HELLO payload and the 7/7 and 6/9 replies, and is used to capture hardware evidence.

### D.2 UI gating by real capabilities (Mac files and members)

| Control | File / member | Rule |
|---|---|---|
| Scene toolbar + polling | Mac/UI/EditorWindow.cs:1652-1654 `RefreshSceneToolbarAsync` → `sceneToolbar.Session(custom, …)` | `custom = detected.Custom && Supports(SceneSnapshot)`. E–H already via `Mx42SceneUsb.Universal` (SceneToolbar.cs:332,370) |
| Move bank menu | EditorWindow.cs:893 `ILibraryHost.SupportsBankMove` | `Supports(SceneSnapshot\|SceneRestore\|PresetAdmission)` instead of `IsMx42` |
| Send-to-pedal on Custom | LibraryPanel `SendToPedalAsync` via `BankPedal` (LibraryPanel.cs:59-71) | Disable with a reason when MX42 is active and `RequireWrite` would fail (Mx42PresetTransactions.cs:76) |
| Branch pan / dual chain | Mac/UI/Flow/SignalFlowView.cs (Dual switch), EditorWindow.cs:1321 `SetDual` | Pan control visible only with `Supports(BranchPan)`. Dual stays native |
| Effect picker | Mac/UI/EditorWorkspace.cs:216 `OpenPicker` → `catalog.ForModule` | On Custom with `UniversalSlotSix` use `ForFamily` + a family selector; mark FX Lab entries (`ResourceName=="FX Lab"`) and unverified entries (see D.3) |
| NAM | Mac/UI/Areas/Nam/EditorWindow.Nam.cs:21-29 | Already flag-based. Hide the rail entry when not Custom |
| FX Lab rail | Mac/UI/Areas/FxLab/EditorWindow.FxLab.cs:10 `CreateFxLabArea` | Disable the rail item unless the 6/9 profile is valid (detected.FxLab) instead of failing on open (FxLabService.cs:41-42) |
| Drum live / bank | Mac/UI/Areas/Drum/EditorWindow.Drum.cs:18, DrumAreaWindow.cs:447 | Live section disabled without the DrumLive flag; bank already via `SupportsBank` |
| Footswitch Scene part | Mac/UI/Areas/Footswitch/EditorWindow.Footswitch.cs:16 `IsMx42` | Use `detected.Custom` (SFU1 vs SFU2 by EightScenes) |
| Rail list | Mac/UI/EditorWindow.cs:292 (rail entries) | Add an `IsVisible` or `IsEnabled` per area from capabilities |
| Firmware area | EditorWindow.cs:881 | Use the detected state |

### D.3 Picker fed by real data with "no verificado" marking

- Source per entry:
  - **Device**: an FX Lab installed descriptor (FxInventory), a NAM slot name, or a CAB via the device CAB map.
  - **Static-confirmed**: a family the device confirmed (HELLO families 12 + catalog counts; EQ count known; PRE 31/32 known).
  - **Static-unverified**: EQ ordinals 6 and 7 when `EqModels==0`; PRE ordinal 31 when Drop is unknown; any native model on a NotDetected device, where we cannot verify which stock version it is.
- Add `AlgorithmInfo.Verification` (Device / Static / Unverified). Compute it in `Catalog.ForFamily`/`ForModule` (Mx42Model.cs:282-287; Catalog.cs:122). The picker shows a "no verificado" chip and keeps unverified entries **selectable only if the current block already holds them** (read-only), per DOC/README.md line 11 and DOC/README.md step 3 ("Keep missing or ambiguous effects read-only").
- Disabled FX Lab targets (bitmap +56) must not inherit native controls (FxInventory.cs:92). Show them as "desactivado".

### D.4 Risks

- **Catalog swap mid-session:** documents, scenes and undo stacks decoded with the stock catalog are invalid under MX42 (and the reverse). Swap only on a fresh connection and re-decode open pedal snapshots.
- **False "stock":** a busy Custom pedal (NAM screen, DAW holding the port) can time out HELLO at 500 ms (DOC/01-transport.md: "Extend reads if the chain screen is busy with NAM"). Allow one idle retry (DOC/01 §Session ownership 2: "After negotiation failure retry only idle reads") and label the result "no detectado", never "stock".
- **Unknown stock reaction to 0x1009:** sending MXE1 to stock may be ignored, may produce an error record, or may have undocumented side effects. HELLO is a query (DeviceOperationKind.cs:33) and is believed safe, but this is unverified.
- **Legacy Scene mailbox on stock** (SceneMailbox.cs:107-113): a native type-5 write to owner 10, word 15. Today it is reachable with a mis-chosen profile. Gating on detection removes it.
- `UniversalObserved` survives `Reset()` (DeviceSession.cs:45). After switching profile or pedal it may keep blocking edits.
- Three separate catalogs (algorithms.json, mx42-catalog.json, Ai effects.json) can drift. AI drafts ignore the detected profile.
- The default `DeviceProfile="MX42"` (AppPreferences.cs:10) means a new user with a stock pedal gets the mis-profile case unless they choose Stock.

### D.5 Needs hardware to confirm

1. Stock reply to HELLO 0/0, 7/7 and 6/9: silence (timeout), an error TLV, or other. Measure the timing.
2. Identity 0x2001 bytes on stock vs Custom, and across stock versions: is it usable as a fingerprint?
3. Whether native IR, SnapTone, settings, dual chain and FX loop behave identically on stock and Custom (assumed above).
4. EQ count on real Custom units: does the 4/0 probe return exactly status 0 with an empty payload on 7-model builds, and what does a 6-model build return (status 8 vs resource-limit)?
5. What the legacy Scene mailbox write (owner 10, word 15) does on stock firmware.
6. Whether HELLO reliably answers within 500 ms when the NAM chain screen is busy.
7. The 7/7 variable field and the 6/8 generation across reconnects (whether they are stable enough to show as "interface info").
