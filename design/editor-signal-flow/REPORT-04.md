# Informe del artboard 04: editor consolidado de la ruta de la señal

Archivo: `04-signal-flow-pro.html` (1440x900, usable a 1080x760). Entrada añadida en `design.json`; las entradas 01-03 y sus archivos no se tocaron.

## Resultado en una frase

La cadena ocupa todo el ancho de la ventana y es la protagonista: la señal entra por la izquierda, pasa por los 11 bloques con cables reales y sale por la derecha; al elegir una escena, la propia cadena marca en ámbar qué se enciende, qué se apaga y qué valor cambia.

## Decisiones de diseño y por qué

| Decisión | Motivo |
| --- | --- |
| Tema oscuro | Es el tema de la app actual, se usa con poca luz (ensayo, escenario) y los colores de categoría y los LED se leen mejor sobre fondo oscuro. No se diseñó variante clara. |
| Un solo acento (ámbar) con un único significado: "difiere de lo guardado" | El ámbar marca la escena elegida, lo que la escena cambia, los cambios sin guardar y la acción principal. La selección de bloque usa un aro blanco, no ámbar, para no confundir "seleccionado" con "cambiado por la escena". El verde se reserva para "en vivo". |
| Cables en un único color neutro | Las ramas A y B se distinguen por etiqueta y posición, no por color. Así los colores quedan solo para las categorías de bloque y el acento; en 01 el turquesa de la rama A competía con el acento y con EQ. |
| La cadena a todo el ancho; la biblioteca baja a la esquina inferior izquierda | Con la biblioteca como columna lateral, el ejemplo de cadena doble dejaba bloques de unos 56 px (calculado, no renderizado). A todo el ancho quedan de 103 px en serie y 86 px en cadena doble a 1440 px. |
| Dos juegos de tamaños por CSS (serie holgado, cadena doble compacto) | La cadena en serie necesita una sola fila y la doble necesita dos ramas más el loop. Cada modo usa su altura y el panel inferior ocupa el resto, sin zonas muertas. |
| Cada bloque tiene un "canal" para el cable | El cable entra y sale por el mismo punto en todos los bloques. Si el bloque está apagado, una línea punteada lo atraviesa: se ve que la señal pasa sin cambios. |
| Debajo de cada bloque, sus valores principales | En BASE se ve el preset completo de un vistazo. Con una escena, esas mismas líneas muestran `antes→ahora` en ámbar. |
| Los cables se dibujan con SVG calculado desde la posición real de cada bloque | No hay coordenadas fijas: el trazado se recalcula al cambiar de estado o de tamaño, y por eso no se descuadra a 1080 px. |
| Franja "Estados del prototipo" separada y rayada | Queda claro que es del artboard y no de la app. |

## Qué se tomó de 01-03

- **De 01:** flujo horizontal de ENTRADA a SALIDA con cables, bloques tipo pedal con franja de color por categoría y LED, bloque punteado cuando está apagado, biblioteca agrupada por banco.
- **De 02:** tabla "Qué cambia cada escena" (BASE frente a A-D con celdas resaltadas), chips de modelo, Bright como interruptor, caja explícita "Mezcla A/B" entre las ramas y la salida.
- **De 03:** el loop de efectos como desvío real (SEND sube a "Pedales externos" y RETURN baja), y el panel de enrutamiento.

## Cómo se resolvió cada una de las 8 correcciones

1. **Solapamientos de 01.** Las etiquetas de rama viven dentro de la caja de su rama; SEND/RETURN tienen su propio hueco entre NR y CAB; la caja de mezcla es un nodo al que llegan y del que salen los cables; los nombres admiten dos líneas equilibradas ("Guitar / EQ 1") y el guion no parte palabras ("G-Chorus").
2. **Recorte de SALIDA y cables rotos de 03.** El ancho de los bloques se calcula con el ancho disponible, así que la salida siempre cabe. El loop son dos verticales con esquina redondeada que salen de NR y entran en CAB.
3. **Zonas vacías.** La cadena usa todo el ancho; el panel inferior reparte biblioteca, inspector y tabla más enrutamiento. El inspector añade "Este bloque en cada escena" y distribuye sus secciones en la altura disponible.
4. **Tipos de control.** Se usa el tipo del catálogo: `knob` es perilla, `switch` es interruptor (Bright, Sync, Trail), `combox` es selector. El modo del loop es un control segmentado Serie/Paralelo.
5. **Escenas conectadas con la cadena.** Al elegir una escena: el bloque afectado lleva borde ámbar y la letra de la escena, debajo aparece `15→8` o "Se apaga", la barra de escenas resume los cambios, el inspector muestra el valor de la escena con "base 15" y una marca de la posición base en la perilla, y la tabla resalta la columna. BASE muestra el preset guardado sin marcas.
6. **Estados.** La franja superior alterna: desconectada (por defecto), conectada en vivo, cambios sin guardar, escena en edición con captura pendiente, y cadena doble OFF/ejemplo. Son combinables entre sí.
7. **Puntos de entrada.** Barra lateral con Editor, NAM, IR, SnapTone, FX Lab, Footswitch, Batería, Ajustes y Perfil. El botón "Preset con IA" sigue en la cabecera.
8. **Explicación para quien no es técnico.** Una leyenda de una línea bajo la cadena: orden de izquierda a derecha, punteado es apagado, ámbar es lo que cambia la escena y, en cadena doble, que las ramas suenan a la vez y BLEND las mezcla.

