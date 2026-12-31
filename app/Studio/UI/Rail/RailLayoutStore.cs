// Rail order and pins on disk (odd/tasks/studio-rail-overflow.md S2): one small json in the app data folder
// (AppPaths.Root keeps its historical name). Missing, corrupt or odd content is the default layout; a failed write is
// reported, never thrown (the rail keeps working with the layout in memory).
using System.Text.Json;

namespace Gp200.Replica;

internal sealed class RailLayoutStore
{
    internal const string FileName = "rail-layout.json";
    const int Version = 1;

    static string? defaultPath;

    /// <summary>Where a new store reads and writes; tests point it at a temp file before opening a window.</summary>
    internal static string DefaultPath
    {
        get => string.IsNullOrEmpty(defaultPath) ? Path.Combine(AppPaths.Root, FileName) : defaultPath;
        set => defaultPath = value;
    }

    internal RailLayoutStore(string? path = null) => FilePath = path ?? DefaultPath;

    internal string FilePath { get; }

    internal RailLayoutState Load(IReadOnlyList<string> defaultOrder)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(FilePath));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new RailLayoutState(defaultOrder);
            return new RailLayoutState(defaultOrder, Strings(root, "order"), Strings(root, "pinned"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return new RailLayoutState(defaultOrder);
        }
    }

    /// <summary>Writes the whole layout through a temp file; false when the folder or file cannot be written.</summary>
    internal bool Save(RailLayoutState state)
    {
        string temp = FilePath + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
            using (var stream = File.Create(temp))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", Version);
                writer.WriteStartArray("order");
                foreach (var key in state.Order) writer.WriteStringValue(key);
                writer.WriteEndArray();
                writer.WriteStartArray("pinned");
                foreach (var key in state.Pinned) writer.WriteStringValue(key);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            File.Move(temp, FilePath, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try { File.Delete(temp); } catch (Exception) { /* best effort */ }
            return false;
        }
    }

    /// <summary>The string items of an array property; a missing or wrongly typed property is empty, non-strings are skipped.</summary>
    static IEnumerable<string> Strings(JsonElement root, string name) =>
        root.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!)
            : [];
}
