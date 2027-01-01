// Port of gp-200-presets/tools/lib/prst.mjs. Error messages must match the JS ones (fixtures/ai contract).
using System.Buffers.Binary;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Gp200.Ai.Song;

/// <summary>A validation failure whose message is part of the shared contract.</summary>
public sealed class SongException(string message) : Exception(message);

public sealed record ParamDef(string Type, string Name, int Idx, double Default, double Min, double Max, double[] OptionIds);
public sealed record EffectDef(uint Id, string Name, string[] Modules, ParamDef[] Params);

/// <summary>Formats values the way JavaScript template literals do, so messages match the JS tools.</summary>
public static class Js
{
    public static string Number(double v) =>
        double.IsInteger(v) && Math.Abs(v) < 1e21 ? ((decimal)v).ToString(CultureInfo.InvariantCulture) : v.ToString("R", CultureInfo.InvariantCulture);

    public static string Text(JsonNode? node, bool present = true)
    {
        if (!present) return "undefined";
        if (node is null) return "null";
        if (node is JsonValue value)
        {
            return value.GetValueKind() switch
            {
                JsonValueKind.String => value.GetValue<string>(),
                JsonValueKind.Number => Number(value.GetValue<double>()),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => value.ToJsonString(),
            };
        }
        return node is JsonArray array ? string.Join(",", array.Select(n => Text(n))) : "[object Object]";
    }

    /// <summary>A number node as a double whether it was parsed from text or built in code (an int-backed node does not convert with GetValue&lt;double&gt;).</summary>
    public static double Double(JsonNode node) => double.Parse(node.ToJsonString(), CultureInfo.InvariantCulture);

