// Our own (odd/tasks/roadmap-songs-live.md T1, S1): the reusable core of "song to pedal". It reads a song spec file
// (presets/songs/*.json) and builds one song with the C# port in app/Ai (SongBuilder: the same validation as
// tools/build.mjs, shared through fixtures/ai), then lists the structured scenes A-H as changes relative to BASE.
// Nothing here talks to the pedal; the MCP tool load_song (Gateway) and, later, the app use it.
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gp200.Ai.Song;

namespace Gp200.Replica.Songs;

/// <summary>One song of a spec file: <see cref="Spec"/> is the JSON object as written (blocks, scenes, notes).</summary>
internal sealed record SongEntry(string File, string Name, string Title, JsonObject Spec);

/// <summary>A song spec file: the artist and preset author, and its songs in file order.</summary>
internal sealed record SongsFile(string Path, string Artist, string Author, IReadOnlyList<SongEntry> Songs)
{
    internal static SongsFile Load(string path) => Parse(System.IO.File.ReadAllText(path), path);

    /// <summary>Reads the file's shape; the songs themselves are validated by <see cref="SongBuilds.Build"/>.</summary>
    internal static SongsFile Parse(string json, string path)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException error) { throw new SongException($"invalid songs file: {error.Message}"); }
        if (root is not JsonObject spec || spec["songs"] is not JsonArray songs) throw new SongException("songs file needs a \"songs\" array");
        if (!Js.IsString(spec["author"])) throw new SongException("songs file needs a string \"author\"");
        var entries = new List<SongEntry>();
        for (int i = 0; i < songs.Count; i++)
        {
            if (songs[i] is not JsonObject song || !Js.IsString(song["file"])) throw new SongException($"songs[{i}] needs a string \"file\"");
            string Text(string key) => Js.IsString(song[key]) ? song[key]!.GetValue<string>() : "";
            entries.Add(new SongEntry(Text("file"), Text("name"), Text("song"), song));
        }
        return new SongsFile(path, Js.IsString(spec["artist"]) ? spec["artist"]!.GetValue<string>() : "", spec["author"]!.GetValue<string>(), entries);
    }

    /// <summary>
    /// The songs <paramref name="key"/> names, ignoring case and outer spaces: the songs whose <c>file</c> matches; if none, those whose
    /// patch <c>name</c> matches; if none, those whose <c>song</c> title matches. More than one entry means the key is ambiguous.
    /// </summary>
    internal IReadOnlyList<SongEntry> Find(string key)
    {
        string wanted = key.Trim();
        bool Same(string text) => string.Equals(text.Trim(), wanted, StringComparison.OrdinalIgnoreCase);
        foreach (var field in new Func<SongEntry, string>[] { s => s.File, s => s.Name, s => s.Title })
            if (Songs.Where(s => Same(field(s))).ToList() is { Count: > 0 } found) return found;
        return [];
    }
}

/// <summary>One parameter of a scene change, by the display name the spec uses.</summary>
internal sealed record SongParam(string Name, double Value);

/// <summary>What a scene changes in one block (PRE … VOL, index 0-10): its on/off state and parameter values, absolute.</summary>
internal sealed record SongSceneChange(string Module, int ModuleIndex, bool? On, IReadOnlyList<SongParam> Params);

/// <summary>
/// What a scene changes in a Dual Chain song (T2, dual-chain-songs): only the BLEND, the alignment and the inverted flag, the words the Scene owns
/// (VOL words 13/14). The topology is the preset's and a scene cannot change it (the build refuses it).
/// </summary>
internal sealed record SongSceneRouting(double? Blend, int? Align, bool? Inverted);

/// <summary>A scene of the song: A = 0 … H = 7, its label and its changes relative to BASE (<see cref="Routing"/>: the Dual Chain values, when it changes any).</summary>
internal sealed record SongScene(string Id, int Index, string Label, IReadOnlyList<SongSceneChange> Changes, SongSceneRouting? Routing = null);

