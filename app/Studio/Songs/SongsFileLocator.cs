// Our own (odd/tasks/roadmap-songs-live.md T15, S11): where the "Cargar canción…" dialog starts. The songs files live in the project repository
// (presets/songs/*.json), not in the app's data folder, so the default is found by walking up from where the app runs (a dotnet build under app/...
// or the working directory) until a repository with the The 1975 file shows up. Nothing is created and nothing is read here beyond File.Exists.
namespace Gp200.Replica.Songs;

internal static class SongsFileLocator
{
    internal const string DefaultFile = "the-1975.json";
    static readonly string[] DefaultParts = ["presets", "songs", DefaultFile];

    /// <summary>The repository's <c>presets/songs/the-1975.json</c> found from the app's own folder or the working directory, or null when neither is inside a checkout.</summary>
    internal static string? Default() => Default(AppContext.BaseDirectory, Directory.GetCurrentDirectory());

    /// <summary>The first <c>presets/songs/the-1975.json</c> found walking up from any of <paramref name="starts"/> (nearest folder first).</summary>
    internal static string? Default(params string?[] starts)
    {
        foreach (string? start in starts)
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            for (var dir = SafeDirectory(start); dir is not null; dir = dir.Parent)
            {
                string candidate = Path.Combine([dir.FullName, .. DefaultParts]);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    static DirectoryInfo? SafeDirectory(string path)
    {
        try { return new DirectoryInfo(path); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException) { return null; }
    }
}
