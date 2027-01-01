// Our own (odd/tasks/live-studio-ideas.md T6, S7): preset tags for the library. Tags live in ONE side index, a small JSON file in
// the app data folder (AppPaths.Root, whose historical name "GP200 Replica" is kept on purpose), never inside a .prst.
//
//   - Predefined tags (Clean, Crunch, Lead, Metal, Ambient, Favorito) are stored by a stable id ("clean" … "favorite") and shown
//     translated (MacText); custom tags are stored as "u:<name in lower case>" with the name as typed.
//   - A pedal slot's tags are keyed by the SLOT and remember the preset name they were made on. The pedal has no preset ids, so when
//     the name in the slot differs the tags are STALE: the panel shows them dimmed ("¿sigue siendo este preset?") and the user
//     confirms or drops them; they are never moved or dropped on their own.
//   - A library file's tags are keyed by its full path.
//   - A missing index reads as empty. A corrupt, oversized, newer or unreadable one also reads as empty and is copied to
//     "tags.json.bak" first, so nothing is lost; a failed save is only logged. This store never raises an error.
using System.Text.Json;

namespace Gp200.Replica;

/// <summary>A tag as offered to the user: its stable <paramref name="Id"/> and the label in the current language.</summary>
internal sealed record TagInfo(string Id, string Label, bool Custom);

internal sealed class TagStore
{
    internal const string Clean = "clean", Crunch = "crunch", Lead = "lead", Metal = "metal", Ambient = "ambient", Favorite = "favorite";
    internal const string FileName = "tags.json";
    internal const int MaxNameLength = 20;
    const string CustomPrefix = "u:";
    const int Version = 1;
    const long MaxBytes = 1024 * 1024;
    const int MaxKey = 1024, MaxTaggedName = 64;

    /// <summary>Id, label in Spanish (the key of <see cref="MacText"/>) and in English (only to recognise a typed name).</summary>
    static readonly (string Id, string Spanish, string English)[] Predefined =
    [
        (Clean, "Clean", "Clean"), (Crunch, "Crunch", "Crunch"), (Lead, "Lead", "Lead"),
        (Metal, "Metal", "Metal"), (Ambient, "Ambient", "Ambient"), (Favorite, "Favorito", "Favorite"),
    ];

    static string? overridePath;
    static TagStore? shared;

    /// <summary>~/Library/Application Support/GP200 Replica/tags.json (the folder keeps its historical name).</summary>
    internal static string UserPath => Path.Combine(AppPaths.Root, FileName);

    /// <summary>The path set here (tests redirect it to a temp folder), else <see cref="UserPath"/>.</summary>
    internal static string DefaultPath
    {
        get => !string.IsNullOrWhiteSpace(overridePath) ? overridePath : UserPath;
        set => overridePath = value;
    }

    /// <summary>The store of the running app (hosts that do not bring their own): at <see cref="DefaultPath"/>, read on first use.</summary>
    internal static TagStore Shared => shared ??= new TagStore(null);

    readonly string? fixedPath;
    bool loaded;
    string? loadedFrom;
    readonly Dictionary<int, SlotEntry> slots = [];
    readonly Dictionary<string, List<string>> files = new(StringComparer.Ordinal);
    readonly SortedDictionary<string, string> custom = new(StringComparer.Ordinal);

    sealed class SlotEntry(string name, List<string> tags)
    {
        public string Name = name;
        public List<string> Tags = tags;
    }

    internal TagStore(string? path) => fixedPath = path;

    string PathNow => fixedPath ?? DefaultPath;

    /// <summary>Why the index could not be read (it was kept as a .bak and the store started empty), or null.</summary>
    internal string? LoadProblem { get; private set; }

    /// <summary>The copy of an unreadable index.</summary>
    internal string BackupPath => PathNow + ".bak";

    // ---------- the tags on offer ----------

    /// <summary>The six predefined tags in their fixed order, then the custom ones by name.</summary>
    internal IReadOnlyList<TagInfo> AllTags()
    {
        EnsureLoaded();
        return [.. Predefined.Select(p => new TagInfo(p.Id, MacText.T(p.Spanish), false)), .. custom.OrderBy(c => c.Value, StringComparer.CurrentCultureIgnoreCase).Select(c => new TagInfo(c.Key, c.Value, true))];
    }

    /// <summary>The label of <paramref name="id"/> in the current language (a custom tag keeps the name as typed).</summary>
    internal string Label(string id)
    {
        EnsureLoaded();
        int index = Array.FindIndex(Predefined, p => p.Id == id);
        if (index >= 0) return MacText.T(Predefined[index].Spanish);
        return custom.TryGetValue(id, out var name) ? name : id;
    }

    bool Known(string id) => Predefined.Any(p => p.Id == id) || custom.ContainsKey(id);

