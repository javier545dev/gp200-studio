// Port of gp-200-presets/tools/lib/concert.mjs (odd/tasks/concert-mode.md S2): a concert file (presets/concerts/*.json) is an ordered list of songs
// of the songs files, each with its pedal slot, stage notes and the order of its scenes. Error messages must match the JS ones
// (fixtures/ai/concerts.json contract).
//
//   { "name", "firstSlot"?, "songs": [ { "songsFile", "song", "slot"?, "notes"?, "sections"?: [ { "label", "scene" } ] } ] }
//   an entry may instead be { "pedalSlot", "slot"?, "notes"?, "sections"? } (S7): "use the preset that is in the pedal at pedalSlot". Loading the
//   concert copies it (with its scene bank) to the entry's `slot`; `slot` equal to `pedalSlot` means "in place" (nothing is written). An entry
//   is EITHER songsFile + song OR pedalSlot, never both. `pedalSlot` is the SOURCE: the target is `slot`, else the next automatic one.
//
// Only the concert's own shape, the songs and their scenes are checked here; building the presets is the songs' business (SongBuilder).
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gp200.Ai.Song;

namespace Gp200.Ai.Concert;

/// <summary>A concert that fails validation; the message is part of the shared contract. An unreadable concert file (I/O) is not this exception.</summary>
public sealed class ConcertException(string message) : Exception(message);

/// <summary>Thrown by a songs file loader for a path whose real location (symlinks resolved) is outside presets/songs/.</summary>
public sealed class ConcertOutsideException() : Exception("outside presets/songs/");

/// <summary>A pedal position: the index 0-255 and its label "NN-L" (bank 01-64, letter A-D).</summary>
public sealed record SlotPosition(int Slot, string Position);

/// <summary>One scene step of a song in the concert: a label and the scene it selects (BASE or A-H).</summary>
public sealed record ConcertSection(string Label, string Scene);

/// <summary>What a concert entry plays: a song of a songs file (built and written at load time) or a preset that already sits in the pedal (copied).</summary>
public enum ConcertEntryKind { Song, Pedal }

/// <summary>
/// One resolved entry. <see cref="Slot"/>/<see cref="Position"/> are always the TARGET slot in the concert block. A <see cref="ConcertEntryKind.Song"/> entry has
/// its songs file, the song's <c>file</c> and its title; a <see cref="ConcertEntryKind.Pedal"/> entry has "" in those three (its name is read from the pedal)
/// and the SOURCE slot in <see cref="SourceSlot"/>/<see cref="SourcePosition"/> (null for songs). <see cref="Notes"/> is "" when none. <see cref="Sections"/> of a song
/// entry default to the song's own scenes; a pedal entry keeps them as written (scene letters unchecked: the copied bank is read at load time) and has
/// NONE (empty list: the show uses the scenes the bank has) when the file gives none.
/// </summary>
public sealed record ConcertSong(
    int Slot, string Position, string SongsFile, string Song, string Title, string Notes, IReadOnlyList<ConcertSection> Sections,
    ConcertEntryKind Kind = ConcertEntryKind.Song, int? SourceSlot = null, string? SourcePosition = null)
{
    public bool IsPedal => Kind == ConcertEntryKind.Pedal;

    /// <summary>A pedal entry whose source is its own target: "use it in place", nothing is written for it.</summary>
    public bool InPlace => IsPedal && SourceSlot == Slot;
}

/// <summary>A validated concert with every song resolved.</summary>
public sealed record ConcertPlan(string Name, IReadOnlyList<ConcertSong> Songs);

public static class ConcertFile
{
    public const int NameMax = 64, MinSongs = 1, MaxSongs = 100, NotesMax = 500, MinSections = 1, MaxSections = 32, LabelMax = 40, Slots = 256;
    const string SongsDir = "presets/songs/";

    static readonly string[] Fields = ["name", "songs", "firstSlot"];
    static readonly string[] SongFields = ["songsFile", "song", "pedalSlot", "slot", "notes", "sections"];
    static readonly string[] SectionFields = ["label", "scene"];
    static readonly Regex Position = new("^([0-9]{1,2})-?([A-Da-d])\\z", RegexOptions.CultureInvariant);
    static readonly Regex SceneLetter = new("^[A-H]\\z", RegexOptions.CultureInvariant);

    static Exception Fail(string message) => new ConcertException(message);

    /// <summary>The canonical "NN-L" label of a position index 0-255.</summary>
    public static string PositionLabel(int slot) => $"{slot / 4 + 1:00}-{"ABCD"[slot % 4]}";

