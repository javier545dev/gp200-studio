// odd/tasks/roadmap-songs-live.md S9 / T12: the local queue of changes prepared for the GP-200 while it was not connected.
//
// FORMAT (version 1), documented here so the gateway can append to it later (agents queue items offline, no pedal needed):
//
//   <root>/                          root = AppPaths.Root + "/sync-queue" (the historical app data folder, ~/Library/Application Support/GP200 Replica)
//     <id>.json                      one item; <id> = 1-64 chars of [A-Za-z0-9_-] and EXACTLY the item's "id" field
//     <id>.payload                   the item's bytes (a .prst, a drum pattern, an IR .wav, a SnapTone/NAM file); absent for a setting
//     <id>.scenes                    optional .gpscene container of a preset item
//
//   <id>.json (UTF-8, camelCase, unknown fields ignored):
//     { "version": 1,
//       "id": "<id>",
//       "kind": "preset" | "drum" | "ir" | "snaptone" | "nam" | "setting",
//       "source": "app" | "agent",
//       "created": "2026-12-30T18:30:00.0000000Z",           // ISO 8601 UTC; the queue is ordered by it, then by id
//       "slot": 12,                                          // preset 0-255, drum 1-100, ir 1-20, snaptone 1-10, nam 1-32; setting: the global selector
//       "name": "01-Chocolate",                              // what is being written (1-64 chars); shown in the list and used as the resource's name
//       "note": "free text",                                 // optional
//       "pedalFingerprint": "..." | null,                    // what the target held when this was prepared, when known (below)
//       "pedalName": "..." | null,                           // human name of that content
//       "value": 1,                                          // setting only: the new value
//       "payload": { "bytes": 1224, "sha256": "<hex>" },     // every kind but setting
//       "scenes":  { "bytes": 4210, "sha256": "<hex>" } }    // optional, preset only
//
//   pedalFingerprint: preset = SHA-256 hex of the slot's preset bytes (same as PedalSlot.Fingerprint, SceneBadgeStore.Fingerprint);
//   ir/snaptone/nam = "empty" or "name:<name>[;sum:<8 hex>]"; setting = "value:<n>". Null when the pedal was never read.
//
// To append: write <id>.payload (and <id>.scenes) first, then <id>.json, each as <file>.tmp renamed into place; the app only
// reads a *.json, so an item appears whole or not at all. To remove: delete <id>.json first, then its payload files.
// Nothing here ever throws on a bad folder: a missing folder is an empty queue and an unreadable or corrupt item file is skipped
// (its neighbours still load); an item whose payload is missing or does not match its recorded size/hash is listed with a Problem.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gp200.Replica;

