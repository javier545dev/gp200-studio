# Incidente: escritura de «75 Chocolate» en 01-A, error «Empty Scene bank/preset did not persist»

## Resumen

- **Causa raíz:** el STORE nativo guarda el sonido LIVE. Al seleccionar el slot, el LIVE ya tiene aplicada la **posición física del pedal EXP**. El preset asigna EXP1 al parámetro 0 (Volume) del módulo VOL, y el camino `WritePlain` del upstream no vuelve a poner los valores BASE antes del STORE. El camino `Write` (bundles) sí lo hace. Por eso Volume se guardó como 0.7871, la posición actual del pedal en una escala de 0..100 (casi talón), en lugar de 85. Después la verificación `Same()`, que usa `EquivalentFunctional` y no excluye las palabras controladas por EXP, rechazó la escritura.
- **No es un problema de unidades.** VOL `0x06000003` «Volume» usa el mismo código y la misma escala 0..100 (default 100) en `mx42-catalog.json` y en `algorithms.json` de stock. Ni `PlainCopy`, ni `At`, ni `PrepareDelayInputs`, ni `BankService.Replacement` tocan ese valor: el esperado conserva 85.
- **El byte 11 y el offset 696 no causaron el fallo.** El byte 11 es el byte alto del `formatCode` de cabecera, que `At()` reescribe a 0x0200, y la comparación lo ignora. El offset 696 es la palabra 5, no declarada, de G-Chorus (MOD); el firmware la escribe y la comparación también la ignora. La única diferencia funcional comparada es VOL Volume.
- **La app tiene el mismo fallo** al escribir desde la biblioteca o importar un .prst plano: pasa por el mismo `WritePlain`. **`undo_last_write` también fallaría** en las condiciones actuales: el preset de fábrica guardado tiene Volume=100 y también asigna EXP1 a VOL.
- **Arreglo propuesto:** en `WritePlain`, preparar los valores BASE de las palabras controladas por EXP y del tempo antes del STORE, igual que `Write`. Es un cambio mínimo de upstream. Creo que no se puede evitar, porque la selección, el STORE y el `throw` ocurren dentro de ese método privado. Mientras tanto: escribir con el pedal EXP en punta y Volume=100, o no escribir presets con EXP→VOL distinto de la posición del pedal.

## 1. Offset 696 = 12.2078

- Los módulos son registros TLV 20 de 68 bytes de valor. `PresetDocument.GetEffect` lee los parámetros desde `r.Offset+12` (`Editor/Source/Model/PresetDocument.cs:126-130`). Las cabeceras de registro de los módulos 0..10 están en 160 + 72·m.
- El módulo 7 (MOD) está en el registro 664, con código `0x04000001` = **G-Chorus** (`mx42-catalog.json`, family 7, ordinal 1). Sus parámetros empiezan en 676, así que 696 es la **palabra 5**.
- G-Chorus solo declara los índices 0..3: Depth, Rate (bind=3), Volume y Sync (SubType Power). La palabra 5 no es un control declarado. Los valores esperados (45, 0.8, 50, 0) coinciden con los guardados.
- 12.2078 es estado interno que el firmware escribe al hacer STORE del LIVE; seguramente es un valor DSP derivado. No conozco su semántica y es una inferencia. Antes del STORE, con otra variante de chorus, valía 0.
- `EquivalentFunctional` compara solo las palabras declaradas (`Editor/Source/Model/PresetComparison.cs:55`), así que no intervino en el fallo.

## 2. VOL Volume 85 → 0.7871

Evidencia del archivo esperado, registros TLV 12:

- `000a 0000 0000c842 00000000` significa EXP ID 0x00 (EXP1 A), dueño módulo 10 (VOL), parámetro 0, extremos 100/0. El mismo registro está en el actual y en el preset de fábrica anterior.
- `tools/lib/prst.mjs:5-7` copia la región de controladores/EXP de una plantilla escrita por el dispositivo. Por eso todos los presets de `tools/build.mjs` heredan EXP1→VOL Volume.

Secuencia en `Editor/Source/Services/Mx42PresetTransactions.cs`:

- `:276`: envía Replacement con el slot no seleccionado y después hace `Select(slot)`. Al cargar, el firmware aplica la posición física de EXP1 al Volume del LIVE.
- `:277-280`: lee y restaura un banco de Scenes vacío y proyecta CHAIN (palabras 13/14 de VOL). **No hay paso de staging de EXP/tempo.**
- `:281`: envía STORE (`BankService.Commit`). Según el protocolo, `02-presets.md` / `04-scenes-store.md:82`, STORE «Saves the current sound».
- `:282-284`: `Same(target,stored)` usa `PresetComparison.EquivalentFunctional` (`:75`). Esa función compara la palabra 0 de VOL y falla, y entonces se lanza la excepción del incidente.

Contraste con el camino de bundles, `Write`:

- `:155-163` dice: «STORE samples LIVE, which can inherit the clock tempo and physical EXP. Stage the patch values only…».
- Aplica `WithRuntimeExp(live.Baseline, baseDoc)` (`:97-109`) más el tempo con `live.ApplyCore` antes del STORE y lo verifica.
- El protocolo lo exige:
  - `04-scenes-store.md:93`: «If BPM or EXP-controlled parameters changed, apply exact BASE values with partial edits … Only then send STORE once».
  - `04-scenes-store.md:7`: «LIVE is the current sound, including EXP movement».
  - `02-presets.md:116`: «Never replay the instantaneous pedal position as a user setting».
- La propia app reconoce el problema en `PresetComparison.EquivalentStoredSettings` (`PresetComparison.cs:4-21`): «EXP-controlled positions are runtime values». Pero `WritePlain` no usa esa función.

Por qué 0.7871:

- Con extremos 0..100, el valor es la posición del pedal × 100. 0.787 corresponde a un pedal casi en talón, con algo de offset del ADC. Esto es una inferencia.
- Se puede comprobar en solo lectura: leer el VOL del preset activo con el pedal en talón y en punta.
- Los presets de fábrica muestran 100 porque se guardaron con ese valor de serie. Su valor guardado no cambia hasta que alguien les hace STORE.

Escala y conversiones:

- `mx42-catalog.json` (family 10, ordinal 0, nativeCode 100663299) y `algorithms.json` (VOL, code 100663299) dicen lo mismo: Volume 0..100, default 100. **No hay otro algoritmo ni otro mapeo, y no hay conversión de unidades.**
- `PlainCopy` (`:286-298`) solo llama a `At` y a `PrepareDelayInputs`, y valida que los valores sean finitos.
- `PrepareDelayInputs` (`Editor/Source/Model/Mx42Model.cs:165-180`) solo actúa sobre módulos con layout `Delay`.
- `At` (`:74`) reconstruye el documento con `FromSnapshot` sin tocar los floats. El esperado tiene 85.0, lo que lo confirma.
- El STORE no convierte unidades: guarda el valor LIVE.

## 3. Byte 11

- Los bytes 10..11 son el `formatCode` u16 LE de la cabecera PRST.
- `At()` llama a `PresetDocument.FromSnapshot(..., 0x200)` (`Mx42PresetTransactions.cs:74`), y `FromSnapshot` lo escribe en `PresetDocument.cs:51`. Por eso el esperado tiene 0x0200, con byte 11 = 2.
- El archivo de origen, el preset de fábrica y lo leído del pedal tienen 0x0600, con byte 11 = 6.
- El pedal no guarda la cabecera del Replacement: el Replacement envía TLV, no cabecera. La lectura reconstruye 0x0600.
- `SnapshotRecords()` solo incluye los TLV, así que la comparación no lo ve. Es inocuo.

Otras diferencias entre el origen y el esperado, todas normales de `At`/`Replacement`:

- bytes 24..31 a cero, por política (`PresetDocument.cs:57-58`);
- slot en el registro 2 (byte 52) y en el registro 8 (byte 144);
- palabras 13/14 del VOL, de 944 a 951 (proyección CHAIN, `:280`).

## 4. ¿La app falla igual? ¿Hay que convertir los presets de build.mjs?

**Sí, la app falla igual.** Todos estos caminos llegan a `Mx42PresetTransactions.ReplaceManyAsync` → `WritePlain` (`:300-301`):

- la biblioteca de Mac: `Mac/UI/Library/LibraryPanel.cs:97,1123` → `BankService.ReplaceManyAsync`, que con MX42 crea `Mx42PresetTransactions("replace-many")` (`Editor/Source/Services/BankService.cs:274-278`);
- `ReplaceAsync` (`BankService.cs:267-271`);
- la importación de .prst del editor (`Editor/Source/UI/EditorWorkspace.cs:181,187`).