## Contenido y fidelidad a los datos

- La vista por defecto es el enrutamiento real de 75 Chocolate: cadena en serie, cadena doble OFF, sin loop.
- El ejemplo con cadena doble (A = MOD, B = DLY + RVB, BLEND 50, pan −30/+30, loop en serie entre NR y CAB) lleva la etiqueta "Ejemplo de cadena doble" y la nota "No es el dato de la canción".
- Bloques, efectos, valores y cambios de las escenas A-D salen de `songs/the-1975.json`. Rangos, tipos y nombres de modelos salen de `tools/data/effects.json`.
- No hay medidores de DSP ni de nivel, ni afinador.

Cuatro cosas que conviene saber, porque no vienen tal cual de los datos:

- **Nombres de escena traducidos.** El JSON trae las etiquetas en inglés ("Dry rhythm: MOD off, DLY Mix 8."). Se muestra el nombre en español, como hacía 01, y la descripción se genera desde `changes`.
- **Valores por defecto.** Los parámetros que la canción no define (por ejemplo Sync, Trail o todo V-Wah) muestran el valor por defecto del catálogo.
- **Bancos y posiciones.** "01-A", "Banco 01" y similares son ilustrativos, heredados de 01; el JSON no trae posiciones.
- **Cambio pendiente de ejemplo.** El estado "Escena en edición" siembra un cambio de muestra (RVB Mix a 12) para poder enseñar la captura pendiente.

## Comprobaciones realizadas

- **Sintaxis:** `node -e` con `new Function(...)` sobre el script en línea, sin errores. El archivo no tiene URL externas, ni `src`, `href`, `url()` o `@import`.
- **Renders con `chrome-headless-shell`:** `/tmp/gp200-shots/04.png` (1440x900) y `/tmp/gp200-shots/04-small.png` (1080x760), abiertos y revisados tras el último cambio.
- **Renders de otros estados**, mediante un enlace con `#` que fija el estado inicial: `04-sceneA.png`, `04-dual.png`, `04-dual-par.png`, `04-dual-small.png`, `04-dual-small-B.png` y `04-small-lib.png`.
- **Comprobación automática de maquetación:** 11 estados por 2 tamaños (22 combinaciones) sobre una copia temporal, `/tmp/gp200-shots/04-check.html`. Busca texto recortado, paneles con desbordamiento vertical, elementos fuera de la ventana y solapamientos entre bloques, etiquetas, caja de mezcla y loop. A 1440x900 no queda ninguna incidencia. A 1080x760 no hay solapamientos ni desbordamientos; quedan solo los recortes con puntos suspensivos descritos abajo.
- **Prueba de interacción:** 19 comprobaciones en `/tmp/gp200-shots/04-interact.html`, todas correctas. Cubre elegir escena, seleccionar bloque, editar una perilla con el teclado manteniendo el foco, capturar y descartar, guardar, conexión, cadena doble, loop en paralelo, BLEND, fase, Bright como interruptor, encendido y que todos los botones tengan nombre accesible.
- **Contraste:** calculado para 15 pares de color de la paleta. El único que fallaba (número de posición sobre el bloque seleccionado, 3,99:1) se corrigió; el resto está entre 4,74:1 y 17:1.

Los primeros renders tuvieron fallos que se corrigieron antes de dar el artboard por bueno: contenido de los bloques centrado en vertical y atravesado por la línea punteada, nombres partidos a 1080 px, leyenda en dos líneas, panel de enrutamiento recortado, etiqueta "Entrada" encima de la barra lateral y lecturas bajo los bloques que se pegaban a las del vecino.

