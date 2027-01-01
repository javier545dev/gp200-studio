namespace Gp200.Replica;

internal static partial class MacText
{
    // EXP assignments (odd/tasks/live-studio-ideas.md S6): the "Expresión (EXP)…" entry, its dialog, the refusals and the status lines.
    static readonly Dictionary<string, string> CatalogExpression = new()
    {
        ["Expresión (EXP)…"] = "Expression (EXP)…",
        ["Opciones del preset"] = "Preset options",
        ["Abre un preset para editar su expresión (EXP)."] = "Open a preset to edit its expression (EXP).",
        ["Expresión (EXP) · {0}"] = "Expression (EXP) · {0}",
        ["Pedales de expresión"] = "Expression pedals",
        ["EXP 1 · Modo A"] = "EXP 1 · Mode A",
        ["EXP 1 · Modo B"] = "EXP 1 · Mode B",
        ["{0} · destino {1}"] = "{0} · target {1}",
        ["Destino {0}"] = "Target {0}",
        ["Destino"] = "Target",
        ["Bloque"] = "Block",
        ["Parámetro"] = "Parameter",
        ["Parámetro {0}"] = "Parameter {0}",
        ["Mín"] = "Min",
        ["Máx"] = "Max",
        ["Mínimo"] = "Minimum",
        ["Máximo"] = "Maximum",
        ["Rango"] = "Range",
        ["Rango {0}…{1}"] = "Range {0}…{1}",
        ["Sin límites conocidos"] = "No known limits",
        ["Ninguno"] = "None",
        ["Desconocido"] = "Unknown",
        ["Asignación conservada ({0}/{1})"] = "Kept assignment ({0}/{1})",
        ["Cancelar"] = "Cancel",
        ["Aplicar"] = "Apply",
        ["Preset activo de la GP-200: al aplicar, el cambio se envía al pedal. Pulsa Guardar para conservarlo en su memoria."] = "Active GP-200 preset: applying sends the change to the pedal. Press Save to keep it in its memory.",
        ["Este preset es una copia local: al aplicar solo cambia el documento (nada se envía al pedal). Guarda o exporta para conservar el cambio."] = "This preset is a local copy: applying only changes the document (nothing is sent to the pedal). Save or export to keep the change.",
        ["Sin conexión con la GP-200: se edita solo el preset local (nada se envía al pedal). Guarda o exporta para conservar el cambio."] = "Not connected to the GP-200: only the local preset is edited (nothing is sent to the pedal). Save or export to keep the change.",
        ["La asignación EXP {0} no existe en este preset."] = "EXP assignment {0} does not exist in this preset.",
        ["{0}: ese destino no existe en el modelo actual del bloque."] = "{0}: that target does not exist on the block's current model.",
        ["{0} · {1}: «{2}» no es un número."] = "{0} · {1}: “{2}” is not a number.",
        ["{0} · {1}: elige uno de los valores de la lista ({2})."] = "{0} · {1}: choose one of the values in the list ({2}).",
        ["{0} · {1}: {2} está fuera del rango {3}…{4}."] = "{0} · {1}: {2} is outside the range {3}…{4}.",
        ["No se cambió nada."] = "Nothing was changed.",
        ["No hay cambios en las asignaciones EXP. No se cambió nada."] = "No changes in the EXP assignments. Nothing was changed.",
        ["No se pudo aplicar: {0}. No se cambió nada."] = "Could not apply: {0}. Nothing was changed.",
        ["Asignaciones EXP cambiadas: {0}."] = "EXP assignments changed: {0}.",
        ["Se envía a la GP-200: pulsa Guardar para conservarlo en su memoria."] = "It is sent to the GP-200: press Save to keep it in its memory.",
        ["Cambio aplicado a la copia local: puedes deshacerlo; guarda o exporta para conservarlo."] = "Change applied to the local copy: you can undo it; save or export to keep it.",
    };
}
