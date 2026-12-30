namespace Gp200.Replica;

internal static partial class MacText
{
    // Effect picker (Studio/UI/Picker): opened from a block tile or the inspector's model selector.
    static readonly Dictionary<string, string> CatalogPicker = new()
    {
        ["{0} · {1} modelos"] = "{0} · {1} models",
        ["{0} · {1} modelo"] = "{0} · {1} model",
        ["Buscar modelo"] = "Search model",
        ["Elegir modelo"] = "Choose model",
        ["Modelo actual"] = "Current model",
        ["Sin resultados"] = "No results",
        ["↑↓ mover · ⏎ elegir · esc cerrar"] = "↑↓ move · ⏎ pick · esc close",
    };
}
