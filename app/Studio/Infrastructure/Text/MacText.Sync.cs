namespace Gp200.Replica;

internal static partial class MacText
{
    // The "Sincronizar" area, the "N cambios pendientes" header badge and the queue behind them
    // (odd/tasks/roadmap-songs-live.md S9 / T12). Spanish -> English; strings with {0} are string.Format templates.
    static readonly Dictionary<string, string> CatalogSync = new()
    {
        // Rail, area and badge
        ["Sincronizar"] = "Sync",
        ["GP-200 · Sincronizar"] = "GP-200 · Sync",
        ["Cambios preparados en este Mac para enviar a la GP-200."] = "Changes prepared on this Mac to send to the GP-200.",
        ["1 cambio pendiente"] = "1 pending change",
        ["{0} cambios pendientes"] = "{0} pending changes",
        ["Hay cambios preparados para enviar a la GP-200. Abre «Sincronizar» para revisarlos."] = "Changes are waiting to be sent to the GP-200. Open «Sync» to review them.",
        ["Hay 1 cambio pendiente: abre «Sincronizar» para enviarlo."] = "There is 1 pending change: open «Sync» to send it.",
        ["Hay {0} cambios pendientes: abre «Sincronizar» para enviarlos."] = "There are {0} pending changes: open «Sync» to send them.",
        // Queueing from the library
        ["Enviar a la GP-200 al conectar…"] = "Send to the GP-200 when connected…",
        ["«{0}» queda en cola para {1}: se enviará al conectar la GP-200, cuando lo confirmes en «Sincronizar»."] = "«{0}» is queued for {1}: it will be sent when the GP-200 is connected, once you confirm it in «Sync».",
        // The list
        ["No hay cambios pendientes."] = "There are no pending changes.",
        ["Usa «Enviar a la GP-200 al conectar…» en un preset de «En este Mac», o pídeselo a un agente."] = "Use «Send to the GP-200 when connected…» on a preset in «On this Mac», or ask an agent.",
        ["Sincronizar seleccionados"] = "Send selected",
        ["Nada se envía solo: elige y confirma."] = "Nothing is sent by itself: choose and confirm.",
        ["{0} de {1} seleccionados"] = "{0} of {1} selected",
        ["Enviar {0}"] = "Send {0}",
        ["Quitar {0} de la cola"] = "Remove {0} from the queue",
        ["Listo para enviar"] = "Ready to send",
        ["Conflicto"] = "Conflict",
        ["No válido"] = "Invalid",
        ["Sin revisar"] = "Not checked",
        ["Sobrescribir igual"] = "Overwrite anyway",
        ["Del agente"] = "From an agent",
        ["Desde la app"] = "From the app",
        ["No se envió: {0}"] = "Not sent: {0}",
        // Run results
        ["Sincronizando…"] = "Syncing…",
        ["Cancelado: no se envió nada."] = "Cancelled: nothing was sent.",
        ["Enviados: {0}."] = "Sent: {0}.",
        ["Con error: {0} (siguen en la cola)."] = "Failed: {0} (they stay in the queue).",
        ["Respaldo en {0}"] = "Backup in {0}",
        ["No se pudo leer la GP-200: {0}"] = "Could not read the GP-200: {0}",
        ["No se pudo sincronizar: {0}"] = "Could not sync: {0}",
        ["Elige al menos un cambio para sincronizar."] = "Choose at least one change to sync.",
        ["Conecta la GP-200 para sincronizar. No se envió nada."] = "Connect the GP-200 to sync. Nothing was sent.",
        ["Conecta la GP-200 para sincronizar."] = "Connect the GP-200 to sync.",
        ["La GP-200 está ocupada con otra operación. Espera a que termine; no se envió nada."] = "The GP-200 is busy with another operation. Wait for it to finish; nothing was sent.",
        ["Los cambios elegidos ya no están en la cola."] = "The chosen changes are no longer in the queue.",
        ["No se pudo leer la GP-200: {0}. No se envió nada."] = "Could not read the GP-200: {0}. Nothing was sent.",
        ["Ninguno de los cambios elegidos se puede enviar: {0} No se envió nada."] = "None of the chosen changes can be sent: {0} Nothing was sent.",
        ["No se pudo hacer el respaldo completo: {0}. No se envió nada."] = "Could not make the full backup: {0}. Nothing was sent.",
        ["No se pudo hacer el respaldo completo. No se envió nada."] = "Could not make the full backup. Nothing was sent.",
        // The one confirmation
        ["Se enviará 1 cambio a la GP-200:"] = "1 change will be sent to the GP-200:",
        ["Se enviarán {0} cambios a la GP-200:"] = "{0} changes will be sent to the GP-200:",
        ["Los otros {0} elegidos no se envían (conflicto sin «Sobrescribir igual» o no válidos)."] = "The other {0} chosen are not sent (conflict without «Overwrite anyway», or invalid).",
        ["Antes de enviar se hace un respaldo completo de la GP-200; si falla, no se envía nada. Cada cambio se escribe con las mismas protecciones que al hacerlo a mano."] =
            "A full backup of the GP-200 is made before sending; if it fails, nothing is sent. Each change is written with the same safeguards as when done by hand.",
        // Status of an item (planner)
        ["«{0}» → {1}"] = "«{0}» → {1}",
        [" + escenas"] = " + scenes",
        ["(ranura vacía)"] = "(empty slot)",
        ["(reemplaza «{0}»)"] = "(replaces «{0}»)",
        ["vacía"] = "empty",
        ["otro contenido"] = "other content",
        ["Conecta la GP-200 para revisar este cambio."] = "Connect the GP-200 to check this change.",
        ["{0} cambió desde que se puso en cola: ahora {1} (antes {2})."] = "{0} changed since it was queued: now {1} (before {2}).",
        ["«{0}» cambió desde que se puso en cola: ahora {1} (antes {2})."] = "«{0}» changed since it was queued: now {1} (before {2}).",
        ["{0} estaba vacía al ponerlo en cola y ahora tiene «{1}»: no se sobrescribe sin revisarlo."] = "{0} was empty when this was queued and now holds «{1}»: it is not overwritten without a review.",
        ["No se pudo leer la lista de presets de la GP-200."] = "Could not read the GP-200's preset list.",
        ["No se pudo leer {0} de la GP-200."] = "Could not read {0} of the GP-200.",
        ["el inventario de IR"] = "the IR inventory",
        ["el inventario de SnapTone"] = "the SnapTone inventory",
        ["el inventario de NAM"] = "the NAM inventory",
        ["No se pudieron leer los ajustes globales de la GP-200."] = "Could not read the GP-200's global settings.",
        ["El ajuste {0} no existe en la GP-200."] = "Setting {0} does not exist on the GP-200.",
        ["El valor {0} está fuera del rango de «{1}» ({2} a {3})."] = "Value {0} is outside the range of «{1}» ({2} to {3}).",
        ["La posición {0} no existe: va de {1} a {2}."] = "Position {0} does not exist: it goes from {1} to {2}.",
        ["El nombre «{0}» no sirve para un NAM: 1 a 16 letras, números, espacio, _ o -."] = "The name «{0}» is not valid for a NAM: 1 to 16 letters, digits, space, _ or -.",
        ["Slot {0}"] = "Slot {0}",
        ["Ajuste {0}"] = "Setting {0}",
        // Stored files (queue)
        ["El archivo guardado de este cambio está dañado."] = "The stored file of this change is damaged.",
        ["Falta el archivo guardado de este cambio."] = "The stored file of this change is missing.",
        ["El preset guardado no es un archivo .prst válido."] = "The stored preset is not a valid .prst file.",
        ["El archivo de escenas guardado está dañado."] = "The stored scene file is damaged.",
        ["Falta el archivo de escenas guardado."] = "The stored scene file is missing.",
        // What this build cannot send yet (host)
        ["La app todavía no envía patrones de batería desde la cola; el patrón sigue guardado aquí."] = "The app cannot send drum patterns from the queue yet; the pattern stays stored here.",
        ["La app todavía no envía SnapTone desde la cola (primero hay que convertir el audio); el archivo sigue guardado aquí."] = "The app cannot send SnapTone from the queue yet (the audio has to be converted first); the file stays stored here.",
        ["Este firmware no sube ni lista NAM (hace falta Custom con NamUpload, NamRecovery y NamNames)."] = "This firmware cannot upload or list NAM (it needs Custom with NamUpload, NamRecovery and NamNames).",
        ["La app todavía no escribe escenas desde la cola. Envía el preset sin escenas o usa el agente (load_song)."] = "The app cannot write scenes from the queue yet. Send the preset without scenes or use the agent (load_song).",
        ["La app todavía no envía este tipo de cambio desde la cola."] = "The app cannot send this kind of change from the queue yet.",
        ["El driver MIDI no se liberó correctamente."] = "The MIDI driver was not released correctly.",
        ["La GP-200 no confirmó el nuevo valor del ajuste."] = "The GP-200 did not confirm the new value of the setting.",
    };
}
