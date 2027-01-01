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
/// <see cref="Pedal"/> (odd/tasks/concert-mode.md T8, S7) is a preset that already sits in the pedal: it has no spec, so its title starts as its position and becomes the
/// preset name read from the pedal when the show reads the slot names (<see cref="ConcertShow.WithPedalNames"/>); it has no patch name to check and no tempo.
/// </summary>
internal sealed record ConcertShowSong(int Slot, string Position, string Title, string PatchName, int? Bpm, string Notes, IReadOnlyList<ConcertShowSection> Sections, bool Pedal = false);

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

    /// <summary>
    /// T8: the show with each pedal entry titled by the preset name the pedal has at the entry's slot (what the show selects there); an empty slot or one the read did not
    /// return keeps the title it had (the position). The same instance when nothing changes.
    /// </summary>
    internal ConcertShow WithPedalNames(IReadOnlyList<PedalSlot> pedal)
    {
        bool changed = false;
        var songs = new List<ConcertShowSong>(Songs.Count);
        foreach (var song in Songs)
        {
            var slot = song.Pedal ? pedal.FirstOrDefault(s => s.Slot == song.Slot) : null;
            string name = slot is { Empty: false } ? slot.Name.Trim() : "";
            if (name.Length == 0 || name == song.Title) { songs.Add(song); continue; }
            songs.Add(song with { Title = name });
            changed = true;
        }
        return changed ? this with { Songs = songs } : this;
    }

    /// <summary>
    /// S6 (the show follows the pedal): what the show does when the app observes the pedal on <paramref name="slot"/> (0-255, null = none known) with active
    /// scene <paramref name="scene"/> ("BASE" or "A".."H", null = not reliable: offline or scenes off). Pure: it decides and never touches the pedal.
    /// A slot of another concert song moves to that song at its start (the next matching one after the current, wrapping, when a song repeats; the
    /// scene of that same observation is ignored, it may still belong to the previous preset). A slot that is no song of the concert keeps the song and
    /// asks for a hint. With the current song's slot, a scene the current section already has is no move; otherwise the first section with that scene
    /// after the current one, else the closest one before it, else no move and a hint. BASE is the song's BASE section or the position before its first scene.
    /// </summary>
    internal ConcertFollowResult Follow(ShowPosition current, int? slot, string? scene)
    {
        if (slot is not int pedal) return new(null, null);
        if (Songs[current.Song].Slot != pedal)
        {
            for (int step = 1; step < Songs.Count; step++)
            {
                int index = (current.Song + step) % Songs.Count;
                if (Songs[index].Slot == pedal) return new(Start(index), null);
            }
            return new(null, new ConcertFollowHint(ConcertFollowHintKind.SlotNotInConcert, ConcertFile.PositionLabel(pedal)));
        }
        if (scene is null || SceneAt(current) == scene) return new(null, null);
        int sections = Songs[current.Song].Sections.Count;
        int? forward = null, before = null;
        for (int section = FirstSection(current.Song); section < sections; section++)
        {
            if (SceneAt(new ShowPosition(current.Song, section)) != scene) continue;
            if (section > current.Section) { forward = section; break; }
            if (section < current.Section) before = section;
        }
        if ((forward ?? before) is int found) return new(current with { Section = found }, null);
        return new(null, new ConcertFollowHint(ConcertFollowHintKind.SceneNotInSong, scene));
    }
}

internal enum ConcertFollowHintKind { SceneNotInSong, SlotNotInConcert }

/// <summary>Something the performer should know about what the pedal is doing; <see cref="Value"/> is the scene letter or the slot's position.</summary>
internal sealed record ConcertFollowHint(ConcertFollowHintKind Kind, string Value)
{
    internal string Text() => Kind == ConcertFollowHintKind.SceneNotInSong
        ? string.Format(MacText.T("La escena {0} no está en el orden de secciones de esta canción"), Value)
        : string.Format(MacText.T("La GP-200 está en {0}, que no es parte del concierto"), Value);
}

/// <summary>The answer of <see cref="ConcertShow.Follow"/>: where to move (null = stay) and the hint to show (null = none).</summary>
internal readonly record struct ConcertFollowResult(ShowPosition? Move, ConcertFollowHint? Hint);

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
            if (song.IsPedal)
            {
                songs.Add(new ConcertShowSong(song.Slot, song.Position, song.Position, "", null, song.Notes, [.. song.Sections.Select(s => new ConcertShowSection(s.Label, s.Scene))], Pedal: true));
                continue;
            }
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
