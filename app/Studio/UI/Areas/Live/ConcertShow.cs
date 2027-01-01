// "Concierto" show mode of "En vivo" (odd/tasks/concert-mode.md T4 / S5): the data and the rules of the show, with no UI and no pedal. A concert file
// (presets/concerts/*.json, resolved by Gp200.Ai.Concert.ConcertFile, S2) becomes a ConcertShow: an ordered list of songs with their pedal slot, tempo,
// notes and sections. The position (song, section) is a plain value; the view moves it only after the pedal calls it needs have worked.
using System.Text.Json.Nodes;
using Gp200.Ai.Concert;
using Gp200.Replica.Songs;

namespace Gp200.Replica;

/// <summary>A concert file that the show can open: <see cref="Name"/> is the file name without its extension.</summary>
internal sealed record LiveConcertChoice(string Name, string Path);

/// <summary>One section of a song in the show: a label and the scene it selects ("BASE" or "A".."H").</summary>
internal sealed record ConcertShowSection(string Label, string Scene);

/// <summary>
/// One song of the show. <see cref="PatchName"/> is the preset name the song's spec gives the slot ("75 Chocolate"; "" when unknown), what the slot
/// check compares with; <see cref="Bpm"/> is the song's tempo when its spec has one.
/// </summary>
internal sealed record ConcertShowSong(int Slot, string Position, string Title, string PatchName, int? Bpm, string Notes, IReadOnlyList<ConcertShowSection> Sections);

/// <summary>Where the show is: the song and its section (-1 = before the first section, the pedal on its saved preset, BASE).</summary>
internal readonly record struct ShowPosition(int Song, int Section);

/// <summary>A concert ready to be shown. Immutable: the position lives in the view, so every move is a pure question.</summary>
internal sealed record ConcertShow(string Name, IReadOnlyList<ConcertShowSong> Songs)
{
    /// <summary>
    /// Where a song begins. Selecting a preset leaves the pedal on BASE, so a song whose first section is a scene (A-H) starts before that section
    /// (-1): "next section" then recalls it. A song whose first section is BASE starts on it.
    /// </summary>
    internal ShowPosition Start(int song) => new(song, FirstSection(song));

    int FirstSection(int song) => Songs[song].Sections.Count > 0 && Songs[song].Sections[0].Scene == "BASE" ? 0 : -1;

    /// <summary>The scene ("BASE" or a letter) a position asks of the pedal.</summary>
    internal string SceneAt(ShowPosition position) =>
        position.Section < 0 || position.Section >= Songs[position.Song].Sections.Count ? "BASE" : Songs[position.Song].Sections[position.Section].Scene;

    internal ConcertShowSection? SectionAt(ShowPosition position) =>
        position.Section >= 0 && position.Section < Songs[position.Song].Sections.Count ? Songs[position.Song].Sections[position.Section] : null;

    /// <summary>The next section of the same song; null at its last one (it never crosses into the next song by itself).</summary>
    internal ShowPosition? NextSection(ShowPosition position) =>
        position.Section + 1 < Songs[position.Song].Sections.Count ? position with { Section = position.Section + 1 } : null;

    /// <summary>The section before, down to the song's start; null there.</summary>
    internal ShowPosition? PreviousSection(ShowPosition position) =>
        position.Section > FirstSection(position.Song) ? position with { Section = position.Section - 1 } : null;

    internal ShowPosition? NextSong(ShowPosition position) => JumpTo(position.Song + 1);

    internal ShowPosition? PreviousSong(ShowPosition position) => JumpTo(position.Song - 1);

    /// <summary>The start of song <paramref name="song"/>, or null when the concert has no such song.</summary>
    internal ShowPosition? JumpTo(int song) => song >= 0 && song < Songs.Count ? Start(song) : null;
}

