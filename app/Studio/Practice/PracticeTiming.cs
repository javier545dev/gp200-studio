// odd/tasks/roadmap-songs-live.md S8b / T9: bar -> time math and the section schedule of a practice run. Pure functions.
namespace Gp200.Replica;

internal static class PracticeTiming
{
    static TimeSpan Beats(long beats, int bpm) =>
        TimeSpan.FromTicks((long)Math.Round(beats * 60.0 * TimeSpan.TicksPerSecond / bpm));

    /// <summary>One beat (a quarter note) at <paramref name="bpm"/>.</summary>
    internal static TimeSpan BeatLength(int bpm) => Beats(1, bpm);

    internal static TimeSpan BarLength(int bpm, int beatsPerBar) => Beats(beatsPerBar, bpm);

    /// <summary>The time <paramref name="bars"/> bars last: bars x beats per bar x 60 / bpm seconds.</summary>
    internal static TimeSpan BarsToTime(int bars, int bpm, int beatsPerBar) => Beats((long)bars * beatsPerBar, bpm);
}

/// <summary>A section placed on the timeline: <paramref name="Start"/> and <paramref name="End"/> count from the moment the drums started.</summary>
internal sealed record PracticeSlot(PracticeSection Section, TimeSpan Start, TimeSpan End);

/// <summary>Where a moment of the run falls: in the count-in, in a section of a pass, or past the end.</summary>
internal sealed record PracticePosition(bool InCountIn, int CountInBeat, bool Finished, int Section, int Cycle, TimeSpan IntoSection, TimeSpan IntoPass);

/// <summary>
/// The timeline of a run: a count-in of <c>countInBars</c> bars, then the sections back to back, every start on a bar line
/// computed from the tempo and the meter. Times count from the moment the drums started.
/// </summary>
internal sealed class PracticeSchedule
{
    internal PracticeSchedule(IReadOnlyList<PracticeSection> sections, int bpm, int beatsPerBar, int countInBars = 1)
    {
        BeatsPerBar = beatsPerBar;
        BeatLength = PracticeTiming.BeatLength(bpm);
        CountIn = PracticeTiming.BarsToTime(countInBars, bpm, beatsPerBar);
        var slots = new List<PracticeSlot>();
        var at = CountIn;
        foreach (var section in sections)
        {
            var end = at + PracticeTiming.BarsToTime(section.Bars, bpm, beatsPerBar);
            slots.Add(new PracticeSlot(section, at, end));
            at = end;
        }
        Slots = slots;
        Total = at - CountIn;
        BarLength = PracticeTiming.BarLength(bpm, beatsPerBar);
    }

    internal int BeatsPerBar { get; }
    internal TimeSpan BeatLength { get; }
    internal TimeSpan BarLength { get; }
    internal TimeSpan CountIn { get; }
    /// <summary>Length of the sections together (one pass), without the count-in.</summary>
    internal TimeSpan Total { get; }
    internal IReadOnlyList<PracticeSlot> Slots { get; }

    /// <summary>
    /// Places <paramref name="elapsed"/> (time since the drums started). With <paramref name="loop"/> the sections repeat
    /// forever, without a new count-in; without it the run is <see cref="PracticePosition.Finished"/> once the last section ends.
    /// </summary>
    internal PracticePosition Locate(TimeSpan elapsed, bool loop)
    {
        if (elapsed < CountIn)
        {
            long beat = elapsed.Ticks / Math.Max(1, BeatLength.Ticks);
            return new PracticePosition(true, (int)(beat % BeatsPerBar) + 1, false, -1, 0, TimeSpan.Zero, TimeSpan.Zero);
        }
        var into = elapsed - CountIn;
        int cycle = 0;
        if (Slots.Count == 0 || into >= Total)
        {
            if (!loop || Total <= TimeSpan.Zero) return new PracticePosition(false, 0, true, Slots.Count - 1, 0, TimeSpan.Zero, Total);
            cycle = (int)(into.Ticks / Total.Ticks);
            into -= TimeSpan.FromTicks(Total.Ticks * cycle);
        }
        int section = 0;
        for (int index = 0; index < Slots.Count; index++)
            if (Slots[index].Start - CountIn <= into) section = index;
        return new PracticePosition(false, 0, false, section, cycle, into - (Slots[section].Start - CountIn), into);
    }
}
