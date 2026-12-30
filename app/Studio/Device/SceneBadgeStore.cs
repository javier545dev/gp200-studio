// Our own (odd/tasks/studio-scene-badges.md S2): which pedal presets have a Scene bank, as far as the app has read.
// The firmware has NO per-slot table: the MX42 snapshot (services 2/7) describes only the preset that is active on the
// pedal (SceneLayout.Slot / Header = that preset; SceneLayout.Identity/Keys are indexed by BLOCK 0..10, not by slot), and
// the stored preset the list read returns carries no scene flag. So the store keeps one count per slot the app has read
// (the active preset, whenever it changes or a scene command ran) and forgets them when the pedal's contents may differ.
using System.Text.Json;

namespace Gp200.Replica;

/// <summary>What one snapshot says about the preset that was active: its slot and how many Scenes its bank has (0 = none).</summary>
internal readonly record struct SceneHead(int Slot, int Count);

internal sealed class SceneBadgeStore
{
    internal static readonly IReadOnlyDictionary<int, int> None = new Dictionary<int, int>();

    readonly Dictionary<int, int> counts = [];
    // odd/tasks/studio-scene-badges.md S5: what the file holds (slot -> count + fingerprint of the preset it was learned on)
    // and the fingerprints of the last list read. A count is only remembered for a slot whose fingerprint is known.
    readonly Dictionary<int, SceneBadgeFile.Entry> remembered = [];
    readonly Dictionary<int, string> fingerprints = [];
    SceneBadgeFile? file;
    int? probedSlot;
    bool dirty = true;

    internal SceneBadgeStore(SceneBadgeFile? file = null) => this.file = file;

    /// <summary>Where the counts are remembered (the window sets the app data file; tests set a temp one).</summary>
    internal void UseFile(SceneBadgeFile file) => this.file = file;

    /// <summary>A count was added, changed or dropped: the list should repaint.</summary>
    internal event Action? Changed;

    /// <summary>Slot -> Scene count (4 or 8) for the slots known to have a bank; slots without one are absent.</summary>
    internal IReadOnlyDictionary<int, int> Counts => counts;

    /// <summary>Whether the active preset should be read again: it is not the one read last, or something marked the data stale.</summary>
    internal bool NeedsProbe(int? activeSlot) => activeSlot is not null && (dirty || probedSlot != activeSlot);

    /// <summary>A scene command or a write the app knows about: read the active preset again at the next chance.</summary>
    internal void MarkDirty() => dirty = true;

    /// <summary>The pedal's contents may differ from what was read (it was written, changed on its own or disconnected).</summary>
    internal void Forget()
    {
        probedSlot = null;
        dirty = true;
        fingerprints.Clear(); // the file stays: the next list read verifies it again (S5)
        if (counts.Count == 0) return;
        counts.Clear();
        Changed?.Invoke();
    }

    /// <summary>Records a count without reading the pedal (tests, and the window when it already knows).</summary>
    internal void Observe(int slot, int count)
    {
        if (Record(slot, count)) Changed?.Invoke();
    }

    /// <summary>Sets the count of a slot (0 = no bank), remembers it with the slot's fingerprint when that is known. True when the shown count changed.</summary>
    bool Record(int slot, int count)
    {
        bool changed = count > 0 ? !counts.TryGetValue(slot, out var known) || known != count : counts.Remove(slot);
        if (count > 0) counts[slot] = count;
        // Without a fingerprint nothing vouches for the count across sessions: the old entry of that slot goes too.
        bool saved = count > 0 && fingerprints.TryGetValue(slot, out var fingerprint)
            ? SetRemembered(slot, new SceneBadgeFile.Entry(fingerprint, count))
            : remembered.Remove(slot);
        if (saved) Save();
        return changed;
    }

    bool SetRemembered(int slot, SceneBadgeFile.Entry entry)
    {
        if (remembered.TryGetValue(slot, out var known) && known == entry) return false;
        remembered[slot] = entry;
        return true;
    }

    void Save() => file?.Save(remembered);

    /// <summary>Connect: loads the file. Nothing is shown yet; <see cref="ListRead"/> verifies each slot against the list.</summary>
    internal void Restore()
    {
        remembered.Clear();
        if (file is null) return;
        foreach (var (slot, entry) in file.Load()) remembered[slot] = entry;
    }

