# Studio: IR auto-read with reload, SnapTone list like IR

Branch `feat/studio-ai-area`.

## Specs

- **S1** (L1) "el ir que al llegar a la pagina automaticamente lea los bancos": opening the IR area reads the IR slots
  from the pedal automatically when connected (no manual "Leer" first); offline: the usual empty/offline state, no
  error. Avoid re-reading on every visit if the data is fresh in this session, unless the pedal changed.
- **S2** (L1) "ponermos un boton de reload en la parte de arriba": the IR area header gets the icon-only reload button
  (`AreaKit.ReloadButton`, tooltip "Recargar") that re-reads the slots.
- **S3** (L1) "para los snaptone vamos a ponerle un listado tal como lo hace el ir": the SnapTone area shows its slots
  as a list with the same structure and behaviour as the IR list (slot number, name, occupied/empty, selection,
  actions), with the same auto-read on arrival and the same reload button.
- **S4** Strings via MacText.T; tests (headless, fakes; never MIDI); screenshots regenerated.

- **S5** (L3) "la vista de nam debe ser igual que ir y snapshop con un listado": the NAM area shows its 32 slots as a
  list with the same structure and behaviour as IR and SnapTone (AreaKit SlotPane/SlotList/SlotRow: slot number, name,
  occupied/empty, "n de 32" counter, selected row = target), auto-read on arrival when connected with the session
  cache, icon-only reload button in the header; keeps NAM upload validation and confirmations.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S4 | gentle-ai-worker | done | feat(studio) IR/SnapTone lists |
| T2 | S5 | gentle-ai-worker | done (uncommitted) | |

## Log

