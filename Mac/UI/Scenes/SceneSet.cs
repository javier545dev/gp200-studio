// Our own (redesign T5): scene data shown on the chain, read from our song specs (gp-200-presets songs/*.json and AI drafts).
using System.Globalization;
using System.Text.Json.Nodes;

namespace Gp200.Replica;

/// <summary>A scene's change to one block: on/off and parameter values (display units, as written in the song spec).</summary>
internal sealed record SceneBlockChange(bool? On, IReadOnlyDictionary<string, string> Params);

internal sealed record SceneInfo(string Id, string Label, IReadOnlyDictionary<byte, SceneBlockChange> Changes);

/// <summary>One row of the "Cambios por escena" table: BASE value and the value in every scene.</summary>
internal sealed record SceneRow(string Label, byte Module, string Base, IReadOnlyDictionary<string, string> Values);

internal sealed class SceneSet
{
    internal SceneSet(IReadOnlyList<SceneInfo> scenes, IReadOnlyList<SceneRow> rows)
    {
        Scenes = scenes;
        Rows = rows;
    }

    internal IReadOnlyList<SceneInfo> Scenes { get; }
    internal IReadOnlyList<SceneRow> Rows { get; }

    internal IReadOnlySet<byte> ModulesChangedBy(string id) =>
        Scenes.FirstOrDefault(s => s.Id == id)?.Changes.Keys.ToHashSet() ?? [];

    static string Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<double>(out var d) ? d.ToString("0.####", CultureInfo.InvariantCulture) : "—";
    static string OnOff(bool on) => on ? "ON" : "OFF";

    /// <summary>Builds the set from one song of a spec ({ blocks, scenes: { A: { label, changes } } }); null when it has no scenes.</summary>
    internal static SceneSet? FromSong(JsonObject song)
    {
        if (song["scenes"] is not JsonObject scenes || scenes.Count == 0 || song["blocks"] is not JsonObject blocks) return null;
        var list = new List<SceneInfo>();
        foreach (var (id, node) in scenes)
        {
            if (node is not JsonObject scene || scene["changes"] is not JsonObject changes) continue;
            var parsed = new Dictionary<byte, SceneBlockChange>();
            foreach (var (blockName, change) in changes)
            {
                int module = Array.IndexOf(PresetDocument.Modules, blockName);
                if (module < 0 || change is not JsonObject c) continue;
                bool? on = c["on"] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
                var values = (c["params"] as JsonObject ?? []).ToDictionary(p => p.Key, p => Number(p.Value));
                parsed[(byte)module] = new SceneBlockChange(on, values);
            }
            list.Add(new SceneInfo(id, scene["label"]?.GetValue<string>() ?? id, parsed));
        }
        if (list.Count == 0) return null;

        // Rows: every block/param any scene touches, in chain order (on/off first, then params).
        var rows = new List<SceneRow>();
        foreach (byte module in list.SelectMany(s => s.Changes.Keys).Distinct().Order())
        {
            string name = PresetDocument.Modules[module];
            var baseBlock = blocks[name] as JsonObject;
            if (list.Any(s => s.Changes.TryGetValue(module, out var ch) && ch.On is not null))
            {
                bool baseOn = baseBlock?["on"]?.GetValue<bool>() ?? false;
                rows.Add(new SceneRow($"{name} · " + MacText.T("estado"), module, OnOff(baseOn),
                    list.ToDictionary(s => s.Id, s => OnOff(s.Changes.TryGetValue(module, out var ch) && ch.On is bool on ? on : baseOn))));
            }
            foreach (var param in list.SelectMany(s => s.Changes.TryGetValue(module, out var ch) ? ch.Params.Keys : []).Distinct())
            {
                string baseValue = Number(baseBlock?["params"]?[param]);
                rows.Add(new SceneRow($"{name} · {param}", module, baseValue,
                    list.ToDictionary(s => s.Id, s => s.Changes.TryGetValue(module, out var ch) && ch.Params.TryGetValue(param, out var v) ? v : baseValue)));
            }
        }
        return new SceneSet(list, rows);
    }

    /// <summary>Finds the song spec that produced a .prst: a JSON next to it or in a songs/ folder up to three levels above, whose song "file" equals the preset file name.</summary>
    internal static SceneSet? ForPresetFile(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        var candidates = new List<string>();
        // Listing can fail on folders macOS protects (TCC) or without permission: such folders are skipped, never fatal.
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 2 };
        for (int level = 0; dir is not null && level < 4; level++, dir = Path.GetDirectoryName(dir))
        {
            try
            {
                candidates.AddRange(Directory.EnumerateFiles(dir, "*.json", new EnumerationOptions { IgnoreInaccessible = true }));
                var songs = Path.Combine(dir, "songs");
                if (Directory.Exists(songs)) candidates.AddRange(Directory.EnumerateFiles(songs, "*.json", options));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Unreadable folder: keep looking higher up.
            }
        }
        foreach (var file in candidates.Distinct())
        {
            try
            {
                if (new FileInfo(file).Length > 2_000_000) continue;
                if (JsonNode.Parse(File.ReadAllText(file))?["songs"] is not JsonArray songs) continue;
                foreach (var song in songs.OfType<JsonObject>())
                    if (song["file"]?.GetValue<string>() == stem)
                        return FromSong(song);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            {
                // Not a song spec: keep looking.
            }
        }
        return null;
    }
}
