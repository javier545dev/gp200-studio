// "En vivo" rail area (odd/tasks/roadmap-songs-live.md S3, song-integration S4/T6): what the stage view needs from the editor.
namespace Gp200.Replica;

/// <summary>Whether the pedal can recall scenes from the live view right now.</summary>
internal enum LiveLink
{
    /// <summary>No Custom GP-200 driving the scene bar (not connected, not detected, or no preset on the pedal): recall is disabled.</summary>
    Offline,
    /// <summary>Connected, but the pedal's Scenes mode is off: the buttons stay disabled until it is turned on.</summary>
    ScenesOff,
    /// <summary>Connected with scenes on: A-H recall.</summary>
    Ready,
}

/// <summary>A scene of the song spec with the text its <c>label</c> gives it ("Name: what changes").</summary>
internal sealed record LiveSceneNote(string Id, string Label);

/// <summary>
/// Everything the stage view shows. <paramref name="Active"/> is the pedal's active scene (0-7 = A-H, null = BASE) and only
/// means something while <paramref name="Link"/> is <see cref="LiveLink.Ready"/>; <paramref name="SceneCount"/> is 4 on a
/// pedal with scenes A-D and 8 with the universal blocks (A-H). <paramref name="Notes"/> is empty when no song spec matches.
/// <paramref name="Song"/> is what practice mode reads from the matching spec (null when none matches: no practice panel).
/// <paramref name="SceneNames"/> are the names the pedal stores for scenes A-H (Custom 0.8.5; null per scene = the letter alone, null list =
/// this firmware or session has none): they take priority over the song spec's labels wherever a scene is named.
/// <paramref name="DeviceSlot"/> is the pedal slot (0-255) of the open preset when it is the pedal's own, null otherwise: the concert show uses it to know
/// whether the pedal is on the song it is showing.
/// </summary>
internal sealed record LiveState(string? PresetName, string? Caption, IReadOnlyList<LiveSceneNote> Notes, LiveLink Link, int? Active, int SceneCount, PracticeSong? Song = null,
    IReadOnlyList<string?>? SceneNames = null, int? DeviceSlot = null);

/// <summary>What the "En vivo" view needs from the editor (and tests replace): its state and the scene recall.</summary>
internal interface ILiveHost
{
    LiveState State { get; }
    /// <summary>Recalls scene <paramref name="scene"/> (0-7) through the scene bar's path; the active one returns the pedal to BASE.</summary>
    Task RecallAsync(int scene);
    /// <summary>The pedal's drum machine for practice mode (S8b); null when this host has none (the song is then practised on scenes only).</summary>
    IPracticeDrums? PracticeDrums => null;
    /// <summary>
    /// What the pedal's Play View shows (S7a): one read through the Footswitch area's own host seam. Null when this host has no pedal to read (tests, offline)
    /// or cannot read now (a live edit is being sent); throws with the pedal's own message when the read fails.
    /// </summary>
    Task<PlayViewData?> ReadPlayViewAsync() => Task.FromResult<PlayViewData?>(null);

    // ---- Concert show (odd/tasks/concert-mode.md S5): read-only towards the pedal; there is no write member on purpose ----
    /// <summary>The concert files of <c>presets/concerts/</c> the show can open; empty when this host has none (tests, no checkout).</summary>
    IReadOnlyList<LiveConcertChoice> Concerts => [];
    /// <summary>Reads and resolves a concert file (throws with the validator's message when it is not valid).</summary>
    ConcertShow OpenConcert(LiveConcertChoice choice) => throw new NotSupportedException();
    /// <summary>
    /// Selects pedal slot <paramref name="slot"/> (0-255) through the same path as a click on a preset of the list; true when the pedal confirmed it.
    /// Never writes a preset.
    /// </summary>
    Task<bool> SelectSlotAsync(int slot) => Task.FromResult(false);
    /// <summary>The names of the pedal's 256 slots (one read), or null when this host has no pedal to read or cannot read now.</summary>
    Task<IReadOnlyList<PedalSlot>?> ReadPedalSlotsAsync() => Task.FromResult<IReadOnlyList<PedalSlot>?>(null);
    /// <summary>
    /// S6: the view tells the host whether the show is open on screen (a concert loaded, the view attached), so the editor polls the scene status faster
    /// (about every 0.5 s) to let the show follow the pedal. Only a polling rate: nothing is sent.
    /// </summary>
    void SetConcertFollowing(bool on) { }
}

/// <summary>Which scene comes before and after another, without touching the pedal.</summary>
internal static class LiveScenes
{
    /// <summary>
    /// The scenes a performer steps through: the ones the song spec stores when it is known (indexes 0-7 of
    /// <paramref name="stored"/>), else every scene the pedal has; always limited to <paramref name="count"/>.
    /// </summary>
    internal static IReadOnlyList<int> Sequence(int count, IReadOnlyCollection<int> stored)
    {
        var reachable = stored.Where(index => index >= 0 && index < count).Distinct().Order().ToList();
        return reachable.Count > 0 ? reachable : [.. Enumerable.Range(0, count)];
    }

    /// <summary>The scene after <paramref name="active"/> (null = BASE), or null when it is the last one.</summary>
    internal static int? Next(int? active, int count, IReadOnlyCollection<int> stored) =>
        Sequence(count, stored).Where(index => index > (active ?? -1)).Select(index => (int?)index).FirstOrDefault();

    /// <summary>The scene before <paramref name="active"/>; -1 = BASE (from the first scene); null at BASE.</summary>
    internal static int? Previous(int? active, int count, IReadOnlyCollection<int> stored)
    {
        if (active is not int current) return null;
        return Sequence(count, stored).Where(index => index < current).Select(index => (int?)index).LastOrDefault() ?? -1;
    }

    internal static string Letter(int scene) => ((char)('A' + scene)).ToString();

    internal static int? IndexOf(string id) => id.Length == 1 && id[0] is >= 'A' and <= 'H' ? id[0] - 'A' : null;
}