internal sealed class SyncQueue(string root)
{
    internal const int Version = 1;
    internal const int MaxPayload = 16 * 1024 * 1024;
    internal const int MaxScenes = SceneBanks.MaxFileBytes;
    internal const int MaxName = 64;
    static readonly Regex IdPattern = new("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static long lastTicks;

    /// <summary>Where the app keeps its queue; tests point it at a temp folder.</summary>
    internal static string DefaultRoot { get; set; } = Path.Combine(AppPaths.Root, "sync-queue");

    readonly object gate = new();

    internal string Root { get; } = root;

    /// <summary>Raised after this instance added or removed an item (another writer's changes show on the next read).</summary>
    internal event Action? Changed;

    // ---------- reading ----------

    /// <summary>Every readable item, oldest first, payload files checked. Never throws.</summary>
    internal IReadOnlyList<SyncItem> Items()
    {
        lock (gate) return Load(verify: true);
    }

    /// <summary>How many items are queued, without reading their payloads.</summary>
    internal int Count
    {
        get { lock (gate) return Load(verify: false).Count; }
    }

    /// <summary>The item's main payload, or null when it has none or the stored file is missing or does not match.</summary>
    internal byte[]? ReadPayload(SyncItem item) => ReadBlob(item.Id, ".payload", item.Payload);

    /// <summary>The item's .gpscene, or null when it has none or the stored file is missing or does not match.</summary>
    internal byte[]? ReadScenes(SyncItem item) => ReadBlob(item.Id, ".scenes", item.Scenes);

    byte[]? ReadBlob(string id, string extension, SyncBlob? blob)
    {
        if (blob is null || !IdPattern.IsMatch(id)) return null;
        try
        {
            string path = Path.Combine(Root, id + extension);
            if (!File.Exists(path) || new FileInfo(path).Length != blob.Bytes) return null;
            byte[] bytes = File.ReadAllBytes(path);
            return string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), blob.Sha256, StringComparison.OrdinalIgnoreCase) ? bytes : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    List<SyncItem> Load(bool verify)
    {
        var items = new List<SyncItem>();
        string[] files;
        try { files = Directory.Exists(Root) ? Directory.GetFiles(Root, "*.json") : []; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return items; }
        foreach (string file in files)
        {
            try
            {
                if (ReadItem(file, verify) is { } item) items.Add(item);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or ArgumentException) { }
        }
        items.Sort((a, b) => a.CreatedUtc != b.CreatedUtc ? a.CreatedUtc.CompareTo(b.CreatedUtc) : string.CompareOrdinal(a.Id, b.Id));
        return items;
    }

    SyncItem? ReadItem(string file, bool verify)
    {
        string fileId = Path.GetFileNameWithoutExtension(file);
        if (!IdPattern.IsMatch(fileId)) return null;
        using var document = JsonDocument.Parse(File.ReadAllBytes(file));
        var json = document.RootElement;
        if (json.ValueKind != JsonValueKind.Object || Int("version", json) != Version) return null;
        if (Text("id", json) != fileId) return null;
        if (Kind(Text("kind", json)) is not { } kind || Source(Text("source", json)) is not { } source) return null;
        if (Int("slot", json) is not int slot || Text("name", json) is not { Length: > 0 } name) return null;
        if (!json.TryGetProperty("created", out var created) || created.ValueKind != JsonValueKind.String ||
            !DateTime.TryParse(created.GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var createdUtc)) return null;
        int? value = Int("value", json);
        var payload = Blob("payload", json);
        var scenes = Blob("scenes", json);
        if (kind == SyncKind.Setting ? value is null : payload is null) return null;
        var item = new SyncItem(fileId, kind, source, DateTime.SpecifyKind(createdUtc, DateTimeKind.Utc), slot, Clean(name), Text("pedalFingerprint", json), Text("pedalName", json),
            Text("note", json), value, payload, scenes);
        return verify ? item with { Problem = CheckFiles(item) } : item;
    }

    string? CheckFiles(SyncItem item)
    {
        if (item.Payload is not null)
        {
            if (ReadPayload(item) is not { } payload)
                return File.Exists(Path.Combine(Root, item.Id + ".payload")) ? MacText.T("El archivo guardado de este cambio está dañado.") : MacText.T("Falta el archivo guardado de este cambio.");
            if (item.Kind == SyncKind.Preset)
            {
                try { _ = new PresetDocument(payload); }
                catch (Exception error) when (error is not OutOfMemoryException) { return MacText.T("El preset guardado no es un archivo .prst válido."); }
            }
        }
        if (item.Scenes is not null && ReadScenes(item) is null)
            return File.Exists(Path.Combine(Root, item.Id + ".scenes")) ? MacText.T("El archivo de escenas guardado está dañado.") : MacText.T("Falta el archivo de escenas guardado.");
        return null;
    }

    static string? Text(string name, JsonElement json) =>
        json.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    static int? Int(string name, JsonElement json) =>
        json.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out int value) ? value : null;

    static SyncBlob? Blob(string name, JsonElement json)
    {
        if (!json.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.Object) return null;
        return Int("bytes", property) is int bytes and >= 0 && Text("sha256", property) is { Length: 64 } hash ? new SyncBlob(bytes, hash) : null;
    }

    static SyncKind? Kind(string? text) => text switch
    {
        "preset" => SyncKind.Preset, "drum" => SyncKind.Drum, "ir" => SyncKind.Ir, "snaptone" => SyncKind.SnapTone, "nam" => SyncKind.Nam, "setting" => SyncKind.Setting, _ => null,
    };

    static string KindName(SyncKind kind) => kind switch
    {
        SyncKind.Preset => "preset", SyncKind.Drum => "drum", SyncKind.Ir => "ir", SyncKind.SnapTone => "snaptone", SyncKind.Nam => "nam", _ => "setting",
    };

    static SyncSource? Source(string? text) => text switch { "app" => SyncSource.App, "agent" => SyncSource.Agent, _ => null };

    /// <summary>One line, no control characters, at most <see cref="MaxName"/> characters.</summary>
    static string Clean(string text)
    {
        var builder = new StringBuilder();
        foreach (char c in text.Trim()) builder.Append(char.IsControl(c) ? ' ' : c);
        string line = builder.ToString().Trim();
        return line.Length <= MaxName ? line : line[..MaxName];
    }

