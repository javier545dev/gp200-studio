namespace Gp200.Replica;

internal static partial class MacText
{
    // Main window header, scene bar and status bar (Studio/UI/EditorWindow.cs, Studio/UI/SceneToolbar.cs).
    static readonly Dictionary<string, string> CatalogHeader = new()
    {
        ["Desconectar"] = "Disconnect",
        // studio-header-polish S6: the one connection button.
        ["Conectando…"] = "Connecting…",
        ["Conectando con la GP-200…"] = "Connecting to the GP-200…",
        ["GP-200 desconectada. Pulsa para conectar"] = "GP-200 disconnected. Click to connect",
        ["Desconectar la GP-200"] = "Disconnect the GP-200",
        ["Guardado"] = "Saved",
        ["Sin guardar"] = "Unsaved",
        ["Slot del preset en la GP-200"] = "Preset slot on the GP-200",
        ["Más acciones"] = "More actions",
        ["Más acciones: archivo, deshacer y rehacer"] = "More actions: file, undo and redo",
        ["Ocultar la lista de presets"] = "Hide the preset list",
        ["Mostrar la lista de presets"] = "Show the preset list",
        ["Idioma"] = "Language",
        ["Activar escenas"] = "Enable scenes",
        ["BASE es el preset guardado."] = "BASE is the saved preset.",
        ["es el preset guardado. Elige una escena y verás qué cambia."] = "is the saved preset. Pick a scene to see what changes.",
        ["cadena en serie"] = "serial chain",
        ["cadena doble"] = "dual chain",
        ["Escena"] = "Scene",
        ["activa: sus cambios están en la GP-200."] = "active: its changes live on the GP-200.",
        ["vacía: suena igual que BASE."] = "empty: sounds the same as BASE.",
        ["cambio sobre BASE:"] = "change over BASE:",
        ["cambios sobre BASE:"] = "changes over BASE:",
        ["se enciende"] = "turns on",
        ["se apaga"] = "turns off",
    };
}
