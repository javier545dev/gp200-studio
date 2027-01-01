// Our own (odd/tasks/concert-mode.md T3, S4): the editable form of a concert file (presets/concerts/<name>.json, format in
// presets/concerts/README.md and Ai/Concert/ConcertFile.cs). The "Conciertos" area edits this, ConcertStore validates and saves it.
// A draft keeps what the user typed (a slot "20a" stays "20a" until it is saved as the canonical "20-A"), so a half-typed value is
// reported by ConcertFile's own error instead of being lost.
using System.Text.Json.Nodes;
using Gp200.Ai.Concert;
using Gp200.Ai.Song;

namespace Gp200.Replica.Concerts;

/// <summary>One step of a song in the concert: a label and the scene it selects (BASE or A-H).</summary>
internal sealed class DraftSection(string label, string scene)
{
    public string Label { get; set; } = label;
    public string Scene { get; set; } = scene;
    internal DraftSection Copy() => new(Label, Scene);
}

/// <summary>
/// One entry of the concert: a song of a songs file with its slot text ("" = automatic), stage notes and sections (null = the song's own scenes).
/// With <see cref="PedalSlot"/> set (odd/tasks/concert-mode.md T8, S7) it is instead a preset that already sits in the pedal, as typed ("45-B"): the entry is
/// written as { pedalSlot, slot, notes, sections } and its sections (null = none, the preset as it is) are checked against its Scene bank when the concert is loaded.
/// </summary>
internal sealed class DraftSong(string songsFile, string song)
{
    public string SongsFile { get; set; } = songsFile;
    public string Song { get; set; } = song;
    /// <summary>The source position of a pedal preset as typed; null for a song of a songs file.</summary>
    public string? PedalSlot { get; set; }
    public bool IsPedal => PedalSlot is not null;
    public string Slot { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<DraftSection>? Sections { get; set; }
}

internal sealed class ConcertDraft
{
    string saved = "";

    public string Name { get; set; } = "";
    /// <summary>The position of the first automatic slot, as typed ("" = none).</summary>
    public string FirstSlot { get; set; } = "";
    public List<DraftSong> Songs { get; } = [];

    /// <summary>The file this draft was read from or saved to; null for a concert that has never been saved.</summary>
    public string? Path { get; private set; }
    /// <summary>The name the file had when it was read or saved (trimmed): the file moves only when the name changes.</summary>
    public string SavedName { get; private set; } = "";

    public bool IsNew => Path is null;
    public bool Dirty => Snapshot() != saved;

    /// <summary>A concert without a file yet: nothing typed but its name, so leaving it loses nothing.</summary>
    public static ConcertDraft Empty(string name)
    {
        var draft = new ConcertDraft { Name = name };
        draft.MarkSaved(null);
        return draft;
    }

    /// <summary>Marks the draft as equal to what the file at <paramref name="path"/> holds now.</summary>
    public void MarkSaved(string? path)
    {
        Path = path;
        SavedName = Name.Trim();
        saved = Snapshot();
    }

    /// <summary>Moves a song to a position of the list; false (nothing moved) for the same place or an index outside the list.</summary>
    public bool Move(int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= Songs.Count || to >= Songs.Count) return false;
        var song = Songs[from];
        Songs.RemoveAt(from);
        Songs.Insert(to, song);
        return true;
    }

    string Snapshot() => ToJson(canonical: false).ToJsonString();

    // ---------- JSON ----------