## Lo que no se pudo resolver o queda pendiente

- **Recortes a 1080 px en el ejemplo de cadena doble.** Los bloques miden 63 px. Un nombre largo como "Threshold" se corta con puntos suspensivos en la lectura bajo el bloque. Cuando un parámetro cambiado no cabe ("Feedback 15→25"), el bloque muestra nombre y valor de escena sin el valor base; el base sigue en la barra de escenas, en el inspector y en la tabla. Con tres cambios, la barra de escenas enseña dos y un "+1".
- **Hueco sobre el tramo común en cadena doble.** A la izquierda del loop queda espacio libre porque el tramo común se centra entre las dos ramas. Es consecuencia de la bifurcación.
- **Controles sin comportamiento.** Los chips de modelo, la lista de presets, el buscador, las entradas de la barra lateral, "Preset con IA" y el botón EN son puntos de entrada, no están diseñados en detalle. El inglés no está traducido.
- **Selector `combox` sin ver.** Ningún efecto de este preset tiene parámetros de ese tipo, así que ese control está programado pero no aparece en ningún render.
- **Sin probar:** lector de pantalla, arrastre de perillas con el ratón (solo se probó el teclado) y navegadores distintos de Chromium.
- **Lienzo de diseño no abierto.** La herramienta `gentle_design` no está disponible en esta sesión; tampoco había subagentes, así que todo el trabajo se hizo en línea.
- **Documento de la feature no actualizado.** `design.json` apunta a `editor-macos/odd/tasks/macos-port.md`; no se añadió la entrada en su registro porque está fuera de esta carpeta.

---

# Segunda pasada (BRIEF-04b): gestión de presets y medidores de nivel

Archivos tocados: `04-signal-flow-pro.html`, la entrada 04 de `design.json` (cambió el *tradeoff*) y este informe. Las secciones anteriores no se reescribieron; donde esta pasada las contradice, vale lo que dice aquí (por ejemplo, "no hay medidores de nivel" ya no es cierto).

## Resultado en una frase

La biblioteca deja de ser una lista y pasa a ser el gestor de presets: separa lo que está **en la GP-200** (los 256 slots, con los vacíos) de lo que está **en este Mac**, y desde ahí se reordena, renombra, duplica, mueve, borra, exporta y respalda sin abrir ventanas nuevas. ENTRADA y SALIDA llevan un medidor de nivel L/R alimentado por el audio USB del pedal.

## 1. Gestión de presets

### Cómo se resolvió cada punto pedido

| Pedido | Solución en el artboard |
| --- | --- |
| Dos orígenes, que se distingan | Dos pestañas con icono, "En la GP-200" y "En este Mac". Debajo, una nota de estado propia de cada origen (última lectura y conexión, o "N en este Mac"). En la GP-200 la lista va por banco, 64 bancos de A a D, con los slots vacíos como "vacío"; los bancos vacíos salen plegados. En el Mac hay dos grupos: "Archivos .prst" y "Borradores de IA". |
| Reordenar arrastrando (= intercambiar) | Se arrastra un preset sobre otro slot. El destino se marca con borde punteado blanco y la etiqueta "⇄ Intercambiar"; el origen se atenúa. Soltar intercambia los dos slots. |
| Alternativa de teclado | ⌥↑ y ⌥↓ sobre una fila intercambian con el slot vecino y el foco sigue al preset. Las mismas acciones están en el menú: "Subir una posición" y "Bajar una posición". |
| Menú contextual por preset | Botón "⋯" en cada fila y clic derecho: Renombrar, Duplicar en…, Mover a…, Intercambiar con…, Subir, Bajar, Exportar .prst, Eliminar (vaciar slot). En un slot vacío: "Importar .prst aquí…". |
| Menú del banco | "⋯" en la cabecera del banco: Copiar banco a…, Mover banco a…. |
| Elegir destino sin ventana nueva | "Duplicar en…", "Mover a…", "Intercambiar con…" y las acciones de banco ponen la propia lista en modo "elige destino": un aviso arriba dice qué se está haciendo, con "Cancelar", y cada fila muestra "→ aquí". |
| Renombrar en línea | El nombre se vuelve un campo con contador "10/16", botones ✓ y ✕, ↵ guarda y Esc cancela. Solo acepta ASCII imprimible: si se escribe una tilde, una ñ o un emoji, se descarta y lo avisa. |
| Selección múltiple | Botón "Seleccionar" (casillas), o ⇧ clic y ⌘ clic. Barra inferior: en el Mac, "Enviar a slots consecutivos…" y "Exportar…"; en la GP-200, "Exportar .prst". Al enviar varios se elige el primer slot y cada fila enseña el rango que ocuparía ("→ 02-A a 02-C"). |
| Confirmación de operaciones destructivas | Diálogo modal para Eliminar, Mover (siempre), Duplicar o Enviar sobre un slot ocupado, Mover banco, Copiar banco sobre un banco con presets y Restaurar. Dice qué se pierde, que antes se guarda un respaldo automático y dónde se restaura: "Presets › Respaldo › Restaurar un respaldo". El foco inicial está en "Cancelar". Ejemplo en la franja: "Confirmación". |
| Entrada "Respaldo" | Botón "Respaldo" en la cabecera de la biblioteca: "Respaldar los 256 presets ahora" y la lista de respaldos (completos y automáticos) con "Restaurar…" en cada uno. |
| Estado desconectado | "En la GP-200" muestra la última lectura con "sin conexión" y explica que hay que conectar. Las filas no se pueden arrastrar y las acciones del pedal aparecen deshabilitadas con el motivo dentro del propio menú. "En este Mac" sigue funcionando: renombrar, duplicar y eliminar. |

