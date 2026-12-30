# Investigación de tono: IRs y capturas NAM para GP-200 (Goaltoday Custom 0.8.4)

Fecha de lectura de todas las fuentes: **2026-12-30**. Investigación solo de lectura: no se descargó ni se ejecutó ningún archivo.

Convenciones:
- **[HECHO]**: lo dice una fuente citada (o el código del generador de Goaltoday).
- **[INFERENCIA]**: conclusión propia, razonada a partir de los hechos. Hay que verificarla antes de comprar o cargar algo.
- Precios en la moneda que muestra la tienda. Pueden cambiar o estar en oferta.

---

## 1. Qué NAM acepta exactamente el generador Custom 0.8.4

### 1.1 Reglas del validador (leídas en el código del configurador)
Fuente: `GP200_Custom_0.8.4_R1.html` en https://github.com/Goaltoday/GP-200-FIRMWARE-MODS (commit `dd3daec`, 2026-12-26), funciones `validateLite()` y `validate()`.

- **[HECHO]** `architecture` tiene que ser `"WaveNet"`. Si no, falla con "Use a compatible WaveNet A2 Lite model."
- **[HECHO]** `sample_rate` tiene que ser exactamente `48000`. Si no, falla con "Esta rama SRC solo admite NAM a 48.000 Hz."
- **[HECHO]** `config` (sin contar `head_scale`) tiene que ser **idéntico** a la configuración A2-Lite: 1 bloque de capas con `channels: 3`, `bottleneck: 3`, 23 capas, `kernel_sizes` de 6 y 15, `dilations` [1,3,7,17,41,101,239, 1,3,7,17,41,101,239, 1,13, 1,3,7,17,41,101,239], activación `LeakyReLU` con pendiente 0,01, cabeza con `kernel_size: 16`, `layer1x1` activo, sin gating y sin FiLM.
- **[HECHO]** Tiene que tener **exactamente 1.871 pesos** float32, y el último peso tiene que coincidir con `head_scale` (que debe ser positivo).
- **[HECHO]** También acepta `architecture: "SlimmableContainer"`: recorre sus `submodels` y exige que **exactamente uno** sea un A2-Lite válido a 48 kHz. Ese es el que usa.
- **[HECHO]** README: "load up to 32 compatible 48 kHz NAM A2 Lite models". docs/NAM.md: "Only NAM A2 files are supported" y "NAM A2 Lite uses approximately 55% of the available DSP budget".

### 1.2 Qué es A2
- **[HECHO]** A2 ("Architecture 2") es la arquitectura estándar de NAM de segunda generación. Se publicó el **2 de junio de 2026** y la desarrollaron TONE3000 y Steve Atkinson. La familia anterior (standard/lite/feather/nano) pasó a llamarse **A1** (A1-standard, A1-lite, A1-feather, A1-nano). Fuentes: https://www.neuralampmodeler.com/post/a2-is-released y https://namforum.com/wiki/index.php/NAM_A2_Architecture
- **[HECHO]** Una descarga A2 es **un único modelo que puede ejecutarse como A2-Full o como A2-Lite**. A2-Lite es para pedaleras y equipos con poca CPU. Fuente: https://www.tone3000.com/guides/nam-a2-the-complete-guide
- **[HECHO]** El archivo A2 estándar exportado es un `SlimmableContainer` con subredes WaveNet normales, y el reproductor elige la que soporta (wiki de NAMFORUM). Motor de referencia: 23 capas de 3 canales (Lite) u 8 canales (Full), 1.871 pesos (Lite) o 12.146 (Full), float32. Fuente: https://github.com/tone-3000/nam-a2-engine
- **[INFERENCIA, confianza alta]** Por lo tanto, el `.nam` A2 normal que se baja de TONE3000 (con "A2-Full ESR" y "A2-Lite ESR" en la página) entra directo en el generador: el validador extrae el sub-modelo Lite del contenedor.
- **[HECHO]** A2 tiene licencia MIT (guía de TONE3000).

