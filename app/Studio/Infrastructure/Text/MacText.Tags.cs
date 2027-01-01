namespace Gp200.Replica;

internal static partial class MacText
{
    // Preset tags in the library (odd/tasks/live-studio-ideas.md T6, S7): Studio/Tags and the panel's chips, menu and filter.
    // "Clean", "Crunch", "Lead", "Metal" and "Ambient" read the same in both languages; only "Favorito" changes.
    static readonly Dictionary<string, string> CatalogTags = new()
    {
        ["Favorito"] = "Favorite",
        ["Etiquetas…"] = "Tags…",
        ["Etiquetas"] = "Tags",
        ["Etiquetas de"] = "Tags of",
        ["Nueva etiqueta…"] = "New tag…",
        ["Nueva etiqueta"] = "New tag",
        ["Nombre de la etiqueta (hasta 20 caracteres)"] = "Tag name (up to 20 characters)",
        ["Añadir"] = "Add",
        ["Nombre de etiqueta no válido: de 1 a 20 caracteres, sin caracteres de control."] = "Invalid tag name: 1 to 20 characters, no control characters.",
        ["Etiqueta añadida:"] = "Tag added:",
        ["Etiqueta quitada:"] = "Tag removed:",
        ["¿sigue siendo este preset?"] = "still the same preset?",
        ["Etiquetado como"] = "Tagged as",
        ["Sí, sigue siendo este preset"] = "Yes, it is still this preset",
        ["Quitar las etiquetas de este slot"] = "Remove this slot's tags",
        ["Confirma primero si este slot sigue siendo el mismo preset."] = "First confirm whether this slot still holds the same preset.",
        ["Quitar el filtro"] = "Clear the filter",
        ["Filtrar por etiquetas: solo se muestra lo que tiene todas las marcadas."] = "Filter by tags: only what has every ticked tag is shown.",
    };
}
