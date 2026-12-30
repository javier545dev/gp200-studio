# Recolección de tonos gratis para GP-200 (Goaltoday Custom 0.8.4)

Fecha: 2026-12-30. Fuente de la lista: `/tmp/gp200-fable/tone-research.md`, secciones 4.1 (IRs gratis) y 4.2 (NAM #1–#9), más los ítems gratis de las secciones 2–3 que los respaldan.

## Resumen

- **No se descargó ningún archivo de tono.** Ninguno de los 15 ítems tiene una descarga directa sin cuenta.
- **14 ítems requieren cuenta gratuita de TONE3000.** Cada página dice "Requires free TONE3000 account". Los archivos están guardados como `r2://models/<id>.wav|.nam` y solo se entregan con un enlace firmado después de iniciar sesión. No se intentó saltar esa barrera.
- **God's Cab (IR #10): no encontrado.** `wilkinsonaudio.com` (y también `signalsaudio.com`, el sitio anterior del autor) muestran hoy una página de dominio aparcado (`/lander`). No hay checkout a 0 USD disponible.
- **NAM #5 (Matchless DC-30 '93 G12M – A2, id 112887): no encontrado.** La página devuelve 404 (también con `/tones/112887`). Como reemplazo está la otra muestra gratis de Tone Factor del mismo amplificador, que figura en la sección 2: id 113474 (ver tabla).
- Como no hay archivos, **no se pudo hacer la verificación de bytes** (canales, frecuencia, pesos, etc.). Los datos de cada tabla vienen de los metadatos públicos de cada página (gear, número de modelos A1/A2, licencia, nombres de archivo y descripción).
- Hay una herramienta de verificación lista: `/tmp/gp200-tones/_tools/gp200_verify.py`. Usa solo stdlib y reproduce exactamente `validateLite()`/`validate()` del `GP200_Custom_0.8.4_R1.html` (commit `dd3daec`; la configuración A2-Lite se copió del objeto `DATA.config` de ese archivo). Ya está probada con archivos sintéticos propios (ver al final).
- Ya existen las carpetas de destino vacías `/tmp/gp200-tones/NN-…/`, una por ítem.

### Cómo descargar en TONE3000 (igual para todos los ítems)
1. Abrir la URL del ítem.
2. Hacer clic en **"Sign In or Create Account"** (cuenta gratuita) e iniciar sesión.
3. Volver a la página del tono:
   - **NAM:** clic en **"Download Tone"** → **"Download all A2"**, o en **"Download model"** solo en los modelos A2 que se quieran. **No usar "Download all A1"**.
   - **IR:** clic en **"Download Tone"** (o "Download model" en cada IR).
4. Guardar el archivo en la carpeta indicada. Si es un zip, descomprimirlo ahí con `unzip -q archivo.zip`.
5. Verificar con: `python3 -I /tmp/gp200-tones/_tools/gp200_verify.py /tmp/gp200-tones/NN-carpeta/`

### Licencias encontradas
- **T3K** (texto de la página): "Users may download and use the data file in software and publish the resulting outputs without royalties or restrictions. However, they may not upload, republish, or distribute the data file without the author's permission."
- **CC BY** (solo Timmy V2, texto de la página): "This license allows reusers to distribute, remix, adapt, and build upon the material in any medium or format, so long as attribution is given to the creator. The license allows for commercial use."
- Conclusión práctica: los BIN que lleven IR o NAM con licencia T3K son solo para uso personal. No hay que publicarlos.

---

## IRs (sección 4.1)

### IR #1 – Rabbit Hole Audio: Celestion Alnico Blue 1963 / Vox AC30 Top Boost 1964 (M160)
| Campo | Valor |
|---|---|
| Estado | **requiere cuenta** |
| Ruta local | `/tmp/gp200-tones/01-ir-rabbithole-ac30-blue/` (vacía) |
| URL y clics | https://www.tone3000.com/tones/celestion-alnico-blue-1963-vox-ac30-top-boost-1964-96217 → Sign In → Download Tone |
| Verificación | No hecha (sin archivo). Según la página: 1 IR, "mono PCM WAV / 48 kHz / 24-bit", 500 ms, "Processing: minimum phase". **[INFERENCIA]** Es apto para la GP-200: mono, 48 kHz y MPT, así que la energía queda en las primeras 1024 muestras. Confirmar con el verificador |
| Licencia | T3K |
| Archivos | 1: "Vox AC30 1964, Celestion Alnico Blue 1963, Beyerdynamic M160" |

### IR #4 – @wendycabs: Matchless 2x12 Celestion G12H30 (SM57)
| Campo | Valor |
|---|---|
| Estado | **requiere cuenta** |
| Ruta local | `/tmp/gp200-tones/02-ir-wendycabs-matchless-2x12/` (vacía) |
| URL y clics | https://www.tone3000.com/tones/matchless-2x12-celestion-g12h30-1873 → Sign In → Download Tone |
| Verificación | No hecha. Página: 1 IR WAV ("Matchless 2x12 G12H30 sm57"). Frecuencia, canales y fase no constan |
| Licencia | T3K |

### IR #5 (alternativa gratis) – @maestrodimusica: 1971 Twin Cabinet con Oxford 12T6-10
| Campo | Valor |
|---|---|
| Estado | **requiere cuenta** |
| Ruta local | `/tmp/gp200-tones/03-ir-twin-1971-oxford/` (vacía) |
| URL y clics | https://www.tone3000.com/tones/1971-twin-cabinet-with-oxford-12t6-10-ir-files-32525 → Sign In → Download Tone |
| Verificación | No hecha. Página: 45 IRs WAV. Micrófonos: SM57 (×2), i5, MD421, R121, C414; posiciones Cap, Cap Edge, Cone, Cone Edge |
| Licencia | T3K |
| 3 candidatos (indie limpio) | `… - SM57 1 - Cap Edge` (brillo controlado), `… - R121 - Cone Edge` (o la posición R121 que haya), `… - MD421 - Cap Edge`. **[INFERENCIA]** Elegidos por nombre; confirmar con el verificador que la energía cae dentro de las 1024 muestras |
| Nota | Combina con la captura amp-only NAM #4 del mismo autor |

### IR #6 – OutmodedElectronics: Supro Black Magick 1x12 – Jensen P12Q
| Campo | Valor |
|---|---|
| Estado | **requiere cuenta** |
| Ruta local | `/tmp/gp200-tones/04-ir-supro-p12q/` (vacía) |
| URL y clics | https://www.tone3000.com/tones/supro-black-magick-1x12-jensen-p12q-53369 → Sign In → Download Tone |
| Verificación | No hecha. Página: 97 IRs WAV, con nombre `P12Q 1x12 <mic> <distancia al centro> <distancia a la rejilla>`. Micrófonos: SM57, ST170, E906, M201, M88, R80, PR20, CM1, D1000E, LR100, M69, BU87IC |
| Licencia | T3K |
| 3 candidatos | `P12Q 1x12 SM57 2.00in 0.0in` (a mitad del cono), `P12Q 1x12 E906 2.00in 0.0in`, `P12Q 1x12 R80 2.00in 0.0in` (cinta, más cálido). **[INFERENCIA]** Si esas distancias no existen exactamente, usar la más cercana a 2 in. Con 0,0 in de la rejilla se evita el retardo inicial que desperdicia muestras |

### IR #8 – @flavortownstudios: Vox Alnico Blue 2X12 (e906)
| Campo | Valor |
|---|---|
| Estado | **requiere cuenta** |
| Ruta local | `/tmp/gp200-tones/05-ir-flavortown-vox-blue-e906/` (vacía) |
| URL y clics | https://www.tone3000.com/tones/vox-alnico-blue-2x12-98463 → Sign In → Download Tone |
| Verificación | No hecha. Página: 6 IRs WAV: `VOX_ALNICO_BLUE_E906_` + `centre_close_LL`, `centre_far_LL`, `cone_edge_LL`, `Dustcap_edge_LL`, `mid_cone_LL` (y uno más) |
| Licencia | T3K |
| 3 candidatos | `…_Dustcap_edge_LL`, `…_mid_cone_LL`, `…_cone_edge_LL` (de más brillante a más oscuro) |

### IR #10 – Wilkinson Audio: God's Cab
| Campo | Valor |
|---|---|
| Estado | **no encontrado** |
| Ruta local | — |
| URL | https://wilkinsonaudio.com/products/gods-cab: el dominio redirige a `/lander` (aparcado); http://signalsaudio.com igual. Una búsqueda de repositorios públicos en GitHub no dio resultados. Solo quedan copias de terceros con licencia dudosa, que no se usaron |
| Licencia | Gratis según la ficha anterior; texto no disponible |
| Nota | **[INFERENCIA]** Es poco relevante para indie limpio (Mesa 4x12 V30). Se puede omitir |

---

## Capturas NAM (sección 4.2, #1–#9)

Regla del generador Custom 0.8.4: `WaveNet` a 48000 Hz con la configuración A2-Lite exacta y 1.871 pesos, o un `SlimmableContainer` con **exactamente un** submodelo así. Ningún archivo se pudo comprobar porque no hay descargas. **[INFERENCIA]** Los modelos marcados como A2 en TONE3000 deberían aceptarse, porque el A2 estándar es un contenedor con el submodelo Lite a 48 kHz. Hay que confirmarlo con el verificador.

| # | Captura | Estado | Ruta local | URL y clics | Datos de la página | Aceptado por el generador | Licencia |
|---|---|---|---|---|---|---|---|
| 1 | Vox AC30CH Normal – Clean Pack (@virgilkane) | requiere cuenta | `11-nam-ac30ch-normal-virgilkane/` | https://www.tone3000.com/tones/vox-ac30ch-normal-channel-clean-pack-tone-cut-sweepcalibrated-117887 → Sign In → Download Tone → Download all A2 | amp (sin gabinete), 5 modelos, todos A2: `AC30 Nrm V9_MV3_TC1/6/9/11/12` | Sin verificar (probable: son A2) | T3K |
| 2 | Vox AC30 1959 Clean 2 without cab (@nolascoguitar) | requiere cuenta | `12-nam-ac30-1959-clean2-nolasco/` | https://www.tone3000.com/tones/vox-ac30-1959-clean-2-without-cab-101557 → Sign In → Download model | amp, 1 modelo A2 | Sin verificar (probable) | T3K |
| 3 | 1973 Fender Twin Reverb (@mick8187) | requiere cuenta | `13-nam-twin-1973-mick8187/` | https://www.tone3000.com/tones/1973-fender-twin-reverb-88227 → Sign In → Download all A2 | amp, 6 modelos A2: `73 Twin N/V 553.5, 555, 676 DI` (N = normal, V = vibrato). Para limpio: `73 Twin V 553.5 DI` | Sin verificar (probable) | T3K |
| 4 | 1971 Fender Twin Reverb (@maestrodimusica) | requiere cuenta | `14-nam-twin-1971-maestrodimusica/` | https://www.tone3000.com/tones/1971-fender-twin-reverb-13767 → Sign In → **Download all A2** (no A1) | amp, 46 modelos: **23 A1 + 23 A2**. Para el borde de la saturación: `71 Twin - All on 10 - Norm/Bright` | Los A1 se **rechazan**; los A2 probablemente se aceptan | T3K |
| 5 | Matchless DC-30 '93 G12M – A2 (Tone Factor), id 112887 | **no encontrado** (404) | — | https://www.tone3000.com/tones/matchless-dc30-93-g12m-a2-112887 → 404 | — | — | — |
| 5b | **Reemplazo:** Matchless DC-30 '93 G12M – CH1 12AX7 & CH2 EF86 (Tone Factor) | requiere cuenta | `15-nam-matchless-dc30-tonefactor/` | https://www.tone3000.com/tones/matchless-dc-30-93-g12m-ch1-12ax7-ch2-ef86-113474 → Sign In → Download all A2 | amp-cab (CAB apagado), 4 modelos A2: `TF DC30 CH1 12AX7 2 - Top Boost`, `CH1 12AX7 3 - Mid Shift`, `CH2 EF86 1 - Top Boost`, `CH2 EF86 5 - Mid Shift` | Sin verificar (probable) | T3K |
| 6 | Fender Tweed Delux (@henriquemarcosaugusto03) | requiere cuenta | `16-nam-tweed-delux/` | https://www.tone3000.com/tones/fender-tweed-delux-41026 → Sign In → **Download all A2** | amp, 8 modelos: 4 A1 + 4 A2 (`Tweed Crunsh`, `Crunsh 2`, `Crunsh 3`, `Tweed Drive`) | A1 se rechazan; A2 probables | T3K |
| 7 | Roland JC-120 (@ivansandoval) | requiere cuenta | `17-nam-jc120-ivansandoval/` | https://www.tone3000.com/tones/roland-jc-120-110565 → Sign In → Download model | amp-cab (CAB apagado), 1 modelo A2 `Roland JC-120 Clean` | Sin verificar (probable) | T3K |
| 8 | Paul Cochraine Timmy V2 (@danielnguyen) | requiere cuenta | `18-nam-timmy-v2-danielnguyen/` | https://www.tone3000.com/tones/paul-cochraine-timmy-v2-5815 → Sign In → **Download all A2** | pedal, 33 modelos: 11 A1 + 22 A2 (11 nativos + 11 "A1 Conversion"). Poca ganancia: `Timmy G2 V4 B8 T8 SYM Clip` o `Timmy G3 V4 B4 T4 SYM Clip` | A1 se rechazan; A2 probables | **CC BY** |
| 9 | TS808 Pack | requiere cuenta | `19-nam-ts808-pack/` | https://www.tone3000.com/tones/ts808-pack-126465 → Sign In → Download all A2 | pedal, 4 modelos A2: `TS 808 nor low`, `nor high`, `bright low`, `bright high`. **Ojo:** la página atribuye el pack a **@arjael**, no a @filipegui como dice la investigación | Sin verificar (probable) | T3K |

---

## Herramienta de verificación (probada)

`/tmp/gp200-tones/_tools/gp200_verify.py` (stdlib, solo lectura, no ejecuta nada de lo que inspecciona):
- **WAV:** lee los bytes RIFF y devuelve canales, frecuencia de muestreo, bits, formato (PCM int / IEEE float), muestras, ms, fracción de energía en las primeras 1024 muestras (medidas a 44,1 kHz), posición del pico y si el nombre indica MPT. Devuelve `USABLE` si queda ≥ 95 % de la energía y el pico está al principio; si no, `CHECK`.
- **NAM:** devuelve architecture, sample_rate, número de pesos y los submodelos del contenedor, con `ACCEPT`/`REJECT` y el motivo.
- Autoprueba (`_tools/selftest.py`, con archivos sintéticos propios): Lite válido → ACCEPT; 44100 Hz → REJECT; 1870 pesos → REJECT; tipo bool en la configuración → REJECT; contenedor Full+Lite → ACCEPT (submodelo #1); contenedor con 2 Lite → REJECT; WAV mono 48 kHz float MPT → USABLE; WAV estéreo 24 bits con pico tardío → CHECK.

---

## Listos para cargar

**Ninguno todavía.** No hay ningún archivo descargado ni verificado. Plan después de descargar con la cuenta y pasar el verificador:

**IR (slots de usuario):**
- 08 → Rabbit Hole AC30 Alnico Blue M160 (MPT) — `01-ir-rabbithole-ac30-blue/`
- 09 → wendycabs Matchless 2x12 G12H30 SM57 — `02-ir-wendycabs-matchless-2x12/`
- 12 → 1971 Twin Oxford, SM57 1 Cap Edge — `03-ir-twin-1971-oxford/`
- 13 → Supro P12Q, SM57 ~2 in — `04-ir-supro-p12q/`
- 14 → Flavortown Vox Blue e906 Dustcap_edge — `05-ir-flavortown-vox-blue-e906/`
- 15–20 → libres (por ejemplo, las otras dos opciones de cada pack grande)

**NAM (catálogo), solo archivos A2 que den `ACCEPT`:**
AC30 Nrm V9_MV3_TC9 (#1), Vox AC30 Clean 2 without cab (#2), 73 Twin V 553.5 DI (#3), 71 Twin All on 10 Norm (#4), TF DC30 CH1 12AX7 2 Top Boost (#5b), Tweed Crunsh 3 (#6), Roland JC-120 Clean (#7), Timmy G2 V4 B8 T8 SYM Clip (#8), TS 808 nor low (#9).
