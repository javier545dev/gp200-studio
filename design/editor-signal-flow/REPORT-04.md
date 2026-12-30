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
- Bloques, efectos, valores y cambios de las escenas A-D salen de `presets/songs/the-1975.json`. Rangos, tipos y nombres de modelos salen de `tools/data/effects.json`.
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

---

# Tercera pasada (BRIEF-04c): biblioteca de presets a toda la altura y plegable

Archivos tocados: `04-signal-flow-pro.html` y este informe. Las secciones anteriores no se reescribieron; donde esta pasada las contradice, vale lo que dice aquí (anchos del inspector, botón "Presets" de la cabecera, umbral del panel emergente, número de filas visibles).

## Resultado en una frase

La lista de presets deja de estar debajo de la ruta de la señal y pasa a ser una columna propia, desde la cabecera hasta la barra de estado, junto a la barra de iconos; se oculta y se muestra con un botón, y al ocultarla la ruta, el inspector y los paneles de escenas ocupan todo el ancho.

## Cómo se resolvió cada punto

| Pedido | Solución en el artboard |
| --- | --- |
| 1. Columna a toda la altura | La biblioteca (pestañas "En la GP-200 / En este Mac", Respaldo, búsqueda, bancos, menús) es ahora la segunda columna de la ventana: 288 px, de la cabecera a la barra de estado. A 1440x900 se ven 16 slots y 7 cabeceras de banco (antes, unos 8 slots en serie y 5 en cadena doble). Escenas, ruta, inspector y tabla de escenas quedan a su derecha. |
| 2. Botón para ocultar y mostrar | Botón "Presets" en la cabecera, justo antes del slot y el nombre del preset, con icono de panel lateral. Además, un tirador "«" en la cabecera de la propia biblioteca. Los dos son `<button>`, con `aria-controls="lib"` y `aria-expanded`; el de la cabecera se llama "Lista de presets" y su `title` alterna entre "Ocultar…" y "Mostrar…". Estado visible: mostrada = botón resaltado y panel del icono relleno; oculta = botón apagado e icono en contorno. |
| 2. Al ocultar, el resto se ensancha | A 1440 px el editor pasa de 1080 a 1368 px: los bloques de la ruta crecen de unos 81 a 112 px, el inspector de 744 a 976 px y la tabla de escenas de 336 a 392 px. Para que el inspector ancho no quede medio vacío, las tarjetas de parámetros se reparten el ancho (hasta 200 px cada una) y las perillas crecen de 80 a 104 px (de 50 a 60 px en cadena doble). La estructura del inspector no cambia, así nada salta de sitio al plegar. |
| 2. Se conserva el desplazamiento | La biblioteca se oculta con `visibility`, no con `display`: sale del orden de tabulación y del árbol de accesibilidad, pero conserva la posición de la lista. Comprobado: se desplaza, se oculta, se muestra y sigue en el mismo punto. |
| 2. Movimiento reducido | La columna se abre y se cierra en 220 ms; con `prefers-reduced-motion` el cambio es inmediato (la regla que ya existía anula todas las transiciones). La animación solo se activa tras el primer clic, para que la primera pintura no empiece a medio camino. |
| 3. A 1080x760 empieza oculta y se abre encima | Por debajo de 1384 px de ancho la biblioteca no ocupa columna: empieza oculta y el mismo botón la abre encima del contenido (300 px, con sombra), de la cabecera a la barra de estado. Se cierra con Escape, con el botón y con el tirador "«". El foco vuelve al botón de la cabecera. |
| 4. Estados de la franja | Conexión, Sin guardar, Escena en edición y Serie/Doble funcionan igual con la biblioteca mostrada u oculta. Los seis estados de "Presets" (Menú, Renombrar, Arrastrar, Selección, Confirmación, Respaldo) abren la biblioteca si estaba oculta, porque lo que enseñan está dentro de ella. |
| Estado para el render | `#library=hidden` (o `#library=shown`) en la URL, leído por el mismo analizador de enlaces que ya usaban las comprobaciones. |

## Decisiones y por qué

