// Our own (odd/tasks/studio-scene-badges.md S5): the scene counts remembered on this Mac between sessions, one small JSON
// file in the app data folder (AppPaths.Root, whose historical name "GP200 Replica" is kept on purpose). Each slot keeps a
// fingerprint of its preset bytes: the count is trusted again only while the pedal still holds the same preset there.
// A missing, corrupt or oversized file reads as empty and a failed save is only logged: this cache never raises an error.
using System.Text.Json;

namespace Gp200.Replica;

internal sealed class SceneBadgeFile
{
    /// <summary>What was learned about one slot: its Scene count (4 or 8) and the fingerprint of the preset it was learned on.</summary>
    internal sealed record Entry(string Fingerprint, int Count);

    const int Version = 1;
    const long MaxBytes = 256 * 1024;
    const int MaxFingerprint = 128;
    static string? overridePath;

    /// <summary>~/Library/Application Support/GP200 Replica/scene-counts.json (the folder keeps its historical name).</summary>
    internal static string UserPath => Path.Combine(AppPaths.Root, "scene-counts.json");

    /// <summary>The path set here (tests redirect it to a temp folder), else <see cref="UserPath"/>.</summary>
    internal static string DefaultPath
    {
        get => !string.IsNullOrWhiteSpace(overridePath) ? overridePath : UserPath;
        set => overridePath = value;
    }

    readonly string? path;

    /// <summary>The default location, resolved at each use.</summary>
    internal SceneBadgeFile() { }
    internal SceneBadgeFile(string path) => this.path = path;

    string Path_ => path ?? DefaultPath;

    sealed record Stored(int Version, Dictionary<string, StoredEntry> Slots);
    sealed record StoredEntry(string? Fingerprint, int Count);

    /// <summary>The remembered entries; anything unreadable gives an empty set and entries that make no sense are skipped.</summary>
    internal Dictionary<int, Entry> Load()
    {
        var entries = new Dictionary<int, Entry>();
        try
        {
            var info = new FileInfo(Path_);
            if (!info.Exists || info.Length is 0 or > MaxBytes) return entries;
            using var json = JsonDocument.Parse(File.ReadAllBytes(Path_));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("slots", out var slots) || slots.ValueKind != JsonValueKind.Object)
                return entries;
            foreach (var property in slots.EnumerateObject())
            {
                if (!int.TryParse(property.Name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int slot) || slot is < 0 or > 255) continue;
                var value = property.Value;
                if (value.ValueKind != JsonValueKind.Object
                    || !value.TryGetProperty("fingerprint", out var fingerprint) || fingerprint.ValueKind != JsonValueKind.String
                    || !value.TryGetProperty("count", out var count) || !count.TryGetInt32(out int scenes)) continue;
                string text = fingerprint.GetString() ?? "";
                if (text.Length is 0 or > MaxFingerprint || scenes is < 1 or > 8) continue;
                entries[slot] = new Entry(text, scenes);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            entries.Clear();
        }
        return entries;
    }

    /// <summary>Replaces the file with <paramref name="entries"/> (write to a temporary file, then move). Failures are logged, not thrown.</summary>
    internal void Save(IReadOnlyDictionary<int, Entry> entries)
    {
        string? temporary = null;
        try
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(Path_))!;
            Directory.CreateDirectory(folder);
            temporary = Path.Combine(folder, $"scene-counts-{Guid.NewGuid():N}.tmp");
            var stored = new Stored(Version, entries.OrderBy(p => p.Key)
                .ToDictionary(p => p.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), p => new StoredEntry(p.Value.Fingerprint, p.Value.Count)));
            File.WriteAllText(temporary, JsonSerializer.Serialize(stored, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
            File.Move(temporary, Path_, true);
            temporary = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            ConnectionLog.Write("scene counts not saved", error);
        }
        finally
        {
            try { if (temporary is not null && File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
