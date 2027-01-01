using System.Globalization;

namespace Gp200.Replica;

/// <summary>The three EXP banks of a preset, in the record order of the model (<c>Assignment.Slot &gt;&gt; 4</c>).</summary>
internal enum ExpressionBank : byte { Exp1ModeA = 0, Exp1ModeB = 1, Exp2 = 2 }

/// <summary>A value a parameter takes from a list instead of a free number: a switch (OFF / ON) or a menu (e.g. a note division).</summary>
internal sealed record ExpressionChoice(string Name, float Value);

/// <summary>
/// What an EXP end point may be for one target: numbers inside [<see cref="Low"/>, <see cref="High"/>] (the parameter's own bounds, the same the
/// upstream patch window checks), or one of <see cref="Choices"/>. Nothing known (no target, or a parameter the catalog does not declare) = any finite number.
/// </summary>
internal sealed record ExpressionRange(float? Low, float? High, IReadOnlyList<ExpressionChoice> Choices)
{
    internal static readonly ExpressionRange Free = new(null, null, []);
    internal bool HasBounds => Low is not null && High is not null;
    internal bool IsChoice => Choices.Count > 0;
}

/// <summary>One of the 9 EXP assignments of a preset (3 per bank): its target and its two end points (<see cref="Min"/> = heel / <c>End0</c>, <see cref="Max"/> = toe / <c>End1</c>).</summary>
internal sealed record ExpressionRow(byte Slot, ExpressionBank Bank, int Index, byte Module, ushort Parameter, float Min, float Max, string TargetLabel, ExpressionRange Range)
{
    internal bool IsNone => Module == ExpressionAssignments.None;
    internal string Label => ExpressionAssignments.RowLabel(Bank, Index);
}

internal sealed record ExpressionModuleOption(byte Module, string Label);
internal sealed record ExpressionParameterOption(ushort Parameter, string Name);

/// <summary>What the dialog holds for one row: a target and the two end points as typed (a number, or the value of a choice).</summary>
internal sealed record ExpressionDraft(byte Slot, byte Module, ushort Parameter, string Min, string Max);

/// <summary>A refused value: which row and end point, and the text the user reads.</summary>
internal sealed record ExpressionIssue(byte Slot, bool IsMax, string Message);

internal enum ExpressionStatus { Applied, Unchanged, Invalid, Failed }

internal sealed record ExpressionOutcome(ExpressionStatus Status, string Message, IReadOnlyList<ExpressionIssue> Issues, int Changed)
{
    internal bool Done => Status == ExpressionStatus.Applied;
}

/// <summary>
/// EXP assignments of the open preset (odd/tasks/live-studio-ideas.md S6): the logic behind the "Expresión (EXP)…" dialog, UI-free and free of MIDI.
/// It does not re-implement the protocol: a change is a call of the upstream model (<c>PresetDocument.SetDestination</c> for the target, <c>SetExpression</c>
/// for the end points, the parameter's <c>Bounds</c> for the limits — what <c>app/Editor/Source/UI/PatchSettingsWindow.cs</c> does) handed to the edit path
/// of the caller. The editor's own <c>Edit</c> is that path: a live preset queues the diff for the pedal (the upstream <c>LiveEditing</c> sends the EXP
/// destination and end point frames), a local one gets an undo step and the unsaved mark, and the normal save stores it.
/// </summary>
internal static class ExpressionAssignments
{
    /// <summary>The module byte of "no target".</summary>
    internal const byte None = 255;

    internal static string BankLabel(ExpressionBank bank) => bank switch
    {
        ExpressionBank.Exp1ModeA => MacText.T("EXP 1 · Modo A"),
        ExpressionBank.Exp1ModeB => MacText.T("EXP 1 · Modo B"),
        _ => "EXP 2", // the same in both languages
    };

    internal static string RowLabel(ExpressionBank bank, int index) => string.Format(MacText.T("{0} · destino {1}"), BankLabel(bank), index + 1);

    /// <summary>The assignments in bank order (A, B, EXP 2) and, inside a bank, record order.</summary>
    internal static IReadOnlyList<ExpressionRow> Read(PresetDocument document, Catalog catalog) =>
        document.Expression.OrderBy(a => a.Slot).Select(a => Row(document, catalog, a)).ToList();

    static ExpressionRow Row(PresetDocument document, Catalog catalog, Assignment a) =>
        new(a.Slot, (ExpressionBank)Math.Min(a.Slot >> 4, 2), a.Slot & 15, a.Module, a.Parameter, a.End0, a.End1, TargetLabel(document, catalog, a.Module, a.Parameter), RangeOf(document, catalog, a.Module, a.Parameter));

    static string ModuleLabel(PresetDocument document, Catalog catalog, int module) =>
        catalog.IsMx42 ? $"{module + 1:00} · {catalog.FamilyLabel(module, document.GetEffect(module).Code)}" : PresetDocument.Modules[module];

