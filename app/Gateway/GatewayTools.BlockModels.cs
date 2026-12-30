// Our own (odd/tasks/gateway-presets-resources.md S3, S4): change the model of one block of a stored preset, and assign a user
// IR (CAB), a SnapTone (AMP / DST) or a NAM (AMP) to it. Both are the same edit as picking that model in the app
// (PresetDocument.SetAlgorithm, which puts the block's parameters on the new model's factory defaults) followed by the guarded
// write of edit_preset: journal, dialog listing "AMP J-120 CL -> ...", readback, undo_last_write.
// An IR / SnapTone / NAM is not a parameter word: it is the block's model code (CAB 0x0a100000 + n, SnapTone 0x0f000000 + n,
// NAM 0xea0b0000 | (k - 1), see ResourceOf), so assigning one is a model change that also checks the slot is occupied.
// Scenes: the upstream Scene bundle ties every block's key and ownership mask to its model (Mx42PresetBundle.Validate,
// "Scene effective family/algorithm does not match PRST"), so a bank cannot follow a block whose model changes. The write keeps
// the app's rule for "blocks change" (write_preset with other blocks): the bank is cleared, the dialog says so (and so a grant
// never skips it), and undo_last_write brings the preset and its bank back from the journal.
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    static IEnumerable<ToolDefinition> BlockDefinitions() =>
    [
        new("set_block_model", "Cambia el modelo de un bloque de un preset guardado (p. ej. AMP «Tweedy» -> otro amplificador), como elegirlo en la app: el modelo se valida contra el catálogo del firmware detectado y los parámetros de ese bloque pasan a los valores de fábrica del modelo nuevo (se pierden los actuales; el diálogo lo dice). Misma escritura protegida que edit_preset (diario, diálogo de macOS con «AMP J-120 CL -> …», relectura) y undo_last_write lo deshace. Si el preset tiene escenas, el cambio de modelo las borra (un banco de escenas no puede seguir a otro modelo): el diálogo lo avisa, siempre se muestra aunque haya permiso del modo agente, y undo_last_write las restaura. Se niega, sin escribir, con un modelo desconocido, el que el bloque ya tiene, NONE (apaga el bloque con edit_preset) o un IR de usuario / SnapTone / NAM (usa set_block_resource).",
            Schema(("slot", "slot", SlotHelp, true), ("module", ModuleSchema(), ModuleHelp, true),
                ("model", "string", "Nombre del modelo como en la app (p. ej. \"Tweedy\", sin distinguir mayúsculas) o su código \"0x…\". La refusal lista los modelos que el firmware ofrece para ese bloque.", true))),
        new("set_block_resource", "Asigna a un bloque un IR de usuario (CAB), un SnapTone (AMP 1-5, DST 6-10) o un NAM (AMP): en la pedalera son el modelo del bloque. La ranura debe existir y estar ocupada según el inventario (sube antes el archivo con upload_ir / upload_snaptone / upload_nam). Indica exactamente uno de ir, snaptone o nam. Misma escritura protegida y mismos avisos que set_block_model (parámetros a valores de fábrica, escenas borradas y restauradas por undo_last_write). El NAM necesita firmware Custom que informe los nombres NAM.",
            Schema(("slot", "slot", SlotHelp, true), ("module", ModuleSchema(), "Bloque: CAB para un IR, AMP para un NAM o un SnapTone 1-5, DST para un SnapTone 6-10 (o su índice 3, 5, 2).", true),
                ("ir", "integer", "Ranura USER IR 1-20 (solo en CAB).", false),
                ("snaptone", "integer", "Ranura SnapTone 1-10 como en inventory (1-5 en AMP, 6-10 en DST).", false),
                ("nam", "integer", "Ranura NAM 1-32 como en inventory (solo en AMP).", false))),
    ];

    static string Nam(int slot) => $"NAM {slot + 1:00}";

    /// <summary>The block name (PRE … VOL) as the refusals say it; the dialog lines use the model's own label like edit_preset.</summary>
    static string BlockName(int module) => PresetDocument.Modules[module];

    static JsonElement RequiredModule(JsonElement arguments)
    {
        if (arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("module", out var module) && module.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            return module.Clone();
        throw new GatewayRefusal($"Falta el argumento «module»: {string.Join(", ", PresetDocument.Modules)}, el nombre del modelo que tiene o su índice 0-10." + NothingSent);
    }

    [GeneratedRegex(@"^\s*(user\s*ir|snaptone|nam)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ResourceModelName();

    const string UseResourceTool = "Los IR de usuario, SnapTone y NAM no se eligen como un modelo: usa set_block_resource (comprueba que la ranura está ocupada).";

    /// <summary>FX Lab effects and Drop Tune are not offered to agents (FX Lab is not exposed in this version).</summary>
    static bool NotForAgents(AlgorithmInfo model) => model.Code >> 24 == 0xeb || model.Code is 0x0400f084 or 0xe9000020;

    /// <summary>
    /// The model the app's picker offers for this block (<c>Catalog.ForModule</c>) that the text names: by name (any case) or by its
    /// hexadecimal code. Refuses, writing nothing, an unknown or ambiguous name, an empty block (NONE), the block's current model,
    /// a user IR / SnapTone / NAM and the effects agents never place.
    /// </summary>
    static AlgorithmInfo ChosenModel(Catalog catalog, PresetDocument document, int module, string text) =>
        ChooseModel(catalog.ForModule(module), module, document.GetEffect(module).Code, text);

    /// <summary>The choice itself over the models a block offers and the code it holds now (kept apart so the refusals are testable with any catalog entry).</summary>
    internal static AlgorithmInfo ChooseModel(IReadOnlyList<AlgorithmInfo> offered, int module, uint currentCode, string text)
    {
        text = text.Trim();
        string block = BlockName(module);
        bool byCode = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _);
        uint code = byCode ? uint.Parse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;
        if (byCode && ResourceOf(module, code) is not null) throw new GatewayRefusal(UseResourceTool + NothingSent);
        var matches = offered.Where(a => byCode ? a.Code == code : string.Equals(a.Name.Trim(), text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
        {
            if (!byCode && ResourceModelName().IsMatch(text)) throw new GatewayRefusal(UseResourceTool + NothingSent);
            var choices = offered.Where(a => a.ParametersKnown && !a.IsNone && ResourceOf(module, a.Code) is null && !NotForAgents(a)).Select(a => a.Name);
            throw new GatewayRefusal($"{block} no tiene el modelo «{text}»; modelos de {block} en este firmware: {string.Join(", ", choices)}." + NothingSent);
        }
        if (matches.Any(a => ResourceOf(module, a.Code) is not null)) throw new GatewayRefusal(UseResourceTool + NothingSent); // the catalog names every user IR "User IR"
        if (matches.Count > 1)
            throw new GatewayRefusal($"«{text}» es ambiguo en {block} ({string.Join(", ", matches.Select(a => $"0x{a.Code:x8}"))}); indica el código «0x…» del modelo." + NothingSent);
        var found = matches[0];
        if (found.IsNone)
            throw new GatewayRefusal($"Dejar {block} vacío (modelo NONE) no se hace con set_block_model: apaga el bloque con edit_preset ({{\"module\": \"{block}\", \"enabled\": false}})." + NothingSent);
        if (NotForAgents(found))
            throw new GatewayRefusal($"«{found.Name}» es un efecto FX Lab / Drop Tune: los agentes no lo asignan; elígelo en la app." + NothingSent);
        if (!found.ParametersKnown)
            throw new GatewayRefusal($"No se conocen los parámetros de «{found.Name}» en el catálogo de la pedalera: no se puede poner sus valores de fábrica." + NothingSent);
        if (currentCode == found.Code)
            throw new GatewayRefusal($"{block} ya tiene el modelo «{found.Name}»." + NothingSent);
        return found;
    }

    /// <summary>What the model change writes, and the warning the human must read in the dialog (null when there is none).</summary>
    sealed record ModelChange(WritePlan Plan, string? Warning);

    /// <summary>
    /// The preset with <paramref name="target"/> in <paramref name="module"/> through the app's own <c>SetAlgorithm</c> (parameters on the
    /// new model's factory defaults, expression and quick assignments of that block restarted), and the dialog lines for it.
    /// </summary>
    static ModelChange ChangeModel(Catalog catalog, PresetDocument document, int module, AlgorithmInfo target, string change, string shortName, byte[] before, SceneBank? bank)
    {
        string label = Label(document, catalog, module);
        string oldName = catalog.Find(module, document.GetEffect(module).Code)?.Name ?? $"0x{document.GetEffect(module).Code:x8}";
        var after = new PresetDocument(before);
        try { after.SetAlgorithm(module, target); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or InvalidDataException)
        {
            throw new GatewayRefusal($"{BlockName(module)}: {error.Message}." + NothingSent);
        }
        if (after.GetEffect(module).Code != target.Code)
            throw new GatewayRefusal($"{BlockName(module)}: la pedalera no admitió el modelo «{shortName}»." + NothingSent);
        PresetValidator.RequireModels(after, catalog);
        var lines = new List<string>
        {
            $"{label} {oldName} -> {change}",
            $"{label}: los parámetros pasan a los valores de fábrica de «{shortName}» (se pierden los de «{oldName}»)",
        };
        var assignments = AssignmentLines(document, after, module, label);
        lines.AddRange(assignments);
        string? warning = assignments.Count == 0 ? null
            : $"Atención: {assignments.Count} asignación(es) de {label} (EXP o rápidas) se reinician o se quitan con el modelo nuevo; están en la lista de cambios.";
        return new(Plan(after.ToBytes(), lines, before, bank), warning);
    }

    /// <summary>The expression and quick assignments that pointed at <paramref name="module"/> and no longer do (or point at another word).</summary>
    static List<string> AssignmentLines(PresetDocument before, PresetDocument after, int module, string label)
    {
        var lines = new List<string>();
        foreach (var (kind, was, now) in new[] { ("EXP", before.Expression, after.Expression), ("rápida", before.Quick, after.Quick) })
            foreach (var old in was.Where(a => a.Module == module))
            {
                var current = now.FirstOrDefault(a => a.Slot == old.Slot);
                if (current is null || current.Module != module) lines.Add($"{label}: asignación {kind} {old.Slot}, parámetro {old.Parameter} -> sin asignar");
                else if (current.Parameter != old.Parameter) lines.Add($"{label}: asignación {kind} {old.Slot}, parámetro {old.Parameter} -> {current.Parameter}");
            }
        return lines;
    }

    async Task<object> SetBlockModelAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = Slot(arguments);
        var moduleArgument = RequiredModule(arguments);
        string model = RequiredString(arguments, "model");
        string? warning = null;
        return await Locked(() => GuardedWriteAsync("set_block_model", WriteJournal.Write, slot, "set_block_model", null, RequireFirmware,
            (session, before, bank) =>
            {
                var catalog = session.Catalog;
                var document = new PresetDocument(before);
                PresetValidator.RequireModels(document, catalog);
                int module = Module(document, catalog, moduleArgument);
                var target = ChosenModel(catalog, document, module, model);
                var change = ChangeModel(catalog, document, module, target, target.Name, target.Name, before, bank);
                warning = change.Warning;
                return change.Plan;
            },
            (position, before, after, folder) => new ApprovalRequest("GP-200 · Cambio de modelo del agente",
                $"Un agente quiere cambiar el modelo de un bloque del preset «{before}» en la posición {position}. Los parámetros de ese bloque pasan a los valores de fábrica del modelo nuevo.\n\nCopia previa de la posición en:\n{folder}\n\n{Apply}"),
            (session, before, bank) => warning, cancel));
    }

    // ---------- set_block_resource (S4) ----------

    /// <summary>Exactly one of ir (1-20), snaptone (1-10), nam (1-32), a whole number in range.</summary>
    static (string Kind, int Number) ResourceArgument(JsonElement arguments)
    {
        var given = new[] { ("ir", 20), ("snaptone", 10), ("nam", 32) }
            .Where(r => arguments.TryGetProperty(r.Item1, out var value) && value.ValueKind != JsonValueKind.Null).ToList();
        if (given.Count != 1)
            throw new GatewayRefusal("Indica exactamente uno de «ir» (USER IR 1-20, en CAB), «snaptone» (1-10, en AMP o DST) o «nam» (1-32, en AMP)." + NothingSent);
        var (kind, count) = given[0];
        var number = arguments.GetProperty(kind);
        if (number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out int n) && n >= 1 && n <= count) return (kind, n);
        throw new GatewayRefusal($"«{kind}» es la ranura 1 … {count}." + NothingSent);
    }

    /// <summary>The 32 NAM slots from the pedal (S2's reader); a firmware that does not report them cannot say which slots are occupied.</summary>
    static async Task<IReadOnlyList<NamSlotName>> NamCatalog(IPedalSession session)
    {
        if (!session.Detected.Has(FirmwareFlags.NamNames))
            throw new GatewayRefusal("No se puede comprobar si la ranura NAM está ocupada: este firmware no informa los nombres NAM (capacidad NamNames)." + NothingSent);
        IReadOnlyList<NamSlotName> slots;
        try { slots = await session.Resources.ReadNamAsync(); }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or IOException or TimeoutException)
        {
            throw new GatewayRefusal($"No se pudieron leer los nombres NAM: {error.Message}." + NothingSent);
        }
        if (slots.Count != 32) throw new GatewayRefusal($"Inventario NAM incompleto ({slots.Count} de 32 ranuras)." + NothingSent);
        return slots;
    }

    const int ModuleDst = 2, ModuleAmp = 3, ModuleCab = 5;

    /// <summary>
    /// The model code of the resource, its label ("USER IR 02") and its installed name, after checking the block takes it and the slot
    /// is occupied in the inventory the pedal reports (IR and SnapTone catalogs, S2's NAM names).
    /// </summary>
    static async Task<(uint Code, string Shown, string Name)> ResolveResource(IPedalSession session, string kind, int number, int module)
    {
        int index = number - 1;
        string block = BlockName(module);
        switch (kind)
        {
            case "ir":
            {
                if (module != ModuleCab) throw new GatewayRefusal($"Un IR de usuario solo va en el bloque CAB, no en {block}." + NothingSent);
                var current = (await IrCatalog(session))[index];
                if (!IrOccupied(current)) throw new GatewayRefusal($"{Ir(index)} está vacía: sube antes un WAV con upload_ir." + NothingSent);
                return (0x0a100000u + (uint)index, Ir(index), Shown(current));
            }
            case "snaptone":
            {
                int expected = index < 5 ? ModuleAmp : ModuleDst;
                if (module != expected)
                {
                    if (module is ModuleAmp or ModuleDst)
                        throw new GatewayRefusal($"SnapTone {number} es de {BlockName(expected)} ({(index < 5 ? "1-5" : "6-10")}); en {block} usa {(index < 5 ? "6-10" : "1-5")}." + NothingSent);
                    throw new GatewayRefusal($"Un SnapTone solo va en AMP (1-5) o DST (6-10), no en {block}." + NothingSent);
                }
                var current = (await SnapToneCatalog(session))[index];
                if (current.State != 0) throw new GatewayRefusal($"{SnapTone(index)} está vacía: sube antes un .clo con upload_snaptone." + NothingSent);
                return (0x0f000000u + (uint)index, SnapTone(index), current.Name);
            }
            default:
            {
                if (module != ModuleAmp) throw new GatewayRefusal($"Un NAM solo va en el bloque AMP, no en {block}." + NothingSent);
                if (!session.Catalog.IsMx42 || !session.Detected.IsCustom)
                    throw new GatewayRefusal("Los NAM necesitan firmware Custom con el catálogo Custom." + NothingSent);
                var current = (await NamCatalog(session)).FirstOrDefault(s => s.Slot == number)
                    ?? throw new GatewayRefusal($"{Nam(index)} no está en el inventario NAM." + NothingSent);
                if (!current.Occupied) throw new GatewayRefusal($"{Nam(index)} está vacía: sube antes un modelo con upload_nam." + NothingSent);
                return (0xea0b0000u | (uint)index, Nam(index), current.Name);
            }
        }
    }

    async Task<object> SetBlockResourceAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = Slot(arguments);
        var moduleArgument = RequiredModule(arguments);
        var (kind, number) = ResourceArgument(arguments);
        string? warning = null, what = null, blockName = null;
        int chosen = -1;
        uint plannedCode = 0;
        string plannedName = "";
        return await Locked(() => GuardedWriteAsync("set_block_resource", WriteJournal.Write, slot, "set_block_resource", null, RequireFirmware,
            async (session, before, bank) =>
            {
                var catalog = session.Catalog;
                var document = new PresetDocument(before);
                PresetValidator.RequireModels(document, catalog);
                int module = Module(document, catalog, moduleArgument);
                blockName = BlockName(module);
                var (code, shown, name) = await ResolveResource(session, kind, number, module);
                var target = catalog.Find(module, code) ?? throw new GatewayRefusal($"El catálogo de la pedalera no ofrece {shown} en {blockName}." + NothingSent);
                if (document.GetEffect(module).Code == code) throw new GatewayRefusal($"{blockName} ya usa {shown}." + NothingSent);
                what = $"{shown} «{name}»";
                (chosen, plannedCode, plannedName) = (module, code, name);
                var change = ChangeModel(catalog, document, module, target, what, shown, before, bank);
                warning = change.Warning;
                return change.Plan;
            },
            (position, before, after, folder) => new ApprovalRequest("GP-200 · Recurso de bloque del agente",
                $"Un agente quiere asignar {what} al bloque {blockName} del preset «{before}» en la posición {position}. Los parámetros de ese bloque pasan a los valores de fábrica del modelo nuevo.\n\nCopia previa de la posición en:\n{folder}\n\n{Apply}"),
            (session, before, bank) => warning, cancel,
            async session =>
            {
                // The dialog can stay open for a long time: the slot may have been emptied or overwritten on the pedal meanwhile.
                try
                {
                    var (code, _, name) = await ResolveResource(session, kind, number, chosen);
                    return code == plannedCode && name == plannedName ? null : $"La ranura {what}";
                }
                catch (GatewayRefusal gone)
                {
                    return $"La ranura {what} (ahora: {gone.Message.Replace(NothingSent, "").Trim().TrimEnd('.')})";
                }
            }));
    }
}
