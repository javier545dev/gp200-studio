# Firmware Custom de Goaltoday para Valeton GP-200: cómo se hizo, qué está documentado y cómo instalarlo bien a la primera

Investigación de solo lectura, 2026-12-29. Etiquetas: **[DOC]** = dicho de forma explícita por la fuente citada; **[CÓDIGO]** = leído directamente en el HTML/ZIP publicado del repositorio (commit `dd3daec`, 2026-12-26); **[INFERIDO]** = conclusión nuestra, sin confirmación de la fuente.

Contexto del pedal del usuario: firmware de fábrica antiguo, respuesta de identidad USB MIDI `0x2001` (bytes `01 00 02 00`), versión exacta desconocida.

---

## 1. Cómo se hizo el firmware Custom

### Quién y cuándo
- **Autor:** Jesús Serra (GitHub `Goaltoday`). La discusión de VLTN Tone Studio lo nombra así: «Jesús Serra (https://github.com/Goaltoday/GP-200-FIRMWARE-MODS) mods» [DOC] — https://github.com/grzmol/VLTN-Tone-Studio/discussions/111
- **Agradecimiento explícito a tntexplosivesltd (Thomas):** «Special thanks to Thomas (tntexplosivesltd) for his discoveries and help throughout the project.» [DOC] — https://github.com/Goaltoday/GP-200-FIRMWARE-MODS
- **Historial:** el README lista versiones de 0.3 a 0.8.4; la carpeta `_OLD/` contiene los generadores desde `Custom_Firmware_0.2.html` hasta `Custom_0.8.2.html`. El generador vigente es `GP200_Custom_0.8.4_R1.html` (último commit «Updated html», 2026-12-26) [CÓDIGO]. Las issues del repo arrancan en noviembre de 2026 (#11 cerrada el 2026-11-07) [DOC] — https://github.com/Goaltoday/GP-200-FIRMWARE-MODS/issues
- La investigación base de ingeniería inversa del GP-200 (tntexplosivesltd) se publicó entre el 20 de julio y el 2 de octubre de 2026 en https://gp200-reversing.hashnode.dev/ [DOC].

### Técnica (lo que se sabe)
1. **El BIN oficial no está cifrado.** El blog de Thomas resume el primer artículo como «a readable, unencrypted update file that hinted at an open door» y, tras volcar la flash, confirma que no hay bloqueo: «the fuse says there's no lock on this device» [DOC] — https://gp200-reversing.hashnode.dev/ (índice de artículos). El procesador es «an NXP i.MX RT1060 running at 600MHz» [DOC] — misma fuente.
2. **Análisis con Ghidra del volcado de flash y del actualizador residente** (el código que recibe la imagen por USB-MIDI y la escribe). Protocolo de actualización: «`F0 7E 48 <CMD> <nibble payload> F7`», bloques de datos de «180 bytes plus a check byte», respuestas ACK `0x7F` / NAK `0x7E` [DOC] — https://gp200-reversing.hashnode.dev/decoding-the-updater-and-the-byte-that-fought-back
3. **Parcheo en el lugar, no recompilación.** Thomas: «The mods are patched into the firmware in place, so the size is the same whichever ones you tick.» y «Valeton's V1.8.2 update relinked the firmware, so a patch built for V1.8.0 would land on the wrong bytes.» [DOC] — https://github.com/tntexplosivesltd/gp200-patcher. Para Goaltoday, el generador acepta tres tamaños: `ensure([6451048,6452728,C.bytes].includes(bytes.length),'Unsupported BIN size.')` [CÓDIGO], es decir 1.8.0 stock, 1.8.2 stock y el tamaño de un BIN Custom ya generado. [INFERIDO] El Custom sí puede cambiar de tamaño (tercer valor), porque añade el banco de NAM y código nuevo; no lo hemos verificado.
4. **Contenedor y comprobaciones del BIN** (lo que valida el generador de Goaltoday) [CÓDIGO]:
   - Byte de suma en el desplazamiento 14 (`0x0E`): `checksum=b=>{let sum=0;for(let j=48;j<b.length;j++)sum=(sum+b[j])&255;return sum}` y `ensure(bytes[14]===checksum(bytes),'Invalid BIN checksum.')`. Es la suma de 8 bits de todos los bytes desde el 48 hasta el final.
   - CRC32 de los datos de modelo: `ensure(crc(bytes.slice(64,7548))===v.getUint32(8,true),'Invalid model data CRC.')` (CRC de los bytes 64-7547 guardado en little-endian en el desplazamiento 8).
   - Identificación por SHA-256 frente a un catálogo `CUSTOM6-INPUTS-1` con los stocks conocidos: 1.8.0 `7ea40d3e9ca5802b836846f745270e4cdc16d2058671b6b421cea30150a191f2` (6 451 048 B) y 1.8.2 `c368618773097b07c556c951eb10792f9d57be929323366648eb6e083d0d23af` (6 452 728 B), además de cientos de combinaciones de salidas de TNT Patcher 1.0.
   - Al escribir, recalcula el byte 14 (`out[14]=checksum(out)`) y calcula el SHA-256 de la salida (`bin_sha256`).
   - Cabecera `FRMW`, tabla de 4 secciones y etiqueta de versión en `0x58`: lo documenta un tercero, no Goaltoday: «automatically verifies the `FRMW` header, hardware model, 8-bit checksum (`0x0E`), SHA-256 signature, 4-section table, and `Boot V0.0.5+` version label integrity» y «warns if the version tag at `0x58` deviates from the official `Vxxx` format» [DOC] — https://github.com/jonaspimenteldev/valeton-gp200-firmware-update-win11
   - **Etiqueta de versión intacta:** los cargadores Boot V0.0.5+ rechazan en silencio un BIN cuya etiqueta se haya cambiado: «units with newer boot software refuse an update when that label has been changed. They refuse it silently» [DOC] — https://github.com/tntexplosivesltd/gp200-patcher
5. **Qué partes modifica:** no hay lista pública por funciones. A la pregunta «Do you plan to publish the source of the firmware changes (the patch code and build scripts), or a per-feature list…?», Goaltoday respondió «Once it is finished I will publish all the info I have.» [DOC] — https://github.com/Goaltoday/GP-200-FIRMWARE-MODS/issues/14. Lo que sí se ve en el manifiesto que genera el HTML: banderas como `reverb_delay_trails`, `scene_recall`, `patch_pure`, `nam_eq`, `drum_grid_panel`, `drum_bank_usb`, el esquema `CUSTOM61-NAM-TNT-1`, `firmware_version:'1.8.2'` y la conservación de las opciones de TNT reconocidas («Recognized TNT options…», «Custom 0.8.4 and Fast Patch are included») [CÓDIGO]. [INFERIDO] Los parches están incrustados como datos binarios (base64) dentro del HTML de 8,8 MB, aplicados sobre una base 1.8.2.
6. **Lo que no modifica:** el cargador de arranque. Thomas: «Update mode lives in a part of the GP-200 that these mods never touch, so a failed or interrupted update can always be undone.» [DOC] — https://github.com/tntexplosivesltd/gp200-patcher. Jonas: «the GP-200's resident bootloader is never overwritten by a `.bin` firmware file» [DOC] — https://github.com/jonaspimenteldev/valeton-gp200-firmware-update-win11. [INFERIDO] Aplica igual al Custom de Goaltoday, que también se instala como BIN normal con el actualizador oficial.

### Licencia y avisos de riesgo
- Repositorio Goaltoday: **GPL-3.0** (archivo `LICENSE`) [CÓDIGO]. El código de los parches no se publica: solo el generador HTML (ver issue #14).
- Aviso del README: «This project is experimental and currently in beta.», «they have not been tested in every possible configuration», «You can always go back to stock firmware.», «**GP200JR and GP200LT are not supported.**», «**Use at your own risk.** Always back up your presets before installing modified firmware» [DOC] — https://github.com/Goaltoday/GP-200-FIRMWARE-MODS
- FX Lab: «Only use effects from trusted sources and back up your presets before replacing any effect.» [DOC] — misma fuente.
- Ninguno de estos proyectos está avalado por Valeton/Hotone [DOC] — https://github.com/jonaspimenteldev/valeton-gp200-firmware-update-win11 («not affiliated with or endorsed by Valeton or Hotone Audio»).

### Qué está documentado públicamente y qué no
| Documentado | Fuente |
|---|---|
| Instalación, retorno a stock, guías de uso (escenas, NAM, bloques universales, dual chain, looper, batería, LED) | README y `docs/` — https://github.com/Goaltoday/GP-200-FIRMWARE-MODS |
| Protocolo USB/MIDI del Custom (Public Protocol 1.4.0 para 0.8.4: SysEx, presets, routing, escenas, NAM/IR/SnapTone, FX Lab, catálogos JSON, codecs en Python y JS) | `GP-200 Custom Firmware USBMIDI Protocol/GP200_Custom_0.8.4_Public_Protocol.zip` (misma repo) |
| SDK de FX Lab 1.0 (efectos en C → `.fxlab`, 7 ejemplos, PDF) | `FXLab-Open-SDK-1.0/` (misma repo) |
| Protocolo de actualización del bootloader y byte de control | https://gp200-reversing.hashnode.dev/ (Thomas, no Goaltoday) |
| **No documentado:** código fuente de los parches, direcciones parcheadas, formato del banco de NAM dentro del BIN, formato interno de las escenas en el BIN | issue #14 |

El protocolo aclara su alcance: «It focuses exclusively on external communication and editor interoperability.» [DOC] — README Goaltoday. También: «There is no single full-backup message.» (capítulo 8, «Component backups») [CÓDIGO, ZIP del protocolo].

---

## 2. Cómo funciona el generador HTML (`GP200_Custom_0.8.4_R1.html`)

- **Entrada aceptada** [CÓDIGO]: texto de la interfaz «Stock firmware 1.8.0 / 1.8.2, a recognized output from TNT Patcher 1.0, or a previous Custom Firmware BIN». Valida tamaño (6 451 048 / 6 452 728 / tamaño Custom), byte 14, CRC de modelos y SHA-256 contra el catálogo. Cualquier otra versión de stock (p. ej. la antigua del usuario) queda rechazada con «Unsupported BIN size.» o como no reconocida.
- **Mensajes:** «Firmware verified. You can generate a BIN or prepare the NAM catalog.» o «Custom 0.8.4 BIN reopened. Model names and slots recovered.» [CÓDIGO]. README: «If the check fails, verify the model and firmware version before continuing.» [DOC].
- **Salida:** [CÓDIGO] la configuración declara `{firmware:'Custom 0.8.4',version:'1.8.2',base_sha256:…}`. [INFERIDO] Aunque la entrada sea 1.8.0, el resultado es un Custom sobre base 1.8.2.
- **Catálogo NAM:** hasta 32 modelos «48 kHz NAM A2 Lite»; la ranura se elige en *Position*, se carga con *Choose NAM file*, se renombra con *Rename* y se vacía con *Clear* [DOC]. Comprueba la integridad de cada ranura (`'NAM checksum mismatch at slot '…`) [CÓDIGO].
- **Botones de descarga** [DOC]:
  - «**Copy NAM from GP-200 & download BIN** — Connect the GP-200 by USB in normal mode. Use Chrome or Edge, allow MIDI / SysEx access and wait for all 32 slots to be verified.» Usa `navigator.requestMIDIAccess({sysex:true})` [CÓDIGO]; sin Web MIDI falla con «Open this HTML in a browser with Web MIDI and SysEx support.» [CÓDIGO]. Safari no tiene Web MIDI [INFERIDO, conocimiento general].
  - «**Download Custom 0.8 BIN** — No USB connection is needed. The BIN includes exactly the slots shown».
  - Aviso: «If the USB copy fails, stop and retry… Installing a BIN with an empty catalog will replace the NAM models on your GP-200.» [DOC]
- **Nombre y manifiesto:** archivo `GP200_Custom_0.8.4_NAM_<n>.bin`; se muestra el `bin_sha256`; «Download manifest» guarda `GP200_Custom_0.8.4_manifest.json` (registro opcional del build y del catálogo NAM) [CÓDIGO]. El BIN se puede reabrir para revisar nombres y ranuras antes de instalar [DOC].
- Nota: el README todavía menciona `Custom0.8.html`, pero el archivo actual de la raíz es `GP200_Custom_0.8.4_R1.html` [CÓDIGO].

---

## 3. Instalación y vuelta a stock

**Opción 1, modo de actualización (bootloader)** [DOC, README Goaltoday]:
1. «Connect the GP-200 to your computer via USB and disconnect the pedal's power supply.»
2. «Hold the **two upper middle footswitches** and the **PARA** knob. Reconnect the power supply while holding all three controls to enter firmware update mode.» Jonas lo concreta como «Hold footswitches **`+`** and **`CTRL`** + the **`PARA`** knob… until **`Firmware Update/Restore`** appears» [DOC] — https://github.com/jonaspimenteldev/valeton-gp200-firmware-update-win11
3. «Open the official GP-200 update software… select the **generated** … `.bin` file and start the update.»
4. «Keep USB and power connected until the update finishes.»

**Opción 2, desde el editor con el pedal en modo normal** [DOC]: «**⚠️Select a stock patch (no chains, no scenes, no universal blocks,...)⚠️**», después «option -> firmware update» en el software oficial. Vídeo: https://www.youtube.com/watch?v=BXEqpVEbuQk

**Volver a stock** [DOC]: «Repeat the installation procedure using the **official Valeton GP-200 stock BIN**. After the pedal restarts, restore your backed-up presets as needed.»

**Software de Valeton:** el actualizador es el editor oficial GP-200 para Windows/macOS (https://www.valeton.net/software/, firmware en https://www.valeton.net/firmware/). No pudimos leer esas páginas con nuestras herramientas (contenido dinámico), así que **no tenemos confirmada la versión exacta del software** para 1.8.2. La FAQ de Valeton exige emparejarlos: «The compatible software should also be updated to the version per firmware suggestion. Otherwise, it will cause parameter misalignment during data transmission, resulting in device crash, patch error, etc.» [DOC] — https://www.valeton.net/gp-200-faq/. [INFERIDO] Hay que usar la versión del editor que Valeton publica junto a 1.8.2.

**Instalación automática desde la app de Goaltoday:** el autor la rechazó: «I prefer right now, not to include that part. I believe this is not for beginners.» [DOC] — https://github.com/Goaltoday/GP-200-FIRMWARE-MODS/issues/22

---

## 4. Pedal con firmware de fábrica ANTIGUO

- **Salto directo:** FAQ de Valeton: «There are several versions of firmware between the latest and the existing, how to update to the latest? The latest firmware could be updated directly.» [DOC] — https://www.valeton.net/gp-200-faq/
- **¿Hay que pasar por 1.8.x oficial?** Para el Custom no es obligatorio por documentación: el generador parte de un BIN stock *descargado*, no del firmware instalado [DOC]. [INFERIDO] Aun así lo recomendamos: (a) prueba que el actualizador, el cable y el sistema funcionan con un archivo oficial, que es el primer paso de diagnóstico de Thomas («check that Valeton's own firmware still updates your unit»); (b) deja el pedal con el formato de presets y ajustes de 1.8.2, que es la base del Custom; (c) permite respaldar con el editor oficial correspondiente.
- **Versión del cargador de arranque:** se ve en la pantalla QC de fábrica: «Press and hold **BACK** and **SAVE** together while powering up the unit… One of the lines on it reads `Boot:`. This screen is totally safe.» [DOC] — https://github.com/tntexplosivesltd/gp200-patcher. Con Boot V0.0.5 o superior un BIN con la etiqueta de versión alterada se rechaza en silencio. El generador de Goaltoday conserva la etiqueta [INFERIDO: no lo vimos explícito, pero sí hay usuarios que instalan 0.8.x sin quejas de este tipo en las issues]. Los pedales antiguos pueden tener Boot V0.0.3 [DOC, misma fuente].
- **Dato real (2026-12-29):** el GP-200 del usuario muestra **Firmware 1.7.4** en About y su identidad USB responde `01 00 02 00`. Los bytes no codifican la versión de forma literal, así que la identidad no sirve para leer la versión; hace falta otra consulta (pendiente: grabar la que use el software oficial de Valeton).
- **Identidad `0x2001`:** no encontramos ninguna tabla pública que relacione esos bytes con una versión de firmware. El protocolo advierte: «A MIDI identity reply alone cannot establish the complete device profile.» [CÓDIGO, ZIP del protocolo]. La versión real se lee en «GLOBAL SETTINGS - About», «Firmware Version» [DOC, FAQ Valeton].
- **Presets, IR, ajustes globales al saltar de versión:** no encontramos un changelog oficial accesible ni informes de usuarios sobre pérdidas concretas en el salto antiguo → 1.8.x (la página de firmware de Valeton no se pudo leer). Lo documentado: el riesgo de desajuste entre editor y firmware (FAQ, arriba) y que el Custom sobrescribe el catálogo NAM con el del BIN [DOC]. [INFERIDO] Exporta presets, IR y una foto o anotación de los ajustes globales antes de cada salto.
- Sobre las versiones de presets dentro del Custom, el protocolo dice: «Older presets retain their left-input sound.» y avisa de presets con 6 o 7 modelos de EQ bajo la misma etiqueta de versión: «Preserve the original data and disable ambiguous edits until the model count is known.» [CÓDIGO, ZIP del protocolo].

---

## 5. Problemas conocidos y cómo se resolvieron

| Problema | Causa / solución | Fuente |
|---|---|---|
| Pedal bloqueado en «Firmware Update/Restore» tras un corte | «a complete update is required to return to normal status… please update the firmware again, after the usage environment returns to normal.» [DOC] | https://www.valeton.net/gp-200-faq/ ; README Goaltoday |
| La barra de progreso aparece y desaparece; el pedal se queda en modo actualización | BIN con etiqueta de versión cambiada en Boot ≥ V0.0.5 (rechazo silencioso); se resolvió con versiones nuevas del patcher [DOC] | https://github.com/tntexplosivesltd/gp200-patcher |
| Windows 11 (24H2+, KB5077181): se cuelga al 0 % o «Request Timeout» | Conflicto de drivers MIDI; Valeton propone cambiar un driver en el Administrador de dispositivos («only one of them should be changed»); alternativa: usar Mac o Windows 10, «what Valeton themselves recommend» [DOC] | https://github.com/tntexplosivesltd/gp200-patcher ; https://github.com/microsoft/MIDI/issues/944 ; https://www.valeton.net/win11-technical-notice/ ; actualizador comunitario https://github.com/jonaspimenteldev/valeton-gp200-firmware-update-win11 |
| USB / hubs | «Connect your GP-200 directly to a PC USB port (avoid unpowered USB hubs) and close the official Valeton editor or any DAW.» [DOC] | Jonas |
| USB MIDI no aparece | «Global Settings → USB Audio → Normal. Legacy mode disables USB MIDI.» [CÓDIGO, protocolo] | ZIP del protocolo |
| NAM perdidos tras instalar | Se instaló un BIN con catálogo vacío o la copia USB falló; repetir la copia o cargar el catálogo [DOC] | README Goaltoday |
| Bugs funcionales (EXP en escenas #15, Dual Chain + No Cab #16, mapeo de footswitch #11) | Corregidos en 0.7.4 / versiones posteriores [DOC] | https://github.com/Goaltoday/GP-200-FIRMWARE-MODS/issues |
| Abiertas a fecha de lectura | #34 «Delay when pressing any footswitches» (2026-12-24), #36 «FX Lab» (2026-12-29) [DOC] | issues Goaltoday |
| macOS | El editor oficial de Valeton para Mac es la vía recomendada por Thomas para recuperar; el editor de Goaltoday es solo Windows (issue #4 de Mac cerrada) [DOC] | patcher README; https://github.com/Goaltoday/GP200_Custom_Editor/issues |

No encontramos issues públicas de «presets que no cargan» tras instalar el Custom. Lo más cercano es la advertencia de la opción 2 (seleccionar un patch stock antes de actualizar) [DOC].

---

## 6. Guía para que salga bien a la primera

### Antes
1. **Leer la versión real:** GLOBAL SETTINGS → About → Firmware Version. *Manual.* No se revisa la línea `Boot:` (decisión del usuario, 2026-12-29): en su lugar se trata cualquier cargador como Boot ≥ V0.0.5, así que solo se instalan BIN con la etiqueta de versión intacta (stock oficial o salida del generador de Goaltoday sin tocar). Si la barra empieza y se detiene sin error, ver el plan de recuperación.
2. **Respaldo completo:** exportar todos los presets, IR, SnapTone/NAM y anotar los ajustes globales. *Automatizable en parte* en nuestra app por SysEx (lectura de presets y recursos), con un manifiesto local por tipo de dato, porque «There is no single full-backup message». El respaldo con el editor oficial sigue siendo la red de seguridad.
3. **Entorno:** Mac (o Windows 10), cable USB de datos directo, sin hub sin alimentación, editor de Valeton y DAWs cerrados salvo el actualizador, fuente de alimentación estable. *Comprobación automatizable* (detectar el puerto USB MIDI y procesos que lo ocupan).
4. **Descargar el stock 1.8.2 de Valeton** y verificar el tamaño (6 452 728 B) y el SHA-256 `c368618773097b07c556c951eb10792f9d57be929323366648eb6e083d0d23af` (1.8.0: 6 451 048 B, `7ea40d3e…a191f2`). *Automatizable* (el hash en `shasum -a 256`). Guardar este archivo: es el plan de vuelta atrás.
5. **Paso intermedio recomendado [INFERIDO]:** con el firmware antiguo, actualizar primero a **1.8.2 oficial** con el editor oficial que le corresponde. Comprobar que arranca, que los presets cargan y que About muestra 1.8.2; volver a respaldar con 1.8.2.
6. **Generar el BIN Custom:** el HTML de Goaltoday en Chrome/Edge debe mostrar «Firmware verified». Si el pedal ya tiene NAM, usar «Copy NAM from GP-200 & download BIN» y esperar a que se verifiquen las 32 ranuras. Si no, dejar el catálogo vacío o cargar los `.nam`. Descargar el manifiesto. *Automatizable* en nuestra app reimplementando las comprobaciones (tamaño, byte 14, CRC 64–7548, SHA-256) para validar entrada y salida. La generación en sí depende de los parches embebidos en el HTML de Goaltoday (GPL-3.0): la opción más segura es ejecutar su HTML sin modificarlo, o extraer su lógica respetando la licencia. Reabrir el BIN generado en el HTML para confirmar las ranuras.
7. Verificar el BIN generado: SHA-256 igual al que muestra la página y al `bin_sha256` del manifiesto. *Automatizable.*

### Durante (manual)
8. En el pedal, seleccionar un patch stock (sin chains, escenas ni bloques universales). El README lo exige en la opción 2; hacerlo también en la opción 1 es una precaución nuestra [INFERIDO].
9. Entrar en modo actualización: quitar la alimentación con el USB conectado, mantener los dos footswitches centrales superiores (`+` y `CTRL`) + PARA, conectar la alimentación y esperar «Firmware Update/Restore».
10. En el software oficial de Valeton, elegir el BIN **generado** y no tocar nada hasta que termine y reinicie. **La escritura del firmware queda en manos del software oficial de Valeton**, igual que decidió Goaltoday en la issue #22.

### Después
11. Comprobar About (versión), que el pedal enumere USB MIDI en modo Normal, el catálogo NAM y que varios presets cargan. *Automatizable:* identidad + HELLO/capabilities del protocolo Custom (detecta Custom 0.8.4) y lectura de ranuras NAM comparadas con el manifiesto.
12. Restaurar presets o ajustes si hace falta y guardar el manifiesto junto al respaldo.

### Plan de recuperación
- **Se queda en «Firmware Update/Restore» o no arranca:** volver a entrar en modo actualización y flashear de nuevo (el Custom o el **stock 1.8.2 verificado**). El bootloader no se toca, así que siempre se puede volver a flashear [DOC].
- **El stock tampoco carga:** el problema es el ordenador o la conexión, no el pedal. Cambiar cable o puerto, quitar el hub, usar Mac o Windows 10. En Windows 11, aplicar el cambio de driver de Valeton o el actualizador de Jonas [DOC].
- **La barra empieza y se para sin error:** sospechar de la etiqueta de versión o de Boot ≥ V0.0.5. Regenerar con la versión más reciente del generador desde un stock limpio y no parchear un archivo ya parcheado [DOC, Thomas].
- **NAM perdidos:** regenerar con el catálogo correcto (reabriendo el BIN Custom anterior para recuperarlo) [DOC].
- **Volver a stock:** el mismo procedimiento con el BIN oficial, y después restaurar los respaldos [DOC].

---

## 7. Fuentes consultadas (leídas el 2026-12-29)
- https://github.com/Goaltoday/GP-200-FIRMWARE-MODS (README, LICENSE, `GP200_Custom_0.8.4_R1.html`, ZIP «Public Protocol 1.4.0», estructura de `docs/`, `_OLD/`, `FXLab-Open-SDK-1.0/`)
- https://github.com/Goaltoday/GP-200-FIRMWARE-MODS/issues (listado), /issues/14, /issues/22
- https://github.com/Goaltoday/GP200_Custom_Editor/issues
- https://github.com/tntexplosivesltd/gp200-patcher
- https://gp200-reversing.hashnode.dev/ (índice) y https://gp200-reversing.hashnode.dev/decoding-the-updater-and-the-byte-that-fought-back
- https://github.com/jonaspimenteldev/valeton-gp200-firmware-update-win11
- https://github.com/microsoft/MIDI/issues/944 (solo resultado de búsqueda)
- https://www.valeton.net/gp-200-faq/
- https://www.valeton.net/download/ (índice); https://www.valeton.net/firmware/ y https://www.valeton.net/software/: **no legibles** con nuestras herramientas (sin versiones ni changelog confirmados)
- https://www.valeton.net/win11-technical-notice/ (citado por Jonas, no leído directamente)
- https://github.com/grzmol/VLTN-Tone-Studio/discussions/111
- Notas locales: `docs/custom-firmware.md`, `docs/firmware-comparison.md`

**Huecos pendientes:** changelog oficial de Valeton y versión del editor emparejada con 1.8.2; correspondencia entre la identidad `0x2001` y la versión de firmware; confirmación explícita de que el generador de Goaltoday conserva la etiqueta de versión en `0x58`; búsquedas en Reddit/YouTube/Facebook (el buscador alcanzó el límite de uso).
