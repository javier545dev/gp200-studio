namespace Gp200.Replica;

internal static partial class MacText
{
    // Settings area (Mac/UI/Areas/Settings), including the shared area controls and write guard.
    static readonly Dictionary<string, string> CatalogSettings = new()
    {
        ["GP-200 · Ajustes"] = "GP-200 · Settings",
        ["Ajustes"] = "Settings",
        ["Leer GP-200"] = "Read GP-200",
        ["Ajustes globales de la GP-200; cada cambio se confirma y se verifica."] = "GP-200 global settings; every change is confirmed and verified.",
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
        ["Referencia del manual suministrado, páginas PDF 76–78. Consulta; no envía mensajes MIDI."] = "Reference from the supplied manual, PDF pages 76–78. Read only; it sends no MIDI messages.",
        ["No se pudo leer la lista MIDI: "] = "The MIDI list could not be read: ",
        ["Rango"] = "Range",
        ["Función"] = "Function",
        ["Idioma"] = "Language",
        ["Idioma del editor"] = "Editor language",
        ["Es el mismo cambio que el botón ES/EN de la ventana principal: se guarda y se aplica al momento."] = "It is the same switch as the ES/EN button of the main window: it is saved and applied right away.",
        ["Idioma cambiado."] = "Language changed.",
    };
}