Cualquier .prst plano con una asignación EXP cuyo valor guardado sea distinto de la posición física actual del pedal falla de la misma forma. Eso incluye casi todos los presets con EXP1→VOL cuando el pedal no está en punta.

**No hace falta convertir unidades.** Al importar un .prst de stock en una sesión MX42, la app solo llama a `PrepareDelayInputs` (`EditorWorkspace.cs:181`), que no cambia VOL. Lo que sí conviene cambiar en `tools/lib/prst.mjs` / `build.mjs` es la semántica:

- Con EXP1→VOL, el valor guardado de Volume se sobrescribe con la posición del pedal cada vez que se carga el preset. Por eso 85 no tiene efecto persistente.
- Usar Volume=100, el valor de fábrica, o bien quitar la asignación EXP si se quiere un nivel fijo de 85.

## 5. ¿Es seguro `undo_last_write`?

**No, en el estado actual.**

- `UndoAsync` (`Gateway/GatewayTools.cs:274-297`) escribe `antes.prst` con `GuardedWriteAsync`, que llama a `write.Bank.ReplaceManyAsync(slot,[incoming])` (`:369`). Es el mismo `WritePlain`.
- El preset de fábrica tiene Volume=100 y EXP1→VOL. Con el pedal en ~0.8 %, el STORE guardará ~0.79, `Same()` fallará con la misma excepción y el diario quedará como «fallida».
- El slot quedaría con «It's GP-200» y un Volume ≈ 0.79. Es funcionalmente casi idéntico, porque el pedal sobrescribe Volume al cargar, pero no es una restauración exacta.
- Además, el aviso de `:292-293` compara `written` (85) con el contenido actual (0.787) mediante `PresetValidator.SameContent` → `EquivalentFunctional` (`Gateway/PresetValidator.cs:59-65`). Mostrará el falso positivo «la posición cambió después de la escritura».

Solución temporal sin código: poner el pedal EXP en **punta** (100 %) antes de aprobar. Entonces LIVE = 100 = el valor guardado y la verificación pasa, siempre que el sensor llegue exactamente al extremo; no está verificado. Lo correcto es aplicar primero el arreglo del punto 6.

## 6. Arreglo concreto y tests

**A. Upstream, mínimo y creo que inevitable.** En `Editor/Source/Services/Mx42PresetTransactions.cs`, `WritePlain`, entre `Mx42SceneUsb.Restore(...)` (`:280`) y el STORE (`:281`), replicar el staging de `Write` (`:157-163`):

```csharp
var live=await LiveEditing.ConnectCurrentAsync();
var staged=WithRuntimeExp(live.Baseline,target);           // valores BASE en palabras EXP
if(staged.Tempo!=target.Tempo)staged.SetPatchTempo(target.Tempo);
if(!Same(target,live.Baseline)){await live.ApplyCore(staged);}
if(!Same(target,await bank.ActiveAsync()))throw new IOException("Active preset differs from target. Replacement sent, STORE not sent. Backup: "+DirectoryPath);
```

- Así el protocolo se cumple (`04-scenes-store.md:93`) y la verificación posterior puede seguir siendo estricta.
- Hay que documentarlo como parche local del vendor, porque `Editor/` solo recibe commits «Update 0.8.x».
- No veo una alternativa fuera de upstream: el `Select`, el STORE y el `throw` están dentro de un método privado, y `LiveEditing`/`WithRuntimeExp` son `internal`.
- Una vía que no he verificado: envolver el .prst plano como `Mx42PresetBundle` con Scenes vacías y pasarlo por `ImportAsync` → `Write` (`:208`), que ya hace el staging. Requiere construir el bundle con las APIs internas; es más arriesgado.

**B. Gateway (`Gateway/`), sin upstream:**

- Preflight en `write_preset`/`undo_last_write`: si `incoming` tiene un TLV 12 con dueño < 11, avisar en el diálogo de aprobación. Mientras A no exista, también se puede rechazar con el mensaje «el valor guardado de X lo fijará la posición del pedal EXP; pon el pedal en …».
- En el aviso de `UndoAsync`, comparar con `PresetComparison.EquivalentStoredSettings` en lugar de `EquivalentFunctional`, para no dar falsos positivos por EXP.

**C. `tools/lib/prst.mjs` / `build.mjs`:**

- Al detectar que la región EXP copiada de la plantilla asigna EXP1 al VOL (registro 12 `00 0a 00 00`), forzar o validar Volume=100, o hacer explícito el nivel con la asignación EXP quitada (owner 255).
- Regenerar `presets/the-1975/*.prst`.
- `Ai/Song/Prst.cs` debe aplicar la misma regla si genera presets.

