namespace Gp200.Replica;

internal static partial class MacText
{
    // "Nivelar volumen" (odd/tasks/live-studio-ideas.md T2, S1): the leveler session, its confirmation and result, and its dialog.
    static readonly Dictionary<string, string> CatalogLeveler = new()
    {
        // session: rows
        ["Conecta la GP-200 para nivelar el volumen."] = "Connect the GP-200 to level the volume.",
        ["vacío: no hay preset que nivelar"] = "empty: no preset to level",
        ["no se puede cambiar su volumen: {0}"] = "its volume cannot be changed: {0}",
        ["no se pudo leer: {0}"] = "could not be read: {0}",
        ["No se puede medir: falta el audio USB de la GP-200."] = "Cannot measure: the GP-200 USB audio is missing.",
        // session: the run
        ["No se escribió nada."] = "Nothing was written.",
        ["La GP-200 está ocupada con otra operación. Espera a que termine."] = "The GP-200 is busy with another operation. Wait for it to finish.",
        ["No hay cambios de volumen que escribir."] = "There are no volume changes to write.",
        ["No hay un nivelado que deshacer."] = "There is no leveling to undo.",
        ["{0}: ahora está vacío; no se toca."] = "{0}: it is empty now; left alone.",
        ["{0}: ya no tiene el nivel {1} (ahora {2}); no se toca."] = "{0}: it no longer has level {1} (now {2}); left alone.",
        ["{0}: no se puede cambiar su volumen ({1}); no se toca."] = "{0}: its volume cannot be changed ({1}); left alone.",
        ["No se pudo leer la GP-200: {0}."] = "The GP-200 could not be read: {0}.",
        ["Ningún preset se puede nivelar ahora."] = "No preset can be leveled now.",
        ["Haciendo el respaldo completo de la GP-200…"] = "Making the full backup of the GP-200…",
        ["No se pudo hacer el respaldo completo: {0}."] = "The full backup could not be made: {0}.",
        ["No se pudo hacer el respaldo completo."] = "The full backup could not be made.",
        ["{0} de {1}: {2}"] = "{0} of {1}: {2}",
        ["Se detuvo en {0}: {1}."] = "Stopped at {0}: {1}.",
        ["interrumpido"] = "interrupted",
        ["al leerlo de vuelta tiene el nivel {0}, no {1}"] = "read back it has level {0}, not {1}",
        ["al leerlo de vuelta el preset no coincide con lo escrito"] = "read back, the preset does not match what was written",
        ["no se pudo leer de vuelta: {0}"] = "could not be read back: {0}",
        // confirmation and result
        ["Se cambiará el volumen de 1 preset de la GP-200:"] = "The volume of 1 preset on the GP-200 will change:",
        ["Se cambiará el volumen de {0} presets de la GP-200:"] = "The volume of {0} presets on the GP-200 will change:",
        ["Se devolverá el volumen de 1 preset a su valor anterior:"] = "The volume of 1 preset will go back to its previous value:",
        ["Se devolverá el volumen de {0} presets a su valor anterior:"] = "The volume of {0} presets will go back to their previous value:",
        ["No se tocan:"] = "Left alone:",
        ["Antes de escribir se hace un respaldo completo de la GP-200; si falla, no se escribe nada. Cada preset se lee de vuelta para comprobar que quedó con el nivel pedido y lo demás igual."] =
            "Before writing, a full backup of the GP-200 is made; if it fails, nothing is written. Each preset is read back to check it holds the requested level and everything else as it was.",
        ["Cancelado: no se escribió nada."] = "Cancelled: nothing was written.",
        ["Deshecho: {0} de {1} presets devueltos a su valor anterior y leídos de vuelta."] = "Undone: {0} of {1} presets put back to their previous value and read back.",
        ["Nivelado terminado: {0} de {1} presets escritos y leídos de vuelta."] = "Leveling finished: {0} of {1} presets written and read back.",
        ["escrito y verificado"] = "written and verified",
        ["sin escribir"] = "not written",
        ["no coincide: {0}"] = "does not match: {0}",
        ["estado desconocido, compruébalo en la GP-200: {0}"] = "state unknown, check it on the GP-200: {0}",
        ["Respaldo completo"] = "Full backup",
        ["«Deshacer nivelado» devuelve los niveles anteriores."] = "«Undo leveling» puts the previous levels back.",
        // measuring
        ["No se encontró el audio USB de la GP-200 (¿está ffmpeg instalado y la pedalera conectada?)."] = "The GP-200 USB audio was not found (is ffmpeg installed and the pedal connected?).",
        ["Medición cancelada."] = "Measurement cancelled.",
        ["El firmware de la GP-200 no ofrece la escritura que conserva las escenas, así que no se puede cambiar el volumen sin borrarlas. No se escribió nada."] = "The GP-200 firmware does not offer the write that keeps the scenes, so the volume cannot be changed without erasing them. Nothing was written.",
        ["No se oyó señal: toca la guitarra mientras se mide."] = "No signal was heard: play the guitar while it measures.",
        // dialog
        ["Nivelar volumen"] = "Level volume",
        ["Banco {0}"] = "Bank {0}",
        ["No se puede nivelar el concierto: {0}"] = "The concert cannot be leveled: {0}",
        ["Aplicar"] = "Apply",
        ["Deshacer nivelado"] = "Undo leveling",
        ["Sugerir niveles"] = "Suggest levels",
        ["Igualar al más bajo"] = "Match the quietest",
        ["Igualar al más fuerte"] = "Match the loudest",
        ["Igualar a"] = "Match to",
        ["Nivel = el volumen del preset (0–100). Escucha cada preset, ajusta su nivel y aplica: solo se escriben los presets cuyo nivel cambió."] =
            "Level = the preset's own volume (0–100). Listen to each preset, adjust its level and apply: only presets whose level changed are written.",
        ["Nivel de"] = "Level of",
        ["Escuchar"] = "Listen",
        ["Medir"] = "Measure",
        ["Escucha el preset unos segundos: toca la guitarra mientras mide."] = "Listens to the preset for a few seconds: play the guitar while it measures.",
        ["Mueve algún nivel para poder aplicar."] = "Move a level to be able to apply.",
        ["Escribe en la GP-200 solo los presets cuyo nivel cambió (pide confirmación y hace un respaldo antes)."] =
            "Writes to the GP-200 only the presets whose level changed (asks for confirmation and makes a backup first).",
        ["Devuelve los niveles del último nivelado (pide confirmación)."] = "Puts back the levels of the last leveling (asks for confirmation).",
        ["Propone niveles a partir de los picos medidos (necesita medir al menos dos presets). Es una aproximación: vuelve a medir y ajusta."] =
            "Proposes levels from the measured peaks (needs at least two presets measured). It is an approximation: measure again and adjust.",
        ["Escuchando {0}…"] = "Listening to {0}…",
        ["{0} está activo en la GP-200."] = "{0} is active on the GP-200.",
        ["Midiendo {0}: toca la guitarra durante unos segundos…"] = "Measuring {0}: play the guitar for a few seconds…",
        ["{0}: pico de {1:0.0} dB."] = "{0}: peak of {1:0.0} dB.",
        ["No se pudo medir."] = "Could not measure.",
        ["La sugerencia no cambia ningún nivel."] = "The suggestion changes no level.",
        ["Niveles sugeridos para {0} presets (aproximados: revísalos y vuelve a medir). Aún no se escribió nada."] =
            "Levels suggested for {0} presets (approximate: review them and measure again). Nothing has been written yet.",
    };
}
