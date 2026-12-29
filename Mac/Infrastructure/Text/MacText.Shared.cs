namespace Gp200.Replica;

internal static partial class MacText
{
    // Example of a per-area catalog; areas add their own file next to this one.
    static readonly Dictionary<string, string> CatalogShared = new()
    {
        ["Cerrar"] = "Close",
        ["inicio de la cadena"] = "start of the chain",
        ["final de la cadena"] = "end of the chain",
        ["Nuevo nombre para"] = "New name for",
    };
}
