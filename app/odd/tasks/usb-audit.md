# Auditoría USB de la app GP-200 para Mac — pedal con firmware antiguo

Fecha: 2026-12-29. Repositorio: `/Users/javier/Documents/gp-200-presets/editor-macos` (rama de trabajo del port macOS).
Documentación de protocolo: `/tmp/gp200-protocol/0.8.4/GP200_Custom_0.8.4_Public_Protocol_1.4.0_EN/` (abreviada `DOC/`).

Marcas de evidencia:
- **[código]** confirmado leyendo el código (ruta:línea).
- **[doc]** confirmado en la documentación del protocolo.
- **[hardware]** observado en la GP-200 conectada hoy (o en `preferences.json`/`conexion.log` de esta máquina).
- **[inferido]** deducción razonable, todavía sin prueba.

---

## 0. Resumen para decidir rápido

1. **El hallazgo más importante:** la app está usando el **catálogo Custom (MX42)** aunque el pedal no responde como Custom.
   `~/Library/Application Support/GP200 Replica/Preferences/preferences.json` tiene `"DeviceProfile": "MX42"` **[hardware]**, que además es
   el valor por defecto (`Editor/Source/Infrastructure/AppPreferences.cs:10`) **[código]**. En modo Automático, un resultado
   "Custom no detectado" **no** cambia el catálogo a Stock (decisión L3/L4; `Mac/Device/FirmwareSession.cs:85-96`) **[código]**.
   Consecuencia: la edición en vivo y la lectura funcionan, pero **todas las operaciones de banco** (renombrar, duplicar, mover,
   intercambiar, vaciar, enviar, restaurar, copiar banco) se desvían a transacciones Custom que **se niegan antes de enviar nada**
   (`Editor/Source/Services/Mx42PresetTransactions.cs:76`, `Editor/Source/Transport/Mx42Policy.cs:104-105`) **[código]**.
   Es seguro (no escribe), pero esas funciones no sirven con este pedal hasta elegir el perfil **Stock** en Perfil y reiniciar.
2. La protección principal es buena: todos los comandos Custom (MXE1) pasan por `Mx42Integration.Request`, que exige el bit de
   capacidad correspondiente; con HELLO fallido las capacidades valen 0 y **no se envía nada** (`Editor/Source/Transport/Mx42Integration.cs:38-39`,
   `Editor/Source/Transport/DeviceOperationKind.cs:9-24`) **[código]**. Excepción: FX Lab (servicio 6, operaciones 0–9) no exige bit
   (`DeviceOperationKind.cs:11`); depende del bloqueo del área (ver §7).
3. La identidad `01000200` **no** identifica versión según la documentación (`DOC/01-transport.md:30`) **[doc]**. No hay tabla que la
   traduzca a una versión. El código sí conoce el firmware de fábrica **1.8.2** (plantilla de preset vacío capturada en una 1.8.2,
   `Editor/Source/Services/BankService.cs:235-237`) **[código]**, pero eso no prueba la versión de este pedal.
4. El asistente de firmware **nunca escribe firmware** (`Mac/Updates/FirmwareWindow.cs:100`) **[código]**; solo depende del USB para el
   respaldo de los 256 presets, que **sí funciona** con este pedal (L5: "256 presets read from the pedal") **[hardware]**.

---

## 1. Inventario de todo lo que depende de la conexión USB

Notación de comandos: `0x11` = petición/lectura nativa, `0x12` = escritura nativa (SysEx de Valeton); TLV = tipo de registro.
MXE1 = servicios Custom encapsulados en TLV `0x1009` (servicio/operación).

### 1.1 Conexión en vivo y reconexión automática

