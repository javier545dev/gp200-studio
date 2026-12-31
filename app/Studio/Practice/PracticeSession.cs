// odd/tasks/roadmap-songs-live.md S8b / T9: the practice scheduler. It owns no timer and no pedal: a caller ticks it, the clock
// is a seam (Stopwatch in the app, a fake in tests), and so are the pedal drums and the scene recall.
using System.Diagnostics;

namespace Gp200.Replica;

/// <summary>A monotonic clock: only differences between two readings mean anything.</summary>
internal interface IPracticeClock
{
    TimeSpan Now { get; }
}

/// <summary>The clock of the app: <see cref="Stopwatch"/> never goes back when the wall clock is adjusted.</summary>
internal sealed class StopwatchPracticeClock : IPracticeClock
{
    readonly Stopwatch stopwatch = Stopwatch.StartNew();
    public TimeSpan Now => stopwatch.Elapsed;
}

/// <summary>The pedal's drum machine, as practice mode drives it: live only, nothing is saved.</summary>
internal interface IPracticeDrums
{
    /// <summary>Selects stock pattern <paramref name="pattern"/> (1-100), sets the tempo and starts playing; returns once the drums run.</summary>
    Task StartAsync(int pattern, int bpm);
    /// <summary>Stops the drums.</summary>
    Task StopAsync();
}

/// <summary>The scene recall the live view uses: <see cref="RecallAsync"/> of the active scene returns the pedal to BASE.</summary>
internal interface IPracticeScenes
{
    /// <summary>The scene the pedal is on (0-7 = A-H), null at BASE or when unknown.</summary>
    int? Active { get; }
    Task RecallAsync(int scene);
}

internal enum PracticePhase { Idle, CountIn, Playing }

/// <summary>
/// Where the run is. <paramref name="Section"/> is -1 during the count-in; <paramref name="Next"/> is the section after it (the first
/// one after the last when looping, null at the end of a run without loop); <paramref name="Cycle"/> counts finished passes of the sections.
/// </summary>
internal sealed record PracticeProgress(PracticePhase Phase, int CountInBeat, int Section, int? Next, int Bar, int Bars, double SectionFraction, double Overall, int Cycle)
{
    internal static readonly PracticeProgress Idle = new(PracticePhase.Idle, 0, -1, null, 0, 0, 0, 0, 0);
}

/// <summary>
/// One practice run. <see cref="StartAsync"/> starts the drums and marks time zero; the count-in lasts one bar and uses the drums
/// themselves (the pedal has no click track) with the beats shown by the caller; <see cref="TickAsync"/> recalls each section's scene
/// when its bar boundary arrives; <see cref="StopAsync"/> stops the drums and returns the pedal to BASE. A tick that comes late recalls
/// only the section that is playing now. Consecutive sections on one scene recall it once (recalling the active scene would go to BASE).
/// </summary>
internal sealed class PracticeSession
{
    readonly PracticeSchedule schedule;
    readonly int bpm;
    readonly int? drumPattern;
    readonly IPracticeClock clock;
    readonly IPracticeScenes scenes;
    readonly IPracticeDrums? drums;
    readonly SemaphoreSlim gate = new(1, 1);
    TimeSpan origin;
    volatile bool running;
    int appliedSection = -1;
    int appliedCycle = -1;

    internal PracticeSession(IReadOnlyList<PracticeSection> sections, int bpm, int beatsPerBar, int? drumPattern, IPracticeClock clock,
        IPracticeScenes scenes, IPracticeDrums? drums, bool loop = false)
    {
        schedule = new PracticeSchedule(sections, bpm, beatsPerBar);
        this.bpm = bpm;
        this.drumPattern = drumPattern;
        this.clock = clock;
        this.scenes = scenes;
        this.drums = drums;
        Loop = loop;
    }

    /// <summary>Repeat the sections instead of finishing; may change while the run is going.</summary>
    internal bool Loop { get; set; }

