// Our own (not a Goaltoday port): Spanish source strings of the Mac-only UI with their English text.
// Ported strings keep using the upstream UiText catalog; MacText layers on top of it.
namespace Gp200.Replica;

internal static class MacText
{
    static readonly Dictionary<string, string> English = new()
    {
        // Editor shell (strings written for the Mac port, not in the upstream catalog)
        ["Abre un preset para explorar bloques, parámetros y asignaciones."] = "Open a preset to explore blocks, parameters and assignments.",
        ["Biblioteca local"] = "Local library",
        ["Cadena de señal · 11 bloques. Selecciona un bloque para editar sus parámetros."] = "Signal chain · 11 blocks. Select a block to edit its parameters.",
        ["Conectar"] = "Connect",
        ["EN VIVO · Parámetros, bypass y cadena se envían con lectura de verificación."] = "LIVE · Parameters, bypass and chain are sent with a verification read.",
        ["Escenas"] = "Scenes",
        ["Exportar preset"] = "Export preset",
        ["Exportar"] = "Export",
        ["GP-200 · Edición confirmada por lectura. Pendiente de guardar."] = "GP-200 · Edit confirmed by readback. Not saved yet.",
        ["Guardar preset como"] = "Save preset as",
        ["Importar preset"] = "Import preset",
        ["Importar"] = "Import",
        ["La GP-200 no respondió a tiempo. No se envió el comando de escena."] = "The GP-200 did not answer in time. The scene command was not sent.",
        ["Lectura GP-200"] = "GP-200 read",
        ["Perfil de dispositivo"] = "Device profile",
        ["Preset guardado como: "] = "Preset saved as: ",
        ["Preset guardado."] = "Preset saved.",
        ["Sin dispositivo conectado. "] = "No device connected. ",
        ["Sin dispositivo conectado. Conecta una GP-200 para edición en vivo."] = "No device connected. Connect a GP-200 for live editing.",
        ["Arrastra verticalmente un control o usa la rueda. Doble clic restaura el valor predeterminado."] = "Drag a control vertically or use the wheel. Double-click restores the default value.",
        ["Los cambios locales se conservan en el documento. Conecta la GP-200 para edición en vivo."] = "Local changes are kept in the document. Connect the GP-200 for live editing.",
        ["Pulsa para recuperar. Pulsa de nuevo la escena activa para volver a BASE. Clic derecho para capturar. Guarda para conservar las escenas."] = "Click to recall. Click the active Scene again to return to BASE. Right-click to capture. Save to retain Scenes.",
        ["Preset con IA"] = "AI preset",
        ["Carga de DSP: en la pantalla de la GP-200"] = "DSP load: on the GP-200 screen",
        ["Mostrar u ocultar la lista de presets"] = "Show or hide the preset list",
        ["Archivo"] = "File",
        ["RUTA DE LA SEÑAL"] = "SIGNAL FLOW",
        ["Alejar"] = "Zoom out",
        ["Acercar"] = "Zoom in",
        ["Ajustar"] = "Fit",
        ["Ajustar la cadena al ancho"] = "Fit the chain to the width",
        ["Entrada"] = "Input",
        ["Salida"] = "Output",
        ["Cadena en serie"] = "Serial chain",
        ["Cadena doble"] = "Dual chain",
        ["MEZCLA A/B"] = "A/B MIX",
        ["Fase B normal"] = "Phase B normal",
        ["Fase B invertida"] = "Phase B inverted",
        ["Loop de efectos"] = "FX loop",
        ["serie"] = "series",
        ["paralelo"] = "parallel",
        ["Rama A vacía"] = "Lane A empty",
        ["Bloque"] = "Block",
        ["Modelo"] = "Model",
        ["Encendido"] = "On",
        ["Apagado"] = "Off",
        ["PARÁMETROS"] = "PARAMETERS",
        ["EN CADA ESCENA"] = "IN EACH SCENE",
        ["preset guardado"] = "saved preset",
        ["igual que BASE"] = "same as BASE",
        ["Este preset no tiene escenas guardadas en el editor."] = "This preset has no scenes stored in the editor.",
        ["Cambios por escena"] = "Changes per scene",
        ["Enrutamiento"] = "Routing",
        ["Bloque · parámetro"] = "Block · parameter",
        ["estado"] = "state",
        ["Cadena"] = "Chain",
        ["Fase B"] = "Phase B",
        ["invertida"] = "inverted",
        ["normal"] = "normal",
        ["sin usar en este preset"] = "not used in this preset",
        ["Con la cadena doble la señal se divide en dos ramas que suenan a la vez y se mezclan con BLEND, ALIGN y fase B."] = "With Dual Chain the signal splits into two lanes that play together and are mixed with BLEND, ALIGN and phase B.",
        ["Rama B vacía"] = "Lane B empty",
        ["rama A"] = "lane A",
        ["rama B"] = "lane B",
        ["posición"] = "position",
        ["RETURN no puede ir antes que SEND en el mismo grupo."] = "RETURN cannot come before SEND in the same group.",
        ["Esa combinación de SEND y RETURN no es válida en el pedal."] = "That SEND and RETURN combination is not valid on the pedal.",
        ["Activa la cadena doble para mover bloques entre ramas."] = "Turn on Dual Chain to move blocks between lanes.",
        ["Arrastra sobre un bloque para mover este punto del loop"] = "Drag onto a block to move this loop point",
        ["Mover SEND/RETURN con la GP-200 conectada todavía no está disponible."] = "Moving SEND/RETURN with the GP-200 connected is not available yet.",
        ["bloques"] = "blocks",
        ["ESCENAS"] = "SCENES",
        ["BASE es el preset guardado. Elige una escena y verás qué cambia."] = "BASE is the saved preset. Pick a scene to see what changes.",
        ["Batería"] = "Drums",
        ["Ajustes"] = "Settings",
        ["Perfil"] = "Profile",
        // AI panel
        ["Preset con IA · borrador"] = "AI preset · draft",
        ["Canción"] = "Song",
        ["Canción - Artista (p. ej. Robbers - The 1975)"] = "Song - Artist (e.g. Robbers - The 1975)",
        ["Proveedor"] = "Provider",
        ["modelo (vacío = predeterminado)"] = "model (empty = default)",
        ["clave API (vacío = variable de entorno)"] = "API key (empty = environment variable)",
        ["archivo de audio (opcional)"] = "audio file (optional)",
        ["enlace de YouTube (solo Gemini)"] = "YouTube link (Gemini only)",
        ["sección m:ss-m:ss"] = "section m:ss-m:ss",
        ["Modo prompt: pega aquí la respuesta del chat"] = "Prompt mode: paste the chat answer here",
        ["Refinar: p. ej. más oscuro, menos chorus"] = "Refine: e.g. darker, less chorus",
        ["Generar"] = "Generate",
        ["Refinar"] = "Refine",
        ["Copiar prompt"] = "Copy prompt",
        ["Abrir en el editor"] = "Open in editor",
        ["Elegir audio…"] = "Choose audio…",
        ["Audio de referencia"] = "Reference audio",
        ["Gemini escucha el audio; con todos los proveedores el audio se mide con código y los números van en el prompt."] =
            "Gemini listens to the audio; with every provider the audio is measured by code and the numbers go into the prompt.",
        ["Generando el borrador…"] = "Generating the draft…",
        ["Refinando el borrador…"] = "Refining the draft…",
        ["Borrador IA"] = "AI draft",
        ["Borrador refinado"] = "Refined draft",
        ["guardado en"] = "saved to",
        ["intento"] = "attempt",
        ["intentos"] = "attempts",
        ["Sin investigar: pruébalo de oído."] = "Not researched: check it by ear.",
        ["abierto en el editor. Enviarlo al pedal requiere la conexión con la GP-200."] = "opened in the editor. Sending it to the pedal needs the GP-200 connection.",
        ["Prompt copiado"] = "Prompt copied",
        ["Pégalo en cualquier chat y pega la respuesta arriba; luego pulsa Generar."] = "Paste it into any chat and paste the answer above; then press Generate.",
        ["Error inesperado"] = "Unexpected error",
        ["Escena"] = "Scene",
        // Language switch
        ["Idioma: cambiar a inglés"] = "Language: switch to Spanish",
    };

    /// <summary>Mac-only strings first, then the upstream catalog (which handles both directions for ported text).</summary>
    internal static string T(string spanish) =>
        UiText.Language == "en" && English.TryGetValue(spanish, out var english) ? english : UiText.Language == "en" ? UiText.T(spanish) : spanish;

    internal static IReadOnlyDictionary<string, string> Catalog => English;

    /// <summary>Change the UI language; with <paramref name="persist"/> it is saved in the editor preferences.</summary>
    internal static void SetLanguage(string language, bool persist = true)
    {
        if (language is not ("es" or "en")) throw new ArgumentOutOfRangeException(nameof(language));
        UiText.Language = language;
        if (persist) (AppPreferences.Load() with { Language = language }).Save();
    }
}