| Aspecto | Detalle |
|---|---|
| Comandos | Lectura identidad `0x11`+TLV `0x2001`, estado `0x1006`→`0x1007`/`0x1004`, preset activo (`ReadQuery.ActivePreset`) (`Editor/Source/Services/LiveEditing.cs:28-32`) **[código]**. Con catálogo MX42 además: HELLO MXE1 0/0 (`Mx42Integration.Probe`, `LiveEditing.cs:31`), luego `ReadNamNames`, `DiscoverFx`, `DiscoverEq` — los tres se saltan con capacidades 0 (`Mx42Integration.cs:84-85,90-94`; `Editor/Source/Model/FxInventory.cs:130-133`; `Editor/Source/Model/ParametricEq.cs:47-49`) **[código]**. Después, el detector Mac repite HELLO con un reintento (`Mac/Device/FirmwareDetection.cs:98-105`) **[código]**. Todo es lectura. |
| Código | `Mac/UI/EditorWindow.cs:1428-1510` (`TryAutoConnectAsync`, `ToggleLiveAsync`); temporizador de 150 ms (`EditorWindow.cs:36,106`); reconexión cada 3 s si está habilitada (`EditorWindow.cs:1430-1436, 1638-1645`) **[código]**. |
| Protección | Lecturas solamente; si falla, `session.Reset()` y estado desconectado (`LiveEditing.cs:40`, `EditorWindow.cs:1498-1505`); el registro va a `~/Library/Logs/GP200 Editor/conexion.log` **[código]**. La desconexión manual apaga la reconexión automática (`EditorWindow.cs:1457-1460`) **[código]**. |
| Firmware antiguo | Funciona: identidad y preset activo responden **[hardware]**. Cada conexión gasta hasta 3 HELLO de 500 ms sin respuesta (~1,5 s) **[código + inferido]**. El log muestra fallos ocasionales en la primera lectura ("No llegó la respuesta esperada", 20:27:06, `LiveEditing.cs:28`) que el reintento automático resuelve **[hardware]**. |

### 1.2 Refresco periódico del preset activo

| Aspecto | Detalle |
|---|---|
| Comandos | Lectura de preset activo (`LiveEditing.ReadCurrentAsync`, `LiveEditing.cs:76-79`) **[código]**. |
| Código | `EditorWindow.RefreshDeviceAsync` (`EditorWindow.cs:1638-1696`) con `DevicePollSchedule`: 150 ms durante 2 s tras actividad o cambio, 500 ms en reposo (`Editor/Source/Services/DevicePollSchedule.cs:4-13`) **[código]**. |
| Protección | No lee si hay edición en curso, área ocupada o lectura pendiente; descarta la lectura si llegó una edición mientras tanto (`EditorWindow.cs:1647, 1656-1658`) **[código]**. |
| Firmware antiguo | Funciona (sesión estable varios minutos, L5) **[hardware]**. |

### 1.3 Lista de los 256 presets del pedal

| Aspecto | Detalle |
|---|---|
| Comandos | 256 lecturas de preset guardado (`BankService.ReadLibraryAsync`/`ReadAsync`, `Editor/Source/Services/BankService.cs:45-66`) **[código]**. |
| Código | `LibraryPanel.RefreshPedalAsync` (`Mac/UI/Library/LibraryPanel.cs:781-795`); se dispara al conectar/desconectar (`EditorWindow.cs:793, 818`) y después de cada escritura de banco (`LibraryPanel.cs:811-815`) **[código]**. |
| Protección | Solo lectura. Sin conexión conserva la última lista leída (`LibraryPanel.cs:783`) **[código]**. |
| Firmware antiguo | Funciona: 256 presets leídos **[hardware, L5]**. |

### 1.4 Operaciones de banco (pestaña Pedal de la Biblioteca)

Todas pasan por `LibraryPanel.Run` (`LibraryPanel.cs:797-817`): exige conexión y que no haya edición en vivo (`RequirePedal`, `LibraryPanel.cs:756-765`), pide confirmación con aviso de respaldo (`LibraryPanel.cs:776`) y relee activo y lista después **[código]**.