- **Botón en la cabecera y tirador en el panel.** El de la cabecera siempre está a la vista, también con la biblioteca oculta; el tirador queda donde uno mira cuando quiere quitarla de en medio. Mismo patrón que la barra lateral de Finder o Notas.
- **La biblioteca no se encoge: se desliza.** Mantiene su ancho y sale de debajo de la barra de iconos mientras su columna se abre, así las filas no se recolocan durante la animación.
- **El tamaño del contenido depende del ancho real del editor, no del de la ventana.** Con la biblioteca acoplada a 1440 px el editor mide 1080 px, casi lo mismo que en la ventana de 1080 px, así que usa esas mismas medidas compactas (ya probadas) con la altura cómoda de 900 px. Las reglas que antes vivían en una *media query* de 1240 px ahora dependen de una clase (`compact`) que el script pone según el ancho medido; una segunda clase (`wide`) activa las tarjetas anchas cuando el editor pasa de 1344 px.
- **Umbral del panel emergente: 1384 px, no 1240.** Con la biblioteca acoplada, por debajo de 1384 px al editor le quedarían menos de 1024 px y el inspector no cabría. Entre 1241 y 1383 px la biblioteca también se abre encima.
- **Escape solo cierra la biblioteca cuando está encima del contenido.** Acoplada no tapa nada, y Escape ya tiene otros usos. Orden: primero cierra el menú o cancela "elige destino"; un diálogo o un renombrado abiertos se cierran ellos y la biblioteca sigue; con texto en el buscador, Escape lo borra antes.
- **Al cambiar el tamaño de la ventana:** si baja de 1384 px, la biblioteca se oculta; si vuelve a crecer, recupera el estado que tenía acoplada.
- **Los cables se redibujan mientras cambia el ancho**, con un `ResizeObserver` sobre la ruta.

## Cambios en lo que ya había

- **Botón "Presets" de la cabecera:** antes solo existía bajo 1240 px, a la derecha. Ahora es el botón único de todos los tamaños, a la izquierda; a 1080 px muestra solo el icono para que la cabecera quepa con "Cambios sin guardar" y "GP-200 conectada · en vivo" a la vez.
- **Barra de escenas con la biblioteca acoplada (1440 px):** solo la escena activa muestra su nombre, igual que a 1080 px, para dejar sitio al resumen de cambios. Los botones de escena llevan ahora `aria-label` y `title` con el nombre, que antes se perdía para el lector de pantalla al ocultarse el texto.
- **Nota "Carga de DSP":** con la biblioteca acoplada pasa a la barra de estado; con la biblioteca oculta vuelve junto a los niveles.
- **Ayuda de arrastre en cadena doble:** se ocultaba para ganar filas; con la columna a toda la altura ya no hace falta y se muestra siempre.
- **Dos recortes corregidos al revisar los renders:** el panel de escenas desbordaba 7 px a 1440x900 con la biblioteca acoplada (filas de 26 a 25 px en ese caso); "Threshold 15" se cortaba bajo el bloque NR a 1080 px en cadena doble (ya ocurría en la pasada anterior).

## Comprobaciones realizadas

- **Sintaxis:** `node` con `new Function(...)` sobre el script en línea, sin errores. Cero URL externas.
- **Renders pedidos**, abiertos y revisados tras el último cambio: `/tmp/gp200-shots/04c.png` (1440x900, mostrada), `04c-hidden.png` (1440x900, oculta) y `04c-small.png` (1080x760, oculta por defecto). También se revisaron recortes al doble de escala de la cabecera y de la ruta.
- **Renders adicionales revisados:** `04c-small-open` (panel abierto a 1080), `04c-dual` y `04c-hidden-dual` (cadena doble en vivo, escena B), `04c-demomenu`, `04c-mac` (En este Mac, escena en edición), `04c-small-dual`, `04c-small-open-demo` (arrastre a 1080) y `04c-1300-open`.
- **Maquetación automática:** 42 estados, con la biblioteca mostrada y oculta, en 5 tamaños de ventana (1440x900, 1080x760, 1440x760, 1300x800 y 1728x1000): 420 combinaciones, 0 incidencias. A las comprobaciones de la pasada anterior se añadieron: biblioteca a toda la altura y pegada a la barra de iconos, editor ocupando el ancho libre, `aria-expanded` acorde al estado, parámetros en una sola fila, nombres y lecturas de los bloques sin recortar, cabecera sin solapes y cables unidos a los conectores. Esta matriz se ejecuta sin transiciones.
- **Interacción en tiempo real** (protocolo de depuración de Chromium, con teclas reales y transiciones reales): 131 comprobaciones, todas correctas. Cubre a 1440x900: Intro y Espacio sobre el botón, ancho intermedio durante la animación, foco, biblioteca no enfocable cuando está oculta, posición de la lista conservada, tirador "«", los 4 estados y los 6 ejemplos de la franja con la biblioteca oculta y mostrada, y el cruce de tamaño de ventana; lo mismo con `prefers-reduced-motion` (duraciones a 0 y ancho final inmediato); y a 1080x760: empieza oculta, se abre encima sin mover el contenido, Escape, orden de Escape con menú, buscador, diálogo y renombrado, y la franja en los dos estados.
- **Regresión de la gestión de presets:** las 79 comprobaciones de la pasada anterior, sin modificar, siguen correctas a 1440x900 y a 1080x760 con la biblioteca abierta. Con la biblioteca oculta fallan 3 de ellas, las que piden poner el foco dentro de la lista: es lo esperado, porque oculta no se puede enfocar.

