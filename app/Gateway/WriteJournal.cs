// Our own (odd/tasks/agent-gateway.md S3-S4): every agent write gets a journal folder before the human is asked: the
// slot as it was (antes.prst), what the agent sends (nuevo.prst), the readback (despues.prst) and entrada.json with the
// outcome. undo_last_write restores the newest write that may have changed the slot (applied, unverified, failed
// verification, failed mid-write, or interrupted while escribiendo) and was not undone yet. Entries are numbered in
// order, so the newest one never depends on the local clock.
using System.Text.Json;

namespace Gp200.Replica.Gateway;

internal sealed record JournalEntry(
    string Id, string Kind, int Slot, string Position, string BeforeName, string NewName, string Source,
    string Status, DateTime Created, DateTime? Finished = null, string? Error = null, string? UndoOf = null, bool Undone = false,
    string? Tool = null, IReadOnlyList<string>? Changes = null,
    // T3 (S12-S15): what the entry touched besides one preset (null = a preset slot), why it cannot be undone, and the
    // slots of a bank operation.
    string? Target = null, string? NoUndo = null, IReadOnlyList<int>? Slots = null,
    // S16: who approved it, "aprobado por permiso" (the app's agent-mode grant) or "aprobado en el diálogo".
    string? Approval = null);

internal sealed class WriteJournal(string root)
{
    internal const string BeforeFile = "antes.prst", NewFile = "nuevo.prst", AfterFile = "despues.prst", EntryFile = "entrada.json";
    /// <summary>The slot's Scene bank before the write (S10), and the bank the gateway wrote / read back.</summary>
    internal const string BeforeScenesFile = "antes.gpscene", NewScenesFile = "nuevo.gpscene", AfterScenesFile = "despues.gpscene";
    /// <summary>The preset was written and verified, but its Scene bank could not be put back (S10).</summary>
    internal const string ScenesLost = "escenas-no-restauradas";
    internal const string Pending = "pendiente", Applied = "aplicado", Cancelled = "cancelado", Failed = "fallo", Mismatch = "verificacion-fallida";
    /// <summary>Written, but the readback itself failed: the slot may or may not hold the new preset.</summary>
    internal const string Unverified = "sin-verificar";
    /// <summary>The slot changed on the pedal while the human was deciding: nothing was written.</summary>
    internal const string Changed = "posicion-cambiada";
    /// <summary>Approved and the write started; the process ended before recording the outcome.</summary>
    internal const string Writing = "escribiendo";
    internal const string Write = "write", Undo = "undo";
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal string Root => root;

    /// <summary>Creates the entry folder with the slot's current content and the incoming preset (status pendiente).</summary>
    internal string Begin(string kind, int slot, byte[] before, byte[] incoming, string source, DateTime now, string? undoOf = null,
        string? tool = null, IReadOnlyList<string>? changes = null)
    {
        string position = BankService.Position(slot);
        string folder = NewFolder(kind, position, now);
        File.WriteAllBytes(Path.Combine(folder, BeforeFile), before);
        File.WriteAllBytes(Path.Combine(folder, NewFile), incoming);
        Save(folder, new JournalEntry(Path.GetFileName(folder), kind, slot, position, new PresetDocument(before).Name, new PresetDocument(incoming).Name, source, Pending, now, UndoOf: undoOf,
            Tool: tool, Changes: changes is { Count: > 0 } ? changes : null));
        return folder;
    }

    /// <summary>
    /// T3: an entry for anything else the gateway writes (bank operations, drum bank, IR/SnapTone, settings): the files
    /// that describe the state before (and what is sent), and the entry itself (status pendiente).
    /// </summary>
    internal string BeginAction(string kind, string target, int slot, string position, string beforeName, string newName,
        IReadOnlyDictionary<string, byte[]> files, string source, DateTime now, string? undoOf, string tool, IReadOnlyList<string> changes,
        string? noUndo = null, IReadOnlyList<int>? slots = null)
    {
        string folder = NewFolder(kind, position, now);
        foreach (var (name, bytes) in files) File.WriteAllBytes(Path.Combine(folder, name), bytes);
        Save(folder, new JournalEntry(Path.GetFileName(folder), kind, slot, position, beforeName, newName, source, Pending, now, UndoOf: undoOf,
            Tool: tool, Changes: changes.Count > 0 ? changes : null, Target: target, NoUndo: noUndo, Slots: slots));
        return folder;
    }