| Operación | Ruta nativa (catálogo Stock) | Ruta con catálogo MX42 (la actual) |
|---|---|---|
| Renombrar (`LibraryPanel.cs:867-876`) | Respaldo + escritura TLV tipo 7 + lectura de verificación (`BankService.cs:251-265`) **[código]** | `RequireSceneBankAccess` → NotSupported sin enviar (`BankService.cs:254`; `Mx42Policy.cs:104-105`) **[código]** |
| Duplicar / Mover (`LibraryPanel.cs:878-893`) | Respaldo + reemplazo completo (tipos 0/1/2/8/12/15/16/20) + verificación; mover vacía el origen con `0x2009` (`BankService.cs:287-299`) **[código]** | `Mx42PresetTransactions` → `RequireWrite` → NotSupported (`BankService.cs:290-291`; `Mx42PresetTransactions.cs:76`) **[código]** |
| Intercambiar (`LibraryPanel.cs:895-906`) | Nativo con respaldo (`BankService.cs:300-310`) **[código]** | NotSupported (`BankService.cs:303-304`) **[código]** |
| Vaciar (`LibraryPanel.cs:908-913`) | Respaldo + `0x2009` + comparación con la plantilla de fábrica 1.8.2 (`BankService.cs:195-213, 233-239`) **[código]** | Se convierte en reemplazo → NotSupported (`BankService.cs:198-201`) **[código]** |
| Copiar banco / Mover banco (`LibraryPanel.cs:918-931`) | Copiar: nativo. Mover: solo Custom (`BankService.cs:320`) y el menú se desactiva por la detección (`Firmware.MoveBank`, `EditorWindow.cs:932`; `FirmwareSession.cs:131`) **[código]** | Ambos NotSupported **[código]** |
| Enviar varios (`LibraryPanel.cs:977-988`) | `ReplaceManyAsync` nativo con respaldo (`BankService.cs:274-285`) **[código]** | NotSupported (`BankService.cs:277-278`) **[código]** |
| Respaldo 256 (`LibraryPanel.cs:947-956`) | 256 lecturas a `~/Documents/GP200 Respaldos/<fecha>/` (`EditorWindow.cs:939`) **[código]** | Igual: solo lectura, **funciona** **[código + hardware L5]** |
| Restaurar (`LibraryPanel.cs:958-975`) | Toma **solo el respaldo más reciente** con 256 archivos y escribe los 256 con `ReplaceManyAsync` **[código]** | NotSupported **[código]** |
| Exportar un preset (`LibraryPanel.cs:933-944`) | Lectura → `.prst` en `GP200 Exportados` **[código]** | Igual, funciona **[código]** |

Respaldo automático previo de la ruta nativa: `BankService.BackupAsync` (`BankService.cs:128`) en `~/Library/Application Support/GP200 Replica/Backups` (`Editor/Source/Infrastructure/AppPaths.cs:5-6`) y registro de cada intercambio (`BankService.cs:32-37`) **[código]**. Además, `BankService.Send` bloquea los tipos 2 y `0x2009` si el catálogo es MX42 (`BankService.cs:30-31`) **[código]**.
Nota: el constructor de `Mx42PresetTransactions` crea una carpeta de respaldo vacía **antes** de la negativa (`Mx42PresetTransactions.cs:72-73`) **[código]**: inofensivo pero deja carpetas vacías.

### 1.5 Edición en vivo (parámetros, bypass, orden, modelo, cadena doble, loop de efectos)

| Aspecto | Detalle |
|---|---|
| Comandos | Escrituras volátiles `0x12`: tipo 5 (parámetro), `0x16` (selección de modelo), escalares de cabecera, y luego lectura de verificación (`LiveEditing.cs:139-252, 279-345`) **[código]**. Cadena doble / loop: palabras de ruteo nativas; la variante Custom (CHAIN 1/0–1/1) solo con el bit `Chain` (`LiveEditing.cs:241`; `Mx42ChainUsb`) **[código]**. |
| Código | `EditorWindow.QueueLive`/`PumpLiveAsync`/`CommitLiveAsync` (`EditorWindow.cs:1536-1632`) + `LiveEditCoordinator` **[código]**. Área Efectos aplica modelos por la misma vía (`Mac/UI/Areas/Effects/EditorWindow.Effects.cs:28`) **[código]**. |
| Protección | Relee el preset antes de enviar y aborta si cambió (`LiveEditing.cs:297-298`); relee después y desconecta si no coincide (`LiveEditing.cs:341`); política MX42 (`Mx42Policy.RequireTransition`, `Mx42Policy.cs:21-37`); bloqueo de IDs universales con catálogo Stock (`Mx42Policy.cs:41-43`) **[código]**. Son cambios volátiles: no se guardan en el pedal hasta un STORE **[código: la app Mac guarda en archivo local, ver investigación B]**. |
| Firmware antiguo | Edición de parámetros y bypass: debería funcionar (escrituras nativas) **[inferido]**. Con catálogo MX42: si el pedal tiene Auto CAB activado, **cambiar de modelo se rechaza** ("This firmware lacks device-managed Auto CAB Match", `LiveEditing.cs:285-289`) **[código]**; cambios de familia y el parámetro 12 del bloque VOL se rechazan sin enviar (`LiveEditing.cs:183-184`; `Mx42Policy.cs:27-28`) **[código]**. El selector ofrece la lista MX42, que puede incluir modelos que el firmware antiguo no tiene **[inferido]**; si se envía uno, la verificación posterior falla y la sesión se desconecta **[código: `LiveEditing.cs:318,341`; efecto en el pedal: inferido]**. |