    /// <summary>
    /// Parses a slot: "01-A" .. "64-D" (case and the dash optional, outer spaces ignored) or a whole number 0..255. <paramref name="field"/> starts
    /// the error message ("slot", "firstSlot").
    /// </summary>
    public static SlotPosition ParseSlot(JsonNode? value, string field = "slot")
    {
        string form = $"{field} must be \"01-A\"..\"64-D\" or a whole number 0..255";
        if (Js.IsNumber(value))
        {
            double number = Js.Double(value!);
            if (!double.IsInteger(number)) throw Fail(form);
            if (number < 0 || number >= Slots) throw Fail($"{field} {Js.Number(number)} outside 0..{Slots - 1}");
            return new SlotPosition((int)number, PositionLabel((int)number));
        }
        if (!Js.IsString(value)) throw Fail(form);
        string text = value!.GetValue<string>();
        var match = Position.Match(text.Trim());
        if (!match.Success) throw Fail(form);
        int bank = int.Parse(match.Groups[1].Value);
        if (bank is < 1 or > 64) throw Fail($"{field} \"{text}\" outside \"01-A\"..\"64-D\"");
        int slot = (bank - 1) * 4 + (char.ToUpperInvariant(match.Groups[2].Value[0]) - 'A');
        return new SlotPosition(slot, PositionLabel(slot));
    }

    /// <summary>A songsFile path is lexical: "presets/songs/" + non-empty segments (no "." or ".."), ending in ".json"; no backslashes or control characters.</summary>
    static bool IsSongsFilePath(string path)
    {
        if (!path.StartsWith(SongsDir, StringComparison.Ordinal) || !path.EndsWith(".json", StringComparison.Ordinal)) return false;
        if (path.Any(c => c == '\\' || c < ' ')) return false;
        var segments = path[SongsDir.Length..].Split('/');
        return segments.All(s => s is not ("" or "." or "..")) && segments[^1].Length > ".json".Length;
    }

    static List<ConcertSection> CheckSections(JsonNode? value, Func<string, Exception> at)
    {
        if (value is not JsonArray list || list.Count < MinSections || list.Count > MaxSections)
            throw at($"sections must be a list of {MinSections}-{MaxSections} sections");
        var sections = new List<ConcertSection>();
        for (int j = 0; j < list.Count; j++)
        {
            Exception In(string message) => at($"sections[{j}]: {message}");
            if (list[j] is not JsonObject section) throw In("expected { label, scene }");
            foreach (var field in section.Select(p => p.Key)) if (!SectionFields.Contains(field)) throw In($"unknown field \"{field}\"");
            if (!section.ContainsKey("label")) throw In($"label is required (1-{LabelMax} characters)");
            string label = Js.IsString(section["label"]) ? section["label"]!.GetValue<string>().Trim() : "";
            if (label.Length < 1 || label.Length > LabelMax) throw In($"label must be 1-{LabelMax} characters");
            if (!section.ContainsKey("scene")) throw In("scene is required (\"BASE\" or a scene letter A-H)");
            if (!Js.IsString(section["scene"])) throw In("scene must be text");
            string raw = section["scene"]!.GetValue<string>();
            string scene = raw.Trim().ToUpperInvariant();
            if (scene != "BASE" && !SceneLetter.IsMatch(scene)) throw In($"scene \"{raw}\" must be \"BASE\" or a scene letter A-H");
            sections.Add(new ConcertSection(label, scene));
        }
        return sections;
    }

    static string? Text(JsonObject song, string key) => Js.IsString(song[key]) ? song[key]!.GetValue<string>() : null;

    /// <summary>The songs of a songs file the key names: by <c>file</c>, else by patch <c>name</c>, else by <c>song</c> title (ignoring case and outer spaces).</summary>
    static List<JsonObject> FindSongs(List<JsonObject> songs, string key)
    {
        string wanted = key.Trim().ToLowerInvariant();
        foreach (var field in new[] { "file", "name", "song" })
        {
            var found = songs.Where(s => Text(s, field) is { } text && text.Trim().ToLowerInvariant() == wanted).ToList();
            if (found.Count > 0) return found;
        }
        return [];
    }

