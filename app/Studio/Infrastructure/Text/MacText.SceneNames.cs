namespace Gp200.Replica;

internal static partial class MacText
{
    // Scene names stored on the pedal (Custom 0.8.5, odd/tasks/firmware-0.8.5.md T2): scene bar menu, rename flow, detection texts.
    // The 31 names themselves are the firmware's own words (SceneLabels.Words) and are shown as they are.
    static readonly Dictionary<string, string> CatalogSceneNames = new()
    {
        ["Los nombres de escena necesitan el firmware Custom 0.8.5."] = "Scene names need Custom firmware 0.8.5.",
        ["nombres de escena"] = "Scene names",
        ["Los nombres de escena no se leyeron de la GP-200."] = "The Scene names were not read from the GP-200.",
        ["Este firmware no guarda nombres de escena."] = "This firmware does not store Scene names.",
        ["El preset no tiene escenas: captura una escena antes de ponerle nombre. No se envió ningún nombre."] = "The preset has no Scenes: capture a Scene before naming it. No name was sent.",
        ["El preset activo cambió. No se envió ningún nombre."] = "The active preset changed. No name was sent.",
        ["El preset tiene {0} escenas: A … {1}. No se envió ningún nombre."] = "The preset has {0} Scenes: A … {1}. No name was sent.",
        ["¿Poner el nombre «{0}» a la escena {1}? Se escribe en la GP-200 y se guarda en el preset; si el preset tiene cambios sin guardar, el nombre queda en la memoria hasta que lo guardes."] = "Name Scene {1} «{0}»? It is written to the GP-200 and stored in the preset; if the preset has unsaved changes, the name stays in memory until you save it.",
        ["¿Dejar la escena {0} solo con la letra, sin nombre? Se escribe en la GP-200 y se guarda en el preset; si el preset tiene cambios sin guardar, el cambio queda en la memoria hasta que lo guardes."] = "Leave Scene {0} with its letter only, no name? It is written to the GP-200 and stored in the preset; if the preset has unsaved changes, the change stays in memory until you save it.",
        ["Pulsa para recuperar. Pulsa de nuevo la escena activa para volver a BASE. Clic derecho para capturar o poner nombre. Guarda para conservar las escenas y sus nombres."] = "Click to recall. Click the active Scene again to return to BASE. Right-click to capture or set a name. Save to keep the Scenes and their names.",
        ["El preset activo cambió. No se guardó ningún nombre."] = "The active preset changed. No name was stored.",
        ["El preset activo ({0}) tiene cambios sin guardar y se perderían al ir a otra posición. No se guardó el nombre."] = "The active preset ({0}) has unsaved changes that would be lost by going to another position. The name was not stored.",
        ["El preset tiene cambios sin guardar: no se guardan con el nombre."] = "The preset has unsaved changes: they are not stored with the name.",
        ["El preset no tiene escenas o cambió. No se guardó ningún nombre."] = "The preset has no Scenes or it changed. No name was stored.",
        ["La pedalera quedó en {0}: vuelve a tu preset a mano."] = "The pedal was left on {0}: go back to your preset by hand.",
        ["El nombre se escribió y se verificó, pero solo está en la memoria de la GP-200: no se guardó en el preset. {0} Guarda el preset en la pedalera o repite el cambio."] = "The name was written and verified, but it is only in the GP-200's memory: it was not stored in the preset. {0} Save the preset on the pedal or repeat the change.",
        ["Los nombres no se conservaron al guardar el preset. No se repitió nada."] = "The names were not kept when the preset was stored. Nothing was repeated.",
        ["Espera a que termine la operación en curso."] = "Wait for the current operation to finish.",
        ["Los nombres de escena de este preset aún no se han leído de la GP-200."] = "This preset's Scene names have not been read from the GP-200 yet.",
        ["Este preset no tiene escenas: captura una escena primero."] = "This preset has no Scenes: capture a Scene first.",
        ["Este preset solo tiene las escenas A … {0}."] = "This preset only has Scenes A … {0}.",
        ["Capturar escena {0}"] = "Capture Scene {0}",
        ["Nombre de escena…"] = "Scene name…",
        ["Opciones de la escena {0}"] = "Scene {0} options",
        ["Solo la letra"] = "Letter only",
        ["Nombre de la escena {0}"] = "Scene {0} name",
        ["La GP-200 no respondió a tiempo. No se envió ningún nombre."] = "The GP-200 did not answer in time. No name was sent.",
        ["Nombre guardado en el preset de la GP-200 y verificado."] = "Name stored in the GP-200 preset and verified.",
        ["Nombre verificado en la memoria de la GP-200. Guarda el preset para conservarlo."] = "Name verified in the GP-200's memory. Save the preset to keep it.",
        ["La escena ya tiene ese nombre. No se envió nada."] = "The Scene already has that name. Nothing was sent.",
        ["Nombre cancelado. No se envió nada."] = "Name cancelled. Nothing was sent.",
        ["Escenas actualizadas desde la GP-200."] = "Scenes updated from the GP-200.",
    };
}