### Decisiones y por qué

- **Intercambiar no pide confirmación; mover sí.** Al intercambiar no se pierde nada. Mover vacía el origen y puede pisar el destino. Duplicar y enviar solo preguntan si el destino está ocupado.
- **Blanco, no ámbar, para arrastrar, elegir destino y seleccionar.** El ámbar sigue significando solo "difiere de lo guardado". Se añade un rojo (`#ff7b72`) exclusivo para acciones destructivas.
- **Las acciones deshabilitadas se pueden enfocar** (`aria-disabled`) para que quien navega con teclado o lector llegue a la explicación.
- **El menú se abre al lado de la fila**, sobre el inspector, para no tapar la lista.
- **La biblioteca crece de 232 a 288 px** (300 px como panel emergente bajo 1240 px). El inspector baja de 744 a 688 px a 1440 px.
- **Después de cada escritura** aparece una línea de estado al pie de la biblioteca ("01-C y 02-B intercambiados. Respaldo automático guardado.").
- **El preset abierto sigue a su slot**: si se mueve o se intercambia, el chip de la cabecera cambia; si su slot se vacía o se pisa, pasa a "sin slot" con cambios sin guardar.

## 2. Medidores

- **Función nueva: medidor de nivel de entrada y salida (L/R).** No existía en el editor. Va junto a los conectores ENTRADA y SALIDA, con el pico en dB encima. Se alimenta del audio USB de la GP-200 (CoreAudio en macOS), aparte del protocolo MIDI.
- **Estado "sin audio USB":** barras vacías con borde punteado, "—" en lugar del valor, y el texto "Niveles E/S: sin audio USB" en la cabecera de la ruta. Con el pedal conectado pasa a "Niveles E/S: audio USB de la GP-200" y las barras van en verde, el mismo verde de "en vivo".
- **No hay medidor de DSP.** Solo la nota "Carga de DSP: en la pantalla de la GP-200", junto a los niveles a 1440 px en serie; en cadena doble y a 1080 px pasa a la barra de estado para no recortar nada.

## Cambios en lo que ya había

- **Franja de estados:** grupo nuevo "Presets" (Menú, Renombrar, Arrastrar, Selección, Confirmación, Respaldo). Para que quepa se acortaron etiquetas ("Sin guardar", "Serie (dato real)") y el aviso "no es la app" pasó al título de la franja.
- **Cabeceras de banco:** ya no llevan el artista ("Banco 01 · The 1975"), porque el pedal no tiene nombres de banco; muestran el uso ("4 de 4", "vacío").
- **"Este bloque en cada escena":** en cadena doble la columna BASE es algo más estrecha para que "Mix 25 · Feedback 25" quepa con el inspector más angosto. De paso dejó de cortarse a 1080 px, donde ya se cortaba.
- **Nota del ejemplo de cadena doble:** a 1080 px se acorta a "No es el dato de la canción." para dejar sitio al estado de los niveles.

## Comprobaciones realizadas

