# Presets comunitarios de The 1975 — búsqueda y parámetros recuperables

**Fecha de investigación:** 2026-12-19  
**Regla de evidencia:** un ajuste sólo aparece abajo cuando la fuente lo escribió de forma explícita. Los rigs hechos por la comunidad se etiquetan **community** y no se usan para afirmar el sonido original. `—` significa que no se publicó un valor, no que el efecto esté apagado.

## Resultado ejecutivo

La búsqueda sí localizó presets/rigs y posts de usuarios, pero **sólo un post comunitario aporta números de parámetros de efecto**: un hilo del foro Kemper propone una doble demora de `0 ms` y `20–30 ms` para *Chocolate*/*Girls*. Es una única recomendación, no un preset de canción descargable ni una coincidencia entre dos autores. Por tanto:

- **Canciones con consenso numérico (>=2 fuentes independientes): ninguna.**
- **Valores numéricos comunitarios utilizables:** sólo `0 ms` / `20–30 ms`, ambos **single-source**.
- Los archivos/presets que se pudieron descargar o localizar no exponen parámetros legibles en la página pública; no se han rellenado valores por oído ni se han inferido desde el título de un vídeo.

Esto es deliberadamente distinto de una receta indie genérica: donde falta el número, la propuesta GP-200 queda sin ajustar.

## Fuentes y artefactos recuperados

| ID | Tipo / plataforma | Autor y fecha | Canción que la fuente nombra | Qué publica exactamente | Estado de parámetros |
|---|---|---|---|---|---|
| K1 | Foro Kemper, post (descripción) | `JT250186`, 2019-11-04; respuestas de `waraba` y `Wheresthedug`, 2019-11-04 | Solicitud: *Chocolate* o *Girls* | `waraba`: “single coil, 'air' chorus, max the trebles, super short verb, double tracking”; recomienda perfiles Welagen o Roland JC-120. `Wheresthedug`: Dual Delay, primer repeat `0ms` paneado totalmente L y segundo `20-30ms` paneado totalmente R. | **Sí:** sólo los tiempos de delay; una recomendación comunitaria, no archivo de rig. |
| K2 | Kemper Performance, archivo descargable | Trent Hays, vídeo publicado 2019-07-15 | “The 1975” en general; no asigna canción | Enlace público del vídeo a un `.kperformance`; el binario contiene los nombres `The 1975`, `The 1975 Lead`, `The 1975 Verse` y texto de perfil `Deluxe Reverb`. | **No extraíble con fiabilidad:** formato SysEx binario, no enumera valores de bloque en texto. |
| Y1 | YouTube / HX Stomp | Brandon Mejias, 2022-05-17 | *Love Me* (solo) | Título: “Love Me // The 1975 // Guitar Solo w/HX Stomp preset breakdown”; la descripción sólo dice que mostrará el walkthrough. | **No:** ningún bloque/valor ni enlace `.hlx` en la descripción. |
| Y2 | YouTube / Quad Cortex | Nico Zona, 2024-03-26 | “The 1975” en general | Vídeo “The 1975 Tone Recreation In The Quad Cortex (Preset Included)” con enlace a Cloud Neural DSP `74d04f99-0c82-4dc2-b2e0-1e7137bfb70c`. | **No:** la URL pública recupera sólo el shell de Neural DSP, sin metadata, bloques ni descarga de preset. |
| Y3 | YouTube / Headrush | Pablo Aguilar GT, 2022-01-09 | *She's American* | Título: “The 1975 - she's american cover Headrush preset”. | **No:** descripción vacía; no adjunto ni valores. |
| Y4 | YouTube / Guitar Rig 5 | Make Pop Music, 2021-07-02 | *Girls* (timestamp `11:26`) | Declara que regala tres tonos Guitar Rig 5 y que el tercero es “Girls by The 1975”. | **No:** la descripción no lista módulos/valores ni identifica el archivo individual. |
| Y5 | YouTube / Kemper | Trent Hays, 2019-07-15 | “The 1975” en general | Vídeo “How to get the 1975's GUITAR TONE”, usado como procedencia de K2. | **No en texto:** dice que todos los efectos están en Kemper Profiler; no da ajustes. |
| Y6 | YouTube / equipo descrito | Moody Shot_ 무디샷, 2022-12-02 | *Girls* | Lista: Fender Jazzmaster, UAFX Ruby 63, A.Y.A R-Comp, Paul Cochrane Tim, Strymon Mobius y BigSky. | **No:** sólo modelos de equipo, sin posiciones de controles. |
| Y7 | YouTube / equipo descrito, atribución conflictiva | Moody Shot_ 무디샷, 2022-12-18 | El título dice *Love Me*, pero la descripción dice *Robbers* | Lista: Fender Strat, UAFX Ruby 63, Dunlop Fuzzface Mini, DigiTech Whammy, Vemuram Jan Ray, Paul Cochrane Tim y Strymon Mobius. | **No:** sin valores; por el conflicto título/descripción no se usa para asignar una canción. |
| Y8 | YouTube / producción | Velvet Year (Seth Goodwin), 2023-10-20 | *Somebody Else* | Tutorial de producción; el índice incluye “Guitar Spice” (`10:06`). | **No:** no hay cadena o ajustes de guitarra publicados. |
| B1 | BOSS Tone Central / ME-80, Live Set oficial (no comunitario) | BOSS / Adam Hann, fecha no expuesta en la página; vídeo BOSS 2014-11-24 | Ocho patches inspirados en álbum/rig de directo | La página/vídeo exige BOSS Tone Studio para descargar los patches. Los nombres de efectos por canción ya están documentados en `research/the-1975-tones.md`. | **No:** la página no publica posiciones numéricas ni un `.tsl` directo. |

Texto fuente conservado: `research/raw/community/youtube-the-1975-descriptions.txt`; K1 ya estaba conservado en `research/raw/kemper-clean-sound-the-1975.txt`. El archivo K2 se conserva en `research/raw/presets/the-1975-trent-hays-2019-07-11.kperformance` (32,147 bytes).

### Valores transcritos literalmente

| Fuente | Bloque/acción | Valor publicado | Clasificación |
|---|---|---|---|
| K1 / `Wheresthedug` | Kemper Dual Delay, primer repeat | `0 ms`, hard-left | **single-source, community** |
| K1 / `Wheresthedug` | Kemper Dual Delay, segundo repeat | `20–30 ms`, hard-right | **single-source, community** |
| K1 / `waraba` | Treble, reverb, chorus | “max the trebles”, “super short verb”, “air chorus” | Descripción cualitativa: **no es un valor numérico** |

## Cobertura por canción prioritaria

El conteo es de fuentes que nombran la canción o un preset/post atribuible a ella. Entre paréntesis: fuentes que contienen **valores numéricos**. B1 se informa por separado como referencia oficial y no infla el conteo comunitario.

| Canción | Presets/posts comunitarios hallados | Con valores numéricos | Observación |
|---|---:|---:|---|
| Love Me | 1 (Y1) | 0 | HX Stomp breakdown anunciado, sin `.hlx` ni texto de bloques. |
| UGH! | 0 | 0 | No apareció preset/post de canción con ajustes publicables. |
| Heart Out | 0 | 0 | No apareció preset/post de canción con ajustes publicables. |
| Robbers | 0 | 0 | Y7 no se cuenta: su título dice *Love Me* y su descripción dice *Robbers*. |
| She's American | 1 (Y3) | 0 | Headrush preset anunciado, sin datos descargables en la descripción. |
| Somebody Else | 1 (Y8) | 0 | Post de producción, no preset de guitarra con parámetros. |
| Girls | 3 (K1, Y4, Y6) | 1 (K1) | K1 aporta los tiempos; Y4/Y6 no publican posiciones de controles. |
| Sex | 0 | 0 | No apareció preset/post de canción con ajustes publicables. |
| Chocolate | 1 (K1) | 1 (K1) | K1 aporta los tiempos de doble delay. |
| The Sound | 0 | 0 | No apareció preset/post de canción con ajustes publicables. |

**Referencia no comunitaria adicional:** B1/BOSS sí cubre *Chocolate*, *Robbers*, *Sex*, *Girls* y *Heart Out* con tipos de efecto, pero no publica valores. No cambia el resultado de consenso.

## Traducción a GP-200, por canción

Los nombres de modelos y controles son los de `tools/data/effects.json`. Una celda “sin propuesta numérica” es intencional: asignar un 20, 50 o “short” sería inventar un preset.

### Love Me

| Bloque de efecto | Valores por fuente | Consenso | Propuesta GP-200 (bloque → parámetro) |
|---|---|---|---|
| Cadena HX Stomp del solo | Y1: walkthrough anunciado; sin bloques/valores | No hay datos | Sin propuesta numérica. No se obtuvo `.hlx`. |

### UGH!

| Bloque de efecto | Valores por fuente | Consenso | Propuesta GP-200 (bloque → parámetro) |
|---|---|---|---|
| Preset comunitario | Ninguna fuente recuperada | No hay datos | Sin propuesta numérica. |

### Heart Out

| Bloque de efecto | Valores por fuente | Consenso | Propuesta GP-200 (bloque → parámetro) |
|---|---|---|---|
| Preset comunitario | Ninguna fuente recuperada | No hay datos | Sin propuesta numérica. B1 sólo confirma tipos, no controles. |

### Robbers

| Bloque de efecto | Valores por fuente | Consenso | Propuesta GP-200 (bloque → parámetro) |
|---|---|---|---|
| Cadena de vídeo | Y7 enumera equipo, pero el título/*Love Me* y la descripción/*Robbers* discrepan; sin controles | No hay dato asignable | Sin propuesta numérica; no usar Y7 como preset de *Robbers*. |

### She's American

| Bloque de efecto | Valores por fuente | Consenso | Propuesta GP-200 (bloque → parámetro) |
|---|---|---|---|
| Preset Headrush | Y3 sólo publica el título | No hay datos | Sin propuesta numérica. |

### Somebody Else

| Bloque de efecto | Valores por fuente | Consenso | Propuesta GP-200 (bloque → parámetro) |
|---|---|---|---|
| “Guitar Spice” de producción | Y8 marca sección de vídeo, sin cadena ni valor | No hay datos | Sin propuesta numérica. |

### Girls

| Bloque de efecto | Valores por fuente | Consenso | Propuesta GP-200 (bloque → parámetro) |
|---|---|---|---|
| Doble delay / doble tracking | K1: repeat 1 `0 ms` hard-left; repeat 2 `20–30 ms` hard-right. Y4/Y6 no dan valores. | **No:** una fuente independiente | `DLY Dual Echo` → `Time B 20–30 ms` (**conversion directa ms→ms**). `Time A`: no trasladar `0 ms`: el rango GP-200 de Dual Echo empieza en `20 ms`; no hay conversión exacta. No existe un parámetro de paneo publicado en ese bloque. |
| Amp limpio / treble | K1: Welagen o Roland JC-120, “max the trebles” | No (cualitativo, una fuente) | `AMP J-120 CL` → `Treble`: **sin valor**. No convertir “max” en 100 porque el control Kemper y el GP-200 no comparten escala publicada. |
| Chorus | K1: “air chorus”; Y6 enumera Mobius, sin ajuste | No | `MOD G-Chorus` → `Depth`, `Rate`, `Volume`: sin valores. |
| Reverb | K1: “super short verb”; Y6 enumera BigSky, sin ajuste | No | `RVB Hall` → `Mix`, `Decay`: sin valores. |

### Sex

| Bloque de efecto | Valores por fuente | Consenso | Propuesta GP-200 (bloque → parámetro) |
|---|---|---|---|
| Preset comunitario | Ninguna fuente recuperada | No hay datos | Sin propuesta numérica. B1 sólo da tipos de efecto. |

### Chocolate

| Bloque de efecto | Valores por fuente | Consenso | Propuesta GP-200 (bloque → parámetro) |
|---|---|---|---|
| Doble delay / doble tracking | K1: repeat 1 `0 ms` hard-left; repeat 2 `20–30 ms` hard-right | **No:** single-source, community | `DLY Dual Echo` → `Time B 20–30 ms` (**conversion directa ms→ms**). `Time A 0 ms` no es representable directamente: mínimo GP-200 `20 ms`; no sustituirlo por `20 ms` como si fuese equivalente. |
| Compresión / chorus / reverb | K1: “air chorus”, “max the trebles”, “super short verb”, sin números | No | Sin propuesta numérica. |

### The Sound

| Bloque de efecto | Valores por fuente | Consenso | Propuesta GP-200 (bloque → parámetro) |
|---|---|---|---|
| Preset comunitario | Ninguna fuente recuperada | No hay datos | Sin propuesta numérica. |

## Archivos HLX y convertibilidad

- **`.hlx` obtenidos: ninguno.** No hay nada que convertir todavía.
- Se verificó el convertidor indicado por el encargo: `phash/gp200editor`, rama `master`, `src/core/HLXConverter.ts`. Declara `HLX → GP200Preset Converter (Experimental)` y exporta `convertHLX`. Copia de consulta: `research/raw/community/phash-gp200editor-HLXConverter.ts`.
- Si se consigue posteriormente un `.hlx` descargable, debe conservarse bajo `research/raw/presets/` y entregarse al controlador para pasar por ese convertidor. K2 es `.kperformance`, no `.hlx`; no es entrada de `HLXConverter.ts`.

## Acceso limitado, bloqueos y descartes

| Fuente/servicio | Resultado observado | Consecuencia |
|---|---|---|
| DuckDuckGo HTML | Challenge anti-bot | No se pudieron usar resultados de descubrimiento. |
| Bing | Las consultas de varias palabras devolvieron resultados ajenos (por ejemplo, definiciones de “the” o chatrooms) | No se tomaron como descubrimiento válido. |
| Reddit JSON (`old.reddit.com` y `www.reddit.com/r/<sub>/search.json`) | Respuesta HTML `Blocked` (1,522 bytes) para cada consulta/subreddit probados | Ningún post de Reddit se cita como evidencia. |
| Line 6 CustomTone | Las rutas de búsqueda devolvieron la shell de CustomTone y señal de login; no expusieron resultados, `.hlx` ni valores en el HTML recuperado | No se descargó ningún `.hlx`. |
| BOSS Tone Central | El Live Set se entrega mediante la aplicación BOSS Tone Studio; la página/vídeo no exponen posiciones de controles ni `.tsl` directo | B1 queda como referencia de tipos de efecto, no como valores. |
| Neural DSP Cloud (Y2) | El enlace de preset devolvió una página shell sin metadata ni descarga legible | Preset anunciado, parámetros inaccesibles desde la URL pública recuperada. |
| Tone3000 | La búsqueda mostraba resultados NAM/IR genéricos con “the 1975”, no un patch de la banda/canción con parámetros | Descartado por ambigüedad. |
| Preset Forge gallery | La recuperación agotó el tiempo de 30 s | Sin evidencia ni descarga; no se presupone que haya un preset. |
| Gumroad/Patreon/PayPal enlazados por los vídeos | Las descripciones redirigen a packs o compras, no adjuntan presets de canción con valores | Contenido potencialmente de pago; no se cuenta como parámetro publicado. |

## Próximo paso con valor probatorio

Para producir valores de canción, la vía con mayor probabilidad es conseguir **archivos exportables**, no copiar controles de vídeos: (1) un `.hlx` de Y1/Line 6 CustomTone, (2) exportación `.qc` del enlace Y2 desde Quad Cortex Cloud autenticado, o (3) un `.tsl` de BOSS Tone Studio. Sólo entonces se pueden extraer bloques y valores, comparar dos fuentes independientes y traducirlos a la escala GP-200 sin inventar ajustes.
