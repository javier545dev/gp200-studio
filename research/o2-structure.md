# The 1975 — estructura y puntos de escucha: O2 London, 16-12-2016

**Vídeo de referencia:** [Vevo Presents: Live at The O2, London](https://www.youtube.com/watch?v=5kiY87XLahk). Ésta no es una hoja de "sonido indie" genérico: los papeles de guitarra sólo se anotan si el tab o la hoja de tonos los nombra. Un guion largo significa que no se recuperó ese dato.

## Método y límites

- Los comienzos de canción son los de `the-1975-tones.md`, sección **“Referencia elegida por el usuario”**. Por tanto el comienzo de cada tema sí es un punto del vídeo, no de Spotify.
- Intenté `https://www.youtube.com/api/timedtext?lang=en&v=5kiY87XLahk` con `curl`; la respuesta no contenía captions. No descargué vídeo ni audio. **No hay anclajes internos de captions/transcript.**
- Salvo el comienzo de cada canción, cada tiempo de las tablas es una **estimación**: suma del comienzo O2 y la duración/formato de estudio. No presupone que el arreglo live conserve compases, tempo o repeticiones. Las ventanas O2 más largas que el máster se señalan expresamente.
- `SongBPM` dio BPM, tonalidad y duración de estudio. Los tabs de Ultimate Guitar (UG) aportan etiquetas de forma y, cuando lo dicen, papel/técnica. Un tab comunitario no es una transcripción oficial: no convierto sus acordes ni sus etiquetas en hecho de producción.
- Cumplir dos fuentes independientes para BPM **no fue posible de forma uniforme**: Chordify y Tunebat devolvieron `403` al acceso directo; GetSongBPM no devolvió resultado para la consulta probada. Se conserva el segundo renglón de fuente como `not found`, en vez de inventar una corroboración. La excepción útil es **UGH!**, cuyo tab declara 99 BPM frente a 100 de SongBPM.

**Leyenda de fuentes:** `SB` = SongBPM; `UG` = Ultimate Guitar; `TS` = `research/the-1975-tones.md` (la fuente de efectos/roles ya auditada); `—` = not found. Los URL y el texto extraído están en `research/raw/structure-…`.

## Love Me

**O2:** 00:01:12–00:04:52 (ventana 3:40; SB estudio 3:42).

| Fuente | BPM | Key | Nota |
|---|---:|---|---|
| SB | 97 (también 194 double-time) | A♯/B♭ minor | valor recuperado |
| UG | not stated | not stated | tab sólo de intro; no sirve para corroborar BPM/key |

No hay desacuerdo verificable: sólo un proveedor publicó ambos valores.

| Sección | Papel de guitarra documentado | Inicio O2 | Estado | Fuente |
|---|---|---:|---|---|
| Intro | dos riffs/notas agudas; el tab dice que después se combinan | 00:01:12 | estimate | UG |
| Verse / pre / chorus | el tab dice que el riff principal ocupa “majority of the song”; reparto por sub-sección not found | 00:01:26 / 00:01:56 / 00:02:11 | estimate | UG; forma interna not found |
| Verse 2 / pre / chorus | mismo límite | 00:02:39 / 00:03:09 / 00:03:24 | estimate | UG; forma interna not found |
| Solo | solo; Micro Synth + Klon + CE-1 y reamp están documentados en la hoja de tonos, no en el tab | 00:03:52 | estimate | TS §Love Me |
| Outro | not found | 00:04:34 | estimate | — |

## UGH!

**O2:** 00:04:52–00:08:00 (ventana 3:08; SB estudio 3:00).

| Fuente | BPM | Key | Nota |
|---|---:|---|---|
| SB | 100 (200 double-time) | F minor | valor recuperado |
| UG | 99 | not stated | desacuerdo menor de 1 BPM; el tab etiqueta toda la forma |

**Desacuerdo:** 99 vs 100 BPM; no es un conflicto de half/double time.

| Sección | Papel de guitarra documentado | Inicio O2 | Estado | Fuente |
|---|---|---:|---|---|
| Intro | not stated | 00:04:52 | estimate | UG |
| Verse 1 | not stated; TS sólo atribuye el Bi-Phase a “rhythm parts”, no a este verso concreto | 00:05:00 | estimate | UG; TS §UGH! |
| Chorus 1 | not stated | 00:05:36 | estimate | UG |
| Instrumental | not stated | 00:05:58 | estimate | UG |
| Verse 2 | not stated | 00:06:04 | estimate | UG |
| Chorus 2 | not stated | 00:06:28 | estimate | UG |
| Bridge | not stated | 00:06:52 | estimate | UG |
| Chorus 3 / outro | el tab manda palm-mute/dead notes hasta el final | 00:07:16 / 00:07:40 | estimate | UG |

## Heart Out

**O2:** 00:08:00–00:12:45 (ventana 4:45; SB estudio 3:22). La ventana live supera el máster por 1:23: no hay base para trasladar con precisión las secciones internas.

| Fuente | BPM | Key | Nota |
|---|---:|---|---|
| SB | 118 (59 half-time / 236 double-time) | D major | valor recuperado |
| UG / Chordify / Tunebat | not found | not found | UG no se recuperó; Chordify/Tunebat bloqueados |

No hay segundo valor recuperado; las alternativas half/double las declara SB, no otra fuente.

| Sección | Papel de guitarra documentado | Inicio O2 | Estado | Fuente |
|---|---|---:|---|---|
| Inicio de canción | ritmo: compresión ligera + chorus fuerte + hall; no es una asignación formal de sección | 00:08:00 | anchored (song start) | TS §Heart Out |
| Intro / verse / pre / chorus / bridge / outro | estructura y posiciones internas not found; no se publican tiempos falsamente precisos sobre un arreglo live 1:23 más largo | not found | not found | — |

## Robbers

**O2:** 00:17:47–00:22:40 (ventana 4:53; SB estudio 4:15).

| Fuente | BPM | Key | Nota |
|---|---:|---|---|
| SB | 100 (200 double-time) | E major | valor recuperado |
| UG | not stated | not stated | tab de acordes/forma, sin métricas |

No hay desacuerdo verificable de BPM/key.

| Sección | Papel de guitarra documentado | Inicio O2 | Estado | Fuente |
|---|---|---:|---|---|
| Intro | acordes arpegiados/strummed: el tab no decide el picking | 00:17:47 | estimate | UG |
| Verse 1 | acordes | 00:18:11 | estimate | UG |
| Chorus 1 | acordes | 00:18:42 | estimate | UG |
| Interlude | interlude rotulado; parte exacta not stated | 00:19:08 | estimate | UG |
| Verse 2 | acordes | 00:19:16 | estimate | UG |
| Chorus 2 | acordes | 00:19:52 | estimate | UG |
| Coda/outro | el tab anota una pasada “strummed once per chord”; no confirma la producción de estudio | 00:20:32 | estimate | UG |

## She’s American

**O2:** 00:47:33–00:52:17 (ventana 4:44). No recuperé una ficha SB con este slug; no sustituyo esa ausencia por una tonalidad/BPM recordados de oído.

| Fuente | BPM | Key | Nota |
|---|---:|---|---|
| SB | not found | not found | la ruta probada devolvió 404 |
| UG | not stated | not stated | sólo tab de intro |

| Sección | Papel de guitarra documentado | Inicio O2 | Estado | Fuente |
|---|---|---:|---|---|
| Intro | riff de notas individuales con slides y hammer-ons | 00:47:33 | estimate | UG |
| Rhythm guitar (ubicación formal) | Music Man JP Signature, coils split/out-of-phase; la fuente de tonos no sitúa esta voz en una sección concreta | not found | not found | TS §She’s American |
| Verse / pre / chorus / bridge / outro | not found | not found | not found | — |

## Somebody Else

**O2:** 01:00:50–01:11:11 (ventana 10:21; SB estudio 5:48). El directo dura **4:33 más** que el máster: trasladar Verse/Chorus de estudio daría una falsa sensación de precisión.

| Fuente | BPM | Key | Nota |
|---|---:|---|---|
| SB | 101 (51 half-time / 202 double-time) | C major | valor recuperado |
| UG / Chordify / Tunebat | not found | not found | UG no se recuperó; Chordify/Tunebat bloqueados |

| Sección | Papel de guitarra documentado | Inicio O2 | Estado | Fuente |
|---|---|---:|---|---|
| Inicio de canción | no hay cadena/rol específico fiable en TS | 01:00:50 | anchored (song start) | setlist O2; TS §Somebody Else |
| Intro / verse / pre / chorus / bridge / outro | not found; se necesitan respuestas de escucha contra este vídeo antes de mapear el largo arreglo live | not found | not found | — |

## Girls

**O2:** 01:21:35–01:26:17 (ventana 4:42; SB estudio 4:15).

| Fuente | BPM | Key | Nota |
|---|---:|---|---|
| SB | 108 (54 half-time / 216 double-time) | B major | valor recuperado |
| UG | not stated | not stated | tab de forma/técnica, no de métricas |

| Sección | Papel de guitarra documentado | Inicio O2 | Estado | Fuente |
|---|---|---:|---|---|
| Intro | riff de acordes/notas con ataques `x` (mute) | 01:21:35 | estimate | UG |
| Verse 1 | golpes aislados de acorde | 01:21:52 | estimate | UG |
| Pre-chorus | acordes con ataques `x` muteados | 01:22:22 | estimate | UG |
| Chorus 1 | vuelve el riff de intro | 01:22:37 | estimate | UG |
| Verse 2 / pre / chorus 2 | golpes aislados / mutes / riff | 01:22:56 / 01:23:26 / 01:23:41 | estimate | UG |
| Bridge | golpes aislados de acorde | 01:24:00 | estimate | UG |
| Pre / chorus final / outro | mutes / riff / patrón de strumming no especificado por el tab | 01:24:25 / 01:24:40 / 01:25:08 | estimate | UG |

## Sex

**O2:** 01:26:17–01:31:30 (ventana 5:13; SB estudio 3:27). Los últimos ~1:46 de la ventana son probablemente una extensión/transition live; no se deben confundir con el metraje del outro de estudio.

| Fuente | BPM | Key | Nota |
|---|---:|---|---|
| SB | 148 (74 half-time / 296 double-time) | D major | valor recuperado |
| UG | not stated | not stated | tab de álbum, declara 448 Hz y mucho distortion en ambas guitarras |

| Sección | Papel de guitarra documentado | Inicio O2 | Estado | Fuente |
|---|---|---:|---|---|
| Intro | Guitar 1: up/down alternado; cuerdas E/A muteadas con pulgar | 01:26:17 | estimate | UG |
| Verse 1 | G1 alternado; G2 deja sonar acordes/notas; G3 riff palm-muted | 01:26:31 | estimate | UG |
| Chorus 1 | G1 strum repetido; G2 riff y tremolo-pick final | 01:26:58 | estimate | UG |
| Break | G1 strum; G2 tremolo picking; G3 entra en la tercera vuelta | 01:27:22 | estimate | UG |
| Verse 2 | G1 strum; G2/G3 entran tarde; G3 palm-muted | 01:27:35 | estimate | UG |
| Chorus / break 2 | rol equivalente según el tab; duración exacta not stated | 01:27:58 / 01:28:20 | estimate | UG |
| Outro | G1 mantiene el acorde; G2 usa tapping en el patrón de notas | 01:28:35 | estimate (final studio); live extension not mapped | UG |

## Chocolate

**O2:** 01:43:30–01:47:25 (ventana 3:55; SB estudio 3:45).

| Fuente | BPM | Key | Nota |
|---|---:|---|---|
| SB | 100 (200 double-time) | B major | valor recuperado |
| UG | not stated | not stated | divide Intro y “Verse-Chorus” |

| Sección | Papel de guitarra documentado | Inicio O2 | Estado | Fuente |
|---|---|---:|---|---|
| Intro | riff repetido; el tab ofrece tres digitaciones alternativas | 01:43:30 | estimate | UG |
| Verse / chorus | mismo patrón de riff para ambos; el tab no separa más roles | 01:43:44 / 01:44:27 | estimate | UG |
| Verse 2 / chorus 2 | mismo patrón | 01:44:52 / 01:45:34 | estimate | UG |
| Bridge / chorus final / outro | estructura formal not found en el tab recuperado; no se asigna papel | 01:45:58 / 01:46:25 / 01:46:52 | estimate | — |

## The Sound

**O2:** 01:47:25–01:52:22 (ventana 4:57; SB estudio 4:09). La ventana es 48 s mayor que el máster: los últimos puntos son especialmente débiles como guía live.

| Fuente | BPM | Key | Nota |
|---|---:|---|---|
| SB | 121 (61 half-time / 242 double-time) | C major | valor recuperado |
| UG | not stated | A minor | el tab escribe “Key: Aminor”; contradice el centro mayor de SB (relativos A minor/C major) |

**Discrepancia:** C major (SB) frente a A minor (UG); son relativos, pero no son la misma etiqueta. No se resuelve sin una fuente más autoritativa.

| Sección | Papel de guitarra documentado | Inicio O2 | Estado | Fuente |
|---|---|---:|---|---|
| Intro | no chords (`N.C.`) en el tab | 01:47:25 | estimate | UG |
| Opening chorus | acordes; técnica not stated | 01:47:42 | estimate | UG |
| Verse 1 / pre / chorus | acordes; técnica not stated | 01:48:10 / 01:48:40 / 01:49:00 | estimate | UG |
| Verse 2 / pre / extended chorus | acordes; técnica not stated | 01:49:30 / 01:50:00 / 01:50:20 | estimate | UG |
| Guitar solo | “Guitar Solo: Adam Hann”; TS confirma Whammy en el solo live, no cadena de estudio | 01:51:05 | estimate | UG; TS §The Sound |
| Final chorus/outro | acordes; posición final exacta no confirmada contra vídeo | 01:51:15 | estimate | UG |

## Preguntas de escucha que sí cierran las incertidumbres

Responder contra el vídeo, con **sí/no** o una corrección de reloj, permite convertir las estimaciones en anclas sin descargarlo:

1. **Heart Out:** ¿a qué hh:mm:ss entra por primera vez la voz de verso, y dónde entra el primer estribillo?
2. **Somebody Else:** ¿en qué hh:mm:ss empiezan el primer verso cantado y la extensión instrumental final?
3. **She’s American:** ¿el riff de intro de notas sigue debajo del primer verso, o cambia a acordes? ¿a qué hora cambia?
4. **Sex:** ¿a qué hh:mm:ss empieza el tapping del outro y hasta cuándo se extiende?
5. **The Sound:** ¿el solo de Adam entra cerca de 01:51:05 o en otro punto?

## Fuentes recuperadas y bloqueos

### Recuperadas

- SongBPM: URLs `https://songbpm.com/@the-1975/<slug>` para Love Me, UGH!, Heart Out, Robbers, Somebody Else, Girls, Sex, Chocolate, The Sound, A Change Of Heart, Paris e If I Believe You. Texto: `research/raw/structure-*-songbpm.txt`.
- Ultimate Guitar, extraído del atributo `data-content` con `html.parser`: Love Me, UGH!, Robbers, Girls, Sex, Chocolate, The Sound y She’s American. Texto: `research/raw/structure-*-ultimate-guitar.txt`.
- Tab para UGH! (`…/ugh-chords-1792395`) declara 99 BPM; es el único segundo BPM recuperado.
- Endpoint de captions de YouTube: `research/raw/structure-o2-youtube-captions.txt`; vacío. El watch page sin JS no entregó transcript útil: `research/raw/structure-o2-youtube-watch.txt`.

### Bloqueadas / no utilizables

- Chordify y Tunebat: `403` en las rutas directas probadas (Love Me); no se usaron como valores.
- Genius: challenge anti-bot; no se usó.
- DuckDuckGo: challenge anti-bot; Bing devolvió resultados no relacionados; no se usaron.
- GetSongBPM: la consulta probada para Love Me devolvió cero resultados.
- SongBPM: la ruta probada para She’s American devolvió `404`.
- Ultimate Guitar: no se recuperaron estructura/tab útiles para Heart Out y Somebody Else dentro del tiempo de investigación.

**Cobertura terminada:** 10/10 canciones principales con comienzo O2; 8/10 con un tab de estructura/rol recuperado; 1/10 (UGH!) con segundo BPM recuperado. Las tres canciones “si da tiempo” no se desarrollaron para no sustituir la precisión solicitada en las diez prioritarias con datos genéricos.
