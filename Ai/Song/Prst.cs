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

    public static bool IsString(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String;
    public static bool IsNumber(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.Number;
    public static bool IsBoolean(JsonNode? node) => node is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False;
}

public static class Prst
{
    public static readonly string[] SlotModules = ["PRE", "WAH", "DST", "AMP", "NR", "CAB", "EQ", "MOD", "DLY", "RVB", "VOL"];

    const int FileSize = 1224;
    const int OffsetName = 0x44;
    const int OffsetAuthor = 0x54;
    const int TextField = 16;
    const int OffsetRouting = 0x94;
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
    public static byte[] BuildPreset(byte[] template, JsonNode? name, bool namePresent, string author, JsonObject blocks)
    {
        if (template.Length != FileSize || Encoding.ASCII.GetString(template, 0, 4) != "TSRP") throw new SongException("template must be a 1224-byte GP-200 user preset");
        var resolved = SlotModules.Select(module =>
        {
            if (blocks[module] is not JsonObject block) throw new SongException($"missing block {module}");
            return ResolveBlock(module, block);
        }).ToList();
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
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(OffsetChecksum), (ushort)Checksum(buf));
        return buf;
    }
}