### 1.6 Escenas

| Aspecto | Detalle |
|---|---|
| Comandos | Sondeo del "buzón" de escenas: escritura `0x12` tipo 5 a owner 10 palabra 15 (`Editor/Source/Services/SceneMailbox.cs:107-113`) y servicios MXE1 2/7 **[código]**. |
| Protección | Barra y sondeo solo si la detección dio Custom con `SceneSnapshot` (`EditorWindow.cs:1708-1731`; `FirmwareSession.cs:130`). Comandos de la barra: `Mx42Policy.RequireScenes` y relectura antes/después (`EditorWindow.cs:1743-1795`) **[código]**. |
| Firmware antiguo | **Desactivado**: no se envía el buzón (antes era el riesgo principal) **[código]**. |

### 1.7 Áreas

| Área | Comandos | Protección | Firmware antiguo |
|---|---|---|---|
| NAM | MXE1 3/0 (nombres), 5/x (carga) (`Mac/UI/Areas/Nam/EditorWindow.Nam.cs:29-57`) | Entrada del riel desactivada por `Firmware.Nam` (`Mac/UI/EditorWindow.Firmware.cs:23-29`; `FirmwareSession.cs:140`) + bits de capacidad | Desactivada **[código]** |
| FX Lab | MXE1 6/0–6/9 (lectura e instalación) (`Mac/UI/Areas/FxLab/EditorWindow.FxLab.cs:19-23`) | Riel desactivado por `Firmware.FxLab`; `FxLabService` exige Probe + `PresetAdmission` (investigación B, `FxLabService.cs:41-42`). **Sin bit en `DeviceOperationKind.cs:11`** | Desactivada **[código]** |
| Batería | Ajustes nativos (`DeviceSettings.SetDrum`, `EditorWindow.Drum.cs:44-46`) y DrumLive MXE1 (`EditorWindow.Drum.cs:52`) | Riel por `Firmware.DrumLive` (`FirmwareSession.cs:133`); bits `DrumLive`/`DrumBank` | Riel desactivado; la parte nativa de batería está en Ajustes **[código]** |
| IR | Nativo `0x100a/0x100c/0x1015`: lectura de catálogo, envío, renombrar, borrar (`Mac/UI/Areas/Ir/EditorWindow.Ir.cs:20-33`; `IrAreaWindow.cs:193-237`) | Confirmación antes de cada escritura (`IrAreaWindow.cs:207,218,235`) y `OperationGate` | Debería funcionar **[inferido]**; escritura persistente sin respaldo previo de IR **[código: no hay respaldo de IR]** |
| SnapTone | Nativo `0x1012`; lectura de ranuras y carga (`Mac/UI/Areas/SnapTone/EditorWindow.SnapTone.cs:25-27`) | Confirmación (`SnapToneAreaWindow.cs:258`) | Debería funcionar **[inferido]**; el código menciona límites de nombres de la 1.8.2 (`SnapToneImportService.cs:5`) |
| Ajustes | Lectura de estado `0x1006`; escritura de globales/EQ/batería con lectura antes y después (`Editor/Source/Services/DeviceSettings.cs:114-127`; `Mac/UI/Areas/Settings/EditorWindow.Settings.cs:15-16`) | Confirmación (`SettingsAreaWindow.cs:160-161`) | Debería funcionar **[inferido]** |
| Footswitch | Plantillas nativas (`DeviceSettings.ApplyAsync`/`ResetFootswitchAsync`); parte de escenas: SFU `0x5346` y buzón (`EditorWindow.Footswitch.cs:19-56`) | La parte de escenas solo con la detección Custom: lanza antes de leer y `HasSceneControl` queda falso, así que el buzón no se envía (`FootswitchAreaWindow.cs:63, 99-104`) **[código]** | Plantillas nativas disponibles; escenas desactivadas **[código]** |
| Perfil | Ninguno propio; muestra la detección (`Mac/UI/Areas/Profile/ProfileAreaWindow.cs`) | — | Muestra "Custom no detectado" **[hardware L5]** |