    internal bool Running => running;

    internal PracticeSchedule Schedule => schedule;

    /// <summary>Raised when the run reached its end by itself (not through <see cref="StopAsync"/>), after the drums stopped.</summary>
    internal event Action? Finished;

    internal PracticeProgress Progress => running ? ProgressAt(clock.Now - origin) : PracticeProgress.Idle;

    PracticeProgress ProgressAt(TimeSpan elapsed)
    {
        var position = schedule.Locate(elapsed, Loop);
        if (position.InCountIn) return new PracticeProgress(PracticePhase.CountIn, position.CountInBeat, -1, schedule.Slots.Count > 0 ? 0 : null, 0, 0, 0, 0, 0);
        if (position.Finished) return PracticeProgress.Idle;
        var section = schedule.Slots[position.Section].Section;
        int? next = position.Section + 1 < schedule.Slots.Count ? position.Section + 1 : Loop ? 0 : null;
        var sectionLength = PracticeTiming.BarsToTime(section.Bars, bpm, schedule.BeatsPerBar);
        int bar = Math.Min(section.Bars, (int)(position.IntoSection.Ticks / schedule.BarLength.Ticks) + 1);
        return new PracticeProgress(PracticePhase.Playing, 0, position.Section, next, bar, section.Bars,
            (double)position.IntoSection.Ticks / sectionLength.Ticks, (double)position.IntoPass.Ticks / schedule.Total.Ticks, position.Cycle);
    }

    /// <summary>Starts the drums (when the song has a pattern and a drum port) and then marks time zero. A failure leaves nothing running.</summary>
    internal async Task StartAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (running || schedule.Slots.Count == 0) return;
            if (drumPattern is int pattern && drums is not null) await drums.StartAsync(pattern, bpm);
            origin = clock.Now;
            appliedSection = -1;
            appliedCycle = -1;
            running = true;
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Advances the run to <see cref="IPracticeClock.Now"/>: recalls the scene of a section that just began and ends the run when the
    /// last one is over. A tick that arrives while another is still working is skipped. A failing recall ends the run (drums stopped)
    /// and then throws.
    /// </summary>
    internal async Task TickAsync()
    {
        if (!running || !await gate.WaitAsync(0)) return;
        try
        {
            if (!running) return;
            var position = schedule.Locate(clock.Now - origin, Loop);
            if (position.Finished)
            {
                var failure = await EndAsync(returnToBase: true);
                Finished?.Invoke();
                if (failure is not null) throw failure;
                return;
            }
            if (position.InCountIn || (position.Section == appliedSection && position.Cycle == appliedCycle)) return;
            appliedSection = position.Section;
            appliedCycle = position.Cycle;
            try { await ApplyAsync(schedule.Slots[position.Section].Section.Scene); }
            catch
            {
                await EndAsync(returnToBase: false);
                throw;
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>Stops the drums and returns the pedal to BASE; does both even if the first fails, then reports that failure. Does nothing when idle.</summary>
    internal async Task StopAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (!running) return;
            if (await EndAsync(returnToBase: true) is { } failure) throw failure;
        }
        finally { gate.Release(); }
    }

    async Task<Exception?> EndAsync(bool returnToBase)
    {
        running = false;
        Exception? failure = null;
        if (drumPattern is not null && drums is not null)
        {
            try { await drums.StopAsync(); }
            catch (Exception error) { failure = error; }
        }
        if (returnToBase)
        {
            try { await ApplyAsync(null); }
            catch (Exception error) { failure ??= error; }
        }
        return failure;
    }

    /// <summary>Puts the pedal on <paramref name="scene"/> (null = BASE) without ever toggling it away from where it should be.</summary>
    async Task ApplyAsync(int? scene)
    {
        int? active = scenes.Active;
        if (scene is int wanted)
        {
            if (active != wanted) await scenes.RecallAsync(wanted);
        }
        else if (active is int current) await scenes.RecallAsync(current);
    }
}
