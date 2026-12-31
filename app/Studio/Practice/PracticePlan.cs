// odd/tasks/roadmap-songs-live.md S8b / T9: the timeline of a practice run, read from a song spec. UI-free and pedal-free.
using System.Globalization;
using System.Text.Json.Nodes;
using Gp200.Ai.Song;

namespace Gp200.Replica;

/// <summary>
/// One stretch of the song: a <paramref name="Label"/>, the <paramref name="Scene"/> the pedal is on during it (0-7 = A-H, null = BASE)
/// and how many bars it lasts.
/// </summary>
internal sealed record PracticeSection(string Label, int? Scene, int Bars);

/// <summary>
/// What practice mode needs from a song spec: the effective tempo (the drums' own bpm, else the song's), the beats per bar
/// (<c>meter</c> "N/4", 4/4 by default), the pedal drums when the spec has them, and the section list.
/// </summary>
internal sealed record PracticeSong(string Name, int? Bpm, int BeatsPerBar, SongDrums? Drums, IReadOnlyList<PracticeSection> Sections)
{
    /// <summary>
    /// Reads one song object of a <c>presets/songs/*.json</c> spec. Sections come from an optional <c>sections</c> list
    /// ([{ label, scene: "A".."H"|"BASE", bars: 1-64 }], invalid entries skipped); when it gives none, one section per scene
    /// A-H is derived from <c>scenes</c> (label = the scene label's short name) with <see cref="PracticePlan.DefaultBars"/> bars.
    /// Invalid <c>drums</c> are ignored: the song can still be practised on its tempo.
    /// </summary>
    internal static PracticeSong FromSpec(JsonObject song)
    {
        string name = Text(song["song"]) ?? Text(song["name"]) ?? "";
        SongDrums? drums = null;
        try { drums = SongBuilder.ResolveDrums(song); }
        catch (Exception error) when (error is SongException or InvalidOperationException or FormatException) { }
        int? bpm = drums?.Bpm ?? Tempo(song["bpm"]);
        var derived = Derive(song["scenes"] as JsonObject);
        var sections = FromList(song["sections"] as JsonArray, derived);
        return new PracticeSong(name, bpm, ParseMeter(song["meter"]), drums, sections.Count > 0 ? sections : derived.Select(d => d.Section).ToList());
    }

    static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

    static double? Number(JsonNode? node) =>
        node is JsonValue value && (value.TryGetValue<double>(out var number) || double.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number)) ? number : null;

    static int? Tempo(JsonNode? node) => Number(node) is double bpm && bpm >= 1 && bpm <= 400 ? (int)Math.Round(bpm) : null;

    /// <summary>"N/4" with N from 1 to 12 beats; anything else (other denominators, numbers) falls back to 4/4.</summary>
    static int ParseMeter(JsonNode? node)
    {
        if (Text(node) is { } meter && meter.Split('/') is [var top, "4"] && int.TryParse(top, NumberStyles.None, CultureInfo.InvariantCulture, out int beats) && beats is >= 1 and <= PracticePlan.MaxBeatsPerBar)
            return beats;
        return PracticePlan.DefaultBeatsPerBar;
    }

    static int? SceneIndex(string id) => id.Length == 1 && id[0] is >= 'A' and <= 'H' ? id[0] - 'A' : null;

    /// <summary>One section per scene A-H of the spec, in letter order.</summary>
    static List<(string Id, PracticeSection Section)> Derive(JsonObject? scenes)
    {
        var list = new List<(string, PracticeSection)>();
        if (scenes is null) return list;
        foreach (var (id, node) in scenes.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            if (SceneIndex(id) is not int scene) continue;
            string label = Text((node as JsonObject)?["label"]) is { } text ? SceneToolbar.ShortName(text) : "";
            list.Add((id, new PracticeSection(label.Length > 0 ? label : id, scene, PracticePlan.DefaultBars)));
        }
        return list;
    }

    static List<PracticeSection> FromList(JsonArray? list, List<(string Id, PracticeSection Section)> derived)
    {
        var sections = new List<PracticeSection>();
        foreach (var node in list ?? [])
        {
            if (node is not JsonObject entry || !entry.ContainsKey("scene") || Number(entry["bars"]) is not double bars) continue;
            if (!double.IsInteger(bars) || bars < PracticePlan.MinBars || bars > PracticePlan.MaxBars) continue;
            int? scene;
            if (entry["scene"] is null) scene = null;
            else if (Text(entry["scene"]) is { } id) scene = id.Equals("BASE", StringComparison.OrdinalIgnoreCase) ? null : SceneIndex(id.ToUpperInvariant()) ?? -1;
            else continue;
            if (scene == -1) continue;
            string fallback = scene is int index ? derived.FirstOrDefault(d => d.Section.Scene == index).Section?.Label ?? LiveScenes.Letter(index) : "BASE";
            sections.Add(new PracticeSection(Text(entry["label"]) ?? fallback, scene, (int)bars));
        }
        return sections;
    }
}

/// <summary>Defaults and limits of a practice timeline.</summary>
internal static class PracticePlan
{
    /// <summary>Length of a derived section, and of one added by hand.</summary>
    internal const int DefaultBars = 8;
    internal const int MinBars = 1;
    internal const int MaxBars = 64;
    internal const int DefaultBeatsPerBar = 4;
    internal const int MaxBeatsPerBar = 12;
}