- **L1** (user, 2026-12-30): "hay un cambio de quedebemos hacer el ir que al llegar a la pagina automaticamente lea los bancos y ponermos un boton de reload en la parte de arriba, y para los snaptone vamos a ponerle un listado tal como lo hace el ir"
- **L2** (T1 worker, 2026-12-30, uncommitted): S1-S4 implemented in `app/Studio/UI/Areas/{AreaKit.cs,Ir/,SnapTone/}`.
  - **Arrival read**: the IR and SnapTone views read on `Opened` when the host is connected (a view is created fresh on every
    visit); offline keeps the unread state and its existing note, no error. `SessionSlots<T>` (AreaKit.cs) remembers the complete
    read per connection: `EditorWindow.irSlots` / `snapToneSlots` (fields in `EditorWindow.Ir.cs` / `.SnapTone.cs`, keyed by the
    `editor.live` object), so arriving again in the same connection shows the stored slots without reading; a new connection
    (another `live`), a failed read or an incomplete catalog (not 20 / 10 slots) reads again. Every write forgets first
    (`IIrHost.ForgetSlots` before rename/delete/import; `ISnapToneHost.ForgetSlots` before the upload), so a failed write is never trusted;
    the verified re-read stores the new names. `RememberedSlots` / `ForgetSlots` are default interface members (no other fake breaks).
  - **Reload (S2)**: header button `AreaKit.ReloadButton` (`IrRead`, `SnapToneRead`), icon only, tooltip/automation name «Recargar»,
    same `Refresh` action as before; the former text button «Leer banco» / «Leer slots» stays only in the empty state (`IrReadEmpty`,
    `SnapToneReadEmpty`).
  - **SnapTone list (S3)**: left pane 288 (`AreaKit.SlotPane` + `SlotList` + `SlotRow`, shared with IR): cap «Slots SnapTone», count
    «{0} de 10», rows = pedal label (`AMP 1`..`DST 5`, 50 wide) + name or italic «vacío» (state != 0, the overwrite question's rule),
    kit empty state until read. The destination `ComboBox` is gone: the selected row is the destination (read selects the first slot like
    IR), shown read-only in the «Destino» card (`SnapToneTarget`). Right side keeps the two-column loader (Origen/Conversión,
    Destino/Biblioteca) in its own scroll; design size 1040x520, min 900x480. `Cargar` is enabled only connected + a slot selected + not
    busy; «Solo convertir» keeps working offline. Upload still asks the same confirmation (overwrite warning for an occupied slot) and
    the list, actions and reload wait while a conversion/upload runs.
  - **Strings (S4)**: `MacText.SnapTone.cs` gains «Slots SnapTone», «Slots no leídos», «Lee los slots para ver los 10 slots SnapTone.»,
    «Selecciona un slot de la lista.», «Elige el slot en la lista de la izquierda.», «{0} de 10» (the old «Pulsa «Leer slots»…» is gone);
    `LanguageTests.Every_shown_literal_has_spanish_and_english_text` finds none of them missing.
  - **Fix on the way**: `FuncDataTemplate` hands the row template a `null` when `ItemsSource` is replaced after a write (NRE in the IR
    delete/rename/import tests); `AreaKit.SlotList` returns null for it.
  - **Tests** (`IrAreaTests`, `SnapToneAreaTests`, headless, fakes, no MIDI): arrival read connected / offline / again in the same
    connection (no read) / after the pedal changed / after a failed write / failed arrival read; reload button icon-only + tooltip ES/EN +
    re-read; SnapTone rows (number, name, occupied/empty, ES/EN), selection sets the destination and enables Cargar, offline and busy
    enabled states, pane layout. Existing tests adapted where arrival now reads (IR «unread» composition test uses an offline host;
    «Acting without reading» became «after a failed read»; SnapTone `ComboBox` -> `ListBox`). RED: `Studio.Tests` did not compile while the
    parallel Sync worker's test files were ahead of `Studio/Sync`, so the RED here is a probe: with both `Opened` arrival reads disabled
    35 of the 62 IR/SnapTone tests failed (arrival, cache, reload, rows, list-dependent flows); restored -> 62/62 pass.
  - **Not done here** (outside the allowed surface): regenerating the screenshots and the `app/AGENTS.md` one-liner for the lists.
- **L3** (user, 2026-12-30): "la vista de nam debe ser igual que ir y snapshop con un listado"
- **L4** (T2 worker, 2026-12-30, uncommitted): S5 implemented in `app/Studio/UI/Areas/Nam/` (+ `MacText.Nam.cs`, `NamAreaTests`).
  - **List (S5)**: left pane 288 (`AreaKit.SlotPane` + `SlotList` + `SlotRow`), cap «Posiciones NAM», count «{0} de 32», rows = number (`01`..`32`) +
    name or italic «vacío» (empty name); kit empty state «Posiciones no leídas» until read. The `NamDestination` `ComboBox` is gone: the selected
    row is the upload target (`NamSlots` list; read keeps the selection or selects the first), shown read-only in the «Destino» card
    (`NamTarget`, `NAM 03 · Lead · seleccionado en un preset`; the status line keeps saying why a slot cannot be loaded). Design size 860x500,
    min 760x500; the loader (Modelo, Destino) scrolls on the right, Renombrar/Cargar stay in the footer.
  - **Auto-read + cache**: `NamWindow` reads on `Opened` when connected (the former constructor read and `Loaded` are gone; tests await `Idle()`).
    `EditorWindow.namSlots` (`SessionSlots<NamSlotInfo>`, field in `EditorWindow.Nam.cs`, keyed by `editor.live`) is filled only by a complete read
    (32 slots, all verified) through `INamHost.SlotsRead`; `RememberedSlots` / `SlotsRead` / `ForgetSlots` are default interface members. A new
    connection, a failed or partial/unverified read, firmware without the loader (names only) and every write from the area (`ForgetSlots` right
    before `UploadAsync` / `RenameAsync`) read the pedal again; the verified re-read after a write stores the new names. Offline: unread state and
    its note, no error.
  - **Reload**: header button `NamRead` (`AreaKit.ReloadButton`, tooltip/automation «Recargar» / «Reload»), and the empty state's «Leer posiciones»
    (`NamReadEmpty`, enabled only connected); both wait while a load/rename runs.
  - **Unchanged**: file/name validation, `CheckCanWrite`, the confirmations (same texts), `RecheckAsync` (fresh slot read right before writing),
    recovery guard messages, `CanLoad` rules and the post-write verified re-read.
  - **Strings**: new «Posiciones NAM», «Posiciones no leídas», «Lee las 32 posiciones para ver los modelos NAM.», «Leer posiciones», «Selecciona una
    posición de la lista.», «Elige la posición en la lista de la izquierda.», «{0} de 32»; removed the ComboBox placeholders.
  - **Tests** (`NamAreaTests`, headless, fakes, no MIDI): arrival read connected / offline / again in the same connection (no read) / after reconnect /
    after a load and a rename (new names remembered) / after a failed write / failed arrival read / partial and unverified reads / no-loader firmware;
    reload button icon-only, tooltip ES/EN, re-read; rows from the fake inventory (number, name, vacío ES/EN); selection sets the target and load/rename
    enabled state; the load goes to the selected row; list, reload and actions wait while a load runs; pane layout. Existing tests adapted (ComboBox ->
    `ListBox`, `Loaded` -> `Idle()`, header now has the reload, new design size). RED: 30 of 35 `NamAreaTests` failed against the old ComboBox window
    (interface defaults added so the tests compile); GREEN: 35/35; full `dotnet test Studio.Tests` 1012/1012, `dotnet build Studio` 0 warnings, 0 errors.
  - **Not done here** (outside the allowed surface): regenerating the screenshots and the `app/AGENTS.md` one-liner for the NAM list.
