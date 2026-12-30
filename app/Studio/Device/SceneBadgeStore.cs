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
    int? probedSlot;
    bool dirty = true;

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
        if (counts.Count == 0) return;
        counts.Clear();
        Changed?.Invoke();
    }

    /// <summary>Records a count without reading the pedal (tests, and the window when it already knows).</summary>
    internal void Observe(int slot, int count)
    {
        bool changed = count > 0 ? !counts.TryGetValue(slot, out var known) || known != count : counts.Remove(slot);
        if (count > 0) counts[slot] = count;
        if (changed) Changed?.Invoke();
    }

    /// <summary>
    /// Runs one read of the active preset's snapshot and records what it says. A null read (firmware without the service)
    /// changes nothing; a failed read throws and leaves the store as it was. True when a count changed.
    /// </summary>
    internal async Task<bool> ProbeAsync(Func<Task<SceneHead?>> read)
    {
        if (await read() is not { } head) return false;
        bool changed = head.Count > 0 ? !counts.TryGetValue(head.Slot, out var known) || known != head.Count : counts.Remove(head.Slot);
        if (head.Count > 0) counts[head.Slot] = head.Count;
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
