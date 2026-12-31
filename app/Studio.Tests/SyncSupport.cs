using System.Runtime.CompilerServices;

namespace Gp200.Replica;

/// <summary>
/// Shared fixtures of the Sync tests (odd/tasks/roadmap-songs-live.md S9 / T12): temp queue folders, preset bytes and a fake
/// <see cref="ISyncHost"/> that records every call. Nothing here opens MIDI or touches the user's real queue folder.
/// </summary>
internal static class SyncSupport
{
    static readonly List<string> Folders = [];

    // Every other test that builds the main window reads an empty queue, never ~/Library/Application Support/GP200 Replica.
    internal static string ProductionDefaultRoot { get; private set; } = "";

    [ModuleInitializer]
    internal static void RedirectDefaultRoot()
    {
        ProductionDefaultRoot = SyncQueue.DefaultRoot;
        SyncQueue.DefaultRoot = Track(Directory.CreateTempSubdirectory("gp200-sync-default-").FullName);
    }

    internal static string Track(string folder) { lock (Folders) Folders.Add(folder); return folder; }

    internal static string TempRoot() => Path.Combine(Track(Directory.CreateTempSubdirectory("gp200-sync-").FullName), "sync-queue");

    internal static byte[] Template()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "tools", "data", "template.prst"))) return File.ReadAllBytes(Path.Combine(dir.FullName, "tools", "data", "template.prst"));
        throw new FileNotFoundException("tools/data/template.prst not found");
    }

    internal static byte[] Preset(string name)
    {
        var document = new PresetDocument(Template());
        document.SetGeneral(name, document.Volume, document.Tempo);
        return document.ToBytes();
    }

    internal static string Fp(byte[] preset) => SceneBadgeStore.Fingerprint(preset);

    internal static PedalSlot Slot(int slot, string name, byte[]? bytes = null, bool empty = false) =>
        new(slot, name, empty, Fp(bytes ?? Preset(name)));

    internal static SyncDraft PresetDraft(int slot, string name, string? pedalFingerprint = null, string? pedalName = null, byte[]? scenes = null, SyncSource source = SyncSource.App) =>
        new(SyncKind.Preset, source, slot, name, Payload: Preset(name), Scenes: scenes, Fingerprint: pedalFingerprint, PedalName: pedalName);

    internal static SyncDraft NamDraft(int slot, string name, string? pedalFingerprint = null) =>
        new(SyncKind.Nam, SyncSource.App, slot, name, Payload: [1, 2, 3, 4], Fingerprint: pedalFingerprint);

    internal static SyncDraft IrDraft(int slot, string name, string? pedalFingerprint = null) =>
        new(SyncKind.Ir, SyncSource.Agent, slot, name, Payload: [0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0], Fingerprint: pedalFingerprint);

    internal static SyncDraft SettingDraft(int selector, int value, string? pedalFingerprint = null) =>
        new(SyncKind.Setting, SyncSource.App, selector, $"selector {selector}", Value: value, Fingerprint: pedalFingerprint);

    internal static SyncResourceSlot Empty() => new(false, "");
    internal static SyncResourceSlot Taken(string name, uint? sum = null) => new(true, name, sum);

    /// <summary>A snapshot of a pedal whose 256 preset slots hold <paramref name="named"/> and are empty otherwise.</summary>
    internal static PedalSnapshot Pedal(IEnumerable<PedalSlot>? named = null, IReadOnlyList<SyncResourceSlot>? ir = null, IReadOnlyList<SyncResourceSlot>? nam = null,
        IReadOnlyDictionary<int, int>? globals = null, IReadOnlyDictionary<SyncKind, string>? unsupported = null, string? scenesUnsupported = null)
    {
        var slots = Enumerable.Range(0, 256).Select(i => new PedalSlot(i, "", true, "empty")).ToList();
        foreach (var slot in named ?? []) slots[slot.Slot] = slot;
        return new PedalSnapshot(slots, ir, null, nam, globals, unsupported, scenesUnsupported);
    }

    /// <summary>Records the order of every call; <see cref="FailOn"/> makes the write of those item ids throw.</summary>
    internal sealed class FakeHost : ISyncHost
    {
        public bool Connected { get; set; } = true;
        public bool Busy { get; set; }
        public PedalSnapshot Snapshot { get; set; } = Pedal();
        public bool Answer { get; set; } = true;
        public string? BackupFolder { get; set; } = "/tmp/gp200-backup";
        public bool BackupThrows { get; set; }
        public HashSet<string> FailOn { get; } = [];
        public List<string> Calls { get; } = [];
        public List<string> Questions { get; } = [];
        public List<SyncWrite> Writes { get; } = [];
        public IReadOnlyCollection<SyncKind>? LastKinds { get; private set; }

        public Task<PedalSnapshot> ReadSnapshotAsync(IReadOnlyCollection<SyncKind> kinds)
        {
            Calls.Add("snapshot");
            LastKinds = kinds;
            return Task.FromResult(Snapshot);
        }

        public Task<bool> ConfirmAsync(string message)
        {
            Calls.Add("confirm");
            Questions.Add(message);
            return Task.FromResult(Answer);
        }

        public Task<string?> BackupAsync()
        {
            Calls.Add("backup");
            if (BackupThrows) throw new IOException("disk full");
            return Task.FromResult(BackupFolder);
        }

        public Task WriteAsync(SyncWrite write)
        {
            Calls.Add($"write:{write.Item.Kind}:{write.Item.Slot}");
            Writes.Add(write);
            if (FailOn.Contains(write.Item.Id)) throw new IOException("la pedalera no respondió");
            return Task.CompletedTask;
        }

        public Task AfterWritesAsync(IReadOnlyList<SyncItem> attempted)
        {
            Calls.Add($"after:{attempted.Count}");
            return Task.CompletedTask;
        }
    }

    /// <summary>A pedal bank that records every preset write and holds the slots a snapshot reads.</summary>
    internal sealed class FakeBank(IReadOnlyList<PedalSlot> slots) : IPedalBank
    {
        public List<(int First, IReadOnlyList<byte[]> Presets)> Replaced { get; } = [];
        public bool FailWrite { get; set; }
        public Task<IReadOnlyList<PedalSlot>> ReadAllAsync() => Task.FromResult(slots);
        public Task<byte[]> ReadAsync(int slot) => Task.FromResult(Preset("x"));
        public Task<bool> IsEmptyAsync(int slot) => Task.FromResult(slots[slot].Empty);
        public Task RenameAsync(int slot, string name) => Task.CompletedTask;
        public Task CopyAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task SwapAsync(int first, int second) => Task.CompletedTask;
        public Task ClearAsync(int slot) => Task.CompletedTask;
        public Task CopyBankAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets)
        {
            if (FailWrite) throw new IOException("STORE falló");
            Replaced.Add((first, presets));
            return Task.CompletedTask;
        }
        public Task<PedalSlot> ReadSlotAsync(int slot) => Task.FromResult(slots[slot]);
    }
}