/// <summary>A concert slot that does not hold its song: <see cref="Found"/> is the name the pedal has there (null = an empty slot).</summary>
internal sealed record ConcertSlotMismatch(int Song, string Position, string Expected, string? Found)
{
    /// <summary>"10-B no tiene 75 Chocolate: ¿cargar el concierto?" (a warning only: loading is another action).</summary>
    internal string Text() => string.Format(MacText.T("{0} no tiene {1}: ¿cargar el concierto?"), Position, Expected);
}

internal static class ConcertSlotCheck
{
    /// <summary>The songs whose slot on the pedal does not carry the preset name of the song (ignoring case and outer spaces), in concert order.</summary>
    internal static IReadOnlyList<ConcertSlotMismatch> Mismatches(ConcertShow show, IReadOnlyList<PedalSlot> pedal)
    {
        var found = new List<ConcertSlotMismatch>();
        for (int index = 0; index < show.Songs.Count; index++)
        {
            var song = show.Songs[index];
            if (string.IsNullOrWhiteSpace(song.PatchName)) continue; // nothing to compare with
            var slot = pedal.FirstOrDefault(s => s.Slot == song.Slot);
            bool holds = slot is { Empty: false } && string.Equals(slot.Name.Trim(), song.PatchName.Trim(), StringComparison.OrdinalIgnoreCase);
            if (!holds) found.Add(new ConcertSlotMismatch(index, song.Position, song.PatchName.Trim(), slot is { Empty: false } ? slot.Name : null));
        }
        return found;
    }
}

internal static class ConcertShowLoader
{
    /// <summary>
    /// Reads and resolves a concert file with <see cref="ConcertFile"/> (its errors reach the caller as they are), then adds from each song's spec
    /// what the plan does not carry: the preset name and the tempo.
    /// </summary>
    internal static ConcertShow Load(string concertFile, string repoRoot)
    {
        var plan = ConcertFile.Load(concertFile, repoRoot);
        var files = new Dictionary<string, JsonArray?>();
        var songs = new List<ConcertShowSong>();
        foreach (var song in plan.Songs)
        {
            if (!files.TryGetValue(song.SongsFile, out var list))
                files[song.SongsFile] = list = ReadSongs(Path.Combine([repoRoot, .. song.SongsFile.Split('/')]));
            var spec = list?.OfType<JsonObject>().FirstOrDefault(s => s["file"] is JsonValue file && file.TryGetValue<string>(out var text) && text == song.Song);
            string patch = spec?["name"] is JsonValue name && name.TryGetValue<string>(out var patchName) ? patchName : "";
            int? bpm = spec?["bpm"] is JsonValue tempo && tempo.TryGetValue<double>(out var value) && value > 0 ? (int)Math.Round(value) : null;
            songs.Add(new ConcertShowSong(song.Slot, song.Position, song.Title, patch, bpm, song.Notes, [.. song.Sections.Select(s => new ConcertShowSection(s.Label, s.Scene))]));
        }
        return new ConcertShow(plan.Name, songs);
    }

    static JsonArray? ReadSongs(string path)
    {
        try { return (JsonNode.Parse(File.ReadAllText(path)) as JsonObject)?["songs"] as JsonArray; }
        catch (Exception error) when (error is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return null; }
    }
}

internal static class ConcertShowLocator
{
    /// <summary>The repository root (the folder holding <c>presets/songs/the-1975.json</c>) found walking up from <paramref name="starts"/>, or null outside a checkout.</summary>
    internal static string? RepoRoot(params string?[] starts) =>
        SongsFileLocator.Default(starts) is { } songs ? Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(songs))) : null;

    /// <summary>The concert files of <c>presets/concerts/</c> of <paramref name="repoRoot"/> (README and other files are not concerts), by name.</summary>
    internal static IReadOnlyList<LiveConcertChoice> Choices(string repoRoot)
    {
        string folder = Path.Combine(repoRoot, "presets", "concerts");
        if (!Directory.Exists(folder)) return [];
        try
        {
            return [.. Directory.EnumerateFiles(folder, "*.json").Select(file => new LiveConcertChoice(Path.GetFileNameWithoutExtension(file), file))
                .OrderBy(choice => choice.Name, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }
}