**D. Tests:**

1. `Core.Tests` o `Editor` tests, regresión de comparación: dos documentos que solo se diferencian en la palabra 0 del VOL con EXP1→VOL. `EquivalentFunctional` debe dar false y `EquivalentStoredSettings` debe dar true.
2. Test del staging: extraer de `WritePlain` un helper puro `StageForStore(target, liveBaseline)` y comprobar que la palabra controlada por EXP vuelve al valor BASE (85), que el tempo se ajusta y que las asignaciones no cambian.
3. `Gateway.Tests` (`WriteSafetyTests`/`Fakes.cs`): un fake de banco que simule «STORE guarda LIVE con la posición EXP = 0.787». Tres casos:
   - antes del arreglo: estado `fallida`, y undo disponible;
   - con el preflight B: aviso o rechazo sin enviar nada;
   - el undo no muestra el aviso falso de «la posición cambió» cuando solo difiere la palabra EXP.
4. Test de node para `tools/lib/prst.mjs`: un preset construido con la plantilla que tiene EXP1→VOL debe acabar con Volume=100, o sin la asignación.

## Estado del pedal

El slot 01-A contiene «75 Chocolate» con Volume 0.7871. En la práctica suena igual que con 85, porque el pedal EXP fija Volume al cargar el preset. El resto de módulos coincide con lo esperado. La copia de fábrica está en el diario y en `0001-0-stored-before.prst` de la carpeta de backup.

## Log

- L1 (2026-12-30): arreglo A aplicado como parche local de hardware en `Mx42PresetTransactions.WritePlain`: tras vaciar Scenes y proyectar CHAIN, `StageForStore(live.Baseline,target)` (reutiliza `WithRuntimeExp` + `SetPatchTempo`, igual que `Write`) y `live.ApplyCore` antes del STORE; sin cambios si LIVE ya coincide. Tests: `Core.Tests/PlainStoreStagingTests.cs` (RED por helper inexistente, luego GREEN).
- L2 (2026-12-30): incidente `rename_preset("04-B","Twiggy Test")` (diario `000018-20261230-085239-write-04-B`): el STORE guardó VOL Volume en la posición física del EXP (bytes 892-895) además de la normalización CHAIN 13/14 (944-951); se restauró con undo. Causa: `Mx42PresetTransactions.Write` (usado por rename, copy/move, swap, save-as, import, copy/swap de banco) solo preparaba LIVE si las palabras LIVE de Scenes o el tempo diferían. Arreglo `7e8cd48`: `StageForBankStore` usa siempre `StageForStore` antes del STORE (RED observado en `Core.Tests/BankStoreStagingTests`). Gateway `3aff7dc`: `BankMismatch` nombra los módulos/parámetros distintos y acepta solo la normalización CHAIN documentada (fixtures reales en `Gateway.Tests/Fixtures/rename-04b-*.prst`). Totales: Mac 481, Core 23, Ai 61, Gateway 171, 0 fallos. Pendiente: confirmar en el pedal real.
- L3 (2026-12-30): incidente `swap_presets` 04-B<->04-C (diario `000031-20261230-090139-write-04-B 04-C`, deshecho en 000032): "04-B («Radio Cat») difiere de lo esperado: VOL Volume 100 -> 0.787". Causa: no era el orden del staging (cada `Write` hace su `Select(slot)` y `StageForBankStore` justo antes de su STORE) sino el bundle capturado: `Backup` -> `Capture` selecciona el slot y lee LIVE con la posición física del EXP; sin Scene BASE guardada, `Mx42PresetBundle.Create` toma BASE = LIVE, así que el staging "restauró" 0.787 y `VerifyStore` lo aceptó. Arreglo (parche local): `Backup` devuelve `WithStoredBase(bundle, stored)`, que toma las palabras controladas por EXP y el tempo del preset almacenado (`WithStoredExp`) en LIVE, BASE y en las LiveWords del snapshot; valida el bundle antes de cualquier escritura. Afecta rename, copy/move, swap y operaciones de banco. Tests `Core.Tests/BankBackupBaseTests.cs` (RED por compilación, luego GREEN). Totales: Mac 481, Core 26, Ai 61, Gateway 171, 0 fallos. Pendiente: confirmar en el pedal real.
