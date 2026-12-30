// Port of gp-200-presets/tools/lib/{song,scenes}.mjs. Error messages must match the JS ones (fixtures/ai contract).
using System.Text.Json.Nodes;

namespace Gp200.Ai.Song;

public static class SongBuilder
{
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
        for (int m = 0; m < Prst.SlotModules.Length; m++)
        {
            string module = Prst.SlotModules[m];
            var change = (scene?["changes"] as JsonObject)?[module] as JsonObject;
            var (effect, _, values) = Prst.ResolveBlock(module, Merge((JsonObject)blocks[module]!, change));
            var slots = effect.Params.Select(p => p.Idx).Concat(m == 10 ? VolExtraSlots : []).Distinct().Order();
            foreach (int slot in slots) words.Add(Bits(values[slot]));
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

    /// <summary>Build one song into preset bytes, validating blocks, scenes and the SC10 estimate.</summary>
    public static (byte[] Bytes, int? SceneBytes) BuildSong(JsonObject song, string author)
    {
        var blocks = song["blocks"] as JsonObject ?? new JsonObject();
        var bytes = Prst.BuildPreset(Prst.Template, song["name"], song.ContainsKey("name"), author, blocks);
        foreach (var key in blocks.Select(kv => kv.Key)) if (!Prst.SlotModules.Contains(key)) throw new SongException($"unknown block {key}");
        foreach (var (id, scene) in Prst.Entries(song["scenes"])) CheckScene(song, id, scene);
        int? sceneBytes = SongSceneSize(song);
        if (sceneBytes > Sc10Capacity) throw new SongException($"scene memory estimate {sceneBytes} bytes exceeds {Sc10Capacity} (SC10, four scenes)");
        return (bytes, sceneBytes);
    }
}
