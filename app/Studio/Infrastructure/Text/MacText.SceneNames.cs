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
        ["¿Poner el nombre «{0}» a la escena {1}? Se escribe en la memoria de la GP-200 y se verifica; guarda el preset para conservarlo."] = "Name Scene {1} «{0}»? It is written to the GP-200's memory and verified; save the preset to keep it.",
        ["¿Dejar la escena {0} solo con la letra, sin nombre? Se escribe en la memoria de la GP-200 y se verifica; guarda el preset para conservarlo."] = "Leave Scene {0} with its letter only, no name? It is written to the GP-200's memory and verified; save the preset to keep it.",
        ["Pulsa para recuperar. Pulsa de nuevo la escena activa para volver a BASE. Clic derecho para capturar o poner nombre. Guarda para conservar las escenas y sus nombres."] = "Click to recall. Click the active Scene again to return to BASE. Right-click to capture or set a name. Save to keep the Scenes and their names.",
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
        ["Nombre verificado en la memoria de la GP-200. Guarda el preset para conservarlo."] = "Name verified in the GP-200's memory. Save the preset to keep it.",
        ["La escena ya tiene ese nombre. No se envió nada."] = "The Scene already has that name. Nothing was sent.",
        ["Nombre cancelado. No se envió nada."] = "Name cancelled. Nothing was sent.",
    };
}
