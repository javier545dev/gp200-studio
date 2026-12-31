namespace Gp200.Replica;

internal static partial class MacText
{
    // The "Historial" area and the editor's A/B switch (odd/tasks/roadmap-songs-live.md S5/S6). The journal's status and approval
    // words are Spanish tokens the gateway writes; MacText.Agents.cs already translates them (MacText.T(status)), unknown ones show as written.
    static readonly Dictionary<string, string> CatalogHistory = new()
    {
        ["Historial"] = "History",
        ["GP-200 · Historial"] = "GP-200 · History",
        ["Respaldos"] = "Backups",
        ["Diario"] = "Journal",
        ["No hay respaldos completos todavía."] = "There are no full backups yet.",
        ["Los respaldos de la app y del agente aparecen aquí."] = "Backups made by the app and by the agent show up here.",
        ["Elige un respaldo para ver sus 256 slots."] = "Choose a backup to see its 256 slots.",
        ["No hay entradas en el diario del agente."] = "There are no entries in the agent's journal.",
        ["Cada escritura del agente deja una entrada con su antes y su después."] = "Every agent write leaves an entry with its before and its after.",
        ["Elige una entrada para ver sus cambios."] = "Choose an entry to see its changes.",
        ["Cambios"] = "Changes",
        ["Sin cambios registrados."] = "No changes recorded.",
        ["Restaurar en la GP-200"] = "Restore on the GP-200",
        ["Abrir antes en el editor"] = "Open before in the editor",
        ["Comparar A/B"] = "Compare A/B",
        ["aplicación"] = "app",
        ["agente"] = "agent",
        ["antes de actualizar"] = "before update",
        ["{0} preset"] = "{0} preset",
        ["{0} presets"] = "{0} presets",
        ["sin archivo"] = "no file",
        ["ilegible"] = "unreadable",
        ["Herramienta"] = "Tool",
        ["Hora"] = "Time",
        ["Aprobación"] = "Approval",
        ["Fallo"] = "Failure",
        ["antes"] = "before",
        // Editor: the preview and the A/B switch.
        ["Vista previa abierta como documento local: no se escribió nada en la GP-200."] = "Preview opened as a local document: nothing was written to the GP-200.",
        ["Comparando A (antes) y B (después): documentos locales, no se escribió nada en la GP-200."] = "Comparing A (before) and B (after): local documents, nothing was written to the GP-200.",
        ["A · antes"] = "A · before",
        ["B · después"] = "B · after",
        ["Ver el preset de antes de la escritura"] = "Show the preset as it was before the write",
        ["Ver el preset como quedó después de la escritura"] = "Show the preset as it was after the write",
    };
}