    /// <summary>
    /// The concert file's JSON. With <paramref name="canonical"/> what parses is written in its canonical form (slots "NN-L", trimmed texts, upper-case
    /// scenes); what does not parse stays as typed, so ConcertFile reports it. Automatic slots and default sections are left out.
    /// </summary>
    public JsonObject ToJson(bool canonical = true)
    {
        string Trim(string text) => canonical ? text.Trim() : text;
        var root = new JsonObject { ["name"] = Trim(Name) };
        if (FirstSlot.Trim().Length > 0) root["firstSlot"] = SlotNode(FirstSlot, "firstSlot", canonical);
        var songs = new JsonArray();
        foreach (var song in Songs)
        {
            var entry = new JsonObject();
            if (song.IsPedal)
            {
                entry["pedalSlot"] = SlotNode(song.PedalSlot!, "pedalSlot", canonical);
                // A song's fields on a pedal entry are kept when typed, so ConcertFile reports the mix instead of the draft hiding it.
                if (song.SongsFile.Length > 0) entry["songsFile"] = song.SongsFile;
                if (song.Song.Length > 0) entry["song"] = Trim(song.Song);
            }
            else
            {
                entry["songsFile"] = song.SongsFile;
                entry["song"] = Trim(song.Song);
            }
            if (song.Slot.Trim().Length > 0) entry["slot"] = SlotNode(song.Slot, "slot", canonical);
            if (song.Notes.Length > 0) entry["notes"] = song.Notes;
            if (song.Sections is { } sections)
            {
                var list = new JsonArray();
                foreach (var section in sections)
                    list.Add(new JsonObject { ["label"] = Trim(section.Label), ["scene"] = canonical ? section.Scene.Trim().ToUpperInvariant() : section.Scene });
                entry["sections"] = list;
            }
            songs.Add(entry);
        }
        root["songs"] = songs;
        return root;
    }

    /// <summary>A slot as typed: digits are the number 0-255 form of the file, anything else text; canonical = the "NN-L" label when it parses.</summary>
    static JsonNode SlotNode(string text, string field, bool canonical)
    {
        string typed = text.Trim();
        JsonNode raw = typed.Length is > 0 and <= 6 && typed.All(char.IsAsciiDigit) ? JsonValue.Create(int.Parse(typed))! : JsonValue.Create(typed)!;
        if (!canonical) return raw;
        try { return JsonValue.Create(ConcertFile.ParseSlot(raw, field).Position)!; }
        catch (ConcertException) { return raw; }
    }

    /// <summary>The position 0-255 a typed slot text means ("45-B", "45b", "177"), or false when it does not parse.</summary>
    internal static bool TryParsePosition(string text, out int slot)
    {
        slot = -1;
        if (text.Trim().Length == 0) return false;
        try
        {
            slot = ConcertFile.ParseSlot(SlotNode(text, "slot", canonical: false), "slot").Slot;
            return true;
        }
        catch (ConcertException) { return false; }
    }

    static string SlotText(JsonNode? node) => node switch
    {
        _ when Js.IsNumber(node) => Js.Number(Js.Double(node!)),
        _ when Js.IsString(node) => node!.GetValue<string>(),
        _ => "",
    };

    static string Text(JsonNode? node) => Js.IsString(node) ? node!.GetValue<string>() : "";

    /// <summary>
    /// Reads the shape the editor can show; the rules are ConcertFile's and are checked when validating. A shape that cannot be shown at all
    /// (not an object, an entry that is not an object) is a <see cref="ConcertException"/> with ConcertFile's text.
    /// </summary>
    public static ConcertDraft FromJson(JsonNode? node, string? path)
    {
        if (node is not JsonObject root) throw new ConcertException("expected a JSON object");
        var draft = new ConcertDraft { Name = Text(root["name"]), FirstSlot = SlotText(root["firstSlot"]) };
        if (root["songs"] is JsonArray entries)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i] is not JsonObject entry) throw new ConcertException($"songs[{i}]: expected an object {{ songsFile, song, slot, notes, sections }}");
                var song = new DraftSong(Text(entry["songsFile"]), Text(entry["song"])) { Slot = SlotText(entry["slot"]), Notes = Text(entry["notes"]) };
                if (entry.ContainsKey("pedalSlot")) song.PedalSlot = SlotText(entry["pedalSlot"]);
                if (entry["sections"] is JsonArray sections)
                {
                    song.Sections = [];
                    for (int j = 0; j < sections.Count; j++)
                    {
                        if (sections[j] is not JsonObject section) throw new ConcertException($"songs[{i}]: sections[{j}]: expected {{ label, scene }}");
                        song.Sections.Add(new DraftSection(Text(section["label"]), Text(section["scene"])));
                    }
                }
                else if (entry.ContainsKey("sections")) throw new ConcertException($"songs[{i}]: sections must be a list of {ConcertFile.MinSections}-{ConcertFile.MaxSections} sections");
                draft.Songs.Add(song);
            }
        }
        draft.MarkSaved(path);
        return draft;
    }
}
