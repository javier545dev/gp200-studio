// odd/tasks/roadmap-songs-live.md S8b / T9: finds the song spec of a preset file for practice mode. Same search as
// SceneSet.ForPresetFile (a JSON next to the preset or in a songs/ folder up to three levels above, whose song "file" equals
// the preset's file name), but it keeps the whole song object so the drums, the tempo and the sections can be read.
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gp200.Replica;

internal static class PracticeSongLookup
{
    /// <summary>The practice song of a .prst, or null when no spec describes it. Reads files: call it off the UI thread.</summary>
    internal static PracticeSong? ForPresetFile(string path)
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
                    if (song["file"] is JsonValue value && value.TryGetValue<string>(out var name) && name == stem)
                        return PracticeSong.FromSpec(song);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                // Not a song spec: keep looking.
            }
        }
        return null;
    }
}