### 1.8 Detección de firmware

HELLO MXE1 0/0 por `Mx42Integration.Request` (500 ms, `Mx42Integration.cs:48`) con un reintento tras 250 ms
(`FirmwareDetection.cs:98-105, 135`); si es válido, 7/7 y 6/9 **[código]**. Validación estricta (versión, 32 NAM, 8 footswitches,
4144 bytes de escena, chunk 128/1024, 12 familias, layout `0x3149584D`) (`FirmwareDetection.cs:108-116`) **[código]**. Según la
documentación, un timeout no establece tipo de firmware ni da permiso de escritura (`DOC/01-transport.md:10`) **[doc]**.
Resultado en este pedal: sin respuesta válida **[hardware L5]**.

### 1.9 Medidor de audio USB

No usa MIDI: lanza `ffmpeg -f avfoundation` sobre el dispositivo de audio GP-200 (`Mac/UI/Flow/UsbAudioMeter.cs:1, 28-37`) y se
arranca al conectar (`EditorWindow.cs:788-809`) **[código]**. Necesita "USB Audio → Normal" en el pedal (`DOC/README.md:15`) **[doc]**.
Funciona (−34 dB) **[hardware L5]**.

### 1.10 Asistente de firmware

Ver §3. Única dependencia USB: el respaldo de 256 presets (`Mac/Updates/FirmwareWindow.cs:245-262` → `EditorWindow.cs:924`) **[código]**.

### 1.11 Otras

- **Reinicio por cambio de perfil**: solo en reposo, con confirmación y liberando la sesión (`EditorWindow.cs:2077-2135`) **[código]**.
- **Borradores de IA**: generan presets locales; solo tocan el USB si después se envían por la Biblioteca o se editan en vivo **[código, investigación B]**.
- **Pan A/B por rama**: MXE1 1/2–1/3, exige `BranchPan` (`LiveEditing.cs:80-103`) **[código]** → no disponible.
- **Expresión / Auto CAB**: relectura de estado `0x1006` (`LiveEditing.cs:17`) **[código]**.

---

## 2. Sincronización con el pedal

**Cuándo lee la app** **[código]**
- Al conectar: identidad, estado, preset activo, detección y lista de 256 (`LiveEditing.cs:28-38`; `EditorWindow.cs:1472-1494, 793`).
- Periódicamente: solo el **preset activo**, cada 500 ms en reposo y 150 ms durante 2 s tras una acción o un cambio (`DevicePollSchedule.cs:8-12`).
- Después de escribir: cada edición en vivo se verifica por lectura (`LiveEditing.cs:297, 341`); cada operación de banco relee activo y lista (`LibraryPanel.cs:811-815`); Ajustes lee antes y después (`DeviceSettings.cs:121-126`).
- Las áreas (Ajustes, Footswitch, IR, SnapTone) leen al abrirse o al pulsar "Leer"; **no** se refrescan solas (`FootswitchAreaWindow.cs:82`) **[código]**.

**Si el usuario cambia de preset en el pedal** **[código]**: en ≤0,5 s el sondeo ve otro índice; si había cambios sin guardar
en la app, los guarda como `.prst` en `Backups/departed-working/` y abre el nuevo preset descartando deshacer/rehacer
(`EditorWindow.cs:1660-1677`).

**Si el usuario mueve una perilla en el pedal** **[código]**: el sondeo detecta la diferencia funcional y reemplaza el documento
de la app por lo leído (`EditorWindow.cs:1678-1683`); muestra "Estado actualizado desde la pedalera".

**Conflictos** **[código]**
- Si la app intenta enviar una edición y el pedal cambió desde la última lectura, la edición **no se envía** y la sesión en vivo
  se cae ("El preset de la pedalera ha cambiado. Vuelve a conectar…", `LiveEditing.cs:298`; `EditorWindow.cs:1586-1601`). La
  edición pendiente no se reenvía. Gana el pedal.
