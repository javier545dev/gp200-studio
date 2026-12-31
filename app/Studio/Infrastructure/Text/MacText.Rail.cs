namespace Gp200.Replica;

internal static partial class MacText
{
    // Rail overflow menu, pins and order (odd/tasks/studio-rail-overflow.md S1-S4). "Listo" lives in MacText.Library.cs.
    static readonly Dictionary<string, string> CatalogRail = new()
    {
        ["Más"] = "More",
        ["Más áreas"] = "More areas",
        ["Opciones de la barra"] = "Bar options",
        ["Fijar"] = "Pin",
        ["Quitar fijación"] = "Unpin",
        ["Subir"] = "Move up",
        ["Bajar"] = "Move down",
        ["Personalizar barra…"] = "Customize bar…",
        ["Personalizar barra"] = "Customize bar",
        ["Restablecer orden"] = "Reset order",
        ["Orden original y sin áreas fijadas"] = "Original order, nothing pinned",
        ["Las áreas fijadas siempre se ven; las demás pasan a «Más» si no caben."] =
            "Pinned areas are always shown; the others move to “More” when they do not fit.",
    };
}
