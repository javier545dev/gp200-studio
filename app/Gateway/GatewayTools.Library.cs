// Our own (odd/tasks/agent-gateway.md S13): the library's bank operations (rename, swap, move) through the app's own
// IPedalBank (BankPedal over upstream BankService; on MX42 the Scene-aware Mx42PresetTransactions), each journaled slot
// by slot (preset and Scene bank), approved, read back, and undone by restoring every touched slot.
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    const string BankTarget = "banco";

    /// <summary>What a touched slot must hold after the operation: a preset (and its Scene bank), or nothing.</summary>
    sealed record SlotExpectation(byte[]? Preset, SceneBank? Scenes, bool Empty = false);

    /// <summary><see cref="Scenes"/> holds the banks that have Scenes; <see cref="Read"/> every bank read, empty ones too (a plan that builds a bank needs the pedal's own empty one).</summary>
    sealed record BankState(Dictionary<int, byte[]> Presets, Dictionary<int, SceneBank> Scenes, Dictionary<int, SceneBank>? Read = null);

    static string BeforeFile(int slot) => $"antes-{BankService.Position(slot)}.prst";
    static string BeforeScenes(int slot) => $"antes-{BankService.Position(slot)}.gpscene";
    static string AfterFile(int slot) => $"despues-{BankService.Position(slot)}.prst";

    [GeneratedRegex("^[\\x20-\\x7e]{1,16}$")]
    private static partial Regex PresetName();

    static string Name(byte[] preset) => new PresetDocument(preset).Name;

    async Task<object> RenamePresetAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = Slot(arguments);
        string name = (arguments.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "").Trim();
        if (!PresetName().IsMatch(name))
            throw new GatewayRefusal("El nombre del preset debe tener de 1 a 16 caracteres ASCII imprimibles (sin tildes ni ñ)." + NothingSent);
        return await Locked(() => BankOperationAsync("rename_preset", WriteJournal.Write, null, [slot],
            (_, state) =>
            {
                byte[] before = state.Presets[slot];
                if (Name(before) == name) throw new GatewayRefusal($"El preset de {BankService.Position(slot)} ya se llama «{name}»." + NothingSent);
                var renamed = new PresetDocument(before);
                renamed.SetGeneral(name, renamed.Volume, renamed.Tempo);
                return ([$"{BankService.Position(slot)}: «{Name(before)}» -> «{name}»"],
                    new() { [slot] = new SlotExpectation(renamed.ToBytes(), state.Scenes.GetValueOrDefault(slot)) },
                    $"Un agente quiere renombrar el preset de la posición {BankService.Position(slot)}.");
            },
            session => session.Bank.RenameAsync(slot, name), cancel));
    }

    async Task<object> SwapPresetsAsync(JsonElement arguments, CancellationToken cancel)
    {
        int first = Slot(arguments, "first"), second = Slot(arguments, "second");
        if (first == second) throw new GatewayRefusal("«first» y «second» son la misma posición." + NothingSent);
        return await Locked(() => BankOperationAsync("swap_presets", WriteJournal.Write, null, [first, second],
            (_, state) => (
                [$"{BankService.Position(first)} «{Name(state.Presets[first])}» <-> {BankService.Position(second)} «{Name(state.Presets[second])}»"],
                new()
                {
                    [first] = new SlotExpectation(state.Presets[second], state.Scenes.GetValueOrDefault(second)),
                    [second] = new SlotExpectation(state.Presets[first], state.Scenes.GetValueOrDefault(first)),
                },
                $"Un agente quiere intercambiar los presets de {BankService.Position(first)} y {BankService.Position(second)}."),
            session => session.Bank.SwapAsync(first, second), cancel));
    }

    async Task<object> MovePresetAsync(JsonElement arguments, CancellationToken cancel)
    {
        int source = Slot(arguments, "source"), destination = Slot(arguments, "destination");
        if (source == destination) throw new GatewayRefusal("«source» y «destination» son la misma posición." + NothingSent);
        bool targetEmpty = false;
        return await Locked(() => BankOperationAsync("move_preset", WriteJournal.Write, null, [source, destination],
            (_, state) =>
            {
                var lines = new List<string> { $"Mover {BankService.Position(source)} «{Name(state.Presets[source])}» -> {BankService.Position(destination)} ({BankService.Position(source)} queda vacía)" };
                if (!targetEmpty)
                    lines.Add($"{BankService.Position(destination)}: se reemplaza «{Name(state.Presets[destination])}»" +
                        (state.Scenes.ContainsKey(destination) ? " y sus escenas" : "") + " (copia en el diario)");
                return (lines,
                    new()
                    {
                        [destination] = new SlotExpectation(state.Presets[source], state.Scenes.GetValueOrDefault(source)),
                        [source] = new SlotExpectation(null, null, Empty: true),
                    },
                    $"Un agente quiere mover el preset de {BankService.Position(source)} a {BankService.Position(destination)}.");
            },
            session => session.Bank.CopyAsync(source, destination, move: true), cancel,
            async session => targetEmpty = await session.Bank.IsEmptyAsync(destination)));
    }

    /// <summary>
    /// The guarded flow for bank operations: every touched slot (and its Scene bank) is journaled, re-read before
    /// writing, and read back against what it must hold after the operation.
    /// </summary>
    Task<object> BankOperationAsync(string tool, string kind, string? undoOf, int[] slots,
        Func<IPedalSession, BankState, (List<string> Lines, Dictionary<int, SlotExpectation> Expected, string What)> plan,
        Func<IPedalSession, Task> operation, CancellationToken cancel, Func<IPedalSession, Task>? before = null,
        Func<IPedalSession, BankState, string?>? warn = null, Func<IPedalSession, Task>? check = null, string? source = null,
        string title = "Biblioteca del agente", Func<IPedalSession, Task>? precheck = null, Func<string?>? incomplete = null,
        Func<IPedalSession, Task<DrumsStage?>>? drums = null, Func<IPedalSession, int?>? namesNeedPersisting = null)
    {
        BankState? state = null;
        Dictionary<int, SlotExpectation>? expected = null;
        return GuardedActionAsync(tool, kind, undoOf, source ?? tool,
            async session =>
            {
                RequireFirmware(session);
                // A tool's own capability refusal (load_setlist: no Scenes firmware) goes before the library's generic one.
                if (precheck is not null) await precheck(session);
                // Upstream Mx42Policy.RequireSceneBankAccess: on the Custom catalog the bank transactions need the full
                // Scene service (snapshot, restore, admission), exactly when this session offers Scenes.
                if (session.Catalog.IsMx42 && session.Scenes is null)
                    throw new GatewayRefusal("Las operaciones de biblioteca con el catálogo Custom necesitan el firmware Custom con Scenes completas (snapshot, restore y admisión de presets), como en la app." + NothingSent);
                if (check is not null) await check(session);
                if (before is not null) await before(session);
                state = await ReadBankState(session, slots);
                var (lines, expect, what) = plan(session, state);
                expected = expect;
                var files = new Dictionary<string, byte[]>();
                foreach (int slot in slots)
                {
                    files[BeforeFile(slot)] = state.Presets[slot];
                    if (state.Scenes.TryGetValue(slot, out var bank)) files[BeforeScenes(slot)] = bank.File;
                }
                string? warning = warn?.Invoke(session, state);
                if (session.Detected.Scenes > 0 && session.Scenes is null)
                    warning = (warning is null ? "" : warning + "\n") + "Atención: el firmware tiene escenas pero no se pueden leer para comprobarlas; si estos presets tienen escenas, revisa la pedalera después.";
                // A long run of consecutive slots (a setlist) is named by its ends: 64 positions would overflow a folder name.
                bool run = slots.Length > 2 && slots.Zip(slots.Skip(1), (a, b) => b == a + 1).All(x => x);
                string position = run ? $"{BankService.Position(slots[0])}..{BankService.Position(slots[^1])}" : string.Join(" ", slots.Select(BankService.Position));
                return new ActionPlan(BankTarget, slots[0], position, string.Join(" / ", slots.Select(s => Name(state.Presets[s]))),
                    string.Join(" / ", slots.Select(s => expect[s].Preset is { } p ? Name(p) : "(vacía)")), lines, files,
                    folder => Ask(title, what, folder), Slots: slots, Warning: warning);
            },
            async session =>
            {
                if (check is not null) await check(session);
                var now = await ReadBankState(session, slots);
                foreach (int slot in slots)
                {
                    if (!PresetValidator.SameContent(new PresetDocument(state!.Presets[slot]), new PresetDocument(now.Presets[slot]), session.Catalog))
                        return $"La posición {BankService.Position(slot)} (ahora «{Name(now.Presets[slot])}»)";
                    bool had = state.Scenes.TryGetValue(slot, out var a), has = now.Scenes.TryGetValue(slot, out var b);
                    if (had != has || had && !session.Scenes!.Same(a!, b!)) return $"Las escenas de {BankService.Position(slot)}";
                }
                // L14: one persistability check for the whole run, after the last re-read and before the first send (the operation's slots are
                // written one after another, so a per-slot refusal would come after earlier slots were already written).
                if (session.Detected.SupportsSceneNames && session.Scenes is not null && namesNeedPersisting?.Invoke(session) is { } persistSlot)
                    await RequireNamesPersistableUpFrontAsync(session, persistSlot);
                return null;
            },
            async session =>
            {
                if (liveBaseline is not null && slots.Contains(liveSlot)) liveBaseline = null;
                await operation(session);
            },
            async session =>
            {
                var files = new Dictionary<string, byte[]>();
                var problems = new List<string>();
                foreach (var (slot, expect) in expected!)
                {
                    string position = BankService.Position(slot);
                    byte[] after = await session.Bank.ReadAsync(slot);
                    files[AfterFile(slot)] = after;
                    if (expect.Empty)
                    {
                        if (!await session.Bank.IsEmptyAsync(slot)) problems.Add($"{position} debía quedar vacía y tiene «{Name(after)}»");
                        continue;
                    }
                    if (BankMismatch(new PresetDocument(expect.Preset!), new PresetDocument(after), session.Catalog) is { } mismatch)
                        problems.Add($"{position} {mismatch}");
                    else if (session.Scenes is { } service)
                    {
                        // D4 (T3): a slot expected without Scenes is read too, so stale Scenes left behind are caught.
                        var stored = await service.ReadAsync(slot);
                        files[$"despues-{position}.gpscene"] = stored.File;
                        if (expect.Scenes is { } scenes)
                        {
                            if (!SameSceneContent(scenes.View, stored.View)) problems.Add($"las escenas de {position} no coinciden");
                        }
                        else if (stored.View.HasScenes) problems.Add($"{position} no debía tener escenas y tiene");
                    }
                }
                // A run that stopped half way (load_setlist) says so first; the slots it never wrote were taken out of `expected`.
                if (incomplete?.Invoke() is { } stopped) problems.Insert(0, stopped);
                return new ActionCheck(problems.Count == 0, string.Join("; ", problems), files);
            },
            null, cancel, drums);
    }

    /// <summary>
    /// Readback of one bank slot: null when it matches (PresetValidator.SameContent, which accepts only the documented
    /// CHAIN words 13/14 normalization), else the differing modules and parameters ("VOL Volume 85 -> 39").
    /// </summary>
    internal static string? BankMismatch(PresetDocument expected, PresetDocument actual, Catalog catalog)
    {
        if (PresetValidator.SameContent(expected, actual, catalog)) return null;
        var lines = Differences(PresetValidator.WithChainNormalization(expected, actual, catalog), actual, catalog);
        return $"(«{actual.Name}») difiere de lo esperado: {string.Join("; ", lines)}";
    }

    async Task<BankState> ReadBankState(IPedalSession session, int[] slots)
    {
        var presets = new Dictionary<int, byte[]>();
        var scenes = new Dictionary<int, SceneBank>();
        var read = new Dictionary<int, SceneBank>();
        foreach (int slot in slots)
        {
            presets[slot] = await session.Bank.ReadAsync(slot);
            if (session.Scenes is not { } service) continue;
            var bank = await ReadScenes(session, service, slot);
            read[slot] = bank;
            if (bank.View.HasScenes) scenes[slot] = bank;
        }
        return new(presets, scenes, read);
    }

    /// <summary>Same Scenes A-H, ignoring which Scene is active (a bank transaction returns the pedal to BASE).</summary>
    static bool SameSceneContent(SceneBankView expected, SceneBankView actual) =>
        SameScenes(expected, actual with { Active = expected.Active });

    /// <summary>Undo of a bank operation: every touched slot gets its journaled preset (and Scene bank) back.</summary>
    async Task<object> UndoBankAsync(string folder, JournalEntry entry, CancellationToken cancel)
    {
        int[] slots = [.. entry.Slots ?? [entry.Slot]];
        var presets = new Dictionary<int, byte[]>();
        var sceneFiles = new Dictionary<int, byte[]>();
        foreach (int slot in slots)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(folder, BeforeFile(slot)));
            PresetValidator.Decode(bytes);
            presets[slot] = bytes;
            string scenes = Path.Combine(folder, BeforeScenes(slot));
            if (File.Exists(scenes)) sceneFiles[slot] = await File.ReadAllBytesAsync(scenes);
        }
        // S8a: a setlist written with the first song's drums put the pedal's pattern and tempo back with its slots.
        var undoDrums = UndoDrums.Read(folder);
        BankState? held = null; // the banks the slots hold now: restoring a name-less bank must also clear the names they persist (review R4)
        var result = await Locked(() => BankOperationAsync("undo_last_write", WriteJournal.Undo, entry.Id, slots,
            (session, state) =>
            {
                held = state;
                var lines = slots.Select(s => $"{BankService.Position(s)}: «{Name(state.Presets[s])}» -> «{Name(presets[s])}»" +
                    (sceneFiles.ContainsKey(s) ? " (con sus escenas)" : "")).ToList();
                return (lines, slots.ToDictionary(s => s, s => new SlotExpectation(presets[s], sceneFiles.TryGetValue(s, out var file) ? session.Scenes!.Parse(file) : null)),
                    $"Deshacer la operación de biblioteca del agente ({entry.Tool}) en {string.Join(" y ", slots.Select(BankService.Position))}.");
            },
            async session =>
            {
                // A slot that had Scenes gets its preset and bank back together (Scene import); the others a plain write.
                foreach (int slot in slots)
                    if (sceneFiles.TryGetValue(slot, out var file)) await WriteBankAsync(session, slot, session.Scenes!.Parse(file), held?.Read?.GetValueOrDefault(slot));
                    else await session.Bank.ReplaceManyAsync(slot, [presets[slot]]);
            }, cancel,
            warn: (session, state) =>
                string.Join("\n", new[]
                {
                    slots.Any(s => File.Exists(Path.Combine(folder, AfterFile(s))) &&
                        !PresetValidator.SameContent(new PresetDocument(File.ReadAllBytes(Path.Combine(folder, AfterFile(s)))), new PresetDocument(state.Presets[s]), session.Catalog))
                        ? "Atención: alguna posición cambió después de la operación del agente; se perderá lo que tiene ahora (queda copiado en el diario)." : null,
                    undoDrums?.Warning(),
                }.OfType<string>()) is { Length: > 0 } warning ? warning : null,
            check: session =>
            {
                foreach (byte[] preset in presets.Values) PresetValidator.RequireModels(new PresetDocument(preset), session.Catalog);
                if (sceneFiles.Count > 0 && session.Scenes is null)
                    throw new GatewayRefusal("La operación que se deshace guardó escenas, y la pedalera ya no ofrece el servicio de escenas para restaurarlas." + NothingSent);
                return Task.CompletedTask;
            },
            source: folder,
            drums: undoDrums is null ? null : undoDrums.PlanAsync,
            // A slot that gets its bank back (import) needs the persisting step when that changes the names it holds now (review R4).
            namesNeedPersisting: session => slots.Where(s => sceneFiles.TryGetValue(s, out var file)
                && NeedsNamePersist(session, session.Scenes!.Parse(file), held?.Read?.GetValueOrDefault(s))).Select(s => (int?)s).FirstOrDefault()));
        if (undoDrums?.ResultNode() is not { } drumsNode) return result;
        var node = JsonSerializer.SerializeToNode(result, Indented)!.AsObject();
        node["drums"] = drumsNode;
        return node;
    }
}