- Mientras una edición está en cola o en curso, el sondeo no aplica datos viejos (`EditorWindow.cs:1656-1658`).
- Ventana de carrera: si el usuario toca el pedal entre dos lecturas (hasta 500 ms) y a la vez edita en la app, lo normal es la
  desconexión descrita arriba **[inferido]**. La reconexión automática recupera la sesión.

**Qué queda desactualizado** **[código]**
- La **lista de 256** si el usuario guarda, renombra o copia presets desde el propio pedal: solo se relee al conectar o tras una
  operación de la app.
- Los valores mostrados en Ajustes, Footswitch, IR y SnapTone si se cambian en el pedal con el área abierta.
- La detección de firmware: se hace una vez por conexión.
- Observación **[hardware]**: los registros de bloque del preset activo contienen bytes residuales en parámetros no usados
  (texto `://www.valeton.net/download.html` y un fragmento DER `2A864886F70D010101`). La comparación funcional los ignora
  (sesión estable L5), y la escritura completa conserva bytes desconocidos (`BankService.cs:219`) **[código]**.

---

## 3. Actualización de firmware

**Qué hace hoy el asistente** (`Mac/Updates/FirmwareWindow.cs`) **[código]**
1. **Respaldar**: botón "Respaldar 256 presets" (necesita USB) o casilla "Ya tengo un respaldo completo" (`:72-73, 114, 245-262`).
2. **Conseguir el firmware de Valeton**: abre la página de descargas; pide «GP-200 Firmware 1.8.0» o «1.8.2» (`:115, 95`).
3. **Generar el .bin Custom**: descarga el generador HTML de Goaltoday (objetivo `GP200_Custom_0.8.4_R1`, `Mac/Updates/UpdateFeed.cs:13`) y lo abre en Chrome (`:264-283`).
4. **Instalar**: instrucciones del modo de arranque y el software oficial de Valeton (`:118-119, 94`). "Marcar como instalado" es manual.
- Texto fijo: "Esta app nunca escribe firmware" (`:100`). Los pasos se desbloquean en orden (`:196-227`).

**Qué depende del USB**: solo el paso 1 (y el texto de estado del pedal, `:107`) **[código]**.

**Qué se puede aprovechar con este pedal antiguo**
- El respaldo completo **funciona** porque usa lecturas nativas **[código + hardware]**.
- Antes de actualizar, guardar también la identidad (`01000200`) y un `read-active` como huella **[inferido]**.
- Después de actualizar: reconectar y mirar la tarjeta "Detectado" de Perfil (HELLO válido ⇒ Custom); volver a correr
  `identity` para comparar los 4 bytes; hacer un segundo respaldo y compararlo archivo a archivo con el primero
  (la app no tiene comparador hoy) **[inferido]**.

**Riesgos** 
- El respaldo cubre **solo los 256 presets**: no guarda ajustes globales, IR, SnapTone, plantillas de footswitch ni NAM **[código: `LibraryPanel.cs:947-956`]**.
- El generador parte de un .bin de Valeton 1.8.0/1.8.2 **[código]**; si este pedal tiene una versión anterior, no hay evidencia de
  que los presets antiguos carguen igual tras el salto **[inferido]**.
- Restaurar con la app tras pasar a Custom usa transacciones Custom con admisión 4/0, que puede rechazar presets que no encajen
  (`Mx42Integration.cs:74-81`) **[código]**; la restauración elige siempre el respaldo **más reciente** (`LibraryPanel.cs:961-969`) **[código]**,
  así que un respaldo hecho después de actualizar "tapa" al anterior para el botón Restaurar.
- El riesgo de inutilizar el pedal está fuera de la app (lo asume el software de Valeton) **[código]**.

---

## 4. Qué significa la identidad `01000200`

- Documentación: "0x2001, four opaque bytes. Does not identify the Custom revision" (`DOC/01-transport.md:30`) y "A MIDI identity
  reply alone cannot establish the complete device profile" (`DOC/README.md:9`) **[doc]**.
- Código: solo valida que sean 4 bytes (`Editor/Source/Transport/ReadOnlyMidi.cs:88, 236`) y la guarda como huella
  (`FirmwareDetection.cs`, S1) **[código]**. No hay tabla de versiones.
