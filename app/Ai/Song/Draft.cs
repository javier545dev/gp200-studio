// Port of gp-200-presets/tools/lib/draft.mjs: AI draft (provider-neutral JSON) -> song spec, plus validation.
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Gp200.Ai.Song;

public static class Draft
{
    public const string Author = "gp200-presets";
    static readonly string[] SceneIds = ["A", "B", "C", "D"];
    // \z, not $: in .NET "$" also matches before a final newline, JS does not.
    static readonly Regex SafeFile = new("^[A-Za-z0-9][A-Za-z0-9-]*\\z");
    static readonly Regex NonAlnum = new("[^A-Za-z0-9]+");

    public static JsonNode? ParseDraft(string text)
    {
        int start = text.IndexOf('{');
        int end = text.LastIndexOf('}');
        if (start < 0 || end < start) throw new SongException("the answer contains no JSON object");
        try
        {
            return JsonNode.Parse(text[start..(end + 1)]);
        }
        catch (JsonException err)
        {
            throw new SongException($"the answer is not valid JSON ({err.Message})");
        }
    }

    static bool Has(JsonObject obj, string key) => obj.ContainsKey(key);

    public static JsonObject ToSong(JsonNode? node)
    {
        if (node is not JsonObject draft) throw new SongException("the answer is not a JSON object");
        if (draft["blocks"] is not JsonObject draftBlocks) throw new SongException("missing blocks");
        foreach (var field in new[] { "name", "song", "album", "guitar" }) if (!Js.IsString(draft[field])) throw new SongException($"{field} must be text");
        if (Has(draft, "notes") && !Js.IsString(draft["notes"])) throw new SongException("notes must be text");
        if (!Js.IsNumber(draft["bpm"]) || !(draft["bpm"]!.GetValue<double>() is >= 20 and <= 400)) throw new SongException("bpm must be a number from 20 to 400");

        JsonObject Params(JsonNode? list, string where)
        {
            if (list is not null && list is not JsonArray) throw new SongException($"{where}: params must be a list");
            var output = new JsonObject();
            foreach (var p in (JsonArray?)list ?? [])
            {
                if (p is not JsonObject param || !Js.IsString(param["name"])) throw new SongException($"{where}: param without a name");
                string name = param["name"]!.GetValue<string>();
                if (name == "__proto__") throw new SongException($"{where}: invalid param name __proto__");
                if (output.ContainsKey(name)) throw new SongException($"{where}: param {name} appears twice");
                output[name] = param["value"]?.DeepClone();
            }
            return output;
        }

        var blocks = new JsonObject();
        foreach (var (module, value) in draftBlocks)
        {
            if (!Prst.SlotModules.Contains(module)) throw new SongException($"unknown block {module}");
            var b = value as JsonObject;
            var block = new JsonObject();
            if (b is not null && Has(b, "effect")) block["effect"] = b["effect"]?.DeepClone();
            if (b is not null && Has(b, "on")) block["on"] = b["on"]?.DeepClone();
            block["params"] = Params(b?["params"], module);
            blocks[module] = block;
        }

        if (draft["scenes"] is not null && draft["scenes"] is not JsonArray) throw new SongException("scenes must be a list");
        var scenes = new JsonObject();
        foreach (var item in (JsonArray?)draft["scenes"] ?? [])
        {
            var scene = item as JsonObject;
            var idNode = scene?["id"];
            string idText = Js.Text(idNode, scene is not null && Has(scene, "id"));
            if (!Js.IsString(idNode) || !SceneIds.Contains(idNode!.GetValue<string>())) throw new SongException($"scene {idText}: AI drafts use scenes A-D only");
            string id = idNode.GetValue<string>();
            if (scenes.ContainsKey(id)) throw new SongException($"scene {id} appears twice");
            if (scene!["changes"] is not JsonArray changesList) throw new SongException($"scene {id}: changes must be a list");
            var changes = new JsonObject();
            foreach (var entry in changesList)
            {
                var c = entry as JsonObject;
                var blockNode = c?["block"];
                if (!Js.IsString(blockNode) || !Prst.SlotModules.Contains(blockNode!.GetValue<string>()))
                    throw new SongException($"scene {id}: unknown block {Js.Text(blockNode, c is not null && Has(c, "block"))}");
                string block = blockNode.GetValue<string>();
                if (changes.ContainsKey(block)) throw new SongException($"scene {id}: block {block} appears twice");
                var change = new JsonObject();
                if (c!["on"] is not null) change["on"] = c["on"]!.DeepClone();
                if (c["params"] is JsonArray { Count: > 0 } list) change["params"] = Params(list, $"scene {id} {block}");
                changes[block] = change;
            }
            var label = new JsonObject();
            if (Has(scene, "label")) label["label"] = scene["label"]?.DeepClone();
            label["changes"] = changes;
            scenes[id] = label;
        }

        string Slug(string v) => NonAlnum.Replace(v, "-").Trim('-');
        string file = Js.IsString(draft["file"]) && SafeFile.IsMatch(draft["file"]!.GetValue<string>())
            ? draft["file"]!.GetValue<string>()
            : Slug(draft["name"]!.GetValue<string>()) is { Length: > 0 } slug ? slug : "ai-draft";

        var routing = ToRouting(draft["routing"]);
        var song = new JsonObject
        {
            ["file"] = file,
            ["name"] = draft["name"]!.DeepClone(),
            ["song"] = draft["song"]!.DeepClone(),
            ["album"] = draft["album"]!.DeepClone(),
            ["bpm"] = draft["bpm"]!.DeepClone(),
            ["guitar"] = draft["guitar"]!.DeepClone(),
            ["blocks"] = blocks,
            ["scenes"] = scenes,
        };
        if (routing is not null) song["routing"] = routing;
        if (Has(draft, "notes")) song["notes"] = draft["notes"]!.DeepClone();
        return song;
    }

    /// <summary>
    /// The draft's routing as the spec's: null (or absent) is a single chain song; the schema makes every routing field required, so "not used"
    /// arrives as null and is left out. Anything else is passed on as it is and the build's routing rules name what is wrong.
    /// </summary>
    static JsonNode? ToRouting(JsonNode? value) => value switch
    {
        null => null,
        JsonObject obj => new JsonObject(obj.Where(kv => kv.Value is not null).Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, kv.Value!.DeepClone()))),
        _ => value.DeepClone(),
    };

    /// <summary>Parse and validate one answer; returns the song or throws with the validator message.</summary>
    public static JsonObject Check(string text)
    {
        var song = ToSong(ParseDraft(text));
        SongBuilder.BuildSong(song, Author);
        return song;
    }
}