    /// <summary>
    /// The pedal list was read: keeps the fingerprints of its slots and checks what is remembered against them. A slot whose
    /// preset changed (or that is empty or missing now) loses its count for good; an unchanged one gets its count back.
    /// </summary>
    internal void ListRead(IReadOnlyList<PedalSlot> slots)
    {
        fingerprints.Clear();
        foreach (var slot in slots)
            if (!slot.Empty && slot.Fingerprint is { Length: > 0 } fingerprint) fingerprints[slot.Slot] = fingerprint;
        bool changed = false, saved = false;
        foreach (var (slot, entry) in remembered.ToList())
        {
            if (fingerprints.TryGetValue(slot, out var current) && current == entry.Fingerprint)
            {
                if (!counts.TryGetValue(slot, out int shown) || shown != entry.Count) { counts[slot] = entry.Count; changed = true; }
                continue;
            }
            remembered.Remove(slot);
            saved = true;
            changed |= counts.Remove(slot);
        }
        if (saved) Save();
        if (changed) Changed?.Invoke();
    }

    /// <summary>The app wrote these slots (a plain write clears a Scene bank whatever the bytes are): their counts are dropped everywhere.</summary>
    internal void Wrote(IEnumerable<int> slots)
    {
        bool changed = false, saved = false;
        foreach (int slot in slots)
        {
            changed |= counts.Remove(slot);
            saved |= remembered.Remove(slot);
            fingerprints.Remove(slot); // the bytes there are not the ones of the last list read any more
        }
        if (saved) Save();
        if (changed) Changed?.Invoke();
    }

    /// <summary>SHA-256 of a preset's bytes, lower-case hex: what ties a remembered count to the preset it was learned on.</summary>
    internal static string Fingerprint(byte[] bytes) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));


    /// <summary>
    /// Runs one read of the active preset's snapshot and records what it says. A null read (firmware without the service)
    /// changes nothing; a failed read throws and leaves the store as it was. True when a count changed.
    /// </summary>
    internal async Task<bool> ProbeAsync(Func<Task<SceneHead?>> read)
    {
        if (await read() is not { } head) return false;
        bool changed = Record(head.Slot, head.Count);
        probedSlot = head.Slot;
        dirty = false;
        if (changed) Changed?.Invoke();
        return changed;
    }

    /// <summary>4 (A-D) or 8 (A-H) for a snapshot with a Scene bank, 0 without one.</summary>
    internal static int CountOf(Mx42SceneSnapshot snapshot) => snapshot.HasScenes ? snapshot.Count : 0;

    /// <summary>
    /// The one read the pedal needs: the active preset's snapshot through the upstream transaction (the same call every scene
    /// command uses, CRC checked), holding the MIDI gate. Null without the snapshot capability. Tests never call it.
    /// </summary>
    internal static async Task<SceneHead?> ReadActiveAsync()
    {
        if (!Mx42Integration.Supports(Mx42Capability.SceneSnapshot)) return null;
        await DeviceMidi.OperationGate.WaitAsync();
        try
        {
            var snapshot = await Mx42SceneUsb.Read();
            return new SceneHead(snapshot.Slot, CountOf(snapshot));
        }
        finally { DeviceMidi.OperationGate.Release(); }
    }

    /// <summary>
    /// The Scene count of a .gpscene file on this Mac (plain bundle or envelope), read from its snapshot; 0 for anything
    /// that is not a valid scene file. No device context needed, so it works offline.
    /// </summary>
    internal static int CountInFile(string path)
    {
        try
        {
            if (!path.EndsWith(".gpscene", StringComparison.OrdinalIgnoreCase)) return 0;
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > SceneBanks.MaxFileBytes) return 0;
            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return 0;
            var bundle = root.TryGetProperty("Mx42", out var inner) && inner.ValueKind == JsonValueKind.Object ? inner : root;
            if (!bundle.TryGetProperty("Snapshot", out var snapshot) || snapshot.ValueKind != JsonValueKind.String) return 0;
            return CountOf(new Mx42SceneSnapshot(snapshot.GetBytesFromBase64()));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidDataException or InvalidOperationException)
        {
            return 0;
        }
    }
}