    // ---------- writing ----------

    /// <summary>
    /// Stores the draft: its payload files first, then the item file, each renamed into place, so a reader sees the item whole
    /// or not at all. <paramref name="createdUtc"/> is for tests; the default is "now", strictly later than any earlier item
    /// this process added. ArgumentException when the draft cannot work (nothing is written).
    /// </summary>
    internal SyncItem Add(SyncDraft draft, DateTime? createdUtc = null)
    {
        string name = Clean(draft.Name ?? "");
        if (name.Length == 0) throw new ArgumentException("A pending change needs a name.", nameof(draft));
        bool needsPayload = draft.Kind != SyncKind.Setting;
        if (needsPayload && draft.Payload is not { Length: > 0 }) throw new ArgumentException("This kind of change needs its file.", nameof(draft));
        if (draft.Payload is { Length: > MaxPayload }) throw new ArgumentException("The file is too large for the queue.", nameof(draft));
        if (draft.Kind == SyncKind.Setting && draft.Value is null) throw new ArgumentException("A setting change needs its value.", nameof(draft));
        if (draft.Scenes is not null && (draft.Kind != SyncKind.Preset || draft.Scenes.Length is 0 or > MaxScenes)) throw new ArgumentException("Only a preset takes a scene file (up to 128 KiB).", nameof(draft));

        string id = Guid.NewGuid().ToString("N");
        var created = (createdUtc ?? NextTime()).ToUniversalTime();
        var payload = needsPayload ? new SyncBlob(draft.Payload!.Length, Convert.ToHexStringLower(SHA256.HashData(draft.Payload))) : null;
        var scenes = draft.Scenes is { } sceneBytes ? new SyncBlob(sceneBytes.Length, Convert.ToHexStringLower(SHA256.HashData(sceneBytes))) : null;
        var item = new SyncItem(id, draft.Kind, draft.Source, created, draft.Slot, name, draft.Fingerprint, draft.PedalName, draft.Note, draft.Value, payload, scenes);
        var json = new Dictionary<string, object?>
        {
            ["version"] = Version, ["id"] = id, ["kind"] = KindName(draft.Kind), ["source"] = draft.Source == SyncSource.Agent ? "agent" : "app",
            ["created"] = created.ToString("O", System.Globalization.CultureInfo.InvariantCulture), ["slot"] = draft.Slot, ["name"] = name,
            ["note"] = draft.Note, ["pedalFingerprint"] = draft.Fingerprint, ["pedalName"] = draft.PedalName, ["value"] = draft.Value,
            ["payload"] = payload is null ? null : new { bytes = payload.Bytes, sha256 = payload.Sha256 },
            ["scenes"] = scenes is null ? null : new { bytes = scenes.Bytes, sha256 = scenes.Sha256 },
        };
        var written = new List<string>();
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(Root);
                if (draft.Payload is { } bytes) Place(id + ".payload", bytes, written);
                if (draft.Scenes is { } sceneFile) Place(id + ".scenes", sceneFile, written);
                Place(id + ".json", JsonSerializer.SerializeToUtf8Bytes(json, Indented), written);
            }
            catch
            {
                foreach (string path in written) try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }
        Changed?.Invoke();
        return item;
    }

    void Place(string file, byte[] bytes, List<string> written)
    {
        string path = Path.Combine(Root, file);
        string temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
        written.Add(path);
    }

    static DateTime NextTime()
    {
        long now = DateTime.UtcNow.Ticks;
        while (true)
        {
            long seen = Interlocked.Read(ref lastTicks);
            long next = Math.Max(now, seen + 1);
            if (Interlocked.CompareExchange(ref lastTicks, next, seen) == seen) return new DateTime(next, DateTimeKind.Utc);
        }
    }

    /// <summary>Removes the item and its files. False when there was no such item.</summary>
    internal bool Remove(string id)
    {
        if (!IdPattern.IsMatch(id)) return false;
        bool existed;
        lock (gate)
        {
            string json = Path.Combine(Root, id + ".json");
            existed = File.Exists(json);
            if (!existed) return false;
            try
            {
                File.Delete(json);   // the item first: from here on no reader sees it
                foreach (string extension in new[] { ".payload", ".scenes" }) File.Delete(Path.Combine(Root, id + extension));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        Changed?.Invoke();
        return existed;
    }
}