/// <summary>
/// A built song: the .prst bytes, the SC10 scene memory estimate (null when it does not apply), the scenes and the drums the spec asks for
/// (S8a: pattern slot 1-100, stock name, tempo; null when the song has none) and its Dual Chain routing (null for a single chain song).
/// </summary>
internal sealed record SongBuild(SongEntry Song, byte[] Preset, int? SceneBytes, IReadOnlyList<SongScene> Scenes, SongDrums? Drums = null, SongRouting? Routing = null);

internal static class SongBuilds
{
    /// <summary>
    /// Builds <paramref name="song"/> with the shared rules (effects, parameters, ranges, scenes, 380-byte SC10 estimate). A failure is a
    /// <see cref="SongException"/> whose message is the build error prefixed by the song file, exactly as tools/build.mjs prints it.
    /// </summary>
    internal static SongBuild Build(SongsFile file, SongEntry song)
    {
        byte[] preset;
        int? sceneBytes;
        try { (preset, sceneBytes) = SongBuilder.BuildSong(song.Spec, file.Author); }
        catch (SongException error) { throw new SongException($"{song.File}: {error.Message}"); }
        // BuildSong validated every scene, so the shapes read here are known good.
        var scenes = Prst.Entries(song.Spec["scenes"])
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => new SongScene(entry.Key, entry.Key[0] - 'A', entry.Value!["label"]!.GetValue<string>(),
                [.. Prst.Entries(entry.Value["changes"]).Where(change => change.Key != RoutingKey).Select(change => Change(change.Key, change.Value!))],
                SceneRouting((entry.Value["changes"] as JsonObject)?[RoutingKey] as JsonObject)))
            .ToList();
        return new SongBuild(song, preset, sceneBytes, scenes, SongBuilder.ResolveDrums(song.Spec), SongBuilder.ResolveRouting(song.Spec));
    }

    /// <summary>The scene's <c>routing</c> change ("routing" is not a block): blend, align and inverted, as the build validated them.</summary>
    const string RoutingKey = "routing";

    static SongSceneRouting? SceneRouting(JsonObject? change) => change is null ? null : new SongSceneRouting(
        change["blend"] is { } blend ? Js.Double(blend) : null,
        change["align"] is { } align ? (int)Js.Double(align) : null,
        change["inverted"] is { } inverted ? inverted.GetValue<bool>() : null);

    static SongSceneChange Change(string module, JsonNode change)
    {
        bool? on = change["on"] is { } flag ? flag.GetValue<bool>() : null;
        var parameters = Prst.Entries(change["params"]).Select(p => new SongParam(p.Key, p.Value!.GetValue<double>())).ToList();
        return new SongSceneChange(module, Array.IndexOf(Prst.SlotModules, module), on, parameters);
    }
}

/// <summary>
/// Text that comes from a songs file (title, artist, scene labels) and is shown to a person in an approval dialog (review
/// R1-dialog-untrusted-text): a crafted file must not be able to add or fake dialog lines. Control, format (bidi overrides, zero-width)
/// and line/paragraph separator characters become spaces, runs of whitespace collapse, and the length is capped with an ellipsis.
/// </summary>
internal static class SongText
{
    internal const int MaxLength = 60;

    internal static string Clean(string? text, int max = MaxLength)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var builder = new StringBuilder(text.Length);
        bool pendingSpace = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool pair = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
            if (pair)
            {
                if (pendingSpace && builder.Length > 0) builder.Append(' ');
                pendingSpace = false;
                builder.Append(c).Append(text[++i]);
                continue;
            }
            if (char.IsWhiteSpace(c) || char.IsSurrogate(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse)
            {
                pendingSpace = true;
                continue;
            }
            if (pendingSpace && builder.Length > 0) builder.Append(' ');
            pendingSpace = false;
            builder.Append(c);
        }
        string clean = builder.ToString();
        if (clean.Length <= max) return clean;
        int cut = Math.Max(max - 1, 0);
        if (cut > 0 && char.IsHighSurrogate(clean[cut - 1])) cut--;
        return clean[..cut].TrimEnd() + "…";
    }
}
