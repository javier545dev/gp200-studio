// Our own (odd/tasks/agent-gateway.md S12): drum patterns through the drum grid's own services (Custom Drum Live for the
// pattern in RAM, Drum Bank for the stored patterns). build_drum_pattern needs no pedal; audition_drums stores nothing in
// the bank (no approval) but selects a pattern and may change the drum tempo, which drums_revert restores (T3 D3);
// save_drum_pattern stores one pattern with the guarded flow and is undoable.
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    const string DrumsTarget = "ritmos";
    const int MaxPatternFile = 64 * 1024;

    string DrumsFolder => Path.Combine(paths.AgentBackups, "ritmos");

    const string PatternFileHelp = "Archivo .gpdrum de build_drum_pattern. Da este o «drumsFile».";
    const string DrumsFileHelp = "Patrón de la biblioteca de ritmos (archivo .json de presets/drums, dentro de tu carpeta personal; mira list_drum_library). Da este o «patternFile».";

    static readonly string InstrumentList = string.Join(", ", DrumPatterns.Instruments);

    static JsonObject DrumSlotSchema(string description) => new() { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = DrumPatterns.Count, ["description"] = description };

    static IEnumerable<ToolDefinition> T3Definitions() =>
    [
        new("read_drums", "Lee la batería de la pedalera (firmware Custom con Drum Live): tempo, patrón activo con su rejilla, y los 100 patrones guardados (estilo, compás, duración, golpes) si hay Drum Bank; guarda una copia .gpdrums en ~/Documents/GP200 Respaldos/agente/ritmos. Solo lectura.", Schema()),
        new("build_drum_pattern", $"Construye un ritmo en el formato de la rejilla de batería de la app, sin tocar la pedalera, y lo guarda como .gpdrum en ~/Documents/GP200 Respaldos/agente/ritmos. «steps» da, por instrumento ({InstrumentList}), una rejilla de semicorcheas (\"X\" fuerte 127, \"x\" 100, \"o\" suave 60, \".\" o \"-\" silencio; espacios y \"|\" se ignoran) o una lista de pasos (0 = primera semicorchea) o de {{step, velocity}}. Máximo cuatro instrumentos a la vez. En lugar de name/steps/meter/bars puedes dar «drumsFile»: un patrón de la biblioteca de ritmos (presets/drums/*.json, mira list_drum_library) con ese mismo formato.",
            Schema(("name", "string", "Nombre del ritmo (para el archivo). Obligatorio sin «drumsFile».", false),
                ("steps", new JsonObject { ["type"] = "object", ["additionalProperties"] = new JsonObject { ["type"] = new JsonArray("string", "array") } }, "Pasos por instrumento. Obligatorio sin «drumsFile».", false),
                ("meter", "string", "Compás: \"4/4\" (por defecto), \"3/4\", \"6/8\"… (1-12 tiempos, negra o corchea).", false),
                ("bars", new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 16 }, "Compases (1-16, por defecto 1).", false),
                ("bpm", new JsonObject { ["type"] = "integer", ["minimum"] = 40, ["maximum"] = 250 }, "Tempo sugerido (40-250); audition_drums lo usa si no se indica otro. Con «drumsFile» sustituye al del archivo.", false),
                ("drumsFile", "string", "Patrón de la biblioteca de ritmos (archivo .json de presets/drums, dentro de tu carpeta personal; mira list_drum_library). Sustituye a name, steps, meter y bars.", false))),
        new("audition_drums", "Escucha un ritmo de build_drum_pattern (o un patrón de la biblioteca, «drumsFile») en la pedalera SIN guardarlo: lo carga en la RAM del patrón activo (o del patrón «slot»), opcionalmente cambia el tempo de la batería como la rejilla de la app, y lo reproduce. No pide aprobación porque no guarda nada en el banco; se pierde al elegir otro patrón. Cambia el patrón seleccionado y el tempo (estado global que la pedalera puede conservar): drums_revert vuelve a lo de antes de la primera escucha. save_drum_pattern lo guarda.",
            Schema(("patternFile", "string", PatternFileHelp, false), ("drumsFile", "string", DrumsFileHelp, false), ("slot", DrumSlotSchema("Patrón 1-100 donde escucharlo (por defecto el activo)."), "Patrón 1-100.", false),
                ("bpm", new JsonObject { ["type"] = "integer", ["minimum"] = 40, ["maximum"] = 250 }, "Tempo de la batería (40-250).", false),
                ("play", "boolean", "true (por defecto) reproduce; false lo deja cargado y detenido.", false))),
        new("drums_revert", "Deshace audition_drums: vuelve a seleccionar el patrón activo de antes, restaura su contenido en RAM, el tempo de la batería y si sonaba o no, y lo comprueba leyendo. No guarda nada.", Schema()),
        new("save_drum_pattern", "Guarda un ritmo de build_drum_pattern (o un patrón de la biblioteca, «drumsFile») en un patrón (1-100) del banco de batería (Drum Bank). Escritura protegida: copia del banco en el diario, diálogo de aprobación con el cambio, relectura del banco; undo_last_write lo restaura. Detén la batería y el looper antes.",
            Schema(("slot", DrumSlotSchema("Patrón 1-100."), "Patrón 1-100.", true), ("patternFile", "string", PatternFileHelp, false), ("drumsFile", "string", DrumsFileHelp, false))),
        new("rename_preset", "Renombra el preset de una posición (operación de biblioteca de la app). Escritura protegida: diario, aprobación, relectura; undo_last_write la deshace. Para copiar y comprobar las escenas, la pedalera carga cada posición un momento y vuelve al preset activo (transacción de la app).",
            Schema(("slot", "slot", SlotHelp, true), ("name", "string", "Nombre nuevo: 1-16 caracteres ASCII imprimibles.", true))),
        new("swap_presets", "Intercambia los presets de dos posiciones (con sus escenas en firmware Custom), como la biblioteca de la app. Escritura protegida con diario de ambas posiciones, aprobación, relectura y undo_last_write. Para copiar y comprobar las escenas, la pedalera carga cada posición un momento y vuelve al preset activo (transacción de la app).",
            Schema(("first", "slot", SlotHelp, true), ("second", "slot", SlotHelp, true))),
        new("move_preset", "Mueve un preset a otra posición (la de origen queda vacía), como la biblioteca de la app. Si el destino tiene un preset, el diálogo dice que se reemplaza. Escritura protegida con diario de ambas posiciones, aprobación, relectura y undo_last_write. Para copiar y comprobar las escenas, la pedalera carga cada posición un momento y vuelve al preset activo (transacción de la app).",
            Schema(("source", "slot", SlotHelp, true), ("destination", "slot", SlotHelp, true))),
        new("upload_ir", "Sube un WAV a una ranura USER IR (1-20) por la ruta de importación de la app. Inventario antes y después en el diario, aprobación (avisa si sobrescribe un IR) y verificación en el catálogo. undo_last_write solo la deshace si la ranura estaba vacía (borra el IR subido).",
            Schema(("slot", new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 20 }, "Ranura USER IR 1-20.", true), ("wavPath", "string", "Archivo .wav.", true),
                ("name", "string", "Nombre en la pedalera (1-16 ASCII; por defecto el del archivo).", false))),
        new("upload_snaptone", "Sube un archivo .clo (SnapTone final de la GP-200) a una ranura SnapTone (1-5 AMP, 6-10 DST) por la ruta de la app. Inventario antes y después en el diario, aprobación (avisa si sobrescribe) y verificación en el catálogo. No se puede deshacer (la pedalera no permite leer ni borrar el SnapTone); guarda el archivo original.",
            Schema(("slot", new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 10 }, "Ranura SnapTone 1-10 (1-5 AMP, 6-10 DST).", true), ("cloPath", "string", "Archivo .clo.", true),
                ("name", "string", "Nombre en la pedalera (1-16 ASCII).", true))),
        new("read_footswitch", "Lee la asignación de footswitch: plantilla activa (Preset, Stomp, User o Escenas, la plantilla 3 del firmware Custom), modo (Wait/Initial) y las acciones TAP/HOLD de cada plantilla. Con el firmware Custom 0.8.5 incluye en «colors» el color ON y OFF de FS1-FS8 (comunes a todos los modos) y la paleta; en 0.8.4 «colors.supported» es false. Solo lectura.", Schema()),
        new("set_footswitch", "Cambia asignaciones de footswitch (TAP/HOLD de una plantilla), la plantilla activa (Preset, Stomp o User; Escenas es solo lectura: se elige en la app), el modo o, con el firmware Custom 0.8.5, los colores ON/OFF de un footswitch ({footswitch, onColor, offColor}; en 0.8.4 se rechaza sin enviar nada; los colores van en una llamada aparte de las asignaciones, plantilla o modo). Escritura protegida: copia de los ajustes en el diario, aprobación con cada cambio, verificación leída; undo_last_write vuelve a los valores previos.",
            Schema(("changes", new JsonObject
            {
                ["type"] = "array", ["minItems"] = 1,
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["template"] = new JsonObject { ["type"] = new JsonArray("string", "integer"), ["description"] = "Preset, Stomp o User." },
                        ["footswitch"] = new JsonObject { ["type"] = new JsonArray("string", "integer"), ["description"] = "1-8 (FS1-FS8) o una combinación: FS1 + FS5, FS5 + FS6, FS6 + FS7, FS7 + FS8." },
                        ["press"] = new JsonObject { ["type"] = "string", ["description"] = "TAP (por defecto) o HOLD." },
                        ["action"] = new JsonObject { ["type"] = new JsonArray("string", "integer"), ["description"] = "Acción: " + string.Join(", ", DeviceSettings.Actions) + "." },
                        ["activeTemplate"] = new JsonObject { ["type"] = new JsonArray("string", "integer"), ["description"] = "Plantilla activa: Preset, Stomp o User. Escenas (plantilla 3 del firmware Custom) es solo lectura aquí: se rechaza sin enviar nada y se elige en la app." },
                        ["mode"] = new JsonObject { ["type"] = "string", ["description"] = "Modo: Wait o Initial." },
                        ["onColor"] = new JsonObject { ["type"] = new JsonArray("string", "integer"), ["description"] = "Color ON de «footswitch» (1-8), solo firmware Custom 0.8.5, sin template/press/action: " + string.Join(", ", FootswitchColorCatalog.Names) + " (también en español)." },
                        ["offColor"] = new JsonObject { ["type"] = new JsonArray("string", "integer"), ["description"] = "Color OFF de «footswitch» (1-8), solo firmware Custom 0.8.5: igual que onColor. Auto (el color automático) se conserva donde ya está, no se puede elegir." },
                    },
                    ["additionalProperties"] = false,
                },
            }, "Cambios: {template, footswitch, press, action}, {footswitch, onColor, offColor}, {activeTemplate} o {mode}.", true))),
        new("read_settings", "Lee los ajustes globales que edita la app (entrada/salida, USB, MIDI, pantalla, Auto CAB Match, EQ global…) con sus rangos u opciones. Solo lectura.", Schema()),
        new("set_setting", "Cambia un ajuste global o del EQ global (nombre como en read_settings). Escritura protegida: copia de los ajustes en el diario, aprobación, verificación leída; undo_last_write vuelve al valor previo.",
            Schema(("setting", "string", "Nombre del ajuste (read_settings), p. ej. \"Input Mode\".", true),
                ("value", new JsonObject { ["type"] = new JsonArray("number", "string") }, "Valor dentro del rango, o el nombre de la opción.", true))),
    ];

    // ---------- shared ----------

    static async Task<T> Drum<T>(Func<Task<T>> work)
    {
        try { return await work(); }
        catch (NotSupportedException unsupported) { throw new GatewayRefusal(unsupported.Message + NothingSent); }
    }

    static void RequireLength(IPedalDrums drums, byte[] pattern)
    {
        try { drums.RequireLengthSupport(DrumPatterns.Retimed(pattern)); }
        catch (NotSupportedException unsupported) { throw new GatewayRefusal(unsupported.Message + NothingSent); }
    }

    static string Meter(DrumPatterns.Info info) => $"{info.Beats}/{info.Unit}";

    static string Summary(byte[] pattern, int slot)
    {
        var info = DrumPatterns.Decode(pattern, slot);
        return $"{Meter(info)}, {info.Bars} compás{(info.Bars == 1 ? "" : "es")}, {info.Hits.Count} golpes";
    }

    /// <summary>The grid per instrument, one character per sixteenth (hits off the grid go to the sixteenth they fall in).</summary>
    static Dictionary<string, string> Grid(DrumPatterns.Info info)
    {
        int steps = Math.Max(1, (info.Duration + DrumPatterns.Step - 1) / DrumPatterns.Step);
        var grid = new Dictionary<string, string>();
        for (int row = 0; row < DrumPatterns.Voices.Count; row++)
        {
            int voice = DrumPatterns.Voices[row];
            var hits = info.Hits.Where(h => h.Voice == voice).ToList();
            if (hits.Count == 0) continue;
            char[] line = [.. Enumerable.Repeat('.', steps)];
            foreach (var hit in hits) line[hit.Tick / DrumPatterns.Step] = hit.Value >= 120 ? 'X' : hit.Value >= 80 ? 'x' : 'o';
            grid[DrumPatterns.Instruments[row]] = new string(line);
        }
        return grid;
    }

    static object Describe(int slot, byte[] pattern, bool grid)
    {
        var info = DrumPatterns.Decode(pattern, slot);
        return new
        {
            slot = slot + 1, style = DrumPatterns.Style(slot), meter = Meter(info), bars = info.Bars, ticks = info.Duration, hits = info.Hits.Count,
            retimed = info.Retimed, custom = !pattern.AsSpan().SequenceEqual(DrumPatterns.FactoryPattern(slot)),
            grid = grid ? Grid(info) : null,
        };
    }

    static int DrumSlot(JsonElement arguments, bool required)
    {
        if (arguments.TryGetProperty("slot", out var value) && value.ValueKind != JsonValueKind.Null)
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n is >= 1 and <= DrumPatterns.Count ? n - 1
                : throw new GatewayRefusal($"«slot» es el número de patrón de batería: 1 … {DrumPatterns.Count}." + NothingSent);
        return required ? throw new GatewayRefusal($"Falta «slot» (patrón de batería 1 … {DrumPatterns.Count})." + NothingSent) : -1;
    }

    static int? OptionalInt(JsonElement arguments, string name, int minimum, int maximum)
    {
        if (!arguments.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n >= minimum && n <= maximum ? n
            : throw new GatewayRefusal($"«{name}» debe ser un entero de {minimum} a {maximum}." + NothingSent);
    }

    /// <summary>
    /// The encoded pattern of a .gpdrum file written by build_drum_pattern, checked like the grid checks it. The file must
    /// be a regular file inside the user's home (T3 verification D5); it is read once.
    /// </summary>
    (byte[] Pattern, string Name, string Path) PatternFile(JsonElement arguments)
    {
        var (full, bytes) = InputFile(arguments, "patternFile", ".gpdrum", 2, MaxPatternFile);
        try
        {
            using var json = JsonDocument.Parse(bytes);
            byte[] pattern = Convert.FromBase64String(json.RootElement.GetProperty("pattern").GetString() ?? "");
            DrumPatterns.Decode(pattern);
            string name = json.RootElement.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : Path.GetFileNameWithoutExtension(full);
            return (pattern, name, full);
        }
        catch (Exception bad) when (bad is JsonException or FormatException or KeyNotFoundException or InvalidOperationException or InvalidDataException)
        {
            throw new GatewayRefusal($"El archivo {full} no es un ritmo válido de build_drum_pattern: {bad.Message}." + NothingSent);
        }
    }

    /// <summary>The pattern as stored in <paramref name="slot"/> (factory meter dropped), checked by Drum Live's limits.</summary>
    static byte[] ForSlot(byte[] pattern, int slot)
    {
        try
        {
            byte[] stored = DrumPatterns.ForSlot(pattern, slot);
            if (!DrumPatterns.ValidFor(stored, slot)) throw new InvalidDataException("duración de bucle no válida");
            return stored;
        }
        catch (InvalidDataException bad) { throw new GatewayRefusal($"El ritmo no cabe en el patrón {slot + 1:00}: {bad.Message}." + NothingSent); }
    }

    // ---------- build_drum_pattern ----------

    [GeneratedRegex("^(\\d{1,2})/(4|8)$")]
    private static partial Regex MeterText();

    async Task<object> BuildDrumPatternAsync(JsonElement arguments)
    {
        if (HasArgument(arguments, "drumsFile")) return await BuildFromLibraryAsync(arguments);
        string name = RequiredString(arguments, "name").Trim();
        if (name.Length > 40) throw new GatewayRefusal("«name» admite hasta 40 caracteres." + NothingSent);
        string meterText = OptionalString(arguments, "meter")?.Trim() ?? "4/4";
        int bars = OptionalInt(arguments, "bars", 1, 16) ?? 1;
        int? bpm = OptionalInt(arguments, "bpm", 40, 250);
        if (MeterText().Match(meterText) is not { Success: true } meter || !DrumPatterns.Accepts(int.Parse(meter.Groups[1].Value), int.Parse(meter.Groups[2].Value), bars))
            throw new GatewayRefusal($"Compás no válido: «{meterText}» con {bars} compases (1-12 tiempos de negra o corchea, como \"4/4\" o \"6/8\"; 1-16 compases)." + NothingSent);
        int beats = int.Parse(meter.Groups[1].Value), unit = int.Parse(meter.Groups[2].Value);
        int perBar = DrumPatterns.BarTicks(beats, unit) / DrumPatterns.Step, total = perBar * bars;
        if (!arguments.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Object || !steps.EnumerateObject().Any())
            throw new GatewayRefusal($"«steps» debe ser un objeto con al menos un instrumento ({InstrumentList})." + NothingSent);

        var hits = new List<(int Tick, int Voice, int Value)>();
        foreach (var property in steps.EnumerateObject())
        {
            int row = Array.FindIndex(DrumPatterns.Instruments, i => string.Equals(i, property.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (row < 0) throw new GatewayRefusal($"Instrumento desconocido «{property.Name}»; usa: {InstrumentList}." + NothingSent);
            int voice = DrumPatterns.Voices[row];
            var placed = new HashSet<int>();
            void Add(int step, int velocity)
            {
                if (step < 0 || step >= total) throw new GatewayRefusal($"{property.Name}: paso {step} fuera del ritmo (0 … {total - 1}; {perBar} semicorcheas por compás)." + NothingSent);
                if (velocity is < 1 or > 127) throw new GatewayRefusal($"{property.Name}: velocity {velocity} fuera de 1 … 127." + NothingSent);
                if (!placed.Add(step)) throw new GatewayRefusal($"{property.Name}: el paso {step} aparece dos veces." + NothingSent);
                hits.Add((step * DrumPatterns.Step, voice, velocity));
            }
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                int step = 0;
                foreach (char c in property.Value.GetString()!)
                {
                    if (c is ' ' or '|') continue;
                    int? velocity = c switch { 'X' => 127, 'x' => 100, 'o' or 'O' => 60, '.' or '-' => null, _ => throw new GatewayRefusal($"{property.Name}: carácter «{c}» no válido en la rejilla (usa X, x, o, . o -)." + NothingSent) };
                    if (velocity is { } v) Add(step, v);
                    else if (step >= total) throw new GatewayRefusal($"{property.Name}: la rejilla tiene más de {total} pasos (0 … {total - 1})." + NothingSent);
                    step++;
                }
            }
            else if (property.Value.ValueKind == JsonValueKind.Array)
                foreach (var item in property.Value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int step)) Add(step, 100);
                    else if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("step", out var s) && s.TryGetInt32(out int at))
                        Add(at, item.TryGetProperty("velocity", out var v) && v.TryGetInt32(out int velocity) ? velocity : 100);
                    else throw new GatewayRefusal($"{property.Name}: cada paso es un número (0 = primera semicorchea) o {{step, velocity}}." + NothingSent);
                }
            else throw new GatewayRefusal($"{property.Name}: usa una rejilla (\"x...x...\") o una lista de pasos." + NothingSent);
        }
        return await WriteBuiltAsync(name, meterText, bars, bpm, beats, unit, perBar, total, hits);
    }

    /// <summary>The common end of build_drum_pattern: the four-instruments rule, the encoding the pedal accepts and the .gpdrum file.</summary>
    async Task<object> WriteBuiltAsync(string name, string meterText, int bars, int? bpm, int beats, int unit, int perBar, int total, List<(int Tick, int Voice, int Value)> hits)
    {
        if (hits.Count == 0) throw new GatewayRefusal("El ritmo no tiene ningún golpe." + NothingSent);
        if (hits.GroupBy(h => h.Tick).FirstOrDefault(g => g.Count() > 4) is { } crowded)
            throw new GatewayRefusal($"Como máximo cuatro instrumentos a la vez: el paso {crowded.Key / DrumPatterns.Step} tiene {crowded.Count()}." + NothingSent);
        byte[] pattern;
        try { pattern = DrumPatterns.Build(beats, unit, bars, hits); }
        catch (InvalidDataException bad) { throw new GatewayRefusal($"La pedalera no admite este ritmo: {bad.Message}." + NothingSent); }

        var info = DrumPatterns.Decode(pattern);
        var grid = Grid(info);
        Directory.CreateDirectory(DrumsFolder);
        string safe = SafeName(name);
        var document = new { format = 1, name, meter = meterText, bars, bpm, stepsPerBar = perBar, steps = total, grid, pattern = Convert.ToBase64String(pattern) };
        string file = await WriteNewFileAsync(DrumsFolder, $"{now():yyyy-MM-dd HH-mm-ss} {(safe.Length == 0 ? "ritmo" : safe)}", JsonBytes(document), ".gpdrum");
        ConnectionLog.Write($"gateway build_drum_pattern: {file}", null);
        return new { name, file, meter = meterText, bars, bpm, steps = total, stepsPerBar = perBar, hits = hits.Count, bytes = pattern.Length, pattern = Convert.ToBase64String(pattern), grid };
    }

    // ---------- read_drums ----------

    Task<object> ReadDrumsAsync() => WithPedal("read_drums", async session =>
    {
        var drums = session.Drums;
        var active = await Drum(drums.ConnectAsync);
        var settings = new DeviceSettings(await session.Settings.ReadAsync());
        byte[][]? bank = drums.SupportsBank ? await Drum(() => drums.ReadBankAsync(DrumPatterns.FactoryLengths())) : null;
        string? file = null;
        if (bank is not null)
        {
            Directory.CreateDirectory(DrumsFolder);
            file = await WriteNewFileAsync(DrumsFolder, $"{now():yyyy-MM-dd HH-mm-ss} banco", DrumPatterns.EncodeBank(bank), ".gpdrums");
            ConnectionLog.Write($"gateway read_drums: {file}", null);
        }
        return (object)new
        {
            bpm = settings.Drum(2), volume = settings.Drum(1), playing = active.Playing,
            active = Describe(active.Slot, active.Bytes, grid: true),
            bank = bank?.Select((pattern, slot) => Describe(slot, pattern, grid: false)).ToList(),
            file,
            note = bank is null ? "El firmware no tiene Drum Bank: solo se lee el patrón activo; save_drum_pattern no está disponible." : "Rejillas aproximadas a semicorcheas; el banco completo está en «file» (formato de la rejilla de la app).",
        };
    });

    // ---------- audition_drums ----------

    async Task<object> AuditionDrumsAsync(JsonElement arguments)
    {
        var source = PatternSource(arguments);
        var (pattern, name) = (source.Pattern, source.Name);
        int slot = DrumSlot(arguments, required: false);
        int? bpm = OptionalInt(arguments, "bpm", 40, 250);
        bool play = !arguments.TryGetProperty("play", out var p) || p.ValueKind != JsonValueKind.False;
        return await WithPedal("audition_drums", async session =>
        {
            var drums = session.Drums;
            var active = await Drum(drums.ConnectAsync);
            int target = slot < 0 ? active.Slot : slot;
            byte[] desired = ForSlot(pattern, target);
            RequireLength(drums, desired);
            int previous = new DeviceSettings(await session.Settings.ReadAsync()).Drum(2);
            // D3 (T3): remember the state before the first audition so drums_revert can put it back.
            drumsBaseline ??= new DrumsBaseline(active.Slot, (byte[])active.Bytes.Clone(), previous, active.Playing);
            if (target != active.Slot) active = (await Drum(() => drums.SelectAsync(target))).Pattern;
            int tempo = previous;
            if (bpm is { } wanted && wanted != previous) tempo = new DeviceSettings(await session.Settings.ApplyAsync(DeviceSettings.SetDrum(2, wanted))).Drum(2);
            var after = await Drum(() => drums.WriteAsync(active, desired));
            bool verified = after.Bytes.AsSpan().SequenceEqual(desired);
            bool playing = await Drum(() => drums.PlayAsync(after, play));
            ConnectionLog.Write($"gateway audition_drums {target + 1:00} «{name}» bpm {tempo}{(verified ? "" : " · RAM readback differs")}", null);
            return (object)new
            {
                slot = target + 1, style = DrumPatterns.Style(target), name, bpm = tempo, previousBpm = previous, playing, verified,
                note = "Solo en la RAM de la pedalera, sin guardar: se pierde al elegir otro patrón. save_drum_pattern lo guarda en el banco; " +
                    $"drums_revert vuelve al patrón {drumsBaseline.Slot + 1:00}, a su contenido y al tempo {drumsBaseline.Bpm} de antes de la primera escucha." +
                    (tempo != previous ? $" El tempo de la batería cambió de {previous} a {tempo} (como en la rejilla de la app)." : "") +
                    (source.LibraryBpm is { } hint ? $" El archivo de la biblioteca sugiere {hint} BPM; pasa «bpm» para cambiar el tempo." : ""),
            };
        });
    }

    // ---------- drums_revert ----------

    /// <summary>The drum state read before the first audition_drums (selected pattern, its RAM, tempo, playing).</summary>
    sealed record DrumsBaseline(int Slot, byte[] Bytes, int Bpm, bool Playing);
    DrumsBaseline? drumsBaseline;

    /// <summary>
    /// D3 (T3): audition_drums selects a pattern and may change the drum tempo (global records the pedal may keep across
    /// a power cycle). drums_revert selects the pattern that was active, puts its RAM content back, restores the tempo
    /// and the playing state, and reads them back. Nothing is stored in the bank.
    /// </summary>
    async Task<object> DrumsRevertAsync()
    {
        if (drumsBaseline is not { } baseline) throw new GatewayRefusal("No hay ninguna escucha de audition_drums que revertir." + NothingSent);
        return await WithPedal("drums_revert", async session =>
        {
            var drums = session.Drums;
            var state = await Drum(drums.ConnectAsync);
            if (state.Slot != baseline.Slot) state = (await Drum(() => drums.SelectAsync(baseline.Slot))).Pattern;
            if (!state.Bytes.AsSpan().SequenceEqual(baseline.Bytes)) state = await Drum(() => drums.WriteAsync(state, baseline.Bytes));
            int tempo = new DeviceSettings(await session.Settings.ReadAsync()).Drum(2);
            if (tempo != baseline.Bpm) tempo = new DeviceSettings(await session.Settings.ApplyAsync(DeviceSettings.SetDrum(2, baseline.Bpm))).Drum(2);
            bool playing = await Drum(() => drums.PlayAsync(state, baseline.Playing));
            var after = await Drum(drums.ConnectAsync);
            int bpm = new DeviceSettings(await session.Settings.ReadAsync()).Drum(2);
            bool verified = after.Slot == baseline.Slot && after.Bytes.AsSpan().SequenceEqual(baseline.Bytes) && bpm == baseline.Bpm && playing == baseline.Playing;
            if (verified) drumsBaseline = null;
            ConnectionLog.Write($"gateway drums_revert {baseline.Slot + 1:00} bpm {bpm}{(verified ? "" : " · readback differs")}", null);
            return (object)new
            {
                slot = after.Slot + 1, style = DrumPatterns.Style(after.Slot), bpm, playing, verified,
                note = verified ? "La batería volvió al estado de antes de audition_drums. No se guardó nada en el banco."
                    : "La lectura no confirma el estado de antes; vuelve a llamar a drums_revert o revisa la pedalera.",
            };
        });
    }

    // ---------- save_drum_pattern ----------

    async Task<object> SaveDrumPatternAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = DrumSlot(arguments, required: true);
        var source = PatternSource(arguments);
        ForSlot(source.Pattern, slot);
        return await Locked(() => SaveDrumAsync("save_drum_pattern", WriteJournal.Write, null, slot, source.Pattern, source.Path, null, cancel));
    }

    Task<object> SaveDrumAsync(string tool, string kind, string? undoOf, int slot, byte[] pattern, string source, byte[]? written, CancellationToken cancel)
    {
        int[] lengths = DrumPatterns.FactoryLengths();
        byte[][]? before = null, wanted = null;
        string style = DrumPatterns.Style(slot);
        static bool Same(byte[][] a, byte[][] b) => a.Length == b.Length && a.Zip(b).All(x => x.First.AsSpan().SequenceEqual(x.Second));
        return GuardedActionAsync(tool, kind, undoOf, source,
            async session =>
            {
                var drums = session.Drums;
                await Drum(drums.ConnectAsync);
                if (!drums.SupportsBank) throw new GatewayRefusal("La pedalera no tiene el firmware Drum Bank: no se pueden guardar ritmos." + NothingSent);
                byte[] desired = ForSlot(pattern, slot);
                RequireLength(drums, desired);
                before = await Drum(() => drums.ReadBankAsync(lengths));
                if (before[slot].AsSpan().SequenceEqual(desired)) throw new GatewayRefusal($"El patrón {slot + 1:00} ya tiene ese ritmo." + NothingSent);
                wanted = [.. before.Select(p => (byte[])p.Clone())];
                wanted[slot] = desired;
                string? warning = written is not null && !before[slot].AsSpan().SequenceEqual(written)
                    ? "Atención: el patrón cambió después de que el agente lo guardara; se perderá lo que tiene ahora (queda copiado en el diario)." : null;
                return new ActionPlan(DrumsTarget, slot, $"ritmo-{slot + 1:00}", style, style,
                    [$"Patrón {slot + 1:00} «{style}»: {Summary(before[slot], slot)} -> {Summary(desired, slot)}"],
                    new Dictionary<string, byte[]> { ["antes.gpdrums"] = DrumPatterns.EncodeBank(before), ["nuevo.gpdrums"] = DrumPatterns.EncodeBank(wanted) },
                    folder => Ask("Ritmo del agente", $"{(kind == WriteJournal.Undo ? "Deshacer el ritmo que guardó el agente" : "Un agente quiere guardar un ritmo")} en el patrón {slot + 1:00} «{style}» del banco de batería. Detén la batería y el looper antes de aprobar.", folder),
                    Warning: warning);
            },
            async session =>
            {
                await Drum(session.Drums.ConnectAsync);
                return Same(await session.Drums.ReadBankAsync(lengths), before!) ? null : "El banco de ritmos";
            },
            async session =>
            {
                int expected = 1;
                if (!await session.Drums.WriteBankAsync(wanted!, lengths, changed => changed == expected))
                    throw new IOException("el banco de la pedalera no coincide con el leído; no se envió nada");
                // The pattern is stored now: drums_revert keeps it instead of putting the audition's old RAM back.
                if (drumsBaseline is { } baseline && baseline.Slot == slot) drumsBaseline = baseline with { Bytes = (byte[])wanted![slot].Clone() };
            },
            async session =>
            {
                var after = await session.Drums.ReadBankAsync(lengths);
                var files = new Dictionary<string, byte[]> { ["despues.gpdrums"] = DrumPatterns.EncodeBank(after) };
                var different = Enumerable.Range(0, DrumPatterns.Count).Where(i => !after[i].AsSpan().SequenceEqual(wanted![i])).Select(i => $"{i + 1:00}").ToList();
                return new ActionCheck(different.Count == 0, $"patrones distintos de lo enviado: {string.Join(", ", different)}", files);
            },
            _ => new() { ["slot"] = slot + 1, ["style"] = style },
            cancel);
    }

    async Task<object> UndoDrumsAsync(string folder, JournalEntry entry, CancellationToken cancel)
    {
        byte[][] saved = DrumPatterns.LoadBank(Path.Combine(folder, "antes.gpdrums"));
        string after = Path.Combine(folder, "despues.gpdrums");
        byte[]? written = File.Exists(after) ? DrumPatterns.LoadBank(after)[entry.Slot] : DrumPatterns.LoadBank(Path.Combine(folder, "nuevo.gpdrums"))[entry.Slot];
        return await Locked(() => SaveDrumAsync("undo_last_write", WriteJournal.Undo, entry.Id, entry.Slot, saved[entry.Slot], folder, written, cancel));
    }
}
