// Our own (odd/tasks/concert-mode.md T3, S4): where the project repository is, for the "Conciertos" area. Concerts and the songs they point at live in the
// repository (presets/concerts, presets/songs), not in the app's data folder, so the root is found by walking up from where the app runs (a dotnet build
// under app/... or the working directory) to the nearest folder that has presets/songs. Nothing is created here.
namespace Gp200.Replica.Concerts;

internal static class ConcertLocator
{
    /// <summary>Tests point the area at a temporary repository.</summary>
    internal static string? RepoRootOverride { get; set; }

    /// <summary>The repository root, or null when neither the app's folder nor the working directory is inside a checkout.</summary>
    internal static string? RepoRoot() => RepoRootOverride ?? Find(AppContext.BaseDirectory, Directory.GetCurrentDirectory());

    /// <summary>The first folder, walking up from any of <paramref name="starts"/> (nearest first), that contains presets/songs.</summary>
    internal static string? Find(params string?[] starts)
    {
        foreach (string? start in starts)
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            for (var dir = SafeDirectory(start); dir is not null; dir = dir.Parent)
                if (Directory.Exists(Path.Combine(dir.FullName, "presets", "songs"))) return dir.FullName;
        }
        return null;
    }

    static DirectoryInfo? SafeDirectory(string path)
    {
        try { return new DirectoryInfo(path); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException) { return null; }
    }
}