    string NewFolder(string kind, string position, DateTime now)
    {
        // A sequence number orders the entries (the local clock can go back at the DST change); the local time only
        // helps a person reading the folder names.
        string folder;
        for (int sequence = NextSequence(); ; sequence++)
        {
            folder = Path.Combine(root, $"{sequence:D6}-{now:yyyyMMdd-HHmmss}-{kind}-{position}");
            if (Directory.Exists(folder)) continue;
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    internal static JournalEntry Read(string folder) =>
        JsonSerializer.Deserialize<JournalEntry>(File.ReadAllText(Path.Combine(folder, EntryFile))) ?? throw new InvalidDataException(folder);

    internal void Finish(string folder, string status, DateTime now, byte[]? after = null, string? error = null, IReadOnlyDictionary<string, byte[]>? files = null)
    {
        if (after is not null) File.WriteAllBytes(Path.Combine(folder, AfterFile), after);
        foreach (var (name, bytes) in files ?? new Dictionary<string, byte[]>()) File.WriteAllBytes(Path.Combine(folder, name), bytes);
        Save(folder, Read(folder) with { Status = status, Finished = now, Error = error });
    }

    /// <summary>
    /// Saved right before the write starts (approved, slot re-read): if the process dies mid-write the entry stays
    /// escribiendo, which counts as may-have-written, while an entry still pendiente provably never wrote.
    /// </summary>
    internal void MarkWriting(string folder) => Save(folder, Read(folder) with { Status = Writing });

    /// <summary>S16: records who approved the write (the grant or the human in the dialog).</summary>
    internal void MarkApproval(string folder, string approval) => Save(folder, Read(folder) with { Approval = approval });

    internal void MarkUndone(string folder) => Save(folder, Read(folder) with { Undone = true });

    /// <summary>Statuses whose write may have reached the pedal (cancelled, refused or pending ones never did).</summary>
    static readonly string[] MayHaveWritten = [Applied, Writing, Unverified, Mismatch, Failed, ScenesLost];

    /// <summary>The entry's sequence number (the 6 leading digits of its folder name), or 0 for any other name.</summary>
    static int Sequence(string folder)
    {
        string name = Path.GetFileName(folder);
        return name.Length > 6 && name[6] == '-' && int.TryParse(name.AsSpan(0, 6), System.Globalization.NumberStyles.None, null, out int n) ? n : 0;
    }

    int NextSequence() => Directory.Exists(root) ? Directory.GetDirectories(root).Select(Sequence).DefaultIfEmpty(0).Max() + 1 : 1;

    /// <summary>
    /// The newest agent write that may have changed the pedal and was not undone yet, or null. An entry that cannot be
    /// undone (an IR or SnapTone overwrite) is returned too, never skipped: undo_last_write refuses it, because undoing an
    /// older write behind it could revert or delete newer work (T3 verification D1).
    /// </summary>
    internal string? LastUndoable()
    {
        if (!Directory.Exists(root)) return null;
        foreach (string folder in Directory.GetDirectories(root).OrderByDescending(Sequence).ThenByDescending(Path.GetFileName, StringComparer.Ordinal))
        {
            JournalEntry entry;
            try { entry = Read(folder); }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException) { continue; }
            if (entry is { Kind: Write, Undone: false } && MayHaveWritten.Contains(entry.Status)) return folder;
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
internal sealed record GatewayPaths(string BackupRoot, string? Home = null)
{
    /// <summary>read_slot only writes under this folder (the user's home; tests use their temp folder).</summary>
    internal string AllowedRoot => Home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    internal static GatewayPaths User => new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GP200 Respaldos"));
    internal string AgentBackups => Path.Combine(BackupRoot, "agente");
    internal string Journal => Path.Combine(AgentBackups, "diario");
}
