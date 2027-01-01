using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gp200.Replica;

/// <summary>
/// Shared fixtures of the "Conciertos" tests (odd/tasks/concert-mode.md T3, S4): a temporary repository with two songs files and a
/// concerts folder, never the real presets/. Nothing here opens MIDI.
/// </summary>
internal sealed class ConcertRepo : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("gp200-concerts-").FullName;
    public string Songs => Path.Combine(Root, "presets", "songs");
    public string Concerts => Path.Combine(Root, "presets", "concerts");

    public ConcertRepo()
    {
        Directory.CreateDirectory(Songs);
        Directory.CreateDirectory(Concerts);
        File.WriteAllText(Path.Combine(Songs, "demo.json"), """
            { "artist": "Demo", "author": "Tests", "songs": [
              { "file": "01-One", "name": "ONE", "song": "One", "scenes": { "A": { "label": "Verse" }, "B": { "label": "Chorus" }, "C": {} } },
              { "file": "02-Two", "name": "TWO", "song": "Two", "scenes": { "A": { "label": "Intro" } } },
              { "file": "03-Three", "name": "THREE", "song": "Three" }
            ] }
            """);
        File.WriteAllText(Path.Combine(Songs, "other.json"), """
            { "artist": "Other", "author": "Tests", "songs": [ { "file": "10-Four", "name": "FOUR", "song": "Four" } ] }
            """);
    }

    public string Write(string fileName, string json)
    {
        string path = Path.Combine(Concerts, fileName);
        File.WriteAllText(path, json);
        return path;
    }

    /// <summary>A valid concert of the three demo songs, consecutive from 20-A.</summary>
    public string WriteValid(string fileName, string name, params string[] songs)
    {
        var list = songs.Length == 0 ? ["01-One", "02-Two"] : songs;
        var entries = string.Join(",", list.Select(song => $$"""{ "songsFile": "presets/songs/demo.json", "song": "{{song}}" }"""));
        return Write(fileName, $$"""{ "name": "{{name}}", "firstSlot": "20-A", "songs": [ {{entries}} ] }""");
    }

    public JsonObject Read(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>The real repository (presets/concerts/example.json), found from the test binaries.</summary>
    public static string? RealRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "presets", "concerts", "example.json"))) return dir.FullName;
        return null;
    }
}
