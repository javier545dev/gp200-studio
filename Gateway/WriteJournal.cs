// Our own (odd/tasks/agent-gateway.md S3-S4): every agent write gets a journal folder before the human is asked: the
// slot as it was (antes.prst), what the agent sends (nuevo.prst), the readback (despues.prst) and entrada.json with the
// outcome. undo_last_write restores the newest applied write that was not undone yet.
using System.Text.Json;

namespace Gp200.Replica.Gateway;

internal sealed record JournalEntry(
    string Id, string Kind, int Slot, string Position, string BeforeName, string NewName, string Source,
    string Status, DateTime Created, DateTime? Finished = null, string? Error = null, string? UndoOf = null, bool Undone = false);

internal sealed class WriteJournal(string root)
{
    internal const string BeforeFile = "antes.prst", NewFile = "nuevo.prst", AfterFile = "despues.prst", EntryFile = "entrada.json";
    internal const string Pending = "pendiente", Applied = "aplicado", Cancelled = "cancelado", Failed = "fallo", Mismatch = "verificacion-fallida";
    internal const string Write = "write", Undo = "undo";
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal string Root => root;

    /// <summary>Creates the entry folder with the slot's current content and the incoming preset (status pendiente).</summary>
    internal string Begin(string kind, int slot, byte[] before, byte[] incoming, string source, DateTime now, string? undoOf = null)
    {
        string position = BankService.Position(slot);
        string id = $"{now:yyyyMMdd-HHmmss-fff}-{kind}-{position}";
        string folder = Path.Combine(root, id);
        for (int n = 2; Directory.Exists(folder); n++) folder = Path.Combine(root, $"{id}-{n}");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, BeforeFile), before);
        File.WriteAllBytes(Path.Combine(folder, NewFile), incoming);
        Save(folder, new JournalEntry(Path.GetFileName(folder), kind, slot, position, new PresetDocument(before).Name, new PresetDocument(incoming).Name, source, Pending, now, UndoOf: undoOf));
        return folder;
    }

    internal static JournalEntry Read(string folder) =>
        JsonSerializer.Deserialize<JournalEntry>(File.ReadAllText(Path.Combine(folder, EntryFile))) ?? throw new InvalidDataException(folder);

    internal void Finish(string folder, string status, DateTime now, byte[]? after = null, string? error = null)
    {
        if (after is not null) File.WriteAllBytes(Path.Combine(folder, AfterFile), after);
        Save(folder, Read(folder) with { Status = status, Finished = now, Error = error });
    }

    internal void MarkUndone(string folder) => Save(folder, Read(folder) with { Undone = true });

    /// <summary>The newest applied agent write not undone yet, or null.</summary>
    internal string? LastUndoable()
    {
        if (!Directory.Exists(root)) return null;
        foreach (string folder in Directory.GetDirectories(root).OrderByDescending(Path.GetFileName, StringComparer.Ordinal))
        {
            JournalEntry entry;
            try { entry = Read(folder); }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException) { continue; }
            if (entry is { Kind: Write, Status: Applied, Undone: false }) return folder;
        }
        return null;
    }

    static void Save(string folder, JournalEntry entry)
    {
        string path = Path.Combine(folder, EntryFile), temporary = path + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(entry, Indented));
        File.Move(temporary, path, true);
    }
}

/// <summary>Where the gateway saves: ~/Documents/GP200 Respaldos/agente (backups) and its diario (journal).</summary>
internal sealed record GatewayPaths(string BackupRoot)
{
    internal static GatewayPaths User => new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GP200 Respaldos"));
    internal string AgentBackups => Path.Combine(BackupRoot, "agente");
    internal string Journal => Path.Combine(AgentBackups, "diario");
}
