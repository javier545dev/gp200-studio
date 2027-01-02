// Our own (odd/tasks/agent-gateway.md S15): footswitch assignments and the global settings the app edits, through
// upstream DeviceSettings (the same changes the Footswitch and Settings areas send, each verified by the state read
// after it). The state records before go into the journal; undo applies the previous values with the same flow. Scene
// FS assignments, FX Lab and firmware stay out. Footswitch ON/OFF colors (Custom 0.8.5, odd/tasks/firmware-0.8.5.md T3) ride
// the same flow as kind "led" edits through IPedalSettings.ReadColorsAsync/ApplyColorsAsync (upstream FootswitchColors).
using System.Globalization;
using System.Text.Json;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    const string SettingsTarget = "ajustes";
    const string SettingsBefore = "ajustes-antes.json", SettingsAfter = "ajustes-despues.json", SettingsEdits = "cambios.json";
    static readonly string[] Templates = ["Preset", "Stomp", "User"];
    /// <summary>Template index 3 of the Custom firmware (the app's Footswitch area calls it "Escenas"): read-only here, the app selects it with its own scene-mode write.</summary>
    const int ScenesTemplate = 3;
    const string ScenesName = "Escenas";
    static readonly string[] Combinations = ["FS1 + FS5", "FS5 + FS6", "FS6 + FS7", "FS7 + FS8"];

    /// <summary>
    /// One setting change: kind global/eq/footswitch/led, its address (selector, template and slot, or footswitch 0-7 and nibble shift 0 = ON,
    /// 4 = OFF), old and new value (a color number 0-9 for led).
    /// </summary>
    internal sealed record SettingEdit(string Kind, int A, int B, double Old, double New, string Line);

    /// <summary>What a plan sees: the settings records and, when the call touches colors, the pedal's footswitch colors.</summary>
    sealed record SettingsState(DeviceSettings Settings, PedalFootswitchColors? Leds);

    static DeviceSettingChange Change(SettingEdit edit, double value) => edit.Kind switch
    {
        "global" => DeviceSettings.SetGlobal(edit.A, checked((int)value)),
        "eq" => DeviceSettings.SetEq(edit.A, (float)value),
        "footswitch" => DeviceSettings.SetFootswitch(edit.A, edit.B, checked((int)value)),
        _ => throw new GatewayRefusal($"Tipo de ajuste desconocido «{edit.Kind}»." + NothingSent),
    };

    static double Current(SettingsState state, SettingEdit edit) => edit.Kind switch
    {
        "global" => state.Settings.Global(edit.A),
        "eq" => state.Settings.Eq(edit.A),
        "footswitch" => state.Settings.Footswitch(edit.A, edit.B),
        "led" => state.Leds is { } leds ? edit.B == 0 ? leds.On(edit.A) : leds.Off(edit.A) : double.NaN,
        _ => double.NaN,
    };

    static bool IsLed(SettingEdit edit) => edit.Kind == "led";

    static string ColorName(double id) => FootswitchColorCatalog.NameOf((int)id);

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
            activeTemplate = template is >= 0 and <= 2 ? Templates[template] : template == ScenesTemplate ? ScenesName : $"desconocida ({template})",
            mode = mode is 0 or 1 ? new[] { "Wait", "Initial" }[mode] : $"desconocido ({mode})",
            templates = Enumerable.Range(0, 3).Select(t => new
            {
                template = Templates[t],
                assignments = Enumerable.Range(0, 20).Select(slot => new
                {
                    footswitch = FootswitchSlot(slot).Footswitch, press = FootswitchSlot(slot).Press, action = ActionName(settings.Footswitch(t, slot)),
                }),
            }),
            colors = await ReadColorsReportAsync(session),
            note = "Plantillas de footswitch de la pedalera. «Escenas» (plantilla 3 del firmware Custom) es solo lectura aquí: sus asignaciones y su selección se hacen en la app. " +
                "Los colores ON/OFF (firmware Custom 0.8.5) son comunes a todos los modos y se cambian con set_footswitch (onColor/offColor).",
        };
    });

    const string NoColorsFirmware = "Los colores de footswitch necesitan el firmware Custom 0.8.5: esta pedalera no los tiene.";
    const string ColorsBusy = "Los colores de footswitch no están disponibles ahora: cierra LED Colors en la pedalera y vuelve a intentarlo.";

    /// <summary>
    /// The colors section of read_footswitch (odd/tasks/firmware-0.8.5.md T3). Upstream decides who has them: a firmware without colors answers null
    /// (Custom 0.8.4, Stock); a pedal with LED Colors open answers a not-ready status; a read that fails is reported, not guessed. The query is an extra
    /// round trip next to the assignments read, so it is isolated: whatever it throws (I/O, timeout, malformed or unexpected reply) becomes
    /// <c>supported: null, available: false</c> and never fails or degrades the assignments (R3-001, R4-004).
    /// </summary>
    static async Task<object> ReadColorsReportAsync(IPedalSession session)
    {
        PedalFootswitchColors? colors;
        try { colors = await session.Settings.ReadColorsAsync(); }
        catch (Exception bad) when (bad is not OutOfMemoryException)
        {
            ConnectionLog.Write("gateway read_footswitch: the color query failed, assignments returned without colors", bad);
            return new { supported = (bool?)null, available = false, reason = "No se pudieron leer los colores de footswitch: " + bad.Message };
        }
        if (colors is null) return new { supported = false, available = false, reason = NoColorsFirmware };
        if (!colors.Ready) return new { supported = true, available = false, reason = ColorsBusy };
        return new
        {
            supported = true,
            available = true,
            shared = "Los colores son comunes a todos los modos (Preset, Stomp, User y Scenes).",
            footswitches = Enumerable.Range(0, FootswitchColorCatalog.Switches).Select(i => new
            {
                footswitch = $"FS{i + 1}", on = FootswitchColorCatalog.NameOf(colors.On(i)), off = FootswitchColorCatalog.NameOf(colors.Off(i)),
            }),
            palette = FootswitchColorCatalog.Names,
            note = "off puede ser Auto (el color automático de la pedalera): se conserva, pero no se puede elegir.",
        };
    }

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
        return await Locked(() => SettingsActionAsync("set_setting", WriteJournal.Write, null, "set_setting", s => [plan(s.Settings)], "Ajuste del agente",
            "Un agente quiere cambiar un ajuste global de la pedalera.", null, false, cancel));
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
        const string Shape = "«changes» es una lista de {template, footswitch, press, action}, {footswitch, onColor, offColor} (firmware Custom 0.8.5), {activeTemplate} o {mode}.";
        if (!arguments.TryGetProperty("changes", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            throw new GatewayRefusal(Shape + NothingSent);
        var requests = new List<Func<DeviceSettings, SettingEdit>>();
        var colorRequests = new List<Func<PedalFootswitchColors, SettingEdit>>();
        var colorLeds = new HashSet<(int Footswitch, int Shift)>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw new GatewayRefusal(Shape + NothingSent);
            var names = item.EnumerateObject().Select(p => p.Name).ToHashSet();
            if (names.SetEquals(["activeTemplate"]))
            {
                var wanted = item.GetProperty("activeTemplate");
                if (wanted.ValueKind == JsonValueKind.Number && wanted.TryGetInt32(out int index) && index == ScenesTemplate ||
                    wanted.ValueKind == JsonValueKind.String && wanted.GetString()!.Trim().ToLowerInvariant() is "escenas" or "scenes")
                    throw new GatewayRefusal($"La plantilla «{ScenesName}» (firmware Custom) es solo lectura aquí: se selecciona en la app; opciones de activeTemplate: {string.Join(", ", Templates)}." + NothingSent);
                int template = Choice(wanted, Templates, "Plantilla");
                requests.Add(s => new SettingEdit("global", 24, 0, s.Global(24), template, $"FS Template: {Show(DeviceSettings.Globals.Single(g => g.Selector == 24), s.Global(24))} -> {Templates[template]}"));
            }
            else if (names.SetEquals(["mode"]))
            {
                int mode = Choice(item.GetProperty("mode"), ["Wait", "Initial"], "Modo");
                requests.Add(s => new SettingEdit("global", 35, 0, s.Global(35), mode, $"FS Mode: {(s.Global(35) == 0 ? "Wait" : "Initial")} -> {(mode == 0 ? "Wait" : "Initial")}"));
            }
            else if (names.IsSubsetOf(["footswitch", "onColor", "offColor"]) && names.Contains("footswitch") && (names.Contains("onColor") || names.Contains("offColor")))
            {
                var fs = item.GetProperty("footswitch");
                string fsText = fs.ValueKind == JsonValueKind.String ? fs.GetString()!.Trim() : fs.ToString();
                if (!(fs.ValueKind == JsonValueKind.Number && fs.TryGetInt32(out int number) || int.TryParse(fsText.ToUpperInvariant().Replace("FS", "").Trim(), out number)) ||
                    number is < 1 or > 8)
                    throw new GatewayRefusal($"«footswitch» no válido para un color: {fsText}; usa 1-8 (FS1-FS8), las combinaciones no tienen LED propio." + NothingSent);
                int led = number - 1;
                foreach (var (property, shift, label) in new[] { ("onColor", 0, "ON"), ("offColor", 4, "OFF") })
                {
                    if (!item.TryGetProperty(property, out var colorValue)) continue;
                    int color = ParseColor(colorValue, property);
                    if (!colorLeds.Add((led, shift)))
                        throw new GatewayRefusal($"El color {label} de FS{number} aparece más de una vez en «changes»." + NothingSent);
                    colorRequests.Add(leds => new SettingEdit("led", led, shift, shift == 0 ? leds.On(led) : leds.Off(led), color,
                        $"Color FS{number} {label}: {ColorName(shift == 0 ? leds.On(led) : leds.Off(led))} -> {ColorName(color)}"));
                }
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
        // Assignments go through the settings records and colors through the color service: two writes. One call mixing them could stop after the first
        // and leave half of what the person approved, so it is refused whole, before the pedal is touched, journaled or asked (R1-001, R4-001).
        if (requests.Count > 0 && colorRequests.Count > 0)
            throw new GatewayRefusal("Cambia asignaciones y colores en llamadas separadas: una sola llamada no puede mezclar asignaciones, plantilla o modo con colores " +
                "ON/OFF (son dos escrituras distintas y una podría quedarse a medias). Envía primero una llamada y después la otra." + NothingSent);
        return await Locked(() => SettingsActionAsync("set_footswitch", WriteJournal.Write, null, "set_footswitch",
            s => [.. requests.Select(r => r(s.Settings)), .. colorRequests.Select(r => r(s.Leds!))],
            "Footswitch del agente", colorRequests.Count == 0 ? "Un agente quiere cambiar la asignación de footswitch." : "Un agente quiere cambiar la asignación o los colores de footswitch.",
            null, colorRequests.Count > 0, cancel));
    }

    /// <summary>One of the 9 palette colors, by name (English or Spanish) or number 0-8. "Auto" exists on the pedal but is never a choice.</summary>
    static int ParseColor(JsonElement value, string what)
    {
        string text = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.ToString();
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number is >= 0 and <= 8) return number;
        if (value.ValueKind == JsonValueKind.String && FootswitchColorCatalog.TryParse(text, out int id)) return id;
        throw new GatewayRefusal($"{what} no válido: «{text.Trim()}»; opciones: {string.Join(", ", FootswitchColorCatalog.Names)} (también en español; Auto no se puede elegir)." + NothingSent);
    }

    // ---------- shared flow ----------

    Task<object> SettingsActionAsync(string tool, string kind, string? undoOf, string source, Func<SettingsState, List<SettingEdit>> plan,
        string title, string what, IReadOnlyList<SettingEdit>? written, bool leds, CancellationToken cancel)
    {
        List<SettingEdit>? edits = null;

        // The colors are only read when the call touches them, and never on a firmware that has none: nothing else changes for 0.8.4.
        async Task<SettingsState> ReadStateAsync(IPedalSession session, IReadOnlyList<WireRecord> records)
        {
            var settings = ReadSettings(records);
            if (!leds) return new SettingsState(settings, null);
            var colors = await session.Settings.ReadColorsAsync() ?? throw new GatewayRefusal(NoColorsFirmware + NothingSent);
            if (!colors.Ready) throw new GatewayRefusal(ColorsBusy + NothingSent);
            return new SettingsState(settings, colors);
        }

        return GuardedActionAsync(tool, kind, undoOf, source,
            async session =>
            {
                var records = await session.Settings.ReadAsync();
                var state = await ReadStateAsync(session, records);
                edits = [.. plan(state).Where(e => !Same(e.Old, e.New))];
                if (edits.Count == 0) throw new GatewayRefusal("Los cambios no cambian nada: la pedalera ya tiene esos valores." + NothingSent);
                foreach (var edit in edits)
                {
                    // Range check with the upstream builders before anything is journaled or asked.
                    try
                    {
                        if (IsLed(edit)) _ = state.Leds!.With(edit.A, edit.B == 0 ? (int)edit.New : null, edit.B == 0 ? null : (int)edit.New);
                        else _ = Change(edit, edit.New);
                    }
                    catch (Exception bad) when (bad is ArgumentOutOfRangeException or OverflowException)
                    {
                        throw new GatewayRefusal($"Valor fuera de rango en «{edit.Line}»." + NothingSent);
                    }
                }
                string? warning = written is not null && written.Any(w => !Same(Current(state, w), w.New))
                    ? "Atención: algún ajuste cambió después de la escritura del agente; se perderá el valor actual (queda copiado en el diario)." : null;
                var files = new Dictionary<string, byte[]> { [SettingsBefore] = RecordsJson(records), [SettingsEdits] = JsonBytes(edits) };
                if (state.Leds is { } colorsBefore) files[LedsBefore] = LedsJson(colorsBefore);
                // Upstream refuses Auto OFF anywhere it is not already (Model/FootswitchColors.cs:27-28), so replacing Auto cannot be restored by undo.
                string? noUndo = written is null && edits.Any(e => IsLed(e) && (int)e.Old == FootswitchColorCatalog.Auto)
                    ? "no se puede deshacer: el color OFF Auto lo decide la pedalera y la pedalera no deja volver a elegirlo (anota el cambio si quieres recuperarlo en la pedalera)" : null;
                return new ActionPlan(SettingsTarget, 0, "ajustes", "", "", [.. edits.Select(e => e.Line)], files,
                    folder => Ask(title, what, folder), NoUndo: noUndo, Warning: warning);
            },
            async session =>
            {
                var state = await ReadStateAsync(session, await session.Settings.ReadAsync());
                return edits!.FirstOrDefault(e => !Same(Current(state, e), e.Old)) is { } moved ? $"El ajuste «{moved.Line.Split(':')[0]}»" : null;
            },
            async session =>
            {
                foreach (var edit in edits!.Where(e => !IsLed(e))) await session.Settings.ApplyAsync(Change(edit, edit.New));
                if (!edits!.Any(IsLed)) return;
                // Every color of the call goes in one upstream write (re-read, backup, a single send, acknowledgement, fresh readback), never retried.
                var before = await session.Settings.ReadColorsAsync() ?? throw new IOException(NoColorsFirmware);
                var pairs = (byte[])before.Pairs.Clone();
                foreach (var edit in edits!.Where(IsLed))
                    pairs[edit.A] = (byte)((pairs[edit.A] & ~(15 << edit.B)) | ((int)edit.New << edit.B));
                await session.Settings.ApplyColorsAsync(before, pairs);
            },
            async session =>
            {
                var records = await session.Settings.ReadAsync();
                var state = await ReadStateAsync(session, records);
                var wrong = edits!.Where(e => !Same(Current(state, e), e.New)).Select(e => e.Line).ToList();
                var files = new Dictionary<string, byte[]> { [SettingsAfter] = RecordsJson(records) };
                if (state.Leds is { } colorsAfter) files[LedsAfter] = LedsJson(colorsAfter);
                return new ActionCheck(wrong.Count == 0, "no se confirman: " + string.Join("; ", wrong), files);
            },
            null, cancel);
    }

    const string LedsBefore = "leds-antes.json", LedsAfter = "leds-despues.json";

    static byte[] LedsJson(PedalFootswitchColors colors) => JsonBytes(new { status = colors.Status, pairs = Convert.ToHexString(colors.Pairs) });

    async Task<object> UndoSettingsAsync(string folder, JournalEntry entry, CancellationToken cancel)
    {
        List<SettingEdit> written;
        try { written = JsonSerializer.Deserialize<List<SettingEdit>>(await File.ReadAllBytesAsync(Path.Combine(folder, SettingsEdits))) ?? []; }
        catch (JsonException bad) { throw new GatewayRefusal($"El diario {folder} no se puede leer: {bad.Message}." + NothingSent); }
        if (written.Count == 0 || written.Any(e => e.Kind is not ("global" or "eq" or "footswitch" or "led")))
            throw new GatewayRefusal($"El diario {folder} no tiene cambios de ajustes válidos." + NothingSent);
        return await Locked(() => SettingsActionAsync("undo_last_write", WriteJournal.Undo, entry.Id, folder,
            s => [.. Enumerable.Reverse(written).Select(e => e with
            {
                Old = Current(s, e), New = e.Old,
                Line = $"{e.Line.Split(':')[0]}: deshacer -> {(e.Kind == "footswitch" ? ActionName((int)e.Old) : IsLed(e) ? ColorName(e.Old) : Number(e.Old))}",
            })],
            "Deshacer ajustes del agente", $"Deshacer los ajustes que cambió el agente ({entry.Tool}).", written, written.Any(IsLed), cancel));
    }
}