- **No hay evidencia** de qué versión es. Leerla como "1.0 / 2.0" (dos u16 little-endian: 1 y 2) es solo una conjetura
  **[inferido]**. Lo que sí sabemos: el pedal no responde HELLO MXE1 y sus presets usan IDs nativos, no universales (`0xE9…`) **[hardware]**.
  Una versión Custom antigua (Custom5, ya no soportada, `AppPreferences.cs:28`; `Mx42Policy.cs:45`) tampoco respondería HELLO MXE1 **[inferido]**.
  Para fijar la versión hace falta mirarla en el propio pedal (menú del sistema) o en el software de Valeton.

---

## 5. Resultado de los comandos de solo lectura (hoy, 20:3x)

Ejecutados en orden desde el repositorio con `eval "$(mise env -s bash)"`, con la app abierta **[hardware]**:

- `ports` → exit 0. Entrada `0: GP-200`, salida `0: GP-200`.
- `identity` → exit 0 al primer intento. `Type 0x2001; Length 4; Data 01000200`.
- `read-active` → exit 0. `Slot: 247` (posición `62-D`, `BankService.cs:24`). Registros: contexto `0x0000`, cabecera `0x0002`
  con nombre **"MCK Vox SOLO"**, orden `0x0008`, 11 bloques `0x0014` (IDs nativos, p. ej. `0x01000023`), 9 `0x000C`,
  3 `0x0010`, 8 `0x000F`. Bytes residuales en parámetros no usados (ver §2).
- `conexion.log` no registró entradas nuevas durante las consultas; la última es el fallo de conexión de 20:27:06 **[hardware]**.

---

## 6. Plan de pruebas en hardware (de menor a mayor riesgo)

Antes de empezar: no tener abierto el editor oficial de Valeton; anotar el preset activo (hoy 62-D).

**Fase A — solo lectura**
1. CLI `ports`, `identity`, `read-active` (hecho). Observar: identidad estable entre ejecuciones.
2. En la app: Perfil → tarjeta "Detectado"; barra de estado; `conexion.log`. Observar: "Custom no detectado", sin errores nuevos.
3. Cambiar de preset en el pedal. Observar: la app sigue en ≤0,5 s; si había cambios sin guardar, aparece un archivo en
   `~/Library/Application Support/GP200 Replica/Backups/departed-working/`.
4. Mover una perilla en el pedal. Observar: el valor cambia en la app.
5. Abrir Ajustes, Footswitch, IR y SnapTone y pulsar solo "Leer". Observar: datos coherentes, ninguna confirmación de escritura.
6. Desenchufar y volver a enchufar el USB. Observar: reconexión automática (posible un primer timeout).

**Fase B — respaldo completo (solo lectura)**
7. Biblioteca → "Respaldar los 256 presets". Observar: carpeta `~/Documents/GP200 Respaldos/<fecha>` con 256 `.prst`.
8. Repetir el respaldo y comparar ambas carpetas (`diff -r`). Observar: idénticas ⇒ lectura determinista.
9. Exportar a mano el preset que se usará de prueba y copiar el respaldo fuera de la carpeta (para que Restaurar no lo sustituya).

**Fase C — escrituras reversibles** (decisión del usuario: con el catálogo MX42 actual las operaciones de banco se negarán;
para probar la ruta nativa hay que elegir **Stock** en Perfil y reiniciar la app)
10. *Con MX42 (sin cambiar nada)*: intentar renombrar un preset de prueba. Esperado: mensaje "MX42 status 5 cannot distinguish…"
    y nada enviado. Deshacer: no hace falta.
11. *Edición en vivo volátil* (cualquier perfil): en el preset de prueba activo, mover un parámetro y activar/desactivar un bypass.
    Observar: "Edición confirmada por lectura" y el cambio audible. Deshacer: cambiar de preset en el pedal sin guardar.
12. *Con Stock*: renombrar un preset vacío o de prueba y volver a renombrarlo. Observar: verificación correcta y carpeta de
    respaldo nueva en `Backups`. Deshacer: renombrar de vuelta.
13. *Con Stock*: duplicar el preset de prueba a una posición vacía y luego vaciarla. Deshacer: vaciar (comparar contra la
    plantilla 1.8.2; si el pedal es más antiguo y no coincide, la app avisará "No se ha confirmado el reinicio").
