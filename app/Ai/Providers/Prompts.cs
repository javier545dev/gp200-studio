// Port of gp-200-presets/tools/lib/prompt.mjs. Texts and schemas must match fixtures/ai/prompts.json.
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gp200.Ai.Song;

namespace Gp200.Ai.Providers;

public static class Prompts
{
    /// <summary>JSON.stringify-compatible output: compact, no HTML escaping, non-ASCII kept as is.</summary>
    public static readonly JsonSerializerOptions JsStringify = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = false };

    static readonly Lazy<string> Catalog = new(BuildCatalogText);

    static string BuildCatalogText()
    {
        using var doc = JsonDocument.Parse(Prst.Resource("effects.json"));
        var effects = doc.RootElement.EnumerateObject().Select(e => e.Value.Clone()).ToList();
        string Param(JsonElement p)
        {
            string name = p.GetProperty("name").GetString()!.Trim();
            if (p.GetProperty("type").GetString() == "knob")
                return $"{name} {Js.Number(p.GetProperty("min").GetDouble())}..{Js.Number(p.GetProperty("max").GetDouble())}";
            var options = p.GetProperty("options").EnumerateArray().Select(o => $"{Js.Number(o.GetProperty("id").GetDouble())}={o.GetProperty("name").GetString()}");
            return $"{name} {{{string.Join(", ", options)}}}";
        }
        return string.Join("\n", Prst.SlotModules.Select(m =>
        {
            var lines = effects
                .Where(e => e.GetProperty("modules").EnumerateArray().Any(x => x.GetString() == m))
                .Select(e =>
                {
                    var ps = string.Join("; ", e.GetProperty("params").EnumerateArray().Select(Param));
                    return $"  - {e.GetProperty("name").GetString()}: {(ps.Length > 0 ? ps : "(no params)")}";
                });
            return $"{m}:\n{string.Join("\n", lines)}";
        }));
    }

    public static string CatalogText() => Catalog.Value;

    static JsonObject Param() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject { ["name"] = new JsonObject { ["type"] = "string" }, ["value"] = new JsonObject { ["type"] = "number" } },
        ["required"] = new JsonArray("name", "value"),
        ["additionalProperties"] = false,
    };

    static JsonObject Block() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["effect"] = new JsonObject { ["type"] = "string" },
            ["on"] = new JsonObject { ["type"] = "boolean" },
            ["params"] = new JsonObject { ["type"] = "array", ["items"] = Param() },
        },
        ["required"] = new JsonArray("effect", "on", "params"),
        ["additionalProperties"] = false,
    };

    static JsonObject BlockList() => new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string", ["enum"] = Modules() } };

    /// <summary>Optional Dual Chain (null = a normal single chain): the spec's routing block, every field required so strict providers accept it.</summary>
    static JsonObject RoutingSchema() => new()
    {
        ["type"] = new JsonArray("object", "null"),
        ["properties"] = new JsonObject
        {
            ["mode"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("dual") },
            ["pre"] = BlockList(),
            ["a"] = BlockList(),
            ["b"] = BlockList(),
            ["post"] = BlockList(),
            ["blend"] = new JsonObject { ["type"] = "number" },
            ["align"] = new JsonObject { ["type"] = "number" },
            ["inverted"] = new JsonObject { ["type"] = "boolean" },
            ["pan"] = new JsonObject
            {
                ["type"] = new JsonArray("object", "null"),
                ["properties"] = new JsonObject { ["a"] = new JsonObject { ["type"] = "number" }, ["b"] = new JsonObject { ["type"] = "number" } },
                ["required"] = new JsonArray("a", "b"),
                ["additionalProperties"] = false,
            },
        },
        ["required"] = new JsonArray("mode", "pre", "a", "b", "post", "blend", "align", "inverted", "pan"),
        ["additionalProperties"] = false,
    };

    static JsonArray Modules() => new(Prst.SlotModules.Select(m => (JsonNode?)JsonValue.Create(m)).ToArray());

    /// <summary>The provider-neutral draft schema (OpenAI and Gemini).</summary>
    public static JsonObject DraftSchema() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["file"] = new JsonObject { ["type"] = "string" },
            ["name"] = new JsonObject { ["type"] = "string" },
            ["song"] = new JsonObject { ["type"] = "string" },
            ["album"] = new JsonObject { ["type"] = "string" },
            ["bpm"] = new JsonObject { ["type"] = "number" },
            ["guitar"] = new JsonObject { ["type"] = "string" },
            ["notes"] = new JsonObject { ["type"] = "string" },
            ["blocks"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject(Prst.SlotModules.Select(m => new KeyValuePair<string, JsonNode?>(m, Block()))),
                ["required"] = Modules(),
                ["additionalProperties"] = false,
            },
            ["scenes"] = new JsonObject
            {
                ["type"] = "array",
                ["maxItems"] = 4,
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["id"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("A", "B", "C", "D") },
                        ["label"] = new JsonObject { ["type"] = "string" },
                        ["changes"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["items"] = new JsonObject
                            {
                                ["type"] = "object",
                                ["properties"] = new JsonObject
                                {
                                    ["block"] = new JsonObject { ["type"] = "string", ["enum"] = Modules() },
                                    ["on"] = new JsonObject { ["type"] = new JsonArray("boolean", "null") },
                                    ["params"] = new JsonObject { ["type"] = "array", ["items"] = Param() },
                                },
                                ["required"] = new JsonArray("block", "on", "params"),
                                ["additionalProperties"] = false,
                            },
                        },
                    },
                    ["required"] = new JsonArray("id", "label", "changes"),
                    ["additionalProperties"] = false,
                },
            },
            ["routing"] = RoutingSchema(),
        },
        ["required"] = new JsonArray("file", "name", "song", "album", "bpm", "guitar", "notes", "blocks", "scenes", "routing"),
        ["additionalProperties"] = false,
    };

    /// <summary>Claude structured outputs reject array limits other than minItems 0/1, so its schema drops maxItems.</summary>
    public static JsonNode? WithoutMaxItems(JsonNode? node) => node switch
    {
        JsonArray array => new JsonArray(array.Select(WithoutMaxItems).ToArray()),
        JsonObject obj => new JsonObject(obj.Where(kv => kv.Key != "maxItems").Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, WithoutMaxItems(kv.Value)))),
        _ => node?.DeepClone(),
    };

    public static JsonObject ClaudeSchema() => (JsonObject)WithoutMaxItems(DraftSchema())!;

    public static string BasePrompt(string request, bool hasRecording, string? measured)
    {
        var lines = new List<string>
        {
            $"Design a Valeton GP-200 preset that recreates the main guitar tone of: {request}.",
            hasRecording
                ? "Listen to the attached recording and base the tone on what you hear (gain, EQ, modulation, delay, reverb), then refine it with what is known about the guitarist's gear."
                : "Base it on what is publicly known about the guitarist's gear and the recorded tone.",
        };
        if (!string.IsNullOrEmpty(measured)) lines.Add(measured);
        lines.AddRange(
        [
            "Rules:",
            "- Use ONLY effect names and parameter names from the catalog below, in the block they are listed under, with values inside the shown ranges (or option ids for {…} params).",
            "- Return all 11 blocks PRE WAH DST AMP NR CAB EQ MOD DLY RVB VOL. Turn unused blocks off. Delay times are milliseconds from the song tempo.",
            "- name: 1-16 printable ASCII characters for the patch name. file: kebab-case file name without extension.",
            "- scenes: up to 4 (A-D) only for sections that clearly need a different sound, each with a short label \"<section>: <changes>\". Changes use absolute values and only blocks of this preset; keep each scene small.",
            "- routing: null for a normal single chain (the usual answer). Use a Dual Chain only when the tone really needs two parallel paths, for example a wide stereo guitar with a dry amp path A and a wet modulation/delay path B: { mode: \"dual\", pre, a, b, post, blend, align, inverted, pan }. pre, a, b and post list the 11 block names exactly once between them, in signal order; a and b may not be empty, pre and post may be; the chain runs pre, then the paths a and b side by side, then post. blend 0-100 is the A/B mix (50 = equal), align -32..32 (0 = none), inverted flips path B phase, pan is null or { a, b } from -100 to 100. Scenes never change the routing.",
            "- notes: one or two sentences on the tone and how to play it. Do not invent facts; say when something is an approximation.",
            "- Answer with a single JSON object that matches the schema. No prose.",
            "",
            "Catalog (block: effect: param min..max; ...):",
            CatalogText(),
        ]);
        return string.Join("\n", lines);
    }

    public static string RepairPrompt(string prompt, string previous, string error) =>
        $"{prompt}\n\nYour previous answer was:\n{previous}\n\nIt failed validation with: {error}\nReturn the complete corrected JSON object.";

    /// <summary>The song spec back in the provider-neutral draft shape, so the model edits what it would return.</summary>
    public static JsonObject ToDraft(JsonObject song, string? notes)
    {
        JsonArray List(JsonNode? parameters) => new(Prst.Entries(parameters).Select(e => (JsonNode?)new JsonObject { ["name"] = e.Key, ["value"] = e.Value?.DeepClone() }).ToArray());
        var draft = new JsonObject();
        foreach (var key in new[] { "file", "name", "song", "album", "bpm", "guitar" }) if (song.ContainsKey(key)) draft[key] = song[key]?.DeepClone();
        draft["notes"] = notes ?? "";
        draft["blocks"] = new JsonObject(Prst.Entries(song["blocks"]).Select(e => new KeyValuePair<string, JsonNode?>(e.Key, new JsonObject
        {
            ["effect"] = e.Value?["effect"]?.DeepClone(),
            ["on"] = e.Value?["on"]?.DeepClone(),
            ["params"] = List(e.Value?["params"]),
        })));
        draft["scenes"] = new JsonArray(Prst.Entries(song["scenes"]).Select(e => (JsonNode?)new JsonObject
        {
            ["id"] = e.Key,
            ["label"] = e.Value?["label"]?.DeepClone(),
            // A scene's Dual Chain change (routing: blend, align, inverted) is not part of the draft shape: drafts never change the routing per scene.
            ["changes"] = new JsonArray(Prst.Entries(e.Value?["changes"]).Where(c => c.Key != "routing").Select(c => (JsonNode?)new JsonObject
            {
                ["block"] = c.Key,
                ["on"] = c.Value?["on"]?.DeepClone(),
                ["params"] = List(c.Value?["params"]),
            }).ToArray()),
        }).ToArray());
        draft["routing"] = ToDraftRouting(song["routing"]);
        return draft;
    }

    /// <summary>The spec's routing in the draft shape (defaults filled, pan null when absent), or null for a single chain song.</summary>
    static JsonNode? ToDraftRouting(JsonNode? routing)
    {
        if (routing is not JsonObject r) return null;
        return new JsonObject
        {
            ["mode"] = r["mode"]?.DeepClone(),
            ["pre"] = r["pre"]?.DeepClone(),
            ["a"] = r["a"]?.DeepClone(),
            ["b"] = r["b"]?.DeepClone(),
            ["post"] = r["post"]?.DeepClone(),
            ["blend"] = r["blend"]?.DeepClone() ?? 50,
            ["align"] = r["align"]?.DeepClone() ?? 0,
            ["inverted"] = r["inverted"]?.DeepClone() ?? false,
            ["pan"] = r["pan"] is JsonObject pan ? new JsonObject { ["a"] = pan["a"]?.DeepClone(), ["b"] = pan["b"]?.DeepClone() } : null,
        };
    }

    public static string RefinePrompt(string prompt, JsonObject draft, string feedback) =>
        $"{prompt}\n\nCurrent preset (JSON, same schema):\n{draft.ToJsonString(JsStringify)}\n\nRevise it with this feedback from the player: {feedback}\nChange only what the feedback needs and keep the rest as it is. Return the complete JSON object.";
}
