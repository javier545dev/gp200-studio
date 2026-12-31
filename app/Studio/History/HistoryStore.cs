// Our own (odd/tasks/roadmap-songs-live.md S5/S6): UI-free reads for the "Historial" rail area. It lists the full backups the app
// and the agent gateway keep under ~/Documents/GP200 Respaldos (the 256-preset folders named "yyyy-MM-dd HH-mm-ss" at the root,
// in "antes de actualizar" and in "agente") and the gateway's write journal (agente/diario/<seq>-<time>-<kind>-<pos>/entrada.json).
// Everything is read-only and rooted at one injectable folder; nothing here touches the pedal or writes a file.
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gp200.Replica;

/// <summary>Where a full backup came from.</summary>
internal enum BackupOrigin { App, BeforeFirmware, Agent }

/// <summary>What a backup holds for one slot: a preset, a cleared slot, no file, or a file that is not a preset.</summary>
internal enum SlotState { Preset, Empty, Missing, Unreadable }

/// <summary>One full backup folder; <paramref name="Name"/> is the folder name, <paramref name="Presets"/> the number of preset files in it.</summary>
internal sealed record HistoryBackup(string Folder, string Name, DateTime When, int Presets, BackupOrigin Origin);

/// <summary>One of the 256 slots of a backup; <paramref name="File"/> is null when the backup has no file for it.</summary>
internal sealed record HistoryBackupSlot(int Slot, string Position, string Name, SlotState State, string? File);

/// <summary>
/// One gateway journal entry (entrada.json). <paramref name="Folder"/> is the entry's folder name under the journal; the files are
/// absolute paths, null when the entry did not keep them (a bank or settings write has no preset files).
/// </summary>
internal sealed record HistoryJournalEntry(
    string Folder, int Sequence, string Tool, int Slot, string Position, DateTime When, string Status, string? Approval,
    string BeforeName, string NewName, string? Error, bool Undone, IReadOnlyList<string> Changes, string? BeforeFile, string? AfterFile);

internal sealed class HistoryStore(string root)
{
    internal const string BeforeFirmwareFolder = "antes de actualizar", AgentFolder = "agente", JournalFolder = "diario";
    const string DateFormat = "yyyy-MM-dd HH-mm-ss";
    static readonly Regex PresetFileName = new(@"^(\d{3}) .+\.prst$", RegexOptions.CultureInvariant);
    static string? overrideRoot;

    /// <summary>~/Documents/GP200 Respaldos (the same folder as the library's backups); tests set a temp folder.</summary>
    internal static string DefaultRoot
    {
        get => overrideRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GP200 Respaldos");
        set => overrideRoot = value;
    }

    internal string Root => root;
    internal string JournalRoot => Path.Combine(root, AgentFolder, JournalFolder);

    /// <summary>Every full backup of the three folders, newest first (a dated folder with no preset files is not a backup).</summary>
    internal IReadOnlyList<HistoryBackup> Backups()
    {
        var found = new List<HistoryBackup>();
        void In(string folder, BackupOrigin origin)
        {
            if (!Directory.Exists(folder)) return;
            foreach (string dir in SafeDirectories(folder))
            {
                string name = Path.GetFileName(dir);
                if (!DateTime.TryParseExact(name, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)) continue;
                int presets = PresetFiles(dir).Count;
                if (presets > 0) found.Add(new HistoryBackup(dir, name, when, presets, origin));
            }
        }
        In(root, BackupOrigin.App);
        In(Path.Combine(root, BeforeFirmwareFolder), BackupOrigin.BeforeFirmware);
        In(Path.Combine(root, AgentFolder), BackupOrigin.Agent);
        return [.. found.OrderByDescending(b => b.When).ThenByDescending(b => b.Folder, StringComparer.Ordinal)];
    }

    /// <summary>The 256 slots of a backup in order, with the preset name read from each .prst file.</summary>
    internal IReadOnlyList<HistoryBackupSlot> Slots(HistoryBackup backup)
    {
        var files = PresetFiles(backup.Folder);
        var slots = new List<HistoryBackupSlot>(256);
        for (int slot = 0; slot < 256; slot++)
        {
            string position = BankService.Position(slot);
            if (!files.TryGetValue(slot, out string? file)) { slots.Add(new(slot, position, "", SlotState.Missing, null)); continue; }
            slots.Add(Read(slot, position, file));
        }
        return slots;
    }

    static HistoryBackupSlot Read(int slot, string position, string file)
    {
        try
        {
            var document = new PresetDocument(File.ReadAllBytes(file));
            return new(slot, position, document.Name, Cleared(document) ? SlotState.Empty : SlotState.Preset, file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            return new(slot, position, "", SlotState.Unreadable, file);
        }
    }

    // The capture BankService compares with needs its Data file; a build without it just shows the preset.
    static bool Cleared(PresetDocument document)
    {
        try { return BankService.IsCleared(document); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException) { return false; }
    }

    /// <summary>The slot-numbered preset files of a backup folder ("000 01-A.prst"), by slot.</summary>
    static SortedDictionary<int, string> PresetFiles(string folder)
    {
        var files = new SortedDictionary<int, string>();
        try
        {
            foreach (string file in Directory.GetFiles(folder, "*.prst").Order(StringComparer.Ordinal))
                if (PresetFileName.Match(Path.GetFileName(file)) is { Success: true } match && int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) is var slot and < 256)
                    files.TryAdd(slot, file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return files;
    }

    static string[] SafeDirectories(string folder)
    {
        try { return Directory.GetDirectories(folder); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    // ---------- journal ----------

    /// <summary>The agent's journal entries, newest first by their sequence number (the clock can go back); unreadable ones are skipped.</summary>
    internal IReadOnlyList<HistoryJournalEntry> Journal()
    {
        var entries = new List<HistoryJournalEntry>();
        foreach (string dir in SafeDirectories(JournalRoot))
            if (ReadEntry(dir) is { } entry) entries.Add(entry);
        return [.. entries.OrderByDescending(e => e.Sequence).ThenByDescending(e => e.Folder, StringComparer.Ordinal)];
    }

    static HistoryJournalEntry? ReadEntry(string dir)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "entrada.json")));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            string Text(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
            string? Optional(string name) => Text(name) is { Length: > 0 } text ? text : null;
            string tool = Text("Tool") is { Length: > 0 } named ? named : Text("Kind");
            var changes = root.TryGetProperty("Changes", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString() ?? "").ToList() : [];
            DateTime when = root.TryGetProperty("Created", out var created) && created.ValueKind == JsonValueKind.String && created.TryGetDateTimeOffset(out var offset) ? offset.LocalDateTime : default;
            int slot = root.TryGetProperty("Slot", out var slotValue) && slotValue.TryGetInt32(out int number) ? number : -1;
            bool undone = root.TryGetProperty("Undone", out var undoneValue) && undoneValue.ValueKind == JsonValueKind.True;
            string name = Path.GetFileName(dir);
            string? Existing(string file) => File.Exists(Path.Combine(dir, file)) ? Path.Combine(dir, file) : null;
            return new HistoryJournalEntry(name, Sequence(name), tool, slot, Text("Position"), when, Text("Status"), Optional("Approval"),
                Text("BeforeName"), Text("NewName"), Optional("Error"), undone, changes, Existing("antes.prst"), Existing("despues.prst") ?? Existing("nuevo.prst"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>The 6 leading digits of an entry folder ("000035-…"), or 0 for any other name.</summary>
    static int Sequence(string name) =>
        name.Length > 6 && name[6] == '-' && int.TryParse(name.AsSpan(0, 6), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
}
