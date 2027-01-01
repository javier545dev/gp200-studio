// Port of gp-200-presets/tools/lib/{song,scenes}.mjs. Error messages must match the JS ones (fixtures/ai contract).
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gp200.Ai.Song;

/// <summary>The drums a song asks for (S8a): the pedal's pattern slot 1-100, its stock name and the tempo in BPM (40-250).</summary>
public sealed record SongDrums(int Pattern, string Name, int Bpm);

public static class SongBuilder
{
    static readonly string[] DrumFields = ["pattern", "bpm"];
    const int MinDrumBpm = 40, MaxDrumBpm = 250;

    /// <summary>The pedal's 100 stock drum pattern names in slot order (upstream DeviceSettings.DrumPatterns); pattern N is <c>DrumPatterns[N - 1]</c>.</summary>
    public static readonly IReadOnlyList<string> DrumPatterns = LoadDrumPatterns();

    static string[] LoadDrumPatterns()
    {
        using var doc = JsonDocument.Parse(Prst.Resource("drum-patterns.json"));
        return [.. doc.RootElement.EnumerateArray().Select(name => name.GetString()!)];
    }

    /// <summary>Capacity of the four-scene (SC10) store in Custom firmware, from Goaltoday SceneLayout.Sc10Capacity.</summary>
    public const int Sc10Capacity = 380;
    static readonly string[] ChangeFields = ["on", "params"];
    static readonly string[] SceneIds = ["A", "B", "C", "D", "E", "F", "G", "H"];
    static readonly string[] Four = ["A", "B", "C", "D"];
    static readonly int[] VolExtraSlots = [13, 14];

    /// <summary>Merge a scene change over the BASE block (JS: { ...base, on: change.on ?? base.on, params: { ...base.params, ...change.params } }).</summary>
    static JsonObject Merge(JsonObject baseBlock, JsonObject? change)
    {
        var merged = (JsonObject)baseBlock.DeepClone();
        if (change is null) return merged;
        if (change["on"] is not null) merged["on"] = change["on"]!.DeepClone();
        var parameters = baseBlock["params"] is JsonObject p ? (JsonObject)p.DeepClone() : new JsonObject();
        foreach (var (key, value) in Prst.Entries(change["params"])) parameters[key] = value?.DeepClone();
        merged["params"] = parameters;
        return merged;
    }

    /// <summary>Validate one scene: { label, changes: { BLOCK: { on?, params? } } } with absolute values relative to BASE.</summary>
    public static void CheckScene(JsonObject song, string id, JsonNode? scene)
    {
        Exception Fail(string message) => new SongException($"scene {id}: {message}");
        if (!SceneIds.Contains(id)) throw Fail("id must be one of A-H");
        if (scene is not JsonObject obj || !Js.IsString(obj["label"]) || obj["changes"] is not (JsonObject or JsonArray)) throw Fail("expected { label, changes }");
        var entries = Prst.Entries(obj["changes"]).ToList();
        if (entries.Count == 0) throw Fail("no changes");
        foreach (var (module, change) in entries)
        {
            if (module == "routing")
            {
                Prst.CheckSceneRouting(change, song, message => Fail($"routing: {message}"));
                continue;
            }
            if ((song["blocks"] as JsonObject)?[module] is not JsonObject baseBlock) throw Fail($"unknown block {module}");
            var fields = Prst.Entries(change).Select(e => e.Key).ToList();
            foreach (var field in fields) if (!ChangeFields.Contains(field)) throw Fail($"{module}: unknown field \"{field}\"");
            if (fields.Count == 0) throw Fail($"{module}: no changes");
            try
            {
                Prst.ResolveBlock(module, Merge(baseBlock, change as JsonObject));
            }
            catch (SongException err)
            {
                throw Fail(err.Message);
            }
        }
    }

    static int Bits(float value) => BitConverter.SingleToInt32Bits(value);

    static int[] SceneWords(JsonObject song, JsonObject? scene)
    {
        var words = new List<int>();
        var blocks = (JsonObject)song["blocks"]!;
        var routing = Prst.SceneRouting(song, scene);
        for (int m = 0; m < Prst.SlotModules.Length; m++)
        {
            string module = Prst.SlotModules[m];
            var change = (scene?["changes"] as JsonObject)?[module] as JsonObject;
            var (effect, _, values) = Prst.ResolveBlock(module, Merge((JsonObject)blocks[module]!, change));
            var slots = effect.Params.Select(p => p.Idx).Concat(m == 10 ? VolExtraSlots : []).Distinct().Order();
            foreach (int slot in slots)
            {
                // A Dual Chain song's VOL words 13/14 are the scene's packed CHAIN word and BLEND.
                if (m == 10 && routing is not null && slot == 13) words.Add(unchecked((int)routing.ChainWord));
                else if (m == 10 && routing is not null && slot == 14) words.Add(Bits((float)routing.Blend));
                else words.Add(Bits(values[slot]));
            }
        }
        return words.ToArray();
    }

    static readonly HashSet<int> Small = Enumerable.Range(0, 201).Select(n => Bits(n)).ToHashSet();