    /// <summary>"AMP · model · Gain", "Ninguno", or "Asignación conservada (m/p)" for a target the dialog does not offer.</summary>
    internal static string TargetLabel(PresetDocument document, Catalog catalog, byte module, ushort parameter)
    {
        if (module == None) return MacText.T("Ninguno");
        if (module >= 11) return string.Format(MacText.T("Asignación conservada ({0}/{1})"), module, parameter);
        var algorithm = catalog.Find(module, document.GetEffect(module).Code);
        return $"{ModuleLabel(document, catalog, module)} · {algorithm?.Name ?? MacText.T("Desconocido")} · {algorithm?.Assignment(parameter)?.Name ?? string.Format(MacText.T("Parámetro {0}"), parameter)}";
    }

    /// <summary>The limits and choices of a target; free when there is no target or the catalog does not declare the parameter (upstream checks nothing then either).</summary>
    internal static ExpressionRange RangeOf(PresetDocument document, Catalog catalog, byte module, ushort parameter)
    {
        if (module >= 11) return ExpressionRange.Free;
        var effect = document.GetEffect(module);
        if (catalog.Find(module, effect.Code)?.Assignment(parameter) is not { } info) return ExpressionRange.Free;
        if (info.Kind == "Switch") return new(0, 1, [new("OFF", 0), new("ON", 1)]);
        if (info.Menus.Count > 0) return new(null, null, info.Menus.Select(m => new ExpressionChoice(m.Name, m.Value)).ToList());
        var (minimum, maximum) = info.Bounds(effect);
        return new(minimum, maximum, []);
    }

    /// <summary>The end points <c>SetDestination</c> writes for a new target (max = parameter maximum, min = parameter minimum): what the dialog offers first.</summary>
    internal static (float Min, float Max) DefaultEnds(PresetDocument document, Catalog catalog, byte module, ushort parameter)
    {
        if (module >= 11 || catalog.Find(module, document.GetEffect(module).Code)?.Assignment(parameter) is not { } info) return (0, 0);
        var (minimum, maximum) = info.Bounds(document.GetEffect(module));
        return (minimum, maximum);
    }

    /// <summary>
    /// The targets a row can take, "no target" first: the modules of the chain with a known model (the upstream menu), plus the row's own target
    /// when the menu would not offer it (<paramref name="keep"/>).
    /// </summary>
    internal static IReadOnlyList<ExpressionModuleOption> Modules(PresetDocument document, Catalog catalog, ExpressionRow? keep = null)
    {
        var options = new List<ExpressionModuleOption> { new(None, MacText.T("Ninguno")) };
        for (byte module = 0; module < 11; module++)
            if (catalog.Find(module, document.GetEffect(module).Code) is not null)
                options.Add(new(module, ModuleLabel(document, catalog, module)));
        if (keep is { IsNone: false } && options.All(o => o.Module != keep.Module))
            options.Add(new(keep.Module, string.Format(MacText.T("Asignación conservada ({0}/{1})"), keep.Module, keep.Parameter)));
        return options;
    }

    /// <summary>The parameters of a module's model the pedal can assign (its catalog list), and the row's own parameter when the list lacks it.</summary>
    internal static IReadOnlyList<ExpressionParameterOption> Parameters(PresetDocument document, Catalog catalog, byte module, ExpressionRow? keep = null)
    {
        var options = new List<ExpressionParameterOption>();
        if (module < 11 && catalog.Find(module, document.GetEffect(module).Code) is { } algorithm)
            options.AddRange(algorithm.Parameters.Select(p => new ExpressionParameterOption((ushort)algorithm.AssignmentIndex(p), p.Name)));
        if (keep is { IsNone: false } && keep.Module == module && options.All(o => o.Parameter != keep.Parameter))
            options.Add(new(keep.Parameter, string.Format(MacText.T("Parámetro {0}"), keep.Parameter)));
        return options;
    }