- **Sintaxis:** `node -e` con `new Function(...)` sobre el script en línea, sin errores. Cero URL externas, `src`, `href`, `url()` o `@import`.
- **Renders pedidos**, abiertos y revisados tras el último cambio: `/tmp/gp200-shots/04b.png` (1440x900) y `/tmp/gp200-shots/04b-small.png` (1080x760).
- **Renders de los demás estados** (enlace con `#`): `04b-live`, `04b-demomenu`, `04b-demorename`, `04b-demodrag`, `04b-demomulti`, `04b-democonfirm`, `04b-demobackup`, `04b-srcmaclive`, `04b-duallivesceneB`, `04b-small-lib` y `04b-small-dual`. Los modos "elige destino", selección en la GP-200 y mensaje de estado se revisaron en recortes temporales que no se conservaron. Tras los dos últimos ajustes de CSS se volvieron a generar todos, pero solo se reabrieron los dos pedidos; el resto lo cubre la comprobación automática.
- **Maquetación automática:** 38 estados por 2 tamaños (76 combinaciones) sobre la copia temporal `/tmp/gp200-shots/04b-check.html`. Busca desbordes, texto recortado, elementos fuera de la ventana, solapes de los medidores con bloques y etiquetas, solapes dentro de la biblioteca, menús que tapen su fila y controles sin nombre accesible. Resultado final: 0 incidencias.
- **Interacción:** 79 comprobaciones en `/tmp/gp200-shots/04b-interact.html`, todas correctas a 1440x900 y a 1080x760 (con la biblioteca abierta). Cubre el estado desconectado, renombrar con filtro ASCII y tope de 16, ⌥↑/⌥↓, intercambiar, mover, duplicar, vaciar, tecla Supr, copiar y mover banco, arrastrar y soltar, exportar, selección múltiple, envío a slots consecutivos, respaldo y restauración, búsqueda, los seis estados de la franja y que escenas, selección de bloque y cadena doble siguen funcionando.
- **Contraste:** 12 pares nuevos calculados, entre 5,00:1 y 17,2:1.

Fallos que aparecieron en los primeros renders y se corrigieron: la clase del botón "⋯" chocaba con la del chip "Ver los 22…" y lo deformaba; el menú se abría encima de la lista; la nota de lectura, la ayuda de renombrar y el título de "Mover banco" partían en dos líneas; "Mix 25 · Feedback 25" se cortaba en cadena doble.

## Supuestos y pendientes

- **Exportar sin conexión.** Se dejó deshabilitado. Si la última lectura guarda los presets completos, podría quedar activo; hay que confirmarlo con el motor.
- **Dónde vive el respaldo.** El diálogo indica la ruta dentro de la app. No se encontró en el repositorio la carpeta en disco ni si el respaldo automático guarda los 256 presets o solo los slots afectados; el texto es neutro en ese punto.
- **Audio USB.** Falta verificar qué canales entrega la GP-200 (señal directa y procesada) y cuáles corresponden a "entrada" y "salida". macOS pide permiso de micrófono para leer audio de entrada: "sin audio USB" debería cubrir también ese caso. En el prototipo los medidores se activan con el mismo interruptor de conexión y los valores son de muestra.
- **Arrastre.** Probado con eventos sintéticos, no con ratón real. Arrastrar sobre un banco plegado no lo despliega (hay que abrirlo antes o usar "Mover a…") y no hay desplazamiento automático de la lista.
- **Renombrar** no se confirma al perder el foco; el campo queda abierto hasta ↵, ✓, Esc o ✕.
- **Sin comportamiento real:** elegir un preset de la lista no lo carga (el prototipo solo tiene los datos de 75 Chocolate); "Importar .prst aquí…" y "Exportar…" en el Mac solo muestran un mensaje, porque abren paneles de archivo de macOS.
- **Pocas filas en cadena doble:** a 1440x900 se ven unos 8 slots en serie y unos 5 con cadena doble. Para llegar a un banco lejano está el buscador, que acepta nombre o slot ("31-").
- **Datos ilustrativos:** posiciones, nombres de archivos locales, borradores de IA, fechas y respaldos de ejemplo.
- **Sin probar:** lector de pantalla y navegadores distintos de Chromium.
- **Herramientas no disponibles en esta sesión:** el lienzo `gentle_design`, los subagentes y la revisión `gentle_review`. Todo se hizo en línea y no se ejecutó ninguna revisión externa. El registro de `editor-macos/odd/tasks/macos-port.md` no se actualizó porque está fuera de los archivos permitidos.
