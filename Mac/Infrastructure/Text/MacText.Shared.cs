namespace Gp200.Replica;

internal static partial class MacText
{
    // Example of a per-area catalog; areas add their own file next to this one.
    static readonly Dictionary<string, string> CatalogShared = new()
    {
        ["Cerrar"] = "Close",
        ["Nuevo nombre para"] = "New name for",
    };
}