    /// <summary>Port of Goaltoday Sc10Capacity.Estimate: header 74 B; equal-word runs 2 B (max 255); 0..200 integers 1 B; other words 5 B.</summary>
    public static int EstimateSc10(int[] baseWords, IReadOnlyList<int[]> sceneWords)
    {
        if (sceneWords.Count != 4) throw new SongException("SC10 requires four scenes");
        int size = 74;
        for (int a = 0; a < 4; a++)
        {
            var words = sceneWords[a];
            var reference = a == 0 ? baseWords : sceneWords[0];
            for (int i = 0; i < words.Length;)
            {
                int run = 0;
                while (i + run < words.Length && run < 255 && words[i + run] == reference[i + run]) run++;
                if (run > 0)
                {
                    size += 2;
                    i += run;
                    continue;
                }
                size += Small.Contains(words[i]) ? 1 : 5;
                i++;
            }
        }
        return size;
    }

    /// <summary>Estimated SC10 bytes when all scenes are within A-D (missing slots count as BASE), else null.</summary>
    public static int? SongSceneSize(JsonObject song)
    {
        var scenes = song["scenes"] as JsonObject;
        var ids = scenes?.Select(kv => kv.Key).ToList() ?? [];
        if (ids.Count == 0 || ids.Any(id => !Four.Contains(id))) return null;
        return EstimateSc10(SceneWords(song, null), Four.Select(id => SceneWords(song, scenes![id] as JsonObject)).ToList());
    }

    /// <summary>A number node as a double whether it was parsed from text or built in code (an int-backed node does not convert with GetValue&lt;double&gt;).</summary>
    static double AsDouble(JsonNode node) => Js.Double(node);

    /// <summary>
    /// Resolves the optional per-song <c>drums</c> ({ pattern, bpm }): <c>pattern</c> is a stock pattern name (ignoring case and outer spaces) or a
    /// number 1-100, <c>bpm</c> a whole number 40-250 that defaults to the song's own <c>bpm</c>. Null when the song has no drums. The error texts
    /// are the ones tools/lib/song.mjs <c>resolveDrums</c> throws (fixtures/ai contract).
    /// </summary>
    public static SongDrums? ResolveDrums(JsonObject song)
    {
        if (!song.ContainsKey("drums")) return null;
        static Exception Fail(string message) => new SongException($"drums: {message}");
        if (song["drums"] is not JsonObject drums) throw Fail("expected { pattern, bpm }");
        foreach (var (field, _) in drums) if (!DrumFields.Contains(field)) throw Fail($"unknown field \"{field}\"");
        const string hint = "a number 1-100 or a name such as \"Pop 1\"";
        if (!drums.ContainsKey("pattern")) throw Fail($"pattern is required ({hint})");
        var patternNode = drums["pattern"];
        int pattern;
        if (Js.IsString(patternNode))
        {
            string text = patternNode!.GetValue<string>();
            string wanted = text.Trim().ToLowerInvariant();
            int index = DrumPatterns.ToList().FindIndex(name => name.ToLowerInvariant() == wanted);
            if (index < 0) throw Fail($"unknown pattern \"{text}\" ({hint})");
            pattern = index + 1;
        }
        else if (Js.IsNumber(patternNode))
        {
            double number = AsDouble(patternNode!);
            if (!double.IsInteger(number)) throw Fail($"pattern must be a whole number 1..{DrumPatterns.Count}");
            if (number < 1 || number > DrumPatterns.Count) throw Fail($"pattern {Js.Number(number)} outside 1..{DrumPatterns.Count}");
            pattern = (int)number;
        }
        else throw Fail("pattern must be a name or a number 1..100");
        bool own = drums.ContainsKey("bpm");
        if (!own && !song.ContainsKey("bpm")) throw Fail("bpm is required (the song has no bpm)");
        var bpmNode = own ? drums["bpm"] : song["bpm"];
        if (!Js.IsNumber(bpmNode)) throw Fail("bpm must be a number");
        double bpm = AsDouble(bpmNode!);
        if (!double.IsInteger(bpm)) throw Fail($"bpm must be a whole number {MinDrumBpm}..{MaxDrumBpm}");
        if (bpm < MinDrumBpm || bpm > MaxDrumBpm) throw Fail($"bpm {Js.Number(bpm)} outside {MinDrumBpm}..{MaxDrumBpm}");
        return new SongDrums(pattern, DrumPatterns[pattern - 1], (int)bpm);
    }

    /// <summary>The song's Dual Chain routing (<c>routing</c>), resolved with the rules of tools/lib/prst.mjs <c>resolveRouting</c>; null for a single chain song.</summary>
    public static SongRouting? ResolveRouting(JsonObject song) => Prst.ResolveRouting(song["routing"], song.ContainsKey("routing"));

    /// <summary>Build one song into preset bytes, validating blocks, the optional Dual Chain routing, scenes, the optional drums and the SC10 estimate.</summary>
    public static (byte[] Bytes, int? SceneBytes) BuildSong(JsonObject song, string author)
    {
        var blocks = song["blocks"] as JsonObject ?? new JsonObject();
        var bytes = Prst.BuildPreset(Prst.Template, song["name"], song.ContainsKey("name"), author, blocks, song["routing"], song.ContainsKey("routing"));
        foreach (var key in blocks.Select(kv => kv.Key)) if (!Prst.SlotModules.Contains(key)) throw new SongException($"unknown block {key}");
        foreach (var (id, scene) in Prst.Entries(song["scenes"])) CheckScene(song, id, scene);
        ResolveDrums(song);
        int? sceneBytes = SongSceneSize(song);
        if (sceneBytes > Sc10Capacity) throw new SongException($"scene memory estimate {sceneBytes} bytes exceeds {Sc10Capacity} (SC10, four scenes)");
        return (bytes, sceneBytes);
    }
}
