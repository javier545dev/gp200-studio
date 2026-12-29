namespace Gp200.Replica;

internal static partial class MacText
{
    // Device profile area (Mac/UI/Areas/Profile).
    static readonly Dictionary<string, string> CatalogProfile = new()
    {
        ["Qué firmware tiene tu GP-200. No se envía nada a la pedalera."] = "Which firmware your GP-200 runs. Nothing is sent to the pedal.",
        ["Perfil"] = "Profile",
        ["GP-200 · Perfil del dispositivo"] = "GP-200 · Device profile",
        ["Firmware instalado"] = "Installed firmware",
        ["Reinicia el editor después de cambiar el perfil."] = "Restart the editor after changing the profile.",
        ["No se envía nada a la pedalera."] = "Nothing is sent to the pedal.",
        ["Guardar perfil"] = "Save profile",
        ["Perfil guardado. Reinicia el editor para conectar."] = "Profile saved. Restart the editor to connect.",
        // Still used by the firmware window's host (EditorWindow.cs).
        ["No conectada"] = "Not connected",
        ["Conectada · responde el firmware Custom"] = "Connected · the Custom firmware answers",
        ["Conectada · firmware de fábrica o perfil estándar"] = "Connected · factory firmware or standard profile",
    };
}