Fallos que aparecieron en los primeros renders y se corrigieron: una primera versión del inspector ancho en dos columnas dejaba huecos de casi 100 px entre secciones y cortaba "BASE ON" (se descartó por las tarjetas anchas); "High Cut 20001" se cortaba bajo el bloque CAB con la biblioteca acoplada; y los dos recortes citados arriba.

## Supuestos y pendientes

- **`design.json` no se tocó** (fuera de los archivos permitidos). Si la descripción de la entrada 04 menciona dónde está la biblioteca, habría que revisarla.
- **Nombres de escena a 1440 px con la biblioteca acoplada:** solo se ve el de la escena activa; el resto queda en el `title`. Con la biblioteca oculta se ven todos.
- **"En este Mac" con pocos archivos:** la lista de ejemplo tiene 7 elementos y deja vacía la parte baja de la columna. No se añadió nada para rellenarla porque sería inventar funciones.
- **Sin clic fuera para cerrar** el panel emergente: se cierra con Escape, con el botón o con el tirador, que es lo pedido. Tampoco hay atajo de teclado para plegar (en macOS lo habitual es ⌥⌘S) ni se recuerda el estado entre sesiones.
- **Cambio de tamaños a mitad de la animación:** al cruzar los umbrales de ancho, las medidas compactas o anchas se aplican de golpe mientras la columna aún se mueve. Dura 220 ms y no se ve con movimiento reducido.
- **Franja de estados entre 1241 y 1383 px:** el último botón se corta por la derecha. Ya ocurría antes y no forma parte de la app.
- **Sin probar:** lector de pantalla, ratón real y navegadores distintos de Chromium.
- **Herramientas no disponibles en esta sesión:** el lienzo `gentle_design`, los subagentes (no hubo verificación independiente) y la revisión `gentle_review`. Todo se hizo y se comprobó en línea. No se creó ningún commit.
- **Archivos temporales** de las comprobaciones: `/tmp/gp200-shots/04c-*` (renders, `04c-check.sh`, `04c-layout.js`, `04c-toggle.js`).

## Cuarta pasada (BRIEF-04d) — cerrada por el orquestador

Fable llegó al límite de 40 minutos durante su ronda final de verificación y no escribió esta sección. La escribió el orquestador después de revisar el archivo resultante.

- Hecho: zoom de la ruta de la señal (− / + / Ajustar, porcentaje visible, 60–150 %); a 60 % la cadena doble completa entra y los bloques se simplifican. Arrastre de bloques con indicador de inserción, zonas por grupo y rama, SEND/RETURN arrastrables, rechazo de movimientos inválidos y alternativa por teclado anunciada con `aria-live` (ver el estado «Arrastrando bloque»). Divisor entre la ruta y el inspector. Selector de modelo como desplegable, «En cada escena» como tira de pastillas, y la tabla de escenas y el enrutamiento como pestañas de un solo panel. La altura de la ruta se adapta: la cadena en serie usa menos alto y la cadena doble muestra común, rama A, rama B y la mezcla A/B completas.
- Verificado por el orquestador con capturas propias (chrome-headless-shell): cadena en serie a 1440×900, cadena doble a 1440×900 y a 1080×760, y zoom al 60 %. Las cuatro se ven sin encimados ni recortes, y el script no tiene errores de sintaxis.
- Pendiente: en la cadena en serie a 1440×900 las perillas siguen siendo grandes (unos 80 px) y queda espacio vacío encima de ellas. El brief pedía unos 52-60 px en una sola fila. El estado de arrastre no lo volvió a renderizar el orquestador; solo existe la captura de Fable en /tmp/gp200-shots/04d-drag.png.