    /// <summary>
    /// The id of the tag called <paramref name="name"/>: a predefined one when the name is its Spanish or English label, the custom
    /// tag that already has that name, or a new custom tag. Null for an empty name, one longer than <see cref="MaxNameLength"/> or with control characters.
    /// </summary>
    internal string? AddCustom(string? name)
    {
        EnsureLoaded();
        string text = (name ?? "").Trim();
        if (text.Length is 0 or > MaxNameLength || text.Any(char.IsControl)) return null;
        foreach (var (id, spanish, english) in Predefined)
            if (string.Equals(text, spanish, StringComparison.OrdinalIgnoreCase) || string.Equals(text, english, StringComparison.OrdinalIgnoreCase)) return id;
        string key = CustomPrefix + text.ToLowerInvariant();
        if (!custom.ContainsKey(key))
        {
            custom[key] = text;
            Save(prune: false);
        }
        return key;
    }

    /// <summary>Chosen ids in the order of <see cref="AllTags"/>, each once, known ones only.</summary>
    List<string> Ordered(IEnumerable<string> ids)
    {
        var set = ids.Where(Known).ToHashSet(StringComparer.Ordinal);
        return [.. Predefined.Select(p => p.Id).Where(set.Contains), .. custom.OrderBy(c => c.Value, StringComparer.CurrentCultureIgnoreCase).Select(c => c.Key).Where(set.Contains)];
    }

    // ---------- pedal slots ----------

    /// <summary>The tags of <paramref name="slot"/> (stale or not), in list order.</summary>
    internal IReadOnlyList<string> SlotTags(int slot)
    {
        EnsureLoaded();
        return slots.TryGetValue(slot, out var entry) ? Ordered(entry.Tags) : [];
    }

    /// <summary>The preset name the slot's tags were made on, or null when it has none.</summary>
    internal string? TaggedName(int slot)
    {
        EnsureLoaded();
        return slots.TryGetValue(slot, out var entry) ? entry.Name : null;
    }

    /// <summary>The slot has tags and the name in it now (<paramref name="currentName"/>, "" when empty) is not the one they were made on.</summary>
    internal bool IsStale(int slot, string currentName)
    {
        EnsureLoaded();
        return slots.TryGetValue(slot, out var entry) && !SameName(entry.Name, currentName);
    }

    static bool SameName(string a, string b) => string.Equals(a.TrimEnd(), b.TrimEnd(), StringComparison.Ordinal);

    /// <summary>
    /// Adds the tag to the slot, or removes it when it is there; the slot remembers <paramref name="currentName"/>. False (nothing changed)
    /// for an unknown tag and for a stale slot: the user decides first with <see cref="ConfirmSlot"/> or <see cref="ClearSlot"/>.
    /// </summary>
    internal bool ToggleSlot(int slot, string currentName, string tagId)
    {
        EnsureLoaded();
        if (!Known(tagId) || slot is < 0 or > 255) return false;
        if (!slots.TryGetValue(slot, out var entry))
            slots[slot] = entry = new SlotEntry(Trim(currentName), []);
        else if (!SameName(entry.Name, currentName)) return false;
        bool removed = entry.Tags.Remove(tagId);
        if (!removed) entry.Tags.Add(tagId);
        if (entry.Tags.Count == 0) slots.Remove(slot);
        Save(prune: removed);
        return true;
    }

    /// <summary>"Yes, it is still this preset": the slot's tags stay and now belong to <paramref name="currentName"/>.</summary>
    internal void ConfirmSlot(int slot, string currentName)
    {
        EnsureLoaded();
        if (!slots.TryGetValue(slot, out var entry)) return;
        entry.Name = Trim(currentName);
        Save(prune: true);
    }

    /// <summary>"No": the slot's tags are dropped.</summary>
    internal void ClearSlot(int slot)
    {
        EnsureLoaded();
        if (slots.Remove(slot)) Save(prune: true);
    }

    static string Trim(string name)
    {
        string text = name.TrimEnd();
        return text.Length > MaxTaggedName ? text[..MaxTaggedName] : text;
    }

    // ---------- library files ----------

    /// <summary>The tags of the file at <paramref name="key"/> (its full path), in list order.</summary>
    internal IReadOnlyList<string> FileTags(string key)
    {
        EnsureLoaded();
        return files.TryGetValue(key, out var tags) ? Ordered(tags) : [];
    }

    /// <summary>Adds the tag to the file or removes it when it is there. False for an unknown tag or an unusable key.</summary>
    internal bool ToggleFile(string key, string tagId)
    {
        EnsureLoaded();
        if (!Known(tagId) || key.Length is 0 or > MaxKey) return false;
        if (!files.TryGetValue(key, out var tags)) files[key] = tags = [];
        bool removed = tags.Remove(tagId);
        if (!removed) tags.Add(tagId);
        if (tags.Count == 0) files.Remove(key);
        Save(prune: removed);
        return true;
    }

    /// <summary>Drops every tag of the file.</summary>
    internal void ClearFile(string key)
    {
        EnsureLoaded();
        if (files.Remove(key)) Save(prune: true);
    }

    // ---------- the filter: every chosen tag must be on the row ----------

