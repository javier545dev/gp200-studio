namespace Gp200.Replica;

internal static partial class MacText
{
    // Drum grid area (Mac/UI/Areas/Drum), Spanish -> English as in Goaltoday's DrumGridWindow.
    static readonly Dictionary<string, string> CatalogDrum = new()
    {
        ["Editor de ritmos"] = "Drum grid",
        ["Reproducir"] = "Play",
        ["Parar"] = "Stop",
        ["Guardar banco"] = "Save bank",
        ["Compás"] = "Meter",
        ["Compases"] = "Bars",
        ["Aplicar duración"] = "Set length",
        ["40–250 BPM · Intro para aplicar"] = "40–250 BPM · Enter to apply",
        ["Clic izquierdo para añadir o quitar un golpe. Clic derecho para editar."] = "Left-click to add or remove a hit. Right-click to edit.",
        ["Instrumento"] = "Instrument",
        ["Valor"] = "Value",
        ["Aplicar"] = "Apply",
        ["Quitar golpe"] = "Delete hit",
        ["Quitar"] = "Remove",
        ["Editar"] = "Edit",
        ["Golpes"] = "Hits",
        ["Compás.Tiempo"] = "Bar.Beat",
        ["¿Cerrar sin guardar el banco en la GP-200? El patrón activo seguirá en RAM hasta cambiar de ritmo."] =
            "Close without saving the bank to the GP-200? The active pattern stays in RAM until you change rhythms.",
        ["La GP-200 no está conectada. Conéctala desde la ventana principal para editar ritmos."] =
            "The GP-200 is not connected. Connect it from the main window to edit rhythms.",
        ["Hay una edición en vivo en curso en el editor. Espera a que termine y vuelve a intentarlo."] =
            "A live edit is running in the editor. Wait for it to finish and try again.",
        ["Las ediciones del editor de ritmos se envían al momento a la GP-200 (patrón activo, tempo, reproducción y RAM del patrón). Son temporales: solo «Guardar banco» las graba de forma permanente. ¿Continuar?"] =
            "Drum grid edits are sent to the GP-200 right away (active pattern, tempo, playback and pattern RAM). They are temporary: only \"Save bank\" stores them permanently. Continue?",
        ["Cancelado: no se envió nada a la GP-200."] = "Cancelled: nothing was sent to the GP-200.",
        ["Introduce un tempo de 40 a 250 BPM."] = "Enter a tempo from 40 to 250 BPM.",
        ["Al acortar el patrón se eliminarán {0} golpes fuera del nuevo final. ¿Continuar?"] =
            "Shortening the pattern removes {0} hits beyond the new end. Continue?",
        ["GP-200 · Edición temporal. Guardar requiere el firmware Drum Bank."] = "GP-200 · Temporary edits only. Saving requires Drum Bank firmware.",
        ["GP-200 · Al día"] = "GP-200 · Up to date",
        ["GP-200 · Patrones sin guardar: {0}"] = "GP-200 · Unsaved patterns: {0}",
        [" · Para la batería antes de guardar."] = " · Stop before saving.",
        [" Elige un patrón para reconectar."] = " Select a pattern to reconnect.",
        ["Duración de bucle inesperada."] = "Unexpected loop duration.",
        ["Cargando desde la GP-200…"] = "Loading from GP-200…",
        ["¿Guardar el banco de forma permanente en la GP-200? Patrones modificados: {0}. No apagues la GP-200."] =
            "Save the bank permanently on the GP-200? Changed patterns: {0}. Keep the GP-200 on.",
        ["GP-200 · Banco guardado y verificado"] = "GP-200 · Bank saved and verified",
        // Area window layout (odd/tasks/area-polish.md T4)
        ["Edita los 100 ritmos de la batería; «Guardar banco» los graba en la pedalera."] =
            "Edit the 100 drum rhythms; \"Save bank\" stores them on the pedal.",
        ["Ritmo"] = "Rhythm",
        ["Duración y tempo"] = "Length and tempo",
        ["Golpe seleccionado"] = "Selected hit",
        ["Rejilla"] = "Grid",
        ["Conectada"] = "Connected",
        ["No conectada"] = "Not connected",
        ["Sin ritmo cargado. Conecta la GP-200 desde la ventana principal y elige un ritmo arriba."] =
            "No rhythm loaded. Connect the GP-200 from the main window and choose a rhythm above.",
    };
}
