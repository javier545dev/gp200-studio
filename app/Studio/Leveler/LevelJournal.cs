// Our own (odd/tasks/live-studio-ideas.md T2, S1): the leveler's write journal. One JSON file per run in one folder (AppPaths.Root/leveler-journal by default):
// which presets were leveled, from what to what and what became of each. "Deshacer nivelado" reads the newest one back. Nothing here touches the pedal.
using System.Globalization;
using System.Text.Json;

namespace Gp200.Replica;

internal sealed record LevelJournalItem(int Slot, string Position, string Name, int Before, int After, string State);

/// <summary><paramref name="Kind"/> is "level" or "undo"; <paramref name="Undone"/> is set on a "level" run once its undo was written.</summary>
internal sealed record LevelJournalEntry(string Kind, string Title, DateTime When, string? Backup, bool Undone, IReadOnlyList<LevelJournalItem> Items)
{
    /// <summary>The slots of this run that ended written and read back equal (the only ones an undo puts back).</summary>
    internal IEnumerable<LevelJournalItem> Written => Items.Where(i => i.State == nameof(LevelState.Written));
}

internal sealed class LevelJournal(string root)
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    internal static string DefaultRoot => Path.Combine(AppPaths.Root, "leveler-journal");

    internal string Root => root;

    /// <summary>Writes (or rewrites, when <paramref name="file"/> is given) the entry and returns its path.</summary>
    internal string Save(LevelJournalEntry entry, string? file = null)
    {
        Directory.CreateDirectory(root);
        file ??= NewFile(entry);
        File.WriteAllText(file, JsonSerializer.Serialize(entry, Options));
        return file;
    }

    string NewFile(LevelJournalEntry entry)
    {
        string stem = $"{entry.When.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture)}-{entry.Kind}";
        string file = Path.Combine(root, stem + ".json");
        for (int n = 2; File.Exists(file); n++) file = Path.Combine(root, $"{stem}-{n}.json");
        return file;
    }

    /// <summary>The newest "level" run that wrote something and was not undone, with its file; null when there is none or the folder is missing.</summary>
    internal (LevelJournalEntry Entry, string File)? LatestUndoable()
    {
        if (!Directory.Exists(root)) return null;
        foreach (string file in Directory.EnumerateFiles(root, "*.json").OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal))
        {
            LevelJournalEntry? entry;
            try { entry = JsonSerializer.Deserialize<LevelJournalEntry>(File.ReadAllText(file)); }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { continue; }
            if (entry is not { Kind: "level", Undone: false } || !entry.Written.Any()) continue;
            return (entry, file);
        }
        return null;
    }
}
