// The own images folder's preference file (odd/tasks/studio-effect-artwork.md S2). The service itself is Artwork/EffectArtwork.cs; this
// file replaces the unused port stub that carried the name (it loaded Data/Effects/<name>.png, which nothing called).
namespace Gp200.Replica;

/// <summary>The own images folder in its own small file under the app data folder (<c>AppPaths.Root</c>, which keeps its historical name).
/// Missing, corrupt or odd content is "no folder"; a failed write is reported, never thrown.</summary>
internal sealed class EffectArtworkPreferences
{
    internal const string FileName = "effect-artwork.json";

    static string? defaultPath;

    /// <summary>Where a new store reads and writes; tests point it at a temp file before opening a window.</summary>
    internal static string DefaultPath
    {
        get => string.IsNullOrEmpty(defaultPath) ? Path.Combine(AppPaths.Root, FileName) : defaultPath;
        set => defaultPath = value;
    }

    internal EffectArtworkPreferences(string? path = null) => FilePath = path ?? DefaultPath;

    internal string FilePath { get; }

    internal string? LoadOwnFolder()
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(FilePath));
            var root = document.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            return root.TryGetProperty("ownFolder", out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    internal bool SaveOwnFolder(string? folder)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
            var json = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?> { ["version"] = 1, ["ownFolder"] = folder },
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