    public static bool IsString(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String;
    public static bool IsNumber(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.Number;
    public static bool IsBoolean(JsonNode? node) => node is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False;
}

/// <summary>The live-only pan of the two paths of a Dual Chain (-100..100 each). It is not stored in the .prst.</summary>
public sealed record SongPan(int A, int B);

/// <summary>
/// A resolved Dual Chain (odd/tasks/dual-chain-songs.md L3): the blocks of the four groups in order, the boundaries (Start, Split, End: groups
/// [0,Start) PRE, [Start,Split) A, [Split,End) B, [End,11) POST), the BLEND 0-100, the alignment in frames -32..32, the inverted flag and the
/// optional live-only pan. Tools/lib/prst.mjs <c>resolveRouting</c> resolves the same spec to the same values.
/// </summary>
public sealed record SongRouting(IReadOnlyList<string> Pre, IReadOnlyList<string> A, IReadOnlyList<string> B, IReadOnlyList<string> Post,
    int Start, int Split, int End, double Blend, int Align, bool Inverted, SongPan? Pan)
{
    /// <summary>The chain permutation (block slot per position): pre, A, B, post.</summary>
    public IReadOnlyList<int> Chain => [.. Pre.Concat(A).Concat(B).Concat(Post).Select(m => Array.IndexOf(Prst.SlotModules, m))];

    /// <summary>The packed CHAIN word (VOL word 13, upstream Mx42ChainConfig.Pack).</summary>
    public uint ChainWord => Pack(Start, Split, End, Align, Inverted);

    public static uint Pack(int start, int split, int end, int align, bool inverted) =>
        0x43400000u | (uint)end << 16 | (uint)split << 12 | (uint)start << 8 | (inverted ? 128u : 0) | (uint)(align + 32);
}

public static class Prst
{
    public static readonly string[] SlotModules = ["PRE", "WAH", "DST", "AMP", "NR", "CAB", "EQ", "MOD", "DLY", "RVB", "VOL"];

    const int FileSize = 1224;
    const int OffsetName = 0x44;
    const int OffsetAuthor = 0x54;
    const int TextField = 16;
    const int OffsetMode = 0x42;
    const int OffsetSend = 0x92;
    const int OffsetReturn = 0x93;
    const int OffsetRouting = 0x94;
    const int ChainWordSlot = 13;
    const int BlendWordSlot = 14;
    const int DualMode = 0x80;
    static readonly string[] RoutingFields = ["mode", "pre", "a", "b", "post", "blend", "align", "inverted", "pan"];
    static readonly string[] RoutingLists = ["pre", "a", "b", "post"];
    static readonly string[] SceneRoutingFields = ["blend", "align", "inverted"];
    static readonly string[] TopologyFields = ["mode", "pre", "a", "b", "post"];
    const double DefaultBlend = 50;
    const int BlockStart = 0xa0;
    const int BlockSize = 72;
    const int ParamsOffset = 12;
    public const int ParamSlots = 15;
    const int OffsetChecksum = 0x4c6;
    const uint CabModuleByte = 0x0a;
    // Undocumented CAB slots the device always writes for an untouched cab.
    static readonly (int Slot, float Value)[] CabHiddenDefaults = [(0, 1), (2, 30), (3, 15), (4, 60)];
    static readonly Regex PrintableAscii = new("^[\\x20-\\x7e]{1,16}$", RegexOptions.CultureInvariant);

    public static readonly IReadOnlyList<EffectDef> Catalog = LoadCatalog();
    public static byte[] Template => Resource("template.prst");

    internal static byte[] Resource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidOperationException($"missing resource {name}");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    static List<EffectDef> LoadCatalog()
    {
        using var doc = JsonDocument.Parse(Resource("effects.json"));
        var effects = new List<EffectDef>();
        foreach (var entry in doc.RootElement.EnumerateObject())
        {
            uint id = Convert.ToUInt32(entry.Name, 16);
            var info = entry.Value;
            var parameters = info.GetProperty("params").EnumerateArray().Select(p => new ParamDef(
                p.GetProperty("type").GetString()!,
                p.GetProperty("name").GetString()!,
                p.GetProperty("idx").GetInt32(),
                p.TryGetProperty("default", out var d) ? d.GetDouble() : 0,
                p.TryGetProperty("min", out var min) ? min.GetDouble() : 0,
                p.TryGetProperty("max", out var max) ? max.GetDouble() : 0,
                p.TryGetProperty("options", out var o) ? o.EnumerateArray().Select(x => x.GetProperty("id").GetDouble()).ToArray() : [])).ToArray();
            effects.Add(new EffectDef(id, info.GetProperty("name").GetString()!, info.GetProperty("modules").EnumerateArray().Select(m => m.GetString()!).ToArray(), parameters));
        }
        return effects;
    }

    static EffectDef FindEffect(string module, JsonNode? name, bool present)
    {
        var named = Catalog.Where(e => Js.IsString(name) && e.Name == name!.GetValue<string>()).ToList();
        if (named.Count == 0) throw new SongException($"{module}: unknown effect \"{Js.Text(name, present)}\"");
        return named.FirstOrDefault(e => e.Modules.Contains(module))
            ?? throw new SongException($"{module}: effect \"{Js.Text(name, present)}\" is not available in this block");
    }

    static void CheckParam(string where, ParamDef def, JsonNode? value)
    {
        if (!Js.IsNumber(value) || !double.IsFinite(value!.GetValue<double>())) throw new SongException($"{where}: {def.Name} must be a number");
        double v = value.GetValue<double>();
        if (def.Type == "knob")
        {
            if (v < def.Min || v > def.Max) throw new SongException($"{where}: {def.Name}={Js.Number(v)} outside {Js.Number(def.Min)}..{Js.Number(def.Max)}");
            return;
        }
        if (!def.OptionIds.Contains(v)) throw new SongException($"{where}: {def.Name}={Js.Number(v)} is not one of {string.Join(", ", def.OptionIds.Select(Js.Number))}");
    }

    /// <summary>Resolve a block spec to effect, on flag and the 15 parameter values, validating every field.</summary>
    public static (EffectDef Effect, bool On, float[] Values) ResolveBlock(string module, JsonObject block)
    {
        var effect = FindEffect(module, block["effect"], block.ContainsKey("effect"));
        var values = new float[ParamSlots];
        if (effect.Id >> 24 == CabModuleByte) foreach (var (slot, value) in CabHiddenDefaults) values[slot] = value;
        foreach (var def in effect.Params) values[def.Idx] = (float)def.Default;
        string where = $"{module} {effect.Name}";
        foreach (var (name, value) in Entries(block["params"]))
        {
            var def = effect.Params.FirstOrDefault(p => p.Name.Trim() == name) ?? throw new SongException($"{where}: unknown param \"{name}\"");
            CheckParam(where, def, value);
            values[def.Idx] = (float)value!.GetValue<double>();
        }
        if (!Js.IsBoolean(block["on"])) throw new SongException($"{where}: on must be true or false");
        return (effect, block["on"]!.GetValue<bool>(), values);
    }

    /// <summary>Object.entries semantics for a JSON node (null/missing -> none, array -> index keys).</summary>
    public static IEnumerable<(string Key, JsonNode? Value)> Entries(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Select(kv => (kv.Key, kv.Value)).ToList(),
        JsonArray array => array.Select((v, i) => (i.ToString(CultureInfo.InvariantCulture), v)).ToList(),
        JsonValue v when Js.IsString(v) => v.GetValue<string>().Select((c, i) => (i.ToString(CultureInfo.InvariantCulture), (JsonNode?)JsonValue.Create(c.ToString()))).ToList(),
        _ => [],
    };

    static void CheckBlend(JsonNode? value, Func<string, Exception> fail)
    {
        if (!Js.IsNumber(value)) throw fail("blend must be a number");
        double v = Js.Double(value!);
        if (v < 0 || v > 100) throw fail($"blend {Js.Number(v)} outside 0..100");
    }

    static void CheckAlign(JsonNode? value, Func<string, Exception> fail)
    {
        if (!Js.IsNumber(value)) throw fail("align must be a number");
        double v = Js.Double(value!);
        if (!double.IsInteger(v)) throw fail("align must be a whole number -32..32");
        if (v < -32 || v > 32) throw fail($"align {Js.Number(v)} outside -32..32");
    }

    static void CheckInverted(JsonNode? value, Func<string, Exception> fail)
    {
        if (!Js.IsBoolean(value)) throw fail("inverted must be true or false");
    }

    static SongPan CheckPan(JsonNode? node, Func<string, Exception> fail)
    {
        if (node is not JsonObject pan) throw fail("pan must be { a, b }");
        foreach (var (field, _) in pan) if (field != "a" && field != "b") throw fail($"pan: unknown field \"{field}\"");
        var values = new int[2];
        for (int i = 0; i < 2; i++)
        {
            string path = i == 0 ? "a" : "b";
            if (!pan.ContainsKey(path)) throw fail($"pan.{path} is required (-100..100)");
            if (!Js.IsNumber(pan[path])) throw fail($"pan.{path} must be a number");
            double v = Js.Double(pan[path]!);
            if (!double.IsInteger(v)) throw fail($"pan.{path} must be a whole number -100..100");
            if (v < -100 || v > 100) throw fail($"pan.{path} {Js.Number(v)} outside -100..100");
            values[i] = (int)v;
        }
        return new SongPan(values[0], values[1]);
    }

    /// <summary>
    /// Validates the optional per-song <c>routing</c> ({ mode: "dual", pre, a, b, post, blend, align, inverted, pan }) and resolves it: pre/a/b/post list the
    /// 11 blocks exactly once (a and b not empty), blend 0-100 (default 50), align -32..32 (default 0), inverted (default false), pan { a, b } -100..100 live only.
    /// Null when the song has no routing. The error texts are the ones tools/lib/prst.mjs <c>resolveRouting</c> throws (fixtures/ai contract).
    /// </summary>
    public static SongRouting? ResolveRouting(JsonNode? node, bool present)
    {
        if (!present) return null;
        static Exception Fail(string message) => new SongException($"routing: {message}");
        if (node is not JsonObject routing) throw Fail($"expected {{ {string.Join(", ", RoutingFields)} }}");
        foreach (var (field, _) in routing) if (!RoutingFields.Contains(field)) throw Fail($"unknown field \"{field}\"");
        if (!routing.ContainsKey("mode")) throw Fail("mode is required (\"dual\")");
        if (!(Js.IsString(routing["mode"]) && routing["mode"]!.GetValue<string>() == "dual"))
            throw Fail($"unknown mode \"{Js.Text(routing["mode"])}\" (only \"dual\" is supported)");
        var groups = new Dictionary<string, List<string>>();
        var seen = new HashSet<string>();
        foreach (string key in RoutingLists)
        {
            if (routing[key] is not JsonArray list) throw Fail($"{key} must be a list of blocks");
            groups[key] = [];
            foreach (var item in list)
            {
                if (!Js.IsString(item) || !SlotModules.Contains(item!.GetValue<string>())) throw Fail($"{key}: unknown block \"{Js.Text(item)}\"");
                string module = item.GetValue<string>();
                if (!seen.Add(module)) throw Fail($"block {module} is listed more than once");
                groups[key].Add(module);
            }
        }
        string? missing = SlotModules.FirstOrDefault(module => !seen.Contains(module));
        if (missing is not null) throw Fail($"block {missing} is missing (pre, a, b and post must list the 11 blocks exactly once)");
        foreach (string key in new[] { "a", "b" }) if (groups[key].Count == 0) throw Fail($"{key} needs at least one block");
        double blend = DefaultBlend;
        if (routing.ContainsKey("blend")) { CheckBlend(routing["blend"], Fail); blend = Js.Double(routing["blend"]!); }
        int align = 0;
        if (routing.ContainsKey("align")) { CheckAlign(routing["align"], Fail); align = (int)Js.Double(routing["align"]!); }
        bool inverted = false;
        if (routing.ContainsKey("inverted")) { CheckInverted(routing["inverted"], Fail); inverted = routing["inverted"]!.GetValue<bool>(); }
        var pan = routing.ContainsKey("pan") ? CheckPan(routing["pan"], Fail) : null;
        int start = groups["pre"].Count, split = start + groups["a"].Count, end = split + groups["b"].Count;
        return new SongRouting(groups["pre"], groups["a"], groups["b"], groups["post"], start, split, end, blend, align, inverted, pan);
    }

    /// <summary>
    /// Validates a Scene's <c>routing</c> change: only blend, align and inverted (VOL words 13/14 belong to the Scene), absolute values. The song must have a
    /// Dual Chain routing. <paramref name="fail"/> adds the "scene X: routing: " prefix.
    /// </summary>
    public static void CheckSceneRouting(JsonNode? change, JsonObject song, Func<string, Exception> fail)
    {
        if (ResolveRouting(song["routing"], song.ContainsKey("routing")) is null) throw fail("the song has no Dual Chain routing");
        if (change is not JsonObject fields) throw fail($"expected {{ {string.Join(", ", SceneRoutingFields)} }}");
        foreach (var (field, _) in fields)
        {
            if (TopologyFields.Contains(field))
                throw fail($"\"{field}\" changes the Dual Chain topology; scenes may only change {string.Join(", ", SceneRoutingFields[..^1])} and {SceneRoutingFields[^1]}");
            if (field == "pan") throw fail("\"pan\" is live only, not a scene value");
            if (!SceneRoutingFields.Contains(field)) throw fail($"unknown field \"{field}\"");
        }
        if (fields.Count == 0) throw fail("no changes");
        if (fields.ContainsKey("blend")) CheckBlend(fields["blend"], fail);
        if (fields.ContainsKey("align")) CheckAlign(fields["align"], fail);
        if (fields.ContainsKey("inverted")) CheckInverted(fields["inverted"], fail);
    }

    /// <summary>The routing a Scene plays: the song's routing with the scene's blend/align/inverted over it; null for a single chain song.</summary>
    public static SongRouting? SceneRouting(JsonObject song, JsonObject? scene)
    {
        var routing = ResolveRouting(song["routing"], song.ContainsKey("routing"));
        if (routing is null || (scene?["changes"] as JsonObject)?["routing"] is not JsonObject change) return routing;
        return routing with
        {
            Blend = change.ContainsKey("blend") ? Js.Double(change["blend"]!) : routing.Blend,
            Align = change.ContainsKey("align") ? (int)Js.Double(change["align"]!) : routing.Align,
            Inverted = change.ContainsKey("inverted") ? change["inverted"]!.GetValue<bool>() : routing.Inverted,
        };
    }

    static void WriteText(byte[] buf, int offset, JsonNode? node, bool present, string label)
    {
        string text = Js.Text(node, present);
        if (!PrintableAscii.IsMatch(text)) throw new SongException($"{label} must be 1-16 printable ASCII characters: \"{text}\"");
        Array.Clear(buf, offset, TextField);
        Encoding.ASCII.GetBytes(text, 0, text.Length, buf, offset);
    }

    static int Checksum(byte[] buf)
    {
        int sum = 0;
        for (int i = 0; i < OffsetChecksum; i++) sum += buf[i];
        return sum & 0xffff;
    }

    /// <summary>Build a .prst file from name, author and the 11 blocks.</summary>
    public static byte[] BuildPreset(byte[] template, JsonNode? name, bool namePresent, string author, JsonObject blocks, JsonNode? routing = null, bool routingPresent = false)
    {
        if (template.Length != FileSize || Encoding.ASCII.GetString(template, 0, 4) != "TSRP") throw new SongException("template must be a 1224-byte GP-200 user preset");
        var resolved = SlotModules.Select(module =>
        {
            if (blocks[module] is not JsonObject block) throw new SongException($"missing block {module}");
            return ResolveBlock(module, block);
        }).ToList();
        var dual = ResolveRouting(routing, routingPresent);
        var buf = (byte[])template.Clone();
        WriteText(buf, OffsetName, name, namePresent, "name");
        WriteText(buf, OffsetAuthor, JsonValue.Create(author), true, "author");
        for (int slot = 0; slot < SlotModules.Length; slot++) buf[OffsetRouting + slot] = (byte)slot;
        for (int slot = 0; slot < resolved.Count; slot++)
        {
            var (effect, on, values) = resolved[slot];
            int @base = BlockStart + slot * BlockSize;
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(@base), 0x00440014);
            buf[@base + 4] = (byte)slot;
            buf[@base + 5] = (byte)(on ? 1 : 0);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(@base + 6), ParamSlots);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(@base + 8), effect.Id);
            for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(@base + ParamsOffset + i * 4), values[i]);
        }
        if (dual is not null)
        {
            var chain = dual.Chain;
            for (int position = 0; position < chain.Count; position++) buf[OffsetRouting + position] = (byte)chain[position];
            buf[OffsetMode] = (byte)(DualMode | dual.Split);
            buf[OffsetSend] = (byte)dual.Start;
            buf[OffsetReturn] = (byte)dual.End;
            int vol = BlockStart + (SlotModules.Length - 1) * BlockSize + ParamsOffset;
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(vol + ChainWordSlot * 4), dual.ChainWord);
            BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(vol + BlendWordSlot * 4), (float)dual.Blend);
        }
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(OffsetChecksum), (ushort)Checksum(buf));
        return buf;
    }
}