    /// <summary>Round-trip text of an end point (the form the upstream window shows).</summary>
    internal static string Format(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>A number as typed: a decimal comma is accepted, NaN and infinity are not.</summary>
    internal static bool TryParse(string? text, out float value)
    {
        value = 0;
        return text is not null && float.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
    }

    /// <summary>The refused values among the rows the draft changes (a row left as it is is never checked: an old preset may store what the bounds would refuse).</summary>
    internal static IReadOnlyList<ExpressionIssue> Validate(PresetDocument document, Catalog catalog, IReadOnlyList<ExpressionDraft> drafts) =>
        Plan(document, catalog, drafts, out _);

    static List<ExpressionIssue> Plan(PresetDocument document, Catalog catalog, IReadOnlyList<ExpressionDraft> drafts, out List<Change> changes)
    {
        changes = [];
        var issues = new List<ExpressionIssue>();
        var rows = Read(document, catalog).ToDictionary(r => r.Slot);
        foreach (var draft in drafts)
        {
            if (!rows.TryGetValue(draft.Slot, out var row))
            {
                issues.Add(new(draft.Slot, false, string.Format(MacText.T("La asignación EXP {0} no existe en este preset."), draft.Slot)));
                continue;
            }
            bool none = draft.Module == None;
            bool targetChanged = row.IsNone != none || !none && (row.Module != draft.Module || row.Parameter != draft.Parameter);
            if (none)
            {
                if (targetChanged) changes.Add(new(row, None, 0, 0, 0));
                continue;
            }
            ExpressionRange range;
            if (targetChanged)
            {
                var algorithm = draft.Module < 11 ? catalog.Find(draft.Module, document.GetEffect(draft.Module).Code) : null;
                if (algorithm?.Assignment(draft.Parameter) is null)
                {
                    issues.Add(new(draft.Slot, false, string.Format(MacText.T("{0}: ese destino no existe en el modelo actual del bloque."), row.Label)));
                    continue;
                }
                range = RangeOf(document, catalog, draft.Module, draft.Parameter);
            }
            else range = row.Range;
            int before = issues.Count;
            float? min = Check(row, range, draft.Min, false, targetChanged ? null : row.Min, issues), max = Check(row, range, draft.Max, true, targetChanged ? null : row.Max, issues);
            if (issues.Count > before || min is null || max is null) continue;
            bool same = !targetChanged && BitConverter.SingleToInt32Bits(min.Value) == BitConverter.SingleToInt32Bits(row.Min) && BitConverter.SingleToInt32Bits(max.Value) == BitConverter.SingleToInt32Bits(row.Max);
            if (!same) changes.Add(new(row, draft.Module, draft.Parameter, min.Value, max.Value, targetChanged));
        }
        return issues;
    }

    sealed record Change(ExpressionRow Row, byte Module, ushort Parameter, float Min, float Max, bool TargetChanged = true);

    /// <summary>One end point: a finite number inside the parameter's bounds, or one of its choices (or exactly what <paramref name="stored"/> already holds). Null = refused (the reason is in <paramref name="issues"/>).</summary>
    static float? Check(ExpressionRow row, ExpressionRange range, string text, bool isMax, float? stored, List<ExpressionIssue> issues)
    {
        string field = isMax ? MacText.T("Máx") : MacText.T("Mín");
        if (!TryParse(text, out float value))
        {
            issues.Add(new(row.Slot, isMax, string.Format(MacText.T("{0} · {1}: «{2}» no es un número."), row.Label, field, text)));
            return null;
        }
        // The value the preset already holds is not a change, whatever the bounds say about it.
        if (stored is { } current && BitConverter.SingleToInt32Bits(current) == BitConverter.SingleToInt32Bits(value)) return value;
        if (range.IsChoice)
        {
            if (range.Choices.Any(c => c.Value == value)) return value;
            issues.Add(new(row.Slot, isMax, string.Format(MacText.T("{0} · {1}: elige uno de los valores de la lista ({2})."), row.Label, field, string.Join(", ", range.Choices.Select(c => c.Name)))));
            return null;
        }
        if (range.HasBounds && (value < range.Low || value > range.High))
        {
            issues.Add(new(row.Slot, isMax, string.Format(MacText.T("{0} · {1}: {2} está fuera del rango {3}…{4}."), row.Label, field, Format(value), Format(range.Low!.Value), Format(range.High!.Value))));
            return null;
        }
        return value;
    }

    /// <summary>
    /// Checks every changed row and, when all are valid, hands ONE mutation of all of them to <paramref name="edit"/> (the editor's <c>Edit</c>: one history
    /// step, one queued live update). Nothing is sent to <paramref name="edit"/> when a value is refused, when nothing changed, and nothing is left half done
    /// when <paramref name="edit"/> throws (the editor applies a candidate copy and keeps it only when the whole mutation and the live checks pass).
    /// </summary>
    internal static ExpressionOutcome Apply(PresetDocument document, Catalog catalog, IReadOnlyList<ExpressionDraft> drafts, Action<Action<PresetDocument>> edit)
    {
        var issues = Plan(document, catalog, drafts, out var changes);
        if (issues.Count > 0)
            return new(ExpressionStatus.Invalid, string.Join(Environment.NewLine, issues.Select(i => i.Message)) + " " + MacText.T("No se cambió nada."), issues, 0);
        if (changes.Count == 0)
            return new(ExpressionStatus.Unchanged, MacText.T("No hay cambios en las asignaciones EXP. No se cambió nada."), [], 0);
        try
        {
            edit(target =>
            {
                foreach (var change in changes)
                {
                    // The target first (upstream SetDestination also resets the end points to the parameter's bounds), then the end points the user chose.
                    if (change.TargetChanged) target.SetDestination(false, change.Row.Slot, change.Module, change.Parameter, catalog);
                    if (change.Module != None) target.SetExpression(change.Row.Slot, change.Max, change.Min);
                }
            });
        }
        catch (Exception error)
        {
            return new(ExpressionStatus.Failed, string.Format(MacText.T("No se pudo aplicar: {0}. No se cambió nada."), error.Message.Trim().TrimEnd('.')), [], 0);
        }
        return new(ExpressionStatus.Applied, string.Format(MacText.T("Asignaciones EXP cambiadas: {0}."), changes.Count), [], changes.Count);
    }
}
