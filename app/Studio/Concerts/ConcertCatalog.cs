// Our own (odd/tasks/concert-mode.md T3, S4): the songs a concert can use, read through the app's song library (Studio/Songs/SongLibrary: SongsFile) from the
// repository's presets/songs/*.json. Read only; nothing here builds a preset or touches the pedal. Files that do not load are skipped (the concert
// validation names them when a concert points at one).
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gp200.Ai.Song;
using Gp200.Replica.Songs;

namespace Gp200.Replica.Concerts;

/// <summary>A song the user picked in the library: the repo-relative songs file and the song's <c>file</c>.</summary>
internal sealed record SongPick(string SongsFile, string Song);

/// <summary>A scene A-H of a song and the label its spec gives it (the letter when it has none).</summary>
internal sealed record CatalogScene(string Id, string Label);

/// <summary>A step of the concert's scene order: the label and the scene it selects.</summary>
internal sealed record CatalogSection(string Label, string Scene);

/// <summary>One song of a songs file: its <c>file</c>, patch <c>name</c> and <c>song</c> title, and its scenes A-H in order.</summary>
internal sealed record CatalogSong(string File, string Name, string Song, IReadOnlyList<CatalogScene> Scenes)
{
    /// <summary>What the concert shows for the song: its title, else its patch name, else its file.</summary>
    public string Title => new[] { Song, Name, File }.First(text => !string.IsNullOrWhiteSpace(text));

    /// <summary>The scenes a section can select: BASE and the song's own.</summary>
    public IReadOnlyList<string> SceneChoices => ["BASE", .. Scenes.Select(scene => scene.Id)];

    /// <summary>The sections a concert gets for the song when it names none (ConcertFile's rule): one per scene with its label, or just BASE.</summary>
    public IReadOnlyList<CatalogSection> DefaultSections =>
        Scenes.Count > 0 ? [.. Scenes.Select(scene => new CatalogSection(scene.Label, scene.Id))] : [new CatalogSection("BASE", "BASE")];
}

/// <summary>A songs file: its repo-relative path ("presets/songs/the-1975.json"), the artist and its songs.</summary>
internal sealed record CatalogFile(string Path, string Artist, IReadOnlyList<CatalogSong> Songs)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

internal sealed class ConcertCatalog(string repoRoot)
{
    static readonly Regex SceneLetter = new("^[A-H]\\z", RegexOptions.CultureInvariant);
    IReadOnlyList<CatalogFile>? files;

    public string SongsFolder { get; } = System.IO.Path.Combine(System.IO.Path.GetFullPath(repoRoot), "presets", "songs");

    /// <summary>The songs files directly inside presets/songs, by name (read once; <see cref="Reload"/> reads again).</summary>
    public IReadOnlyList<CatalogFile> Files() => files ??= Load();

    public void Reload() => files = null;

    IReadOnlyList<CatalogFile> Load()
    {
        if (!Directory.Exists(SongsFolder)) return [];
        var result = new List<CatalogFile>();
        foreach (string path in Directory.EnumerateFiles(SongsFolder, "*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            try
            {
                var file = SongsFile.Load(path);
                result.Add(new CatalogFile($"presets/songs/{System.IO.Path.GetFileName(path)}", file.Artist, [.. file.Songs.Select(Song)]));
            }
            catch (Exception error) when (error is SongException or IOException or UnauthorizedAccessException or JsonException) { }
        }
        return result;
    }

    static CatalogSong Song(SongEntry entry)
    {
        var scenes = new List<CatalogScene>();
        if (entry.Spec["scenes"] is JsonObject declared)
        {
            foreach (string id in declared.Select(p => p.Key).Where(id => SceneLetter.IsMatch(id)).OrderBy(id => id, StringComparer.Ordinal))
            {
                string? label = Js.IsString(declared[id]?["label"]) ? declared[id]!["label"]!.GetValue<string>() : null;
                scenes.Add(new CatalogScene(id, label is { } text && text.Trim() != "" ? text : id));
            }
        }
        return new CatalogSong(entry.File, entry.Name, entry.Title, scenes);
    }

    /// <summary>The song <paramref name="key"/> names in a songs file (by file, else name, else title, ignoring case and outer spaces), or null when there is none or it is ambiguous.</summary>
    public CatalogSong? Find(string path, string key)
    {
        if (Files().FirstOrDefault(f => f.Path == path) is not { } file) return null;
        string wanted = key.Trim();
        foreach (var field in new Func<CatalogSong, string>[] { s => s.File, s => s.Name, s => s.Song })
        {
            var found = file.Songs.Where(s => string.Equals(field(s).Trim(), wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count > 0) return found.Count == 1 ? found[0] : null;
        }
        return null;
    }
}
