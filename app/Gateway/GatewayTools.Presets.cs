// Our own (odd/tasks/gateway-presets-resources.md S1, S2): read_preset, a structured read of one stored preset, and the
// NAM slots of the inventory. Read-only, no approval. The preset comes from the bank read read_slot uses; model names,
// parameter names and ranges come from the catalog of the session (the detected firmware's); the Scene summary uses the
// same transactional bank export as read_scenes (the pedal loads the slot for a moment and goes back to the active
// preset), without saving a .gpscene file. IR / NAM / SnapTone selections are model codes, not parameter words
// (see ResourceOf).
using System.Text.Json;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    // ---------- read_preset (S1) ----------

    async Task<object> ReadPresetAsync(JsonElement arguments)
    {
        int slot = Slot(arguments);
        return await WithPedal("read_preset", async session =>
        {
            byte[] bytes = await session.Bank.ReadAsync(slot);
            var document = new PresetDocument(bytes);
            var catalog = session.Catalog;
            // The same export round trip as read_scenes (loads the slot, reads its bank, selects the active preset again).
            SceneBank? bank = session.Scenes is { } scenes ? await ReadScenes(session, scenes, slot) : null;
            var names = new ResourceNames(session);
            var blocks = new List<object>();
            for (int module = 0; module < PresetDocument.Modules.Length; module++)
                blocks.Add(await PresetBlock(document, catalog, module, names));
            var preset = new Dictionary<string, object?>
            {
                ["slot"] = slot,
                ["position"] = BankService.Position(slot),
                ["name"] = document.Name,
                ["author"] = document.Author,
                ["tempo"] = (int)document.Tempo,
                ["catalog"] = catalog.IsMx42 ? "MX42" : "Stock",
                ["firmware"] = session.Detected.IsCustom ? "Custom" : "Stock (Custom no detectado)",
                ["chain"] = document.Chain.Select(m => PresetDocument.Modules[m]).ToList(),
                ["routing"] = PresetRouting(document, catalog),
                ["blocks"] = blocks,
                ["scenes"] = bank is null ? new { available = false, note = NoScenes } : SceneSummary(document, catalog, bank, session.Detected.SupportsSceneNames),
            };
            if (CatalogWarning(session) is { } warning) preset["warning"] = warning;
            return (object)preset;
        });
    }

    /// <summary>The model names are the catalog's: when it is not the detected firmware's, say so instead of refusing a read.</summary>
    static string? CatalogWarning(IPedalSession session)
    {
        bool mx42 = session.Catalog.IsMx42, custom = session.Detected.IsCustom;
        if (mx42 == custom) return null;
        return mx42
            ? "El catálogo en uso es el Custom (MX42) pero la pedalera no responde como Custom: los nombres de modelo y de parámetros pueden no ser fiables."
            : "La pedalera responde como Custom pero el catálogo en uso es el Stock (reinicia la app con el perfil Custom): los nombres de modelo y de parámetros pueden no ser fiables.";
    }

    static object PresetRouting(PresetDocument document, Catalog catalog)
    {
        byte[] raw = document.RoutingRaw;
        bool dual = ChainEdits.Dual(document);
        var routing = new Dictionary<string, object> { ["dualChain"] = dual, ["send"] = (int)raw[0], ["return"] = (int)raw[1], ["loopMode"] = (int)document.FxLoopMode };
        if (dual)
        {
            try
            {
                var groups = ChainEdits.Groups(document, catalog.IsMx42);
                string[] names = ["pre", "a", "b", "post"];
                routing["branches"] = names.Zip(groups).ToDictionary(pair => pair.First, pair => pair.Second.Select(m => PresetDocument.Modules[m]).ToList());
            }
            catch (Exception error) when (error is ArgumentException or IndexOutOfRangeException)
            {
                routing["note"] = "Las ramas de Dual Chain no se pudieron calcular con la configuración guardada.";
            }
        }
        return routing;
    }

    async Task<object> PresetBlock(PresetDocument document, Catalog catalog, int module, ResourceNames names)
    {
        var effect = document.GetEffect(module);
        var algorithm = catalog.Find(module, effect.Code);
        var block = new Dictionary<string, object?>
        {
            ["index"] = module,
            ["module"] = PresetDocument.Modules[module],
            ["model"] = algorithm?.Name,
            ["code"] = $"0x{effect.Code:x8}",
            ["enabled"] = effect.Enabled,
            ["parameters"] = algorithm is { ParametersKnown: true, IsNone: false }
                ? algorithm.Parameters.OrderBy(p => p.Slot).Where(p => p.Slot < effect.Parameters.Length).Select(p => ParameterRow(p, effect)).ToList()
                : new List<object>(),
        };
        if (ResourceOf(catalog, module, effect.Code) is var (kind, resourceSlot))
            block[kind] = await names.Describe(kind, resourceSlot);
        return block;
    }

    static object ParameterRow(ParameterInfo info, Effect effect)
    {
        float value = effect.Parameters[info.Slot];
        var row = new Dictionary<string, object> { ["name"] = info.Name, ["value"] = Math.Round((double)value, 4) };
        if (info.Menus.Count > 0)
        {
            row["option"] = info.Menus.FirstOrDefault(m => m.Value == value)?.Name ?? "(valor fuera de las opciones)";
            return row;
        }
        var (minimum, maximum) = info.Bounds(effect);
        row["min"] = Math.Round((double)minimum, 4);
        row["max"] = Math.Round((double)maximum, 4);
        if (info.Unit.Length > 0) row["unit"] = info.Unit.Trim();
        return row;
    }

    /// <summary>
    /// A user IR, a NAM model or a SnapTone is not a parameter word: it is the block's model code (the same codes the app's
    /// catalog uses, Catalog.UpdateUserIrNames / UpdateSnapToneNames and Mx42NamService "0xea0b0000 | slot"):
    /// CAB code 0x0a100000 + n (n 0-19) = USER IR n+1; code 0x0f000000 + n (n 0-9) = SnapTone n+1 (0-4 in AMP, 5-9 in DST);
    /// code 0xea0b0000 + n (n 0-31) = NAM n+1 (Custom, any block).
    /// </summary>
    internal static (string Kind, int Slot)? ResourceOf(int module, uint code)
    {
        if (module == 5 && code >> 20 == 0x0a1 && (code & 0xfffff) < 20) return ("userIr", (int)(code & 0xfffff) + 1);
        if (code >> 24 == 0x0f && (code & 0xffffff) is var n && (module == 3 && n < 5 || module == 2 && n is >= 5 and < 10)) return ("snapTone", (int)n + 1);
        if ((code & 0xffff0000) == 0xea0b0000 && (code & 0xffff) < 32) return ("nam", (int)(code & 0xffff) + 1);
        return null;
    }

    /// <summary>
    /// <see cref="ResourceOf(int, uint)"/> for what a preset READ from the pedal holds (roadmap-songs-live L11): the pedal may report a resource by its
    /// universal wire code (0xe9 | family &lt;&lt; 16 | ordinal, in any block) instead of the native one, so on the Custom catalog the block is also identified by
    /// family and ordinal, the same identity the catalog resolves the model name with: family 5 ordinals 70-89 = USER IR 1-20, family 3 ordinals 71-75 =
    /// SnapTone 1-5 (AMP), family 2 ordinals 38-42 = SnapTone 6-10 (DST), family 11 ordinals 0-31 = NAM 1-32.
    /// </summary>
    internal static (string Kind, int Slot)? ResourceOf(Catalog catalog, int module, uint code)
    {
        if (ResourceOf(module, code) is { } native) return native;
        if (!catalog.IsMx42 || catalog.Identity(module, code) is not { Known: true, IsNone: false } id) return null;
        return (id.EffectiveFamily, id.Ordinal) switch
        {
            (5, >= 70 and < 90) => ("userIr", id.Ordinal - 69),
            (3, >= 71 and < 76) => ("snapTone", id.Ordinal - 70),
            (2, >= 38 and < 43) => ("snapTone", id.Ordinal - 32),
            (11, >= 0 and < 32) => ("nam", id.Ordinal + 1),
            _ => null,
        };
    }

    /// <summary>The names of the IR, SnapTone and NAM slots a preset uses, each catalog read from the pedal only if the preset needs it.</summary>
    sealed class ResourceNames(IPedalSession session)
    {
        IReadOnlyList<IrSlot>? ir;
        IReadOnlyList<SnapToneSlot>? snapTone;
        IReadOnlyList<NamSlotName>? nam;
        readonly Dictionary<string, string> failures = [];

        async Task<T?> Read<T>(string kind, Func<Task<T>> read) where T : class
        {
            try { return await read(); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                failures[kind] = (error is GatewayRefusal ? error.Message.Replace(NothingSent, "", StringComparison.Ordinal) : error.Message).Trim();
                ConnectionLog.Write($"gateway read_preset: {kind} names not read", error);
                return null;
            }
        }

        public async Task<object> Describe(string kind, int slot)
        {
            object Unnamed(string note) => new { slot, name = (string?)null, note };
            switch (kind)
            {
                case "userIr":
                    if (ir is null && !failures.ContainsKey(kind)) ir = await Read(kind, () => IrCatalog(session));
                    return ir?.FirstOrDefault(s => s.Index == slot - 1) is { } irSlot ? new { slot, occupied = IrOccupied(irSlot), name = irSlot.Name }
                        : Unnamed($"No se pudo leer el catálogo IR: {failures.GetValueOrDefault(kind) ?? "la ranura no está en el catálogo"}.");
                case "snapTone":
                    if (snapTone is null && !failures.ContainsKey(kind)) snapTone = await Read(kind, () => SnapToneCatalog(session));
                    return snapTone?.FirstOrDefault(s => s.Index == slot - 1) is { } toneSlot ? new { slot, occupied = toneSlot.State == 0, name = toneSlot.Name }
                        : Unnamed($"No se pudo leer el catálogo SnapTone: {failures.GetValueOrDefault(kind) ?? "la ranura no está en el catálogo"}.");
                default:
                    if (!session.Detected.Has(FirmwareFlags.NamNames)) return Unnamed(NamNotReported);
                    if (nam is null && !failures.ContainsKey(kind)) nam = await Read(kind, session.Resources.ReadNamAsync);
                    return nam?.FirstOrDefault(s => s.Slot == slot) is { } namSlot ? new { slot, occupied = namSlot.Occupied, name = namSlot.Name }
                        : Unnamed($"No se pudieron leer los nombres NAM: {failures.GetValueOrDefault(kind) ?? "la ranura no está en el inventario"}.");
            }
        }
    }

    const string NamNotReported = "Este firmware no informa los nombres NAM (capacidad NamNames): se sabe la ranura, no el nombre.";

    // ---------- Scene summary ----------

    /// <summary>Per Scene A-H, only what differs from BASE: owned parameter values and block switches, in the shape write_scene takes.</summary>
    static object SceneSummary(PresetDocument document, Catalog catalog, SceneBank bank, bool names)
    {
        var view = bank.View;
        if (!view.HasScenes) return new { available = true, count = 0, sceneNames = names, scenes = Array.Empty<object>() };
        var baseState = view.Base ?? [.. Enumerable.Range(0, 11).Select(m => document.GetEffect(m)).Select(e => new SceneBlockState(e.Enabled, e.Parameters))];
        string Name(int module, int word) => catalog.Find(module, document.GetEffect(module).Code)?.Parameters.FirstOrDefault(p => p.Slot == word)?.Name ?? $"palabra {word}";
        object Changes(SceneBlockState[] scene)
        {
            var changes = new List<object>();
            for (int m = 0; m < 11; m++)
            {
                string label = Label(document, catalog, m);
                if (scene[m].Enabled != baseState[m].Enabled) changes.Add(new { module = label, enabled = scene[m].Enabled });
                for (int i = 0; i < 15; i++)
                    if (view.Owns(m, i) && BitConverter.SingleToInt32Bits(scene[m].Values[i]) != BitConverter.SingleToInt32Bits(baseState[m].Values[i]))
                        changes.Add(new { module = label, parameter = Name(m, i), @base = Math.Round((double)baseState[m].Values[i], 4), value = Math.Round((double)scene[m].Values[i], 4) });
            }
            return changes;
        }
        return new
        {
            available = true,
            count = view.Count,
            sceneNames = names,
            active = view.Active is >= 0 and < 8 ? SceneLetter(view.Active) : "BASE",
            owned = Enumerable.Range(0, 11).Where(m => view.Owned[m] != 0).Select(m => new
            {
                module = Label(document, catalog, m),
                parameters = Enumerable.Range(0, 15).Where(i => view.Owns(m, i)).Select(i => Name(m, i)),
            }),
            // Custom 0.8.5: the Scene's name on the pedal ("letter" = none), as write_scene takes it; 0.8.4 has no «name».
            scenes = view.Scenes.Select((scene, i) => names
                ? (object)new { scene = SceneLetter(i), name = view.NameOf(i) ?? SceneNameCatalog.Letter, changes = Changes(scene) }
                : new { scene = SceneLetter(i), changes = Changes(scene) }),
        };
    }

    // ---------- NAM slots in the inventory (S2) ----------

    /// <summary>The inventory's NAM section: the 32 slots when the firmware reports NAM names, otherwise why not (the pedal is not asked).</summary>
    static async Task<object> NamSection(IPedalSession session)
    {
        if (!session.Detected.Has(FirmwareFlags.NamNames)) return new { available = false, note = NamNotReported };
        try
        {
            var slots = await session.Resources.ReadNamAsync();
            return new { available = true, slots = slots.Select(s => new { slot = s.Slot, occupied = s.Occupied, name = s.Name }).ToList() };
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or IOException or TimeoutException)
        {
            ConnectionLog.Write("gateway inventory: NAM names not read", error);
            return new { available = true, error = error.Message };
        }
    }
}