    static List<JsonObject> CheckSongsFile(JsonNode? value)
    {
        if (value is not JsonObject file || file["songs"] is not JsonArray list) throw Fail("songs file needs a \"songs\" array");
        var songs = new List<JsonObject>();
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is not JsonObject song || !Js.IsString(song["file"])) throw Fail($"songs[{i}] needs a string \"file\"");
            songs.Add(song);
        }
        return songs;
    }

    /// <summary>
    /// Validates a concert (the parsed JSON) and resolves it against its songs files. <paramref name="loadSongsFile"/> returns the parsed songs file at a
    /// repository-relative path, or null when it does not exist (it may throw <see cref="ConcertOutsideException"/> for a path outside presets/songs/, or any
    /// other error, reported as the songs file's). Entries are checked in order, each one completely, so the first error is the entry's own.
    /// </summary>
    public static ConcertPlan Resolve(JsonNode? concert, Func<string, JsonNode?> loadSongsFile)
    {
        if (concert is not JsonObject root) throw Fail("expected a JSON object");
        foreach (var field in root.Select(p => p.Key)) if (!Fields.Contains(field)) throw Fail($"unknown field \"{field}\"");

        if (!root.ContainsKey("name")) throw Fail($"name is required (1-{NameMax} characters)");
        string name = Js.IsString(root["name"]) ? root["name"]!.GetValue<string>().Trim() : "";
        if (name.Length < 1 || name.Length > NameMax) throw Fail($"name must be 1-{NameMax} characters");

        if (!root.ContainsKey("songs")) throw Fail($"songs is required ({MinSongs}-{MaxSongs} songs)");
        if (root["songs"] is not JsonArray entries) throw Fail($"songs must be a list of {MinSongs}-{MaxSongs} songs");
        if (entries.Count < MinSongs || entries.Count > MaxSongs) throw Fail($"songs has {entries.Count} entries ({MinSongs}..{MaxSongs} allowed)");
        SlotPosition? first = root.ContainsKey("firstSlot") ? ParseSlot(root["firstSlot"], "firstSlot") : null;

        var files = new Dictionary<string, List<JsonObject>>();
        var taken = new Dictionary<int, int>();
        var written = new Dictionary<int, int>();
        int? cursor = first?.Slot;
        var songs = new List<ConcertSong>();
        for (int i = 0; i < entries.Count; i++)
        {
            int index = i;
            Exception At(string message) => Fail($"songs[{index}]: {message}");
            if (entries[i] is not JsonObject entry) throw At("expected an object { songsFile, song, slot, notes, sections }");
            foreach (var field in entry.Select(p => p.Key)) if (!SongFields.Contains(field)) throw At($"unknown field \"{field}\"");

            bool isPedal = entry.ContainsKey("pedalSlot");
            if (isPedal && (entry.ContainsKey("songsFile") || entry.ContainsKey("song")))
                throw At("pedalSlot cannot be combined with songsFile or song (an entry is either a song of a songs file or a preset of the pedal)");
            if (!isPedal && !entry.ContainsKey("songsFile") && !entry.ContainsKey("song"))
                throw At("songsFile + song or pedalSlot is required (for example { \"songsFile\": \"presets/songs/the-1975.json\", \"song\": \"01-Chocolate\" } or { \"pedalSlot\": \"45-B\" })");
            SlotPosition? source = null;
            string songsFile = "";
            string? key = null;
            Exception Outside() => At($"songsFile \"{songsFile}\" must be a .json file inside {SongsDir}");
            if (isPedal)
            {
                try { source = ParseSlot(entry["pedalSlot"], "pedalSlot"); }
                catch (ConcertException bad) { throw At(bad.Message); }
            }
            else
            {
                if (!entry.ContainsKey("songsFile")) throw At("songsFile is required (for example \"presets/songs/the-1975.json\")");
                if (!Js.IsString(entry["songsFile"])) throw At("songsFile must be text");
                songsFile = entry["songsFile"]!.GetValue<string>();
                if (!IsSongsFilePath(songsFile)) throw Outside();

                if (entry.ContainsKey("song") && !Js.IsString(entry["song"])) throw At("song must be text");
                key = entry.ContainsKey("song") ? entry["song"]!.GetValue<string>() : null;
                if (key is null || key.Trim() == "") throw At("song is required (the file, name or title of a song in songsFile)");
            }

            SlotPosition? slot = null;
            if (entry.ContainsKey("slot"))
            {
                try { slot = ParseSlot(entry["slot"]); }
                catch (ConcertException bad) { throw At(bad.Message); }
            }
            string? notes = null;
            if (entry.ContainsKey("notes"))
            {
                if (!Js.IsString(entry["notes"]) || entry["notes"]!.GetValue<string>().Length > NotesMax) throw At($"notes must be text of up to {NotesMax} characters");
                notes = entry["notes"]!.GetValue<string>();
            }
            var sections = entry.ContainsKey("sections") ? CheckSections(entry["sections"], At) : null;

            JsonObject? song = null;
            string file = "";
            List<string> scenes = [];
            if (!isPedal)
            {
                if (!files.ContainsKey(songsFile))
                {
                    JsonNode? loaded;
                    try { loaded = loadSongsFile(songsFile); }
                    catch (ConcertOutsideException) { throw Outside(); }
                    catch (Exception error) when (error is not ConcertException) { throw At($"songsFile \"{songsFile}\": {error.Message}"); }
                    if (loaded is null) throw At($"songsFile \"{songsFile}\" not found");
                    try { files[songsFile] = CheckSongsFile(loaded); }
                    catch (ConcertException bad) { throw At($"songsFile \"{songsFile}\": {bad.Message}"); }
                }
                var found = FindSongs(files[songsFile], key!);
                if (found.Count == 0) throw At($"song \"{key}\" not found in \"{songsFile}\"");
                if (found.Count > 1)
                    throw At($"song \"{key}\" matches more than one song of \"{songsFile}\": {string.Join(", ", found.Select(s => Text(s, "file")))} (use the file name)");
                song = found[0];
                file = Text(song, "file")!;
                scenes = song["scenes"] is JsonObject sceneObject
                    ? sceneObject.Select(p => p.Key).Where(id => SceneLetter.IsMatch(id)).OrderBy(id => id, StringComparer.Ordinal).ToList()
                    : [];

                if (sections is not null)
                {
                    for (int j = 0; j < sections.Count; j++)
                    {
                        string scene = sections[j].Scene;
                        if (scene != "BASE" && !scenes.Contains(scene))
                            throw At($"sections[{j}]: scene {scene} is not in song \"{file}\" (scenes: {string.Join(", ", new[] { "BASE" }.Concat(scenes))})");
                    }
                }
            }

            if (slot is null)
            {
                if (cursor is null) throw At("no slot and the concert has no firstSlot");
                if (cursor >= Slots) throw At($"automatic slot {cursor} is past 64-D");
                slot = new SlotPosition(cursor.Value, PositionLabel(cursor.Value));
                cursor += 1;
            }
            if (taken.TryGetValue(slot.Slot, out int owner)) throw At($"slot {slot.Position} is already used by songs[{owner}]");
            taken[slot.Slot] = i;
            if (isPedal)
            {
                // Copies happen in list order: a source that an earlier entry has already written over is gone. An in-place entry writes nothing.
                if (written.TryGetValue(source!.Slot, out int writer))
                    throw At($"pedalSlot {source.Position} is overwritten by songs[{writer}] before it is copied");
                if (source.Slot != slot.Slot) written[slot.Slot] = i;
                songs.Add(new ConcertSong(slot.Slot, slot.Position, "", "", "", notes ?? "", sections ?? [], ConcertEntryKind.Pedal, source.Slot, source.Position));
                continue;
            }
            written[slot.Slot] = i;

            string title = new[] { Text(song!, "song"), Text(song!, "name"), file }.First(t => !string.IsNullOrWhiteSpace(t))!;
            sections ??= scenes.Count > 0
                ? [.. scenes.Select(id => new ConcertSection(Text((JsonObject)((JsonObject)song!["scenes"]!)[id]!, "label") is { } label && label.Trim() != "" ? label : id, id))]
                : [new ConcertSection("BASE", "BASE")];
            songs.Add(new ConcertSong(slot.Slot, slot.Position, songsFile, file, title, notes ?? "", sections));
        }
        return new ConcertPlan(name, songs);
    }

    /// <summary>Parses the text of a concert file and resolves it; text that is not JSON is a <see cref="ConcertException"/> too.</summary>
    public static ConcertPlan Parse(string json, Func<string, JsonNode?> loadSongsFile)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(json); }
        catch (Exception bad) when (bad is JsonException or ArgumentException) { throw Fail($"the file is not valid JSON ({bad.Message})"); }
        return Resolve(node, loadSongsFile);
    }

    /// <summary>Reads and resolves a concert file; <paramref name="repoRoot"/> is the repository root that the concert's <c>songsFile</c> paths are relative to.</summary>
    public static ConcertPlan Load(string file, string repoRoot) => Parse(File.ReadAllText(file), DiskSongsLoader(repoRoot));

    /// <summary>The repo's songs files from disk: null when missing; a path whose real location (symlinks resolved) is outside presets/songs/ is refused.</summary>
    static Func<string, JsonNode?> DiskSongsLoader(string repoRoot) => path =>
    {
        string full = Path.Combine([repoRoot, .. path.Split('/')]);
        if (!File.Exists(full)) return null;
        string real = RealPath(full);
        string dir = RealPath(Path.Combine(repoRoot, "presets", "songs"));
        if (!real.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new ConcertOutsideException();
        try { return JsonNode.Parse(File.ReadAllText(real)) ?? throw new IOException("songs file needs a \"songs\" array"); }
        catch (JsonException bad) { throw new IOException($"not valid JSON ({bad.Message})"); }
    };

    /// <summary>The path with every symbolic link in it resolved (the C# equivalent of realpath).</summary>
    static string RealPath(string path, int depth = 0)
    {
        if (depth > 40) throw new IOException("too many levels of symbolic links");
        path = Path.GetFullPath(path);
        string current = Path.GetPathRoot(path)!;
        foreach (string part in path[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            var info = new FileInfo(current);
            if (info.LinkTarget is not null)
                current = RealPath(Path.GetFullPath(info.LinkTarget, Path.GetDirectoryName(current)!), depth + 1);
        }
        return current;
    }
}