14. *Con Stock*: intercambiar dos presets de prueba y volver a intercambiarlos.
15. Ajustes: cambiar un global inocuo y volver a su valor.

**Fase D — mayor riesgo (solo si hace falta)**
16. IR/SnapTone: cargar en una ranura libre (escritura persistente sin respaldo de IR).
17. Enviar varios / Restaurar 256: solo con un respaldo verificado (paso 8) y sabiendo que Restaurar usa el más reciente.

---

## 7. Riesgos y problemas encontrados (priorizados)

1. **Alta — catálogo MX42 activo con un pedal no Custom** (`preferences.json` **[hardware]**; `AppPreferences.cs:10`; `FirmwareSession.cs:85-96` **[código]**).
   Las operaciones de banco fallan con mensajes técnicos en inglés y el selector ofrece modelos que el firmware quizá no tiene;
   el cambio de modelo se bloquea si Auto CAB está activo. Recomendación: cuando la detección dé "Custom no detectado" en
   Automático, ofrecer pasar a Stock (con reinicio) o, al menos, un aviso claro en Perfil y en la Biblioteca.
2. **Media — FX Lab sin bit de capacidad** (`DeviceOperationKind.cs:11`: `(6, <=9) => 0`, incluidas escrituras 6/1–6/6) **[código]**.
   Hoy lo protegen el riel desactivado y las comprobaciones de `FxLabService`; cualquier llamada nueva que las salte podría enviar
   escrituras FX Lab a un pedal antiguo.
3. **Media — conflicto pedal/app desconecta la sesión** (`LiveEditing.cs:298`) **[código]**: seguro, pero la edición se pierde y el
   usuario ve un error en lugar de un "el pedal cambió, recargado".
4. **Media — lista de 256 desactualizada** si se guardan presets desde el pedal (`EditorWindow.cs:793, 818`; `LibraryPanel.cs:811-815`) **[código]**.
   Las confirmaciones usan nombres de esa lista (`LibraryPanel.cs:777`).
5. **Media — respaldo incompleto para actualizar firmware**: solo presets; ni ajustes, ni IR, ni SnapTone, ni footswitch (`LibraryPanel.cs:947-956`) **[código]**.
6. **Media — Restaurar elige siempre el respaldo más reciente** sin selector (`LibraryPanel.cs:961-969`) **[código]**.
7. **Baja — "vaciar" compara con la plantilla capturada en 1.8.2** (`BankService.cs:233-239`) **[código]**: en una versión anterior
   la verificación puede fallar aunque el pedal haya vaciado bien **[inferido]**.
8. **Baja — hasta tres HELLO por conexión** (Probe + detector + reintento) **[código]**: ~1,5 s extra y consultas desconocidas para
   el firmware antiguo; la documentación dice que no tienen respuesta y no conceden escrituras **[doc]**.
9. **Baja — carpetas de respaldo vacías** al rechazar transacciones MX42 (`Mx42PresetTransactions.cs:72-76`) **[código]**.
10. **Baja — primera consulta con timeout** tras arrancar el servidor MIDI (L5; log 20:27:06) **[hardware]**; el reintento lo cubre.
11. **Por confirmar — lecturas concurrentes**: la lista de 256 se lee al conectar a la vez que el sondeo del activo
    (`EditorWindow.cs:793`); la serialización depende de `DeviceMidi.OperationGate` y no se verificó en esta auditoría **[inferido]**.

- **Data point (user, 2026-12-29):** pedal About shows Firmware **1.7.4**; identity reply `01 00 02 00`. The identity bytes do not encode the version literally.
- **1.7.4 -> 1.8.2 comparison (2026-12-29, backups 22-59-59 vs 23-14-20):** 256 presets decode identical (blocks, params, names; raw diffs only in padding bytes 67/159, the 0x0f/0x08 tail records and the file checksum); IR, SnapTone, footswitch and identity identical; identity stays `01 00 02 00` on 1.8.2, so it does not encode the version. Global settings differ in 0x1007 bytes 54-56, 0x1002 bytes 6-7 and the twenty 0x000a records (not interpreted by the app; look like volatile state/uninitialized fill).
