// odd/tasks/roadmap-songs-live.md S9 / T12: what the local sync queue holds. Values only: no file, no MIDI, no UI.
namespace Gp200.Replica;

/// <summary>What a pending change writes. Slots are numbered the way the user sees them: presets 0-255 (the library's slot),
/// drum patterns 1-100, IR 1-20, SnapTone 1-10, NAM 1-32; a setting's "slot" is the global-settings selector.</summary>
internal enum SyncKind { Preset, Drum, Ir, SnapTone, Nam, Setting }

/// <summary>Who queued the change: the user in the app, or an agent through the gateway (no pedal needed either way).</summary>
internal enum SyncSource { App, Agent }

/// <summary>A payload file stored next to the item: its size and SHA-256 (lower-case hex), checked every time it is read.</summary>
internal sealed record SyncBlob(int Bytes, string Sha256);

/// <summary>
/// One pending change. <see cref="Fingerprint"/> is what the target held on the pedal when the change was prepared, when it
/// was known (null: never read, e.g. queued offline): a preset slot's fingerprint (<c>PedalSlot.Fingerprint</c>), a resource
/// slot's <see cref="SyncFingerprint.Resource"/> or a setting's <see cref="SyncFingerprint.Setting"/>. <see cref="PedalName"/>
/// is the human name of that content. <see cref="Problem"/> is set (not stored) when the stored files are missing or damaged.
/// </summary>
internal sealed record SyncItem(
    string Id, SyncKind Kind, SyncSource Source, DateTime CreatedUtc, int Slot, string Name,
    string? Fingerprint, string? PedalName, string? Note, int? Value, SyncBlob? Payload, SyncBlob? Scenes, string? Problem = null);

/// <summary>What to queue: the item's bytes travel with it (a preset's .prst and optional .gpscene, a drum pattern, an IR WAV, a NAM file...).</summary>
internal sealed record SyncDraft(
    SyncKind Kind, SyncSource Source, int Slot, string Name, byte[]? Payload = null, byte[]? Scenes = null,
    string? Fingerprint = null, string? PedalName = null, int? Value = null, string? Note = null);

/// <summary>One item handed to the host's write seam with its stored bytes.</summary>
internal sealed record SyncWrite(SyncItem Item, byte[]? Payload, byte[]? Scenes);

/// <summary>One slot of a resource inventory (IR, SnapTone, NAM): occupied, its name and, when the pedal reports one, a sum.</summary>
internal sealed record SyncResourceSlot(bool Occupied, string Name, uint? Sum = null);

/// <summary>
/// What the pedal holds now, for the kinds that were asked for; a group that is null could not be read. <see cref="Unsupported"/>
/// maps a kind this build or firmware cannot send to the reason; <see cref="ScenesUnsupported"/> is why a preset's scenes cannot be written.
/// <see cref="Unreadable"/> maps a kind whose read failed to that failure: only the items of that kind are held back, the other kinds still plan.
/// </summary>
internal sealed record PedalSnapshot(
    IReadOnlyList<PedalSlot>? Presets = null, IReadOnlyList<SyncResourceSlot>? Ir = null, IReadOnlyList<SyncResourceSlot>? SnapTone = null,
    IReadOnlyList<SyncResourceSlot>? Nam = null, IReadOnlyDictionary<int, int>? Globals = null,
    IReadOnlyDictionary<SyncKind, string>? Unsupported = null, string? ScenesUnsupported = null,
    IReadOnlyDictionary<SyncKind, string>? Unreadable = null);

/// <summary>The fingerprints the queue stores for what a target held on the pedal, and how they are compared.</summary>
internal static class SyncFingerprint
{
    const string SumMark = ";sum:";

    /// <summary>"empty", or "name:&lt;name&gt;" with ";sum:&lt;8 hex&gt;" when the pedal reports a (non-zero) sum.</summary>
    internal static string Resource(SyncResourceSlot slot) =>
        !slot.Occupied ? "empty" : "name:" + slot.Name.TrimEnd() + (slot.Sum is > 0 ? SumMark + slot.Sum.Value.ToString("x8") : "");

    internal static string Setting(int value) => "value:" + value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    internal static int? SettingValue(string? fingerprint) =>
        fingerprint is { } text && text.StartsWith("value:", StringComparison.Ordinal) && int.TryParse(text.AsSpan(6), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value) ? value : null;

    internal static bool WasEmpty(string? fingerprint) => fingerprint == "empty";

    /// <summary>
    /// True when the slot still holds what the fingerprint recorded. A sum the pedal does not report (or reports as 0: the IR sum
    /// reads 0 on stock 1.7.4 and later, app/AGENTS.md) is not a content check, so the name alone decides then.
    /// </summary>
    internal static bool SameResource(string queued, SyncResourceSlot now)
    {
        if (queued == "empty") return !now.Occupied;
        if (!queued.StartsWith("name:", StringComparison.Ordinal) || !now.Occupied) return false;
        string body = queued[5..];
        uint? queuedSum = null;
        int mark = body.LastIndexOf(SumMark, StringComparison.Ordinal);
        if (mark >= 0 && uint.TryParse(body.AsSpan(mark + SumMark.Length), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint parsed))
        {
            queuedSum = parsed;
            body = body[..mark];
        }
        if (body != now.Name.TrimEnd()) return false;
        return queuedSum is not > 0 || now.Sum is not > 0 || queuedSum == now.Sum;
    }

    /// <summary>The human name recorded for a resource fingerprint ("empty" -> null).</summary>
    internal static string? ResourceName(string? fingerprint)
    {
        if (fingerprint is not { } text || !text.StartsWith("name:", StringComparison.Ordinal)) return null;
        string body = text[5..];
        int mark = body.LastIndexOf(SumMark, StringComparison.Ordinal);
        return mark >= 0 ? body[..mark] : body;
    }
}
