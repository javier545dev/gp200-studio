namespace Gp200.Replica;

internal static partial class MacText
{
    // Drum grid area (Studio/UI/Areas/Drum), Spanish -> English as in Goaltoday's DrumGridWindow.
    static readonly Dictionary<string, string> CatalogDrum = new()
    {
        ["Editor de ritmos"] = "Drum grid",
        ["Reproducir"] = "Play",
        ["Parar"] = "Stop",
        ["Guardar"] = "Save",
        ["Compás"] = "Meter",
        ["Compases"] = "Bars",
        ["Aplicar duración"] = "Set length",
        ["40–250 BPM · Intro para aplicar"] = "40–250 BPM · Enter to apply",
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
        ["Hay una edición en vivo en curso en el editor. Espera a que termine y vuelve a intentarlo."] =
            "A live edit is running in the editor. Wait for it to finish and try again.",
        ["Las ediciones del editor de ritmos se envían a la GP-200 al escuchar o cambiar el tempo (patrón activo, reproducción y RAM del patrón). Son temporales: solo «Guardar» las graba de forma permanente. ¿Continuar?"] =
            "Drum grid edits are sent to the GP-200 when you listen or change the tempo (active pattern, playback and pattern RAM). They are temporary: only \"Save\" stores them permanently. Continue?",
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
        // Area window layout (odd/tasks/fable-review-areas.md 2.6)
        ["100 ritmos · «Guardar» los graba en la pedalera"] = "100 rhythms · “Save” writes them to the pedal",
        ["Duración"] = "Length",
        ["Conecta la GP-200"] = "Connect the GP-200",
        ["Sin ritmo cargado"] = "No rhythm loaded",
        ["Conecta la GP-200 y elige un ritmo."] = "Connect the GP-200 and choose a rhythm.",
        ["Clic para añadir o quitar un golpe. Clic derecho para editar uno."] = "Click to add or remove a hit. Right-click to edit one.",
        ["GP-200 desconectada. Conéctala en la ventana principal para editar ritmos."] =
            "GP-200 disconnected. Connect it in the main window to edit rhythms.",
        ["Ritmo"] = "Rhythm",
        ["Golpe seleccionado"] = "Selected hit",
        // Step editor (odd/tasks/roadmap-songs-live.md S8c): edits stay in the grid until Listen or Save
        ["Escuchar"] = "Listen",
        ["Revertir"] = "Revert",
        ["Envía el patrón editado a la GP-200 y lo reproduce, sin guardarlo"] = "Sends the edited pattern to the GP-200 and plays it, without saving",
        ["Descarta los cambios sin guardar de este patrón"] = "Discards this pattern's unsaved changes",
        ["Cambios sin guardar"] = "Unsaved changes",
        ["Cambios sin guardar: {0}"] = "Unsaved changes: {0}",
        ["GP-200 · Escuchando el patrón editado (temporal, sin guardar)"] = "GP-200 · Listening to the edited pattern (temporary, not saved)",
    };
}
