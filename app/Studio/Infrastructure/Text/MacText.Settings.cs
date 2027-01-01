namespace Gp200.Replica;

internal static partial class MacText
{
    // Settings area (Studio/UI/Areas/Settings), including the shared area controls and write guard.
    static readonly Dictionary<string, string> CatalogSettings = new()
    {
        ["GP-200 · Ajustes"] = "GP-200 · Settings",
        ["Ajustes"] = "Settings",
        // Ajustes -> App -> Imágenes (odd/tasks/studio-effect-artwork.md S2)
        ["Imágenes"] = "Images",
        ["Carpeta de imágenes propia"] = "Own images folder",
        ["Sin carpeta propia: se usan las imágenes de la app."] = "No own folder: the app's images are used.",
        ["La carpeta no se encuentra: se usan las imágenes de la app."] = "The folder cannot be found: the app's images are used.",
        ["Carpeta elegida: sus imágenes se usan antes que las de la app."] = "Folder chosen: its images are used before the app's.",
        ["Carpeta elegida, pero no se pudo guardar en las preferencias: vale hasta cerrar la app."] = "Folder chosen, but it could not be saved in the preferences: it applies until the app closes.",
        ["Carpeta quitada: se usan las imágenes de la app."] = "Folder removed: the app's images are used.",
        ["Carpeta quitada, pero no se pudo guardar en las preferencias."] = "Folder removed, but it could not be saved in the preferences.",
        ["Las imágenes de esa carpeta se usan antes que las de la app, como fondo de cada bloque, del inspector y del selector de efectos. Usa los mismos nombres: effects_bg/<TIPO>/<Modelo>.png, y effects_bg/NAM/NAM_<Modelo>.png para NAM."] =
            "Images in that folder are used before the app's, as the background of each block, the inspector and the effect picker. Use the same names: effects_bg/<TYPE>/<Model>.png, and effects_bg/NAM/NAM_<Model>.png for NAM.",
        ["La carpeta solo se guarda como ruta en las preferencias: no se copia nada. Si no existe o una imagen no se puede leer, se usa la imagen de la app o el color del bloque."] =
            "The folder is only saved as a path in the preferences: nothing is copied. If it does not exist or an image cannot be read, the app's image or the block colour is used.",
        ["Leer GP-200"] = "Read GP-200",
        ["Ajustes globales de la GP-200. Cada cambio se confirma y se verifica."] = "Global settings of the GP-200. Every change is confirmed and verified.",
        ["Ajustes no leídos"] = "Settings not read",
        ["Lee la GP-200 para ver y cambiar este grupo."] = "Read the GP-200 to see and change this group.",
        ["Conecta la GP-200 por USB para ver y cambiar este grupo."] = "Connect the GP-200 over USB to see and change this group.",
        ["Conectada"] = "Connected",
        ["No conectada"] = "Not connected",
        ["Ajustes leídos de GP-200."] = "Settings read from GP-200.",
        ["Estado leído; cada cambio pide confirmación antes de enviarse."] = "State read; every change asks for confirmation before it is sent.",
        ["Pulsa Leer GP-200 para cargar los ajustes actuales."] = "Press Read GP-200 to load the current settings.",
        ["Comunicando con GP-200…"] = "Communicating with GP-200…",
        ["Espera a que termine la lectura o verificación en curso."] = "Wait for the current read or verification to finish.",
        ["Conecta la GP-200 para leer o cambiar los ajustes."] = "Connect the GP-200 to read or change its settings.",
        ["Espera a que termine la edición en vivo de la GP-200."] = "Wait for the live edit on the GP-200 to finish.",
        ["Cambio cancelado; no se envió nada."] = "Change cancelled; nothing was sent.",
        ["¿Enviar a la GP-200: {0}?"] = "Send to the GP-200: {0}?",
        ["Verificado: "] = "Verified: ",
        ["Introduce un valor entre {0} y {1}."] = "Enter a value between {0} and {1}.",
        ["Valor desconocido conservado: "] = "Unknown value preserved: ",
        ["Entrada / salida"] = "Input / output",
        ["Audio USB"] = "USB audio",
        ["Pantalla del equipo"] = "Device display",
        ["EXP / Footswitch externo"] = "EXP / external footswitch",
        ["Las asignaciones de los footswitch del equipo están en el área Footswitch."] = "The device footswitch assignments are in the Footswitch area.",
        ["EQ global"] = "Global EQ",
        ["Volumen maestro"] = "Master volume",
        ["Entrada MIDI"] = "MIDI input",
        ["Salida MIDI"] = "MIDI output",
        ["Reloj MIDI"] = "MIDI clock",
        ["Omni recibe en todos los canales. DIN Only, USB Only y External usan reloj externo; en esos modos TAP Tempo no controla el tempo. Clock Out habilita la salida de reloj del equipo."] =
            "Omni receives on every channel. DIN Only, USB Only and External use an external clock; in those modes TAP Tempo does not control the tempo. Clock Out enables the device clock output.",
        ["Ritmos"] = "Rhythms",
        ["Patrón"] = "Pattern",
        ["Volumen"] = "Volume",
        ["Tempo en BPM"] = "Tempo (BPM)",
        ["Parar ritmo"] = "Stop rhythm",
        ["Reproducir ritmo"] = "Play rhythm",
        ["El editor de patrones está en el área Batería."] = "The pattern editor is in the Drum area.",
        ["Lista MIDI"] = "MIDI list",
        ["Pedalera"] = "Pedal",
        ["App"] = "App",
        ["Referencia del manual suministrado, páginas PDF 76–78. Consulta; no envía mensajes MIDI."] = "Reference from the supplied manual, PDF pages 76–78. Read only; it sends no MIDI messages.",
        ["No se pudo leer la lista MIDI: "] = "The MIDI list could not be read: ",
        ["Rango"] = "Range",
        ["Función"] = "Function",
        ["Idioma"] = "Language",
        ["Idioma del editor"] = "Editor language",
        ["Es el mismo cambio que el botón ES/EN de la ventana principal: se guarda y se aplica al momento."] = "It is the same switch as the ES/EN button of the main window: it is saved and applied right away.",
        ["Idioma cambiado."] = "Language changed.",
        // Display view (odd/tasks/firmware-0.8.5.md S7c).
        ["Play View (los 8 footswitches y la escena activa en la pantalla) necesita el firmware Custom 0.8.5."] =
            "Play View (the 8 footswitches and the active Scene on the screen) needs the Custom 0.8.5 firmware.",
    };
}
