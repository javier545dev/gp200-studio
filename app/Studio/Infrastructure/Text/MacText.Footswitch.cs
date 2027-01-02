namespace Gp200.Replica;

internal static partial class MacText
{
    // Footswitch area (Studio/UI/Areas/Footswitch).
    static readonly Dictionary<string, string> CatalogFootswitch = new()
    {
        ["GP-200 · Asignación de footswitch"] = "GP-200 · Footswitch assignments",
        ["Asignaciones leídas de GP-200."] = "Assignments read from GP-200.",
        ["Asignación comprobada."] = "Assignment verified.",
        ["Plantilla"] = "Template",
        ["Qué hace cada footswitch en TAP y en HOLD"] = "What each footswitch does on TAP and on HOLD",
        // Layout (odd/tasks/fable-review-areas.md 2.5): empty state and status before reading.
        ["Ajustes no leídos"] = "Settings not read",
        ["Ajustes no leídos."] = "Settings not read.",
        ["Lee la GP-200 para ver y cambiar sus footswitches."] = "Read the GP-200 to see and change its footswitches.",
        ["Conecta la GP-200 en la ventana principal primero."] = "Connect the GP-200 in the main window first.",
        ["GP-200 desconectada."] = "GP-200 disconnected.",
        ["Footswitches"] = "Footswitches",
        ["Combinaciones"] = "Combinations",
        ["Combinaciones y EXT"] = "Combinations and EXT",
        ["Modo Patch"] = "Patch Mode",
        ["Modo Stomp"] = "Stomp Mode",
        ["Modo User"] = "User Mode",
        ["Escenas"] = "Scenes",
        ["Bloque"] = "Block",
        ["Usuario"] = "User",
        // Footswitch colors (odd/tasks/firmware-0.8.5.md T3), upstream's palette (UI/FootswitchColorSettings.cs:46-47).
        ["Por defecto"] = "Default",
        ["Apagado"] = "Off",
        ["Rojo"] = "Red",
        ["Verde"] = "Green",
        ["Amarillo"] = "Yellow",
        ["Azul"] = "Blue",
        ["Cian"] = "Cyan",
        ["Blanco"] = "White",
        ["Color {0} de FS {1}: {2}"] = "{0} color of FS {1}: {2}",
        ["Colores LED comunes a todos los modos. Cada cambio se guarda en la GP-200 y se verifica."] =
            "LED colors shared by every mode. Each change is saved on the GP-200 and verified.",
        ["Colores no disponibles. Cierra LED Colors en la pedalera y vuelve a leerla."] = "LED colors unavailable. Close LED Colors on the pedal and read again.",
        ["No se pudieron leer los colores LED. "] = "LED colors could not be read. ",
        ["Los colores de footswitch no se leyeron de la GP-200."] = "The footswitch colors were not read from the GP-200.",
        ["Restablecer plantilla…"] = "Reset template…",
        ["¿Cambiar la plantilla de footswitch a {0}?"] = "Change the footswitch template to {0}?",
        ["¿Restablecer las asignaciones de {0}? Se guardará una copia previa en Backups."] = "Reset the {0} assignments? A previous copy will be saved in Backups.",
        ["Solicitud de reset enviada; plantilla releída. Copia previa en Backups."] = "Reset request sent; template read again. Previous copy in Backups.",
        ["Modo Footswitch confirmado."] = "Footswitch mode confirmed.",
        ["Modo Footswitch desconocido conservado. Relee el equipo antes de editar asignaciones."] = "Unknown footswitch mode preserved. Read the device again before editing assignments.",
        ["El modo Scenes no está verificado para esta generación."] = "Custom Scene mode is not verified for this generation.",
        ["La GP-200 no confirmó el cambio de modo de escenas."] = "Scene mode change was not confirmed.",
        ["La plantilla releída no coincide con el modo pedido."] = "Footswitch template readback differs from the requested mode.",
        ["Las escenas requieren el perfil Custom (MX42)."] = "Scenes require the Custom (MX42) profile.",
        ["La configuración Scene FS no está lista. Vuelve a leer."] = "Scene FS configuration is not ready. Read again.",
        ["Lee la GP-200 antes de editar las asignaciones de escenas."] = "Read the GP-200 before editing scene assignments.",
        ["Scene FS · Asignaciones leídas de GP-200. Se usa su persistencia de ajustes globales. Capture: mantén pulsado mientras eliges una escena."] =
            "Scene FS · Assignments read from GP-200. Changes use its global settings persistence. Capture: hold this switch while selecting a Scene.",
        ["Las asignaciones requieren firmware con soporte USB Scene FS. Pulsa Leer GP-200 después de instalarlo. "] =
            "Scene assignments require firmware with Scene FS USB support. Use Read GP-200 after installing it. ",
    };

    // Action names come from upstream DeviceSettings.Actions (English ids) and upstream's Spanish catalog (Editor/Source/Infrastructure/UiText.cs,
    // untouchable) calls the drum pattern actions "Patrón +/−", easy to confuse with Preset +/− ("Patch +/−"). Spanish overrides live here;
    // English stays the upstream text.
    static readonly Dictionary<string, string> FootswitchActionSpanish = new()
    {
        ["Drum Patch +"] = "Patrón de batería +",
        ["Drum Patch −"] = "Patrón de batería −",
    };

    /// <summary>Display text of a footswitch action id (an entry of <c>DeviceSettings.Actions</c>, or a Scene action) in the current language.</summary>
    internal static string FootswitchAction(string action) =>
        UiText.Language != "en" && FootswitchActionSpanish.TryGetValue(action, out var spanish) ? spanish : UiText.T(action);
}
