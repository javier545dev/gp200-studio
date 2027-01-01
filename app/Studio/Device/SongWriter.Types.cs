// Our own (odd/tasks/roadmap-songs-live.md T15, S11): the data of "Cargar canción…" / "Cargar setlist…" in GP200 Studio. The writer itself is
// SongWriter.cs (same two-phase logic as the gateway's load_song / load_setlist, over the app's own device primitives); these are its
// request, its confirmation plan and its result, all UI-free so the tests drive them with a fake device and a fake host.
using Gp200.Replica.Songs;

namespace Gp200.Replica;

/// <summary>A reason nothing was written: the text is shown as is (it always ends with "No se escribió nada.").</summary>
internal sealed class SongWriteRefusal(string message) : Exception(message);

/// <summary>
/// What the user asked for: the songs (file name, patch name or title, as in the gateway), the slot of the first one (song <em>i</em> goes to
/// <c>FirstSlot + i</c>), and whether to create and fill their scenes and to leave the pedal on the first song's drums.
/// <paramref name="Setlist"/> is the "Cargar setlist…" action: it takes a full backup of the pedal first.
/// A concert (<see cref="ForConcert"/>, odd/tasks/concert-mode.md T2, S3) carries an explicit slot per song, possibly from several songs files
/// (<see cref="Placements"/>), and takes the same full backup; the setlist form keeps consecutive slots from <see cref="FirstSlot"/>.
/// </summary>
internal sealed record SongWriteRequest(SongsFile File, IReadOnlyList<string> Songs, int FirstSlot, bool Scenes = true, bool Drums = true, bool Setlist = false)
{
    /// <summary>An explicit slot per song (a concert); null for a setlist, whose songs take consecutive slots from <see cref="FirstSlot"/>.</summary>
    internal IReadOnlyList<SongPlacement>? Placements { get; init; }

    /// <summary>The concert's name, shown in the confirmation; null when this is not a concert.</summary>
    internal string? Concert { get; init; }

    internal bool IsConcert => Placements is not null;

    /// <summary>Every song with the file it comes from and the slot it goes to, in the order they are written.</summary>
    internal IReadOnlyList<SongPlacement> Items => Placements ?? [.. Songs.Select((song, i) => new SongPlacement(File, song, FirstSlot + i))];

    /// <summary>A concert: the songs of <paramref name="placements"/> each to its own slot, in order, with a full backup first.</summary>
    internal static SongWriteRequest ForConcert(string name, IReadOnlyList<SongPlacement> placements, bool scenes = true, bool drums = true) =>
        new(placements.Count > 0 ? placements[0].File : new SongsFile("", "", "", []), [.. placements.Select(p => p.Song)], placements.Count > 0 ? placements[0].Slot : 0, scenes, drums, Setlist: true)
        { Placements = placements, Concert = name };
}

/// <summary>
/// One entry to write: a song (its songs file, its key in that file: file name, patch name or title) and the slot it goes to, or (odd/tasks/concert-mode.md T8,
/// S7) a preset that already sits in the pedal (<see cref="PedalSource"/> = its slot; File/Song are empty): it is copied WITH its scene bank to
/// <see cref="Slot"/>, or used where it is when the source is the target (<see cref="InPlace"/>, nothing is written). <see cref="PedalScenes"/> are the scene
/// letters (A-H) the concert's sections ask of it; they are checked against the source's bank before anything is sent.
/// </summary>
internal sealed record SongPlacement(SongsFile File, string Song, int Slot)
{
    internal int? PedalSource { get; init; }
    internal IReadOnlyList<string> PedalScenes { get; init; } = [];
    internal bool IsPedal => PedalSource is not null;
    internal bool InPlace => PedalSource == Slot;

    /// <summary>A preset of the pedal at <paramref name="source"/> that the concert plays from <paramref name="slot"/>.</summary>
    internal static SongPlacement FromPedal(int source, int slot, IEnumerable<string>? scenes = null) =>
        new(new SongsFile("", "", "", []), "", slot) { PedalSource = source, PedalScenes = [.. scenes ?? []] };
}

/// <summary>How one slot ended. <see cref="InPlace"/>: a pedal preset the concert uses where it is (nothing was written). <see cref="PresetOnly"/>: the preset is on the pedal and verified, its scenes are not (the reason is in the detail).</summary>
internal enum SongSlotState { Written, PresetOnly, Mismatch, Unknown, NotWritten, InPlace }

internal sealed record SongSlotOutcome(int Slot, string Song, string PresetName, SongSlotState State, string? Detail, IReadOnlyList<string> Scenes, bool Verified)
{
    internal string Position => BankService.Position(Slot);
}

/// <summary>The global drum state the pedal keeps: the stock pattern 1-100 and the tempo in BPM.</summary>
internal sealed record SongDrumsState(int Pattern, int Bpm)
{
    internal string Text => Pattern is >= 1 and <= DrumPatterns.Count
        ? string.Format(MacText.T("patrón {0} «{1}» a {2} BPM"), Pattern, DrumPatterns.Style(Pattern - 1), Bpm)
        : string.Format(MacText.T("patrón {0} a {1} BPM"), Pattern, Bpm);
}

/// <summary>What the song's drums did: the state before, the one wanted, the one the pedal reported and why it could not be confirmed.</summary>
internal sealed record SongDrumsOutcome(SongDrumsState Wanted, SongDrumsState Before, SongDrumsState? Applied, string? Problem)
{
    internal bool Changed => Before != Wanted;
    internal bool Verified => Problem is null && (!Changed || Applied == Wanted);
}

/// <summary>
/// The outcome of a run. <see cref="Refusal"/> = nothing was written and why; <see cref="Cancelled"/> = the confirmation was declined;
/// <see cref="Stopped"/> = a slot failed and the rest were left alone (the sentence says which slots were written, which were not and which are unknown).
/// <see cref="NotApplied"/> lists what the songs ask for that this write does not do (a setlist's later drums, the live pan).
/// </summary>
internal sealed record SongWriteResult(
    string? Refusal, bool Cancelled, string? BackupFolder, IReadOnlyList<SongSlotOutcome> Slots, SongDrumsOutcome? Drums,
    IReadOnlyList<string> NotApplied, string? Stopped)
{
    internal static SongWriteResult Refused(string reason) => new(reason, false, null, [], null, [], null);

    /// <summary>The write ran (it was confirmed and started), whatever its outcome.</summary>
    internal bool Ran => Refusal is null && !Cancelled;

    /// <summary>Every slot has its preset (and scenes when asked) on the pedal and verified, and nothing stopped the run.</summary>
    internal bool AllWritten => Ran && Stopped is null && Slots.Count > 0 && Slots.All(s => s.State == SongSlotState.InPlace || s.State == SongSlotState.Written && s.Verified) && Drums is not { Verified: false };

    internal IEnumerable<SongSlotOutcome> WrittenSlots => Slots.Where(s => s.State is SongSlotState.Written or SongSlotState.PresetOnly or SongSlotState.Mismatch);
}