### 1.3 ¿TONE3000/ToneHunt dejan filtrar por arquitectura?
- **[HECHO]** ToneHunt ahora es TONE3000 (tonehunt.org redirige a TONE3000; ver también https://guitaroke.app/blog/tone3000).
- **[HECHO]** A2 es la arquitectura por defecto para las capturas nuevas en TONE3000. En la página de cada tono aparece "Download all A2" y cada modelo muestra "A2-Full ESR" y "A2-Lite ESR". Los A1 se ven con **Filters > Technical > "A1 – Legacy"** (guía A2).
- **[INFERENCIA]** No hace falta ningún filtro "A2": todo lo que baja por defecto es A2. Lo que hay que **evitar** es "Download all A1". Para elegir modelos para la GP-200, conviene mirar el **A2-Lite ESR**, que es el que suena en el pedal (más bajo es mejor; por debajo de ~0,01 es muy bueno).
- **[HECHO]** Para descargar hace falta una cuenta gratuita de TONE3000 (guía del plugin: https://www.tone3000.com/guides/tone3000-plugin).

### 1.4 ¿Se pueden convertir los WaveNet A1 (standard/lite/feather)?
- **[HECHO]** A2 "no es backwards compatible" y no hay un conversor directo de pesos.
- **[HECHO]** TONE3000 generó datos sintéticos a partir de modelos A1 para entrenar A2 nuevos. Aparecen como **"Convert"** en la sección Models de cada pack. Según TONE3000 suenan igual que el A1 (guía A2).
- **[HECHO]** Si se conservan la señal de entrenamiento y la grabación de salida, se puede **reentrenar en A2** sin volver a capturar el equipo (wiki de NAMFORUM).
- **[HECHO]** Herramienta: `neural-amp-modeler` **v0.13.0** (2026-06-02). Su GUI local y el notebook de Colab entrenan A2 con una configuración empaquetada fija ("packed training"). Fuentes: https://github.com/sdatkinson/neural-amp-modeler/releases/tag/v0.13.0 y https://neural-amp-modeler.readthedocs.io/en/stable/tutorials/packed-training.html. TONE3000 también entrena A2 online.
- **[INFERENCIA]** Si solo se tiene un `.nam` A1 sin el audio original, la vía práctica es buscar su versión "Convert" en TONE3000. La alternativa es pasar la señal de entrada estándar de NAM por el modelo A1 en un reproductor, grabar el resultado y entrenar A2 con eso. Esto replica lo que hizo TONE3000, con algo de pérdida.
- **[INFERENCIA]** Un A2 entrenado a 44,1 kHz sería rechazado. Los A2 estándar de TONE3000 y del trainer son de 48 kHz.

---

## 2. Capturas NAM por equipo (primero gratis, después pago)

Todas las de TONE3000 son **gratis con cuenta**. Licencia mostrada: **"T3K © 2026 TONE3000. All rights reserved."** salvo que se indique otra cosa. Para descargar: abrir la página, iniciar sesión y usar **"Download all A2"** o el modelo individual.

"Amp Head" significa captura sin gabinete (para usar con IR). "Amp + Cab" incluye el gabinete microfoneado (para usarla con el CAB apagado).

### AMP: Match CL → Matchless DC-30
| Captura | Tipo | Notas | URL |
|---|---|---|---|
| Matchless DC-30 '93 G12M – A2 (Tone Factor) | Amp + Cab, 2 modelos de muestra | **[HECHO]** Muestra gratis de un pack A2 de pago | https://www.tone3000.com/tones/matchless-dc30-93-g12m-a2-112887 |
| Matchless DC-30 '93 G12M – CH1 12AX7 & CH2 EF86 (Tone Factor) | Amp + Cab | **[HECHO]** Muestra A2 | https://www.tone3000.com/tones/matchless-dc-30-93-g12m-ch1-12ax7-ch2-ef86-113474 |
| RL's Matchless DC30 (V-Type) | Amp + Cab, 3 modelos | **[HECHO]** Ejemplo: A2-Lite ESR 0,014 (OCD); la mayoría son drive | https://www.tone3000.com/tones/rls-matchless-dc30-111733 |
| Matchless DC-30 (CelineDesigner2NAM, calibrado) – @83ennui | Amp Head | **[HECHO]** Es una **simulación** SPICE, no el amplificador real | https://www.tone3000.com/tones/matchless-dc-30-celinedesigner2nam-calibrated-128457 |
| **De pago:** Tone Factor MATCHLESS DC30 '93 G12M – NAM A2 | 48 Amp+Cab + **12 DI** + 1 IR | **[HECHO]** 35 USD, "NAM A2" | https://www.tonefactor.co/product-page/matchless-dc30-93-g12m-nam-a2 |

### AMP: Dark Twin → Fender Twin Reverb (blackface)
| Captura | Tipo | Notas | URL |
|---|---|---|---|
| 1973 Fender Twin Reverb (blackfaced, JBL E120) – @mick8187 | **Amp Head**, 6 modelos A2 | **[HECHO]** Canales normal y vibrato, capturado con load box | https://www.tone3000.com/tones/1973-fender-twin-reverb-88227 |
| 1971 Fender Twin Reverb – @maestrodimusica | **Amp Head** | **[HECHO]** Amp-only, ambos canales, muchos volúmenes; tiene un IR de su gabinete vinculado | https://www.tone3000.com/tones/1971-fender-twin-reverb-13767 |
| 1971 Fender Twin Reverb – @dahmanmusic | **Amp Head** | **[HECHO]** Amp-only, incluye variantes con más ganancia | https://www.tone3000.com/tones/1971-fender-twin-reverb-6106 |
| Fender Twin Reverb '65 RI – @slamminmofo | Amp Head (teaser) | **[HECHO]** Calibrado a +18,1 dBu; pack completo de 76 capturas de pago en https://slammincaptures.bigcartel.com/ (precio no verificado) | https://www.tone3000.com/tones/fender-twin-reverb-65-blackface-ri-45968 |
| Fender Twin Reverb '65 Reissue – @trippinonahole | Amp + Cab, A2 | **[HECHO]** Jensen C12K, SM57, Bright ON | https://www.tone3000.com/tones/fender-twin-reverb-65-reissue-109744 |
| Fender Twin Reverb '67 (clean captures) – @ronkiballe | Amp + Cab, 11 modelos | **[HECHO]** Recomienda subir la salida ~+12 dB | https://www.tone3000.com/tones/fender-twin-reverb-67-clean-captures-94526 |

### AMP: Foxy 30N → Vox AC30 (Normal / Top Boost)
| Captura | Tipo | Notas | URL |
|---|---|---|---|
| Vox AC30CH Normal Channel – Clean Pack (Tone Cut Sweep) – @virgilkane | **Amp Head**, 5 modelos | **[HECHO]** Canal Normal, volumen a las 9 y master a las 3, captura directa | https://www.tone3000.com/tones/vox-ac30ch-normal-channel-clean-pack-tone-cut-sweepcalibrated-117887 |
| Vox AC30 1959 Clean 2 without cab – @nolascoguitar | **Amp Head** | **[HECHO]** A2-Lite ESR 0,0023 | https://www.tone3000.com/tones/vox-ac30-1959-clean-2-without-cab-101557 |
| VOX Ac30 Clean – @luciopooh | Amp + Cab | **[HECHO]** A2-Lite ESR 0,0141 | https://www.tone3000.com/tones/vox-ac30-clean-66092 |
| **De pago:** Amalgam VX TB30 1964 (AC30 Top Boost) | 45 DI + 3 IR (2x12 Silver Alnico) | **[HECHO]** 15–35 €, plataforma NAM disponible. **[INFERENCIA]** Hay que confirmar que la versión NAM sea A2 antes de comprar | https://amalgamcaptures.com/product/vx-tb30/ |

### AMP: J-120 CL → Roland JC-120
| Captura | Tipo | Notas | URL |
|---|---|---|---|
| Roland JC-120 – @ivansandoval | Amp + Cab | **[HECHO]** A2-Lite ESR 0,0006 | https://www.tone3000.com/tones/roland-jc-120-110565 |
| JC 120 Clean Low (The Overlook) – @tonmon42 | Amp + Cab, 2 modelos | **[HECHO]** A2-Lite ESR 0,001, Dry/Wet, C214 y SM57 | (aparece en la búsqueda de TONE3000 "JC 120 Clean Low Overlook"; no se obtuvo la URL exacta) |
| 2006 Roland JC-120B – @dahmanmusic | Amp + Cab | **[HECHO]** 2 limpios, C414, 48 kHz | https://www.tone3000.com/tones/2006-roland-jc-120b-jazz-chorus-amp-5955 |
| **[INFERENCIA]** No se encontró ninguna captura "amp only" de JC-120 | | El JC es un amplificador de estado sólido casi lineal, así que el nativo J-120 CL con un buen IR ya está muy cerca. La mejora con NAM es pequeña. | |

### AMP: Tweedy → Fender Tweed Deluxe 5E3 / Bassman 5F6A
| Captura | Tipo | Notas | URL |
|---|---|---|---|
| Fender Tweed Delux – @henriquemarcosaugusto03 | **Amp Head**, 4 modelos A2 | **[HECHO]** "Tweed Crunsh 3": A2-Lite ESR 0,0101 | https://www.tone3000.com/tones/fender-tweed-delux-41026 |
| Fender Tweed Deluxe 5E3 Captures | (verificar) | **[HECHO]** Existe; no se revisaron los detalles | https://www.tone3000.com/tones/fender-tweed-deluxe-5e3-captures-1091 |
| DIY Tweed Deluxe 5E3 Head (11.5 dBu) | **Amp Head** | **[HECHO]** Calibrado a 11,5 dBu | https://www.tone3000.com/tones/diy-tweed-deluxe-5e3-head-115dbu-4976 |
| Fender Tweed Bassman 5F6A 1957 – Edge of Breakup (Amalgam) | Amp + Cab (muestra) | **[HECHO]** 4x10 P10R; el pack DI+IR completo es de pago | https://www.tone3000.com/tones/fender-tweed-bassman-5f6a-1957-edge-of-breakup-124356 |
| Fender Bassman 5F6A (Amp Only v2) – @neampmod | **Amp Head** | **[HECHO]** Es un **modelo emulado** en Python, no el amplificador real | https://www.tone3000.com/tones/fender-bassman-5f6a-series-amp-only-v2-26378 |

### DST: Green OD / Scream OD → Ibanez TS808 / TS9
| Captura | Tipo | Notas | URL |
|---|---|---|---|
| Ibanez TS808 (Japan Reissue 2003) – @v24x | Pedal, 50 modelos | **[HECHO]** Muy popular (18,36 K) | https://www.tone3000.com/tones/30104 |
| TS808 Pack – @filipegui | Pedal, 4 modelos A2 | **[HECHO]** A2-Lite ESR 0,0006 | https://www.tone3000.com/tones/ts808-pack-126465 |
| TS808 – @skinsafeaudio | Pedal, 4 modelos A2 | **[HECHO]** A2-Lite ESR 0,0014 | https://www.tone3000.com/tones/ts808-66205 |
| Ibanez TS9 – @studioampcaptures / @mackenzie / @flaviussixtus | Pedal | **[HECHO]** Existen; no se revisaron los ESR | https://www.tone3000.com/tones/ibanez-ts9-tube-screamer-36827 · https://www.tone3000.com/tones/ibanez-ts9-tube-screamer-102179 · https://www.tone3000.com/tones/ibanez-ts9-tube-screamer-116228 |

### DST: Timmy OD → Paul Cochrane Timmy
| Captura | Tipo | Notas | URL |
|---|---|---|---|
| Paul Cochraine Timmy V2 – @danielnguyen | Pedal, 22 modelos | **[HECHO]** A2-Lite ESR 0,0004–0,0005 | https://www.tone3000.com/tones/paul-cochraine-timmy-v2-5815 |
| Timmy – @frank67 | Pedal | **[HECHO]** Gain 5; el autor dice que hay que ajustarlo según el amplificador | https://www.tone3000.com/tones/timmy-102031 |

**[INFERENCIA, importante]** Un bloque NAM usa ~55 % del DSP, así que en la práctica entra **un solo NAM por preset**. Si el NAM es el amplificador, el overdrive tiene que ser el nativo (Green/Timmy/Scream). Las capturas de pedal solo sirven si se usan delante de un AMP nativo. Por eso conviene dejarles pocos slots del catálogo.

---

## 3. Packs de IR (primero gratis, después pago)

Límite del pedal: **[HECHO]** 20 slots de usuario, 1024 muestras a 44,1 kHz (~23 ms). Los archivos más largos se recortan y las otras frecuencias de muestreo se convierten. Fuentes: https://gp200studio.com/guide y https://github.com/grzmol/VLTN-Tone-Studio (citan el manual de Valeton, firmware 1.5.0).

**[INFERENCIA]** Conviene usar versiones **minimum-phase (MPT)** o ya recortadas a 1024 muestras: así casi toda la energía queda dentro de los 23 ms y no se pierde cuerpo al recortar. También hay que mezclar a mono y convertir a 44,1 kHz con una herramienta offline antes de cargar.

### Gratis
| Pack | Gabinete | Formato | Licencia | Descarga |
|---|---|---|---|---|
| **God's Cab** (Wilkinson Audio) | Mesa OS 4x12 V30 → reemplaza **Mess** | **[HECHO]** 700+ WAV, 44,1/48/96 kHz, **todos recortados a 1024 muestras** (salvo los de sala) | Gratis | https://wilkinsonaudio.com/products/gods-cab (checkout a $0) |
| Celestion Alnico Blue 1963 / Vox AC30 Top Boost 1964 (Rabbit Hole Audio) | AC30 2x12 Blue, M160 → **Foxy 2** | **[HECHO]** Mono, 48 kHz/24 bits, 500 ms, **minimum phase** | T3K | https://www.tone3000.com/tones/celestion-alnico-blue-1963-vox-ac30-top-boost-1964-96217 |
| Vox Alnico Blue 2X12 – @flavortownstudios | AC30 moderno, Blue, e906, 6 IRs → **Foxy 2** | **[HECHO]** WAV | T3K | https://www.tone3000.com/tones/vox-alnico-blue-2x12-98463 |
| '64 Vox AC30 Blue Alnicos 2x12 – XR (Tone Factor) | Muestra de 1 IR → **Foxy 2** | **[HECHO]** WAV | T3K | https://www.tone3000.com/tones/-64-vox-ac30-blue-alnicos-2x12-xr-ir-pack-79866 |
| Matchless 2x12 Celestion G12H30 – @wendycabs | Matchless ESD 2x12, SM57 → **Match** | **[HECHO]** 1 IR | T3K | https://www.tone3000.com/tones/matchless-2x12-celestion-g12h30-1873 |
| Matchless DC30 G12M & G12H – XR (Tone Factor) | Muestra → **Match** | **[HECHO]** | T3K | https://www.tone3000.com/tones/matchless-dc30-g12m-g12h-xr-ir-pack-90465 |
| 1971 Twin Cabinet with Oxford 12T6-10 – @maestrodimusica | Twin 2x12 (combina con su captura amp-only) → **Dark Twin** | **[HECHO]** | T3K | https://www.tone3000.com/tones/1971-twin-cabinet-with-oxford-12t6-10-ir-files-32525 |
| Fender Twin Reverb Cabinet – @johnjones4032 | Twin, AKG P120, 2 IRs | **[HECHO]** | T3K | https://www.tone3000.com/tones/fender-twin-reverb-cabinet-55155 |
| Supro Black Magick 1x12 – Jensen P12Q (OutmodedElectronics) | Supro 1x12, 97 IRs → **SUP ZEP** (y sirve para Fender de los 50–60) | **[HECHO]** | T3K | https://www.tone3000.com/tones/supro-black-magick-1x12-jensen-p12q-53369 |
| Valeton GP-200 Free IR's (foro guitarpatches) | Variados | **[HECHO]** ZIP de 115 KiB, más de 9.000 descargas | **[INFERENCIA]** Origen y licencia poco claros; no recomendado | https://guitarpatches.com (hilo "Valeton GP-200 Free IR's") |
| ML Sound Lab "Free Premium IR" | **[INFERENCIA]** Gabinete rock/metal, poco útil para indie limpio | No verificado (la página no cargó) | Gratis con email | https://ml-sound-lab.com/products/free-premium-ir |

### De pago
| Pack | Gabinete | Precio | Formato | Notas |
|---|---|---|---|---|
| **York Audio VX30 212 Blue** | AC30 2x12 Blue → **Foxy 2** | **[HECHO]** 19,99 USD (14,99 USD en oferta) | **[HECHO]** WAV 44,1/48/96 kHz, archivos de 500 ms, versiones **MPT y RAW**, 6 micrófonos más mezclas | https://www.yorkaudio.co/ — se compra en la web de York (WAV), **no** en la tienda de Fractal, que vende formato UltraRes |
| **York Audio MTCH 212 ESD-V2** | Matchless 2x12 → **Match** | **[HECHO]** 19,99 / 14,99 USD | igual que arriba | https://www.yorkaudio.co/ |
| **York Audio FTWN 212 D120** | Twin 2x12 JBL D120 → **Dark Twin** | **[HECHO]** 19,99 / 14,99 USD | igual que arriba | https://www.yorkaudio.co/ |
| York Audio DXVB Verb Deluxe / BMAN 410 P10Q / PRNC 110 OX Lite | Deluxe Reverb / Bassman 4x10 / Princeton → **Tweedy** y limpios | **[HECHO]** 19,99 / 14,99 USD; PRNC Lite 9,99 USD | igual que arriba | https://www.yorkaudio.co/ |
| York Audio AC-212 Blue & Gold | AC30 '94 Blue + Gold, 334 IRs | **[HECHO]** 29,99 USD en la tienda Fractal (formato Fractal) | Comprobar si York lo vende en WAV | https://shop.fractalaudio.com/products/cab-pack-york-audio-ac-212-blue-gold |
| Celestion Blue 2x12 Open Back (oficial) | Alnico Blue → **Foxy 2** | **[HECHO]** 11,99–15,99 USD (IR o DSR) | No consta la frecuencia de muestreo | https://www.celestionplus.com/product/celestion-blue-2x12-open-back/ |
| ChopTones Bogna 212OS V30 Essential | Bogner 2x12 V30 → **Bog** | **[HECHO]** 6,99 € (antes 14,90 €); 10 IRs; WAV 44/48/96 kHz a 24 bits | Longitud no consta | https://www.choptones.com/products/bogna-212os-v30-essential-cabinet-ir |
| Passion for Tone BOG 212 V30 | Bogner 2x12 V30 → **Bog** | **[HECHO]** 20 USD | No consta | https://passionfortone.com/products/pft-bogner-2x12-celestion-vintage-30-ir-pack |
| OwnHammer 212 VC30 BLUE MMMC | AC30 Blue → **Foxy 2** | No verificado (la página daba 404) | **[HECHO]** WAV; la tienda no documenta longitudes | https://ownhammer.com (buscar "212 VC30 BLUE") |
| Tone Factor XR IR Collection | AC30 Blue, Matchless, etc. | No verificado | No verificado | https://www.tonefactor.co/impulse-responses |
| Seacow Cabs | Sin resultados utilizables en esta búsqueda | No verificado | No verificado | — |

---

## 4. Lista recomendada

### 4.1 Top 10 IRs para los 20 slots (los otros 10 quedan libres para pruebas)
| # | IR | Reemplaza | Por qué encaja |
|---|---|---|---|
| 1 | Rabbit Hole Audio – Alnico Blue 1963 / AC30 '64, M160 (gratis, MPT) | Foxy 2 | Brillo "chime" de AC30 limpio, típico del indie británico. Al ser MPT, sobrevive al recorte de 1024 muestras |
| 2 | York VX30 212 Blue – mezcla 57+121, MPT (pago) | Foxy 2 / User IR principal | Un IR "de estudio" de AC30, muy pulido para limpios con chorus |
| 3 | York MTCH 212 ESD-V2 – mezcla (pago) | Match | Matchless 2x12 para Match CL y para el punto justo antes del crunch |
| 4 | wendycabs Matchless 2x12 G12H30 SM57 (gratis) | Match | Alternativa gratis para Match |
| 5 | York FTWN 212 D120 (pago) o 1971 Twin / Oxford (gratis) | Dark Twin | Limpio grande y con headroom para delays y reverbs largas |
| 6 | Supro Black Magick 1x12 P12Q (gratis) | SUP ZEP / Tweedy | 1x12 Jensen, cálido y algo comprimido; sirve para tweed y Supro |
| 7 | York DXVB Verb Deluxe o PRNC 110 (pago) | Tweedy / limpios pequeños | Limpio americano más estrecho, bueno para arpegios en capas |
| 8 | flavortownstudios Vox Alnico Blue e906 (gratis) | Foxy 2 (variante oscura) | Segunda versión de AC30 para escenas con más agudos en el amplificador |
| 9 | ChopTones Bogna 212OS V30 Essential (6,99 €) | Bog | Barato. Solo si se usa Bog para escenas con más ganancia |
| 10 | God's Cab – un IR SM57/U87 a 1024 muestras (gratis) | Mess | Ya viene recortado a 1024. **[INFERENCIA]** Es poco relevante para The 1975; un solo slot alcanza |

### 4.2 Top 10 capturas NAM para el catálogo de 32
| # | Captura | Reemplaza | Por qué encaja |
|---|---|---|---|
| 1 | Vox AC30CH Normal Channel – Clean Pack (@virgilkane), amp-only | Foxy 30N | Canal Normal limpio que reacciona a la púa; combinar con IR #1/#2 |
| 2 | Vox AC30 1959 Clean 2 without cab (@nolascoguitar) | Foxy 30N | Lite ESR 0,0023; segunda variante de AC30 |
| 3 | 1973 Fender Twin Reverb (@mick8187), amp-only, canal vibrato limpio | Dark Twin | Twin limpio de verdad para pads con chorus y reverb |
| 4 | 1971 Fender Twin Reverb (@maestrodimusica), amp-only, volumen alto | Dark Twin (punto de crunch) | Varios volúmenes, incluido el borde de la saturación |
| 5 | Matchless DC-30 '93 G12M – A2 (Tone Factor, muestra gratis) | Match CL | Matchless real. Como es Amp+Cab, se usa con el CAB apagado |
| 6 | Fender Tweed Delux (@henriquemarcosaugusto03), amp-only | Tweedy | Crunch de tweed para estribillos |
| 7 | Roland JC-120 (@ivansandoval) | J-120 CL | Lite ESR 0,0006. Amp+Cab: CAB apagado y chorus nativo después |
| 8 | Paul Cochraine Timmy V2 (@danielnguyen), ajuste de poca ganancia | Timmy OD (delante de un AMP nativo) | Lite ESR 0,0004; overdrive transparente |
| 9 | TS808 Pack (@filipegui), "nor low" | Green OD (delante de un AMP nativo) | Lite ESR 0,0006 |
| 10 | **Pago:** Tone Factor Matchless DC30 NAM A2 (35 USD, 12 DI) o Amalgam VX TB30 (15–35 €, verificar A2) | Match CL / Foxy 30N | Las capturas DI permiten elegir el IR |

---

## 5. Notas prácticas

1. **Nivel de entrada y salida.** **[HECHO]** Goaltoday sugiere INPUT 36 y OUTPUT 65 mientras no haya una calibración completa (docs/NAM.md). **[HECHO]** Algunas capturas están calibradas (+18,1 dBu, 11,5 dBu) o piden +12 dB de salida. **[INFERENCIA]** El generador no lee los metadatos de calibración (solo valida pesos y configuración), así que hay que igualar volumen de oído con el OUTPUT de cada preset, comparando con el AMP nativo al mismo volumen.
2. **NAM amp-only + IR.** **[INFERENCIA]** Con una captura "Amp Head", el bloque CAB va encendido con el User IR. Con "Amp + Cab", el CAB va apagado; si no, el sonido queda filtrado dos veces y opaco. Goaltoday muestra NAM → EQ en el camino A (docs/dual-chain.md).
3. **DSP.** **[HECHO]** NAM A2 Lite usa ~55 %. El firmware limita al 95 %. Evitar SnapTone, Empire OD, Revolt, Bass Hammer, Flagman Dist, Broken Delay, Ice Delay, Tube Spring y Amp Spring incluso apagados. **[INFERENCIA]** Para el estilo de The 1975 (chorus, delay y reverb grandes) hay que elegir delay y reverb que no estén en esa lista y vigilar el medidor de DSP.
4. **Catálogo.** **[HECHO]** Instalar un BIN con el catálogo vacío borra los NAM del pedal. Hay que usar "Copy NAM from GP-200 & download BIN" o reabrir el BIN anterior.
5. **Qué puede fallar.**
   - **[HECHO]** Archivos A1 o A2 a 44,1 kHz, configuraciones A2 no estándar, o contenedores con más de un Lite válido: el generador los rechaza.
   - **[INFERENCIA]** El Lite tiene más ESR que el Full. Las capturas de alta ganancia pierden más fidelidad, pero en limpios suele estar por debajo de 0,01.
   - **[INFERENCIA]** Los IRs de 500 ms en fase RAW pierden graves y sala al recortarse a 23 ms.
   - Algunas capturas son **simulaciones** (83ennui, neampmod), no el equipo real.
6. **Licencias.**
   - **[HECHO]** Los tonos de TONE3000 con licencia T3K dicen "All rights reserved". TONE3000 también ofrece CC-BY y otras licencias según el creador (https://www.tone3000.com/api).
   - **[HECHO]** El EULA de York Audio es personal, no transferible y prohíbe redistribuir (https://www.yorkaudio.co/faq-licensing).
   - **[INFERENCIA]** No hay que publicar ni compartir los BIN con NAM o IR de terceros dentro, ni subirlos al repositorio. Hay que guardar solo nombres y URLs, y que cada usuario descargue los archivos por su cuenta.

---

## 6. Fuentes (leídas el 2026-12-30)
- https://github.com/Goaltoday/GP-200-FIRMWARE-MODS (README, docs/NAM.md, docs/dual-chain.md, GP200_Custom_0.8.4_R1.html, commit dd3daec)
- https://www.tone3000.com/guides/nam-a2-the-complete-guide
- https://www.tone3000.com/guides/tone3000-plugin
- https://www.tone3000.com/guides/tone-sharing-guidelines
- https://www.tone3000.com/api
- https://www.neuralampmodeler.com/post/a2-is-released
- https://namforum.com/wiki/index.php/NAM_A2_Architecture
- https://github.com/tone-3000/nam-a2-engine
- https://github.com/sdatkinson/neural-amp-modeler/releases/tag/v0.13.0
- https://neural-amp-modeler.readthedocs.io/en/stable/tutorials/packed-training.html
- https://guitaroke.app/blog/tone3000
- Páginas de tonos de TONE3000 citadas en las secciones 2 y 3
- https://www.tonefactor.co/product-page/matchless-dc30-93-g12m-nam-a2
- https://amalgamcaptures.com/product/vx-tb30/ · https://amalgamcaptures.com/platform/nam/
- https://www.yorkaudio.co/ · https://www.yorkaudio.co/faq-licensing
- https://shop.fractalaudio.com/products/cab-pack-york-audio-ac-212-blue-gold
- https://www.celestionplus.com/product/celestion-blue-2x12-open-back/
- https://www.choptones.com/products/bogna-212os-v30-essential-cabinet-ir
- https://passionfortone.com/products/pft-bogner-2x12-celestion-vintage-30-ir-pack
- https://wilkinsonaudio.com/products/gods-cab (datos tomados del resultado de búsqueda; la página no se pudo extraer)
- https://ownhammer.com/pages/ir-tutorials-file-formats
- https://gp200studio.com/guide · https://github.com/grzmol/VLTN-Tone-Studio
- https://slammincaptures.bigcartel.com/ (solo citado; no leído)