    /// <summary>True without a filter; otherwise the slot has all the chosen tags and they are not stale (they may belong to another preset).</summary>
    internal bool SlotMatches(int slot, string currentName, IReadOnlyCollection<string> required)
    {
        if (required.Count == 0) return true;
        if (IsStale(slot, currentName)) return false;
        var have = SlotTags(slot);
        return required.All(have.Contains);
    }

    internal bool FileMatches(string? key, IReadOnlyCollection<string> required)
    {
        if (required.Count == 0) return true;
        if (key is null) return false;
        var have = FileTags(key);
        return required.All(have.Contains);
    }

    // ---------- the file ----------

    void EnsureLoaded()
    {
        string path = PathNow;
        if (loaded && loadedFrom == path) return;
        loaded = true;
        loadedFrom = path;
        Load(path);
    }

    void Load(string path)
    {
        slots.Clear();
        files.Clear();
        custom.Clear();
        LoadProblem = null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return;
            if (info.Length > MaxBytes) throw new JsonException("the tag index is too large");
            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException("the tag index is not an object");
            if (!root.TryGetProperty("version", out var version) || !version.TryGetInt32(out int number) || number is < 1 or > Version)
                throw new JsonException("the tag index has an unknown version");
            ReadCustom(root);
            ReadSlots(root);
            ReadFiles(root);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            slots.Clear();
            files.Clear();
            custom.Clear();
            LoadProblem = error.Message;
            ConnectionLog.Write("tag index unreadable: started empty, kept a .bak", error);
            KeepBackup(path);
        }
    }

    static void KeepBackup(string path)
    {
        try { File.Copy(path, path + ".bak", overwrite: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
    }

    static bool Object(JsonElement root, string name, out JsonElement value)
    {
        value = default;
        if (!root.TryGetProperty(name, out value)) return false; // an absent section is just empty
        if (value.ValueKind != JsonValueKind.Object) throw new JsonException($"\"{name}\" is not an object");
        return true;
    }

    void ReadCustom(JsonElement root)
    {
        if (!Object(root, "custom", out var section)) return;
        foreach (var property in section.EnumerateObject())
            if (property.Name.StartsWith(CustomPrefix, StringComparison.Ordinal) && property.Name.Length > CustomPrefix.Length && property.Value.ValueKind == JsonValueKind.String
                && property.Value.GetString() is { Length: > 0 and <= MaxNameLength } name && !name.Any(char.IsControl))
                custom[property.Name] = name;
    }

    List<string> ReadTags(JsonElement array)
    {
        var tags = new List<string>();
        if (array.ValueKind != JsonValueKind.Array) return tags;
        foreach (var item in array.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } id && Known(id) && !tags.Contains(id)) tags.Add(id);
        return tags;
    }

    void ReadSlots(JsonElement root)
    {
        if (!Object(root, "slots", out var section)) return;
        foreach (var property in section.EnumerateObject())
        {
            if (!int.TryParse(property.Name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int slot) || slot is < 0 or > 255) continue;
            var value = property.Value;
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String
                || !value.TryGetProperty("tags", out var tagList)) continue;
            var tags = ReadTags(tagList);
            if (tags.Count > 0) slots[slot] = new SlotEntry(Trim(name.GetString() ?? ""), tags);
        }
    }

    void ReadFiles(JsonElement root)
    {
        if (!Object(root, "files", out var section)) return;
        foreach (var property in section.EnumerateObject())
        {
            if (property.Name.Length is 0 or > MaxKey) continue;
            var tags = ReadTags(property.Value);
            if (tags.Count > 0) files[property.Name] = tags;
        }
    }

    /// <summary>
    /// Replaces the file (write to a temporary file, then move). With <paramref name="prune"/> (something was removed) a custom tag that nothing
    /// uses is forgotten; a tag just created is kept until it is applied. Failures are logged, not thrown.
    /// </summary>
    void Save(bool prune)
    {
        if (prune)
        {
            var used = slots.Values.SelectMany(s => s.Tags).Concat(files.Values.SelectMany(t => t)).ToHashSet(StringComparer.Ordinal);
            foreach (var key in custom.Keys.Where(k => !used.Contains(k)).ToList()) custom.Remove(key);
        }
        string path = PathNow;
        string? temporary = null;
        try
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(folder);
            temporary = Path.Combine(folder, $"tags-{Guid.NewGuid():N}.tmp");
            var stored = new
            {
                version = Version,
                custom = custom.ToDictionary(c => c.Key, c => c.Value),
                slots = slots.OrderBy(s => s.Key).ToDictionary(s => s.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), s => new { name = s.Value.Name, tags = Ordered(s.Value.Tags) }),
                files = files.OrderBy(f => f.Key, StringComparer.Ordinal).ToDictionary(f => f.Key, f => Ordered(f.Value)),
            };
            File.WriteAllText(temporary, JsonSerializer.Serialize(stored, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, true);
            temporary = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            ConnectionLog.Write("tags not saved", error);
        }
        finally
        {
            try { if (temporary is not null && File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
