// Our own (odd/tasks/agent-gateway.md S15): footswitch assignments and the global settings the app edits, through
// upstream DeviceSettings (the same changes the Footswitch and Settings areas send, each verified by the state read
// after it). The state records before go into the journal; undo applies the previous values with the same flow. Scene
// FS assignments, FX Lab and firmware stay out.
using System.Globalization;
using System.Text.Json;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    const string SettingsTarget = "ajustes";
    const string SettingsBefore = "ajustes-antes.json", SettingsAfter = "ajustes-despues.json", SettingsEdits = "cambios.json";
    static readonly string[] Templates = ["Preset", "Stomp", "User"];
    static readonly string[] Combinations = ["FS1 + FS5", "FS5 + FS6", "FS6 + FS7", "FS7 + FS8"];

    /// <summary>One setting change: kind global/eq/footswitch, its address (selector, or template and slot), old and new value.</summary>
    internal sealed record SettingEdit(string Kind, int A, int B, double Old, double New, string Line);

    static DeviceSettingChange Change(SettingEdit edit, double value) => edit.Kind switch
    {
        "global" => DeviceSettings.SetGlobal(edit.A, checked((int)value)),
        "eq" => DeviceSettings.SetEq(edit.A, (float)value),
        "footswitch" => DeviceSettings.SetFootswitch(edit.A, edit.B, checked((int)value)),
        _ => throw new GatewayRefusal($"Tipo de ajuste desconocido «{edit.Kind}»." + NothingSent),
    };

    static double Current(DeviceSettings settings, SettingEdit edit) => edit.Kind switch
    {
        "global" => settings.Global(edit.A),
        "eq" => settings.Eq(edit.A),
        "footswitch" => settings.Footswitch(edit.A, edit.B),
        _ => double.NaN,
    };

    static bool Same(double a, double b) => (float)a == (float)b;

    static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    static string Show(GlobalSettingDefinition definition, int value) =>
        definition.Choices is { } choices && value - definition.Minimum is int i && i >= 0 && i < choices.Length ? choices[i] : Number(value);

    static string ActionName(int value) => value >= 0 && value < DeviceSettings.Actions.Length ? DeviceSettings.Actions[value] : $"desconocida ({value})";

    static (string Footswitch, string Press) FootswitchSlot(int slot) =>
        slot < 16 ? ($"FS{slot / 2 + 1}", slot % 2 == 0 ? "TAP" : "HOLD") : (Combinations[slot - 16], "TAP");

    static DeviceSettings ReadSettings(IReadOnlyList<WireRecord> records)
    {
        try { return new DeviceSettings(records); }
        catch (Exception bad) when (bad is InvalidDataException or InvalidOperationException or ArgumentException)
        {
            throw new GatewayRefusal($"Los ajustes leídos de la pedalera están incompletos: {bad.Message}." + NothingSent);
        }
    }

    static byte[] RecordsJson(IReadOnlyList<WireRecord> records) =>
        JsonBytes(records.Select(r => new { type = $"0x{r.Type:x4}", value = Convert.ToHexString(r.Value) }));

    // ---------- read tools ----------

    Task<object> ReadFootswitchAsync() => WithPedal("read_footswitch", async session =>
    {
        var settings = ReadSettings(await session.Settings.ReadAsync());
        int template = settings.Global(24), mode = settings.Global(35);
        return (object)new
        {
            activeTemplate = template is >= 0 and <= 2 ? Templates[template] : $"desconocida ({template})",
            mode = mode is 0 or 1 ? new[] { "Wait", "Initial" }[mode] : $"desconocido ({mode})",
            templates = Enumerable.Range(0, 3).Select(t => new
            {
                template = Templates[t],
                assignments = Enumerable.Range(0, 20).Select(slot => new
                {
                    footswitch = FootswitchSlot(slot).Footswitch, press = FootswitchSlot(slot).Press, action = ActionName(settings.Footswitch(t, slot)),
                }),
            }),
            note = "Plantillas de footswitch de la pedalera. Las asignaciones del modo Scene FS (firmware Custom) se editan en la app.",
        };
    });

    static string? EqWord(DeviceSettings settings, int word)
    {
        try { return Number(settings.Eq(word)); }
        catch (Exception error) when (error is ArgumentException or IndexOutOfRangeException or InvalidOperationException or KeyNotFoundException) { return null; }
    }

    Task<object> ReadSettingsAsync() => WithPedal("read_settings", async session =>
    {
        var settings = ReadSettings(await session.Settings.ReadAsync());
        return (object)new
        {
            globals = DeviceSettings.Globals.Select(g => new
            {
                selector = g.Selector, name = g.Name, value = Show(g, settings.Global(g.Selector)), raw = settings.Global(g.Selector),
                minimum = g.Minimum, maximum = g.Maximum, choices = g.Choices,
            }),
            eq = DeviceSettings.Equalizer.Select(e => new
            {
                selector = e.Selector, name = "EQ " + e.Name, value = Number(settings.Eq(e.Selector)), minimum = Number(e.Minimum), maximum = Number(e.Maximum),
            }),
            // Every float word of the global EQ record, including the ones no setting names yet (per-band on/off probe,
            // odd/tasks/studio-global-eq-graph.md L3). Read-only.
            eqWords = Enumerable.Range(0, 31).Select(word => new { word, value = EqWord(settings, word) }),
        };
    });

    // ---------- set_setting ----------

    static double Value(JsonElement value, string name, double minimum, double maximum, string[]? choices, bool integer)
    {
        if (value.ValueKind == JsonValueKind.String && choices is not null &&
            Array.FindIndex(choices, c => string.Equals(c, value.GetString()!.Trim(), StringComparison.OrdinalIgnoreCase)) is int index && index >= 0)
            return minimum + index;
        double? number = value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) => parsed,
            _ => null,
        };
        if (number is not { } n || !double.IsFinite(n) || n < minimum || n > maximum || integer && n != Math.Floor(n))
            throw new GatewayRefusal($"{name}: fuera de rango: {value} (de {Number(minimum)} … {Number(maximum)}" +
                (choices is null ? "" : $"; opciones: {string.Join(", ", choices)}") + ")." + NothingSent);
        return n;
    }

    async Task<object> SetSettingAsync(JsonElement arguments, CancellationToken cancel)
    {
        string setting = RequiredString(arguments, "setting").Trim();
        if (!arguments.TryGetProperty("value", out var value)) throw new GatewayRefusal("Falta el argumento «value»." + NothingSent);
        string bare = setting.StartsWith("EQ ", StringComparison.OrdinalIgnoreCase) ? setting[3..].Trim() : setting;
        var global = DeviceSettings.Globals.FirstOrDefault(g => string.Equals(g.Name, setting, StringComparison.OrdinalIgnoreCase));
        var eq = global is null ? DeviceSettings.Equalizer.FirstOrDefault(e => string.Equals(e.Name, bare, StringComparison.OrdinalIgnoreCase)) : null;
        Func<DeviceSettings, SettingEdit> plan;
        if (global is not null)
        {
            int wanted = (int)Value(value, global.Name, global.Minimum, global.Maximum, global.Choices, integer: true);
            plan = s => new SettingEdit("global", global.Selector, 0, s.Global(global.Selector), wanted,
                $"{global.Name}: {Show(global, s.Global(global.Selector))} -> {Show(global, wanted)}");
        }
        else if (eq is not null)
        {
            double wanted = Value(value, "EQ " + eq.Name, eq.Minimum, eq.Maximum, null, integer: false);
            plan = s => new SettingEdit("eq", eq.Selector, 0, s.Eq(eq.Selector), wanted, $"EQ {eq.Name}: {Number(s.Eq(eq.Selector))} -> {Number(wanted)}");
        }
        else throw new GatewayRefusal($"Ajuste desconocido «{setting}»; usa un nombre de read_settings (p. ej. {string.Join(", ", DeviceSettings.Globals.Take(3).Select(g => g.Name))})." + NothingSent);
        return await Locked(() => SettingsActionAsync("set_setting", WriteJournal.Write, null, "set_setting", s => [plan(s)], "Ajuste del agente",
            "Un agente quiere cambiar un ajuste global de la pedalera.", null, cancel));
    }

    // ---------- set_footswitch ----------

    static int Choice(JsonElement value, string[] options, string what)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n >= 0 && n < options.Length) return n;
        if (value.ValueKind == JsonValueKind.String)
        {
            string text = value.GetString()!.Trim().Replace('-', '−');
            int index = Array.FindIndex(options, o => string.Equals(o.Replace('-', '−'), text, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) return index;
        }
        throw new GatewayRefusal($"{what} no válido: {value}; opciones: {string.Join(", ", options)}." + NothingSent);
    }

    async Task<object> SetFootswitchAsync(JsonElement arguments, CancellationToken cancel)
    {
        const string Shape = "«changes» es una lista de {template, footswitch, press, action}, {activeTemplate} o {mode}.";
        if (!arguments.TryGetProperty("changes", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            throw new GatewayRefusal(Shape + NothingSent);
        var requests = new List<Func<DeviceSettings, SettingEdit>>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw new GatewayRefusal(Shape + NothingSent);
            var names = item.EnumerateObject().Select(p => p.Name).ToHashSet();
            if (names.SetEquals(["activeTemplate"]))
            {
                int template = Choice(item.GetProperty("activeTemplate"), Templates, "Plantilla");
                requests.Add(s => new SettingEdit("global", 24, 0, s.Global(24), template, $"FS Template: {Show(DeviceSettings.Globals.Single(g => g.Selector == 24), s.Global(24))} -> {Templates[template]}"));
            }
            else if (names.SetEquals(["mode"]))
            {
                int mode = Choice(item.GetProperty("mode"), ["Wait", "Initial"], "Modo");
                requests.Add(s => new SettingEdit("global", 35, 0, s.Global(35), mode, $"FS Mode: {(s.Global(35) == 0 ? "Wait" : "Initial")} -> {(mode == 0 ? "Wait" : "Initial")}"));
            }
            else if (names.IsSubsetOf(["template", "footswitch", "press", "action"]) && names.IsSupersetOf(["template", "footswitch", "action"]))
            {
                int template = Choice(item.GetProperty("template"), Templates, "Plantilla");
                var fs = item.GetProperty("footswitch");
                string press = item.TryGetProperty("press", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()!.Trim().ToUpperInvariant() : "TAP";
                if (press is not ("TAP" or "HOLD")) throw new GatewayRefusal("«press» es TAP o HOLD." + NothingSent);
                int slot;
                string fsText = fs.ValueKind == JsonValueKind.String ? fs.GetString()!.Trim() : fs.ToString();
                if ((fs.ValueKind == JsonValueKind.Number && fs.TryGetInt32(out int number) || int.TryParse(fsText.ToUpperInvariant().Replace("FS", "").Trim(), out number)) && number is >= 1 and <= 8)
                    slot = (number - 1) * 2 + (press == "HOLD" ? 1 : 0);
                else if (Array.FindIndex(Combinations, c => string.Equals(c.Replace(" ", ""), fsText.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) is int combo && combo >= 0)
                {
                    if (press == "HOLD") throw new GatewayRefusal("Las combinaciones de footswitch solo tienen TAP." + NothingSent);
                    slot = 16 + combo;
                }
                else throw new GatewayRefusal($"«footswitch» no válido: {fsText}; usa 1-8 o {string.Join(", ", Combinations)}." + NothingSent);
                int action = Choice(item.GetProperty("action"), DeviceSettings.Actions, "Acción");
                var (label, pressed) = FootswitchSlot(slot);
                requests.Add(s => new SettingEdit("footswitch", template, slot, s.Footswitch(template, slot), action,
                    $"{Templates[template]} {label} {pressed}: {ActionName(s.Footswitch(template, slot))} -> {DeviceSettings.Actions[action]}"));
            }
            else throw new GatewayRefusal(Shape + NothingSent);
        }
        return await Locked(() => SettingsActionAsync("set_footswitch", WriteJournal.Write, null, "set_footswitch", s => [.. requests.Select(r => r(s))],
            "Footswitch del agente", "Un agente quiere cambiar la asignación de footswitch.", null, cancel));
    }

    // ---------- shared flow ----------

    Task<object> SettingsActionAsync(string tool, string kind, string? undoOf, string source, Func<DeviceSettings, List<SettingEdit>> plan,
        string title, string what, IReadOnlyList<SettingEdit>? written, CancellationToken cancel)
    {
        List<SettingEdit>? edits = null;
        return GuardedActionAsync(tool, kind, undoOf, source,
            async session =>
            {
                var records = await session.Settings.ReadAsync();
                var settings = ReadSettings(records);
                edits = [.. plan(settings).Where(e => !Same(e.Old, e.New))];
                if (edits.Count == 0) throw new GatewayRefusal("Los cambios no cambian nada: la pedalera ya tiene esos valores." + NothingSent);
                foreach (var edit in edits)
                {
                    // Range check with the upstream builders before anything is journaled or asked.
                    try { _ = Change(edit, edit.New); }
                    catch (Exception bad) when (bad is ArgumentOutOfRangeException or OverflowException)
                    {
                        throw new GatewayRefusal($"Valor fuera de rango en «{edit.Line}»." + NothingSent);
                    }
                }
                string? warning = written is not null && written.Any(w => !Same(Current(settings, w), w.New))
                    ? "Atención: algún ajuste cambió después de la escritura del agente; se perderá el valor actual (queda copiado en el diario)." : null;
                return new ActionPlan(SettingsTarget, 0, "ajustes", "", "", [.. edits.Select(e => e.Line)],
                    new Dictionary<string, byte[]> { [SettingsBefore] = RecordsJson(records), [SettingsEdits] = JsonBytes(edits) },
                    folder => Ask(title, what, folder), Warning: warning);
            },
            async session =>
            {
                var settings = ReadSettings(await session.Settings.ReadAsync());
                return edits!.FirstOrDefault(e => !Same(Current(settings, e), e.Old)) is { } moved ? $"El ajuste «{moved.Line.Split(':')[0]}»" : null;
            },
            async session =>
            {
                foreach (var edit in edits!) await session.Settings.ApplyAsync(Change(edit, edit.New));
            },
            async session =>
            {
                var records = await session.Settings.ReadAsync();
                var settings = ReadSettings(records);
                var wrong = edits!.Where(e => !Same(Current(settings, e), e.New)).Select(e => e.Line).ToList();
                return new ActionCheck(wrong.Count == 0, "no se confirman: " + string.Join("; ", wrong), new Dictionary<string, byte[]> { [SettingsAfter] = RecordsJson(records) });
            },
            null, cancel);
    }

    async Task<object> UndoSettingsAsync(string folder, JournalEntry entry, CancellationToken cancel)
    {
        List<SettingEdit> written;
        try { written = JsonSerializer.Deserialize<List<SettingEdit>>(await File.ReadAllBytesAsync(Path.Combine(folder, SettingsEdits))) ?? []; }
        catch (JsonException bad) { throw new GatewayRefusal($"El diario {folder} no se puede leer: {bad.Message}." + NothingSent); }
        if (written.Count == 0 || written.Any(e => e.Kind is not ("global" or "eq" or "footswitch")))
            throw new GatewayRefusal($"El diario {folder} no tiene cambios de ajustes válidos." + NothingSent);
        return await Locked(() => SettingsActionAsync("undo_last_write", WriteJournal.Undo, entry.Id, folder,
            s => [.. Enumerable.Reverse(written).Select(e => e with { Old = Current(s, e), New = e.Old, Line = $"{e.Line.Split(':')[0]}: deshacer -> {(e.Kind == "footswitch" ? ActionName((int)e.Old) : Number(e.Old))}" })],
            "Deshacer ajustes del agente", $"Deshacer los ajustes que cambió el agente ({entry.Tool}).", written, cancel));
    }
}
