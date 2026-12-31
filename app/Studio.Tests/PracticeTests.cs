using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/roadmap-songs-live.md S8b / T9: practice mode inside "En vivo". The timeline (sections of label, scene and bars) is
/// derived from the song spec, bar times come from bpm and meter, a scheduler on a monotonic clock recalls each section's scene
/// at its bar boundary through the live view's recall path, and the pedal drums start/stop through a seam. Everything here uses
/// a fake clock, fake drums and fake scenes: no MIDI is ever opened.
/// </summary>
[Collection("UiLanguage")]
public sealed class PracticeTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    // ---------- Fakes ----------

    sealed class FakeClock : IPracticeClock
    {
        public TimeSpan Now { get; set; }
        public void At(double seconds) => Now = TimeSpan.FromTicks((long)Math.Round(seconds * 1000) * TimeSpan.TicksPerMillisecond); // whole ms: no float noise at a bar line
    }

    sealed class FakeDrums(FakeClock? clock = null) : IPracticeDrums
    {
        public List<string> Calls { get; } = [];
        public Exception? FailStart { get; set; }
        public Task StartAsync(int pattern, int bpm)
        {
            if (FailStart is { } error) throw error;
            Calls.Add($"start {pattern} {bpm}");
            return Task.CompletedTask;
        }
        public Task StopAsync()
        {
            Calls.Add("stop");
            return Task.CompletedTask;
        }
    }

    /// <summary>Recalling a scene selects it; recalling the active one returns to BASE (like the scene bar). Logs the clock time.</summary>
    sealed class FakeScenes(FakeClock clock) : IPracticeScenes
    {
        public int? Active { get; set; }
        public List<(double Seconds, int Scene)> Recalls { get; } = [];
        public Exception? Fail { get; set; }
        public Task RecallAsync(int scene)
        {
            if (Fail is { } error) throw error;
            Recalls.Add((Math.Round(clock.Now.TotalSeconds, 3), scene));
            Active = Active == scene ? null : scene;
            return Task.CompletedTask;
        }
    }

    static JsonObject Spec(string json) => (JsonObject)JsonNode.Parse(json)!;

    const string Chocolate = """
        { "song": "Chocolate", "bpm": 100, "drums": { "pattern": "Pop 1" }, "blocks": {},
          "scenes": { "A": { "label": "Dry rhythm: MOD off, DLY Mix 8.", "changes": {} },
                      "B": { "label": "Lead line: DST on.", "changes": {} },
                      "C": { "label": "Big chorus: MOD Depth 65.", "changes": {} },
                      "D": { "label": "Solo/level boost: VOL +10.", "changes": {} } } }
        """;

    static PracticeSection[] Sections(params (string Label, int? Scene, int Bars)[] items) =>
        [.. items.Select(item => new PracticeSection(item.Label, item.Scene, item.Bars))];

    // 120 BPM in 4/4: a beat is 0.5 s, a bar 2 s, the count-in ends at 2 s.
    static (PracticeSession Session, FakeClock Clock, FakeScenes Scenes, FakeDrums Drums) Session(
        PracticeSection[] sections, int bpm = 120, int beats = 4, int? pattern = 48, bool loop = false, bool withDrums = true)
    {
        var clock = new FakeClock();
        var scenes = new FakeScenes(clock);
        var drums = new FakeDrums(clock);
        return (new PracticeSession(sections, bpm, beats, pattern, clock, scenes, withDrums ? drums : null, loop), clock, scenes, drums);
    }

    // ---------- Sections from the spec ----------

    [AvaloniaFact]
    public void Sections_are_derived_one_per_scene_with_the_default_length()
    {
        var song = PracticeSong.FromSpec(Spec(Chocolate));
        Assert.Equal(["Dry rhythm", "Lead line", "Big chorus", "Solo/level boost"], song.Sections.Select(s => s.Label));
        Assert.Equal<int?>([0, 1, 2, 3], song.Sections.Select(s => s.Scene));
        Assert.All(song.Sections, section => Assert.Equal(PracticePlan.DefaultBars, section.Bars));
        Assert.Equal(8, PracticePlan.DefaultBars);
    }

    [AvaloniaFact]
    public void Derived_sections_follow_the_scene_letters_and_skip_ids_that_are_not_scenes()
    {
        var song = PracticeSong.FromSpec(Spec("""{ "bpm": 90, "scenes": { "C": { "label": "Chorus: x" }, "A": { "label": "Verse: y" }, "X": { "label": "Nope" }, "BASE": { "label": "No" } } }"""));
        Assert.Equal<int?>([0, 2], song.Sections.Select(s => s.Scene));
        Assert.Equal(["Verse", "Chorus"], song.Sections.Select(s => s.Label));
    }

    [AvaloniaFact]
    public void A_scene_without_a_label_is_named_after_its_letter_and_a_spec_without_scenes_has_no_sections()
    {
        var song = PracticeSong.FromSpec(Spec("""{ "bpm": 90, "scenes": { "B": { "changes": {} } } }"""));
        Assert.Equal(["B"], song.Sections.Select(s => s.Label));
        Assert.Empty(PracticeSong.FromSpec(Spec("""{ "bpm": 90 }""")).Sections);
    }

    [AvaloniaFact]
    public void A_sections_list_in_the_spec_wins_over_the_derived_one()
    {
        var song = PracticeSong.FromSpec(Spec("""
            { "bpm": 100, "scenes": { "A": { "label": "Verse: a" }, "C": { "label": "Chorus: c" } },
              "sections": [ { "label": "Intro", "scene": "BASE", "bars": 4 }, { "label": "Verse", "scene": "A", "bars": 16 }, { "label": "Chorus", "scene": "C", "bars": 8 } ] }
            """));
        Assert.Equal(["Intro", "Verse", "Chorus"], song.Sections.Select(s => s.Label));
        Assert.Equal<int?>([null, 0, 2], song.Sections.Select(s => s.Scene));
        Assert.Equal([4, 16, 8], song.Sections.Select(s => s.Bars));
    }

    [AvaloniaFact]
    public void Invalid_entries_of_a_sections_list_are_skipped_and_an_unusable_list_falls_back_to_the_scenes()
    {
        var mixed = PracticeSong.FromSpec(Spec("""
            { "bpm": 100, "sections": [ { "label": "Zero", "scene": "A", "bars": 0 }, { "label": "Odd", "scene": "Z", "bars": 4 },
              { "label": "Huge", "scene": "A", "bars": 999 }, { "label": "Half", "scene": "A", "bars": 2.5 }, "text", { "label": "Ok", "scene": "b", "bars": 2 }, { "scene": "C", "bars": 3 } ] }
            """));
        Assert.Equal(["Ok", "C"], mixed.Sections.Select(s => s.Label));
        Assert.Equal<int?>([1, 2], mixed.Sections.Select(s => s.Scene));

        var unusable = PracticeSong.FromSpec(Spec("""
            { "bpm": 100, "scenes": { "A": { "label": "Verse: a" } }, "sections": [ { "label": "Zero", "scene": "A", "bars": 0 } ] }
            """));
        Assert.Equal(["Verse"], unusable.Sections.Select(s => s.Label));
    }

    // ---------- Tempo, drums and meter from the spec ----------

    [AvaloniaFact]
    public void The_song_drums_give_the_pattern_and_the_tempo()
    {
        var song = PracticeSong.FromSpec(Spec(Chocolate));
        Assert.Equal(48, song.Drums!.Pattern); // "Pop 1" is the stock pattern 48
        Assert.Equal(100, song.Drums.Bpm);
        Assert.Equal(100, song.Bpm);
        Assert.Equal("Chocolate", song.Name);

        var own = PracticeSong.FromSpec(Spec("""{ "bpm": 120, "drums": { "pattern": 7, "bpm": 90 } }"""));
        Assert.Equal(7, own.Drums!.Pattern);
        Assert.Equal(90, own.Bpm); // the drums' own tempo is what plays
    }

    [AvaloniaFact]
    public void Without_drums_the_song_bpm_sets_the_tempo_and_without_either_there_is_no_tempo()
    {
        var plain = PracticeSong.FromSpec(Spec("""{ "bpm": 128 }"""));
        Assert.Null(plain.Drums);
        Assert.Equal(128, plain.Bpm);
        Assert.Null(PracticeSong.FromSpec(Spec("""{ "song": "x" }""")).Bpm);
        Assert.Null(PracticeSong.FromSpec(Spec("""{ "bpm": 0 }""")).Bpm);
    }

    [AvaloniaFact]
    public void Invalid_drums_are_ignored_but_keep_the_song_tempo()
    {
        var song = PracticeSong.FromSpec(Spec("""{ "bpm": 110, "drums": { "pattern": 101 } }"""));
        Assert.Null(song.Drums);
        Assert.Equal(110, song.Bpm);
    }

    [AvaloniaTheory]
    [InlineData("""{ "bpm": 100 }""", 4)]
    [InlineData("""{ "bpm": 100, "meter": "3/4" }""", 3)]
    [InlineData("""{ "bpm": 100, "meter": "7/4" }""", 7)]
    [InlineData("""{ "bpm": 100, "meter": "4/4" }""", 4)]
    [InlineData("""{ "bpm": 100, "meter": "13/4" }""", 4)]
    [InlineData("""{ "bpm": 100, "meter": "3/8" }""", 4)]
    [InlineData("""{ "bpm": 100, "meter": 3 }""", 4)]
    public void The_meter_is_beats_per_bar_with_4_4_as_the_default(string json, int beats) =>
        Assert.Equal(beats, PracticeSong.FromSpec(Spec(json)).BeatsPerBar);

    // ---------- Bar -> time ----------

    [AvaloniaTheory]
    [InlineData(120, 4, 1, 2.0)]
    [InlineData(120, 4, 8, 16.0)]
    [InlineData(60, 4, 2, 8.0)]
    [InlineData(100, 4, 8, 19.2)]
    [InlineData(90, 3, 4, 8.0)]
    [InlineData(200, 4, 1, 1.2)]
    [InlineData(40, 4, 1, 6.0)]
    [InlineData(250, 7, 2, 3.36)]
    public void Bars_become_time_from_bpm_and_meter(int bpm, int beats, int bars, double seconds) =>
        Assert.Equal(seconds, PracticeTiming.BarsToTime(bars, bpm, beats).TotalSeconds, 3);

    [AvaloniaFact]
    public void A_beat_lasts_a_sixtieth_of_a_minute_over_bpm_and_a_bar_is_beats_per_bar_of_them()
    {
        Assert.Equal(0.5, PracticeTiming.BeatLength(120).TotalSeconds, 6);
        Assert.Equal(1.5, PracticeTiming.BarLength(120, 3).TotalSeconds, 6);
    }

    [AvaloniaFact]
    public void The_schedule_puts_a_one_bar_count_in_before_the_sections_and_starts_each_one_on_a_bar_line()
    {
        var schedule = new PracticeSchedule(Sections(("Verse", 0, 2), ("Chorus", 1, 1), ("Outro", null, 3)), 120, 4);
        Assert.Equal(2.0, schedule.CountIn.TotalSeconds, 6);
        Assert.Equal(12.0, schedule.Total.TotalSeconds, 6);
        Assert.Equal([2.0, 6.0, 8.0], schedule.Slots.Select(slot => slot.Start.TotalSeconds));
        Assert.Equal([6.0, 8.0, 14.0], schedule.Slots.Select(slot => slot.End.TotalSeconds));
    }

    [AvaloniaFact]
    public void The_same_sections_take_longer_at_a_slower_tempo()
    {
        var sections = Sections(("A", 0, 4), ("B", 1, 4));
        Assert.Equal(16.0, new PracticeSchedule(sections, 120, 4).Total.TotalSeconds, 6);
        Assert.Equal(32.0, new PracticeSchedule(sections, 60, 4).Total.TotalSeconds, 6);
        Assert.Equal(12.0, new PracticeSchedule(sections, 120, 3).Total.TotalSeconds, 6);
    }

    [AvaloniaFact]
    public void The_clock_is_monotonic_and_the_default_is_a_stopwatch()
    {
        var clock = new StopwatchPracticeClock();
        var first = clock.Now;
        var second = clock.Now;
        Assert.True(second >= first);
        Assert.True(first >= TimeSpan.Zero);
    }

    // ---------- Scheduler: start, count-in ----------

    [AvaloniaFact]
    public async Task Start_starts_the_drums_at_the_pattern_and_bpm_and_marks_time_zero_after_they_are_running()
    {
        var (session, clock, scenes, drums) = Session(Sections(("Verse", 0, 2)));
        clock.At(50); // an arbitrary clock origin: only differences count
        await session.StartAsync();
        Assert.True(session.Running);
        Assert.Equal(["start 48 120"], drums.Calls);
        Assert.Empty(scenes.Recalls);
        Assert.Equal(PracticePhase.CountIn, session.Progress.Phase);
        Assert.Equal(1, session.Progress.CountInBeat);
    }

    [AvaloniaFact]
    public async Task The_count_in_shows_beats_1_to_4_for_one_bar_and_recalls_nothing()
    {
        var (session, clock, scenes, _) = Session(Sections(("Verse", 0, 2)));
        await session.StartAsync();
        var seen = new List<int>();
        foreach (double second in new[] { 0.0, 0.25, 0.5, 1.0, 1.5, 1.99 })
        {
            clock.At(second);
            await session.TickAsync();
            Assert.Equal(PracticePhase.CountIn, session.Progress.Phase);
            seen.Add(session.Progress.CountInBeat);
        }
        Assert.Equal([1, 1, 2, 3, 4, 4], seen);
        Assert.Empty(scenes.Recalls);
        Assert.Equal(-1, session.Progress.Section);
        Assert.Equal(0, session.Progress.Next);
    }

    [AvaloniaFact]
    public async Task The_count_in_has_as_many_beats_as_the_meter()
    {
        var (session, clock, _, _) = Session(Sections(("Verse", 0, 2)), bpm: 120, beats: 3);
        await session.StartAsync();
        clock.At(1.4);
        await session.TickAsync();
        Assert.Equal(3, session.Progress.CountInBeat);
        clock.At(1.5);
        await session.TickAsync();
        Assert.Equal(PracticePhase.Playing, session.Progress.Phase);
    }

    // ---------- Scheduler: scene recalls at the right fake time ----------

    [AvaloniaFact]
    public async Task Each_section_scene_is_recalled_exactly_at_its_bar_boundary()
    {
        // 120 BPM 4/4: count-in 0-2, A bars 1-2 (2-6), B bar 1 (6-8), C bars 1-2 (8-12).
        var (session, clock, scenes, _) = Session(Sections(("Verse", 0, 2), ("Chorus", 1, 1), ("Solo", 2, 2)));
        await session.StartAsync();
        async Task Tick(double second)
        {
            clock.At(second);
            await session.TickAsync();
        }

        await Tick(1.99);
        Assert.Empty(scenes.Recalls);
        await Tick(2.0);
        Assert.Equal([(2.0, 0)], scenes.Recalls);
        await Tick(3.99);
        await Tick(4.0); // bar 2 of the same section: nothing new
        await Tick(5.99);
        Assert.Single(scenes.Recalls);
        await Tick(6.0);
        Assert.Equal([(2.0, 0), (6.0, 1)], scenes.Recalls);
        await Tick(7.99);
        await Tick(8.0);
        Assert.Equal([(2.0, 0), (6.0, 1), (8.0, 2)], scenes.Recalls);
        Assert.True(session.Running);
    }

    [AvaloniaFact]
    public async Task Progress_reports_the_current_and_next_section_and_the_bar()
    {
        var (session, clock, _, _) = Session(Sections(("Verse", 0, 2), ("Chorus", 1, 1)));
        await session.StartAsync();
        clock.At(2.0);
        await session.TickAsync();
        var progress = session.Progress;
        Assert.Equal(PracticePhase.Playing, progress.Phase);
        Assert.Equal(0, progress.Section);
        Assert.Equal(1, progress.Next);
        Assert.Equal(1, progress.Bar);
        Assert.Equal(2, progress.Bars);
        Assert.Equal(0.0, progress.SectionFraction, 3);
        Assert.Equal(0.0, progress.Overall, 3);

        clock.At(4.0);
        await session.TickAsync();
        Assert.Equal(2, session.Progress.Bar);
        Assert.Equal(0.5, session.Progress.SectionFraction, 3);
        Assert.Equal(2.0 / 6.0, session.Progress.Overall, 3);

        clock.At(6.0);
        await session.TickAsync();
        Assert.Equal(1, session.Progress.Section);
        Assert.Null(session.Progress.Next); // last section, no loop
        Assert.Equal(4.0 / 6.0, session.Progress.Overall, 3);
    }

    [AvaloniaFact]
    public async Task A_late_tick_recalls_only_the_section_that_is_playing_now()
    {
        var (session, clock, scenes, _) = Session(Sections(("Verse", 0, 2), ("Chorus", 1, 1), ("Solo", 2, 2)));
        await session.StartAsync();
        clock.At(6.5); // the tick missed the start of the verse and of the chorus' bar line
        await session.TickAsync();
        Assert.Equal([(6.5, 1)], scenes.Recalls);
    }

    [AvaloniaFact]
    public async Task Consecutive_sections_on_the_same_scene_do_not_recall_it_again()
    {
        // Recalling the active scene would return the pedal to BASE, so the scheduler must not do it.
        var (session, clock, scenes, _) = Session(Sections(("Verse 1", 0, 1), ("Verse 2", 0, 1), ("Chorus", 1, 1)));
        await session.StartAsync();
        foreach (double second in new[] { 2.0, 4.0, 6.0 })
        {
            clock.At(second);
            await session.TickAsync();
        }
        Assert.Equal([(2.0, 0), (6.0, 1)], scenes.Recalls);
        Assert.Equal(1, scenes.Active);
    }

    [AvaloniaFact]
    public async Task A_scene_the_pedal_already_has_active_is_not_toggled_off_at_the_first_section()
    {
        var (session, clock, scenes, _) = Session(Sections(("Verse", 0, 1)));
        scenes.Active = 0;
        await session.StartAsync();
        clock.At(2.0);
        await session.TickAsync();
        Assert.Empty(scenes.Recalls);
        Assert.Equal(0, scenes.Active);
    }

    [AvaloniaFact]
    public async Task A_BASE_section_returns_the_pedal_to_BASE_and_does_nothing_when_it_already_is()
    {
        var (session, clock, scenes, _) = Session(Sections(("Intro", null, 1), ("Verse", 0, 1), ("Break", null, 1)));
        await session.StartAsync();
        foreach (double second in new[] { 2.0, 4.0, 6.0 })
        {
            clock.At(second);
            await session.TickAsync();
        }
        // Intro: already BASE, nothing; Verse: A; Break: A again to get back to BASE.
        Assert.Equal([(4.0, 0), (6.0, 0)], scenes.Recalls);
        Assert.Null(scenes.Active);
    }

    // ---------- Scheduler: end, stop, loop ----------

    [AvaloniaFact]
    public async Task At_the_end_without_loop_the_drums_stop_and_the_pedal_returns_to_BASE()
    {
        var (session, clock, scenes, drums) = Session(Sections(("Verse", 0, 1), ("Chorus", 1, 1)));
        int finished = 0;
        session.Finished += () => finished++;
        await session.StartAsync();
        foreach (double second in new[] { 2.0, 4.0 })
        {
            clock.At(second);
            await session.TickAsync();
        }
        Assert.True(session.Running);
        clock.At(6.0);
        await session.TickAsync();
        Assert.False(session.Running);
        Assert.Equal(1, finished);
        Assert.Equal(["start 48 120", "stop"], drums.Calls);
        Assert.Equal(PracticePhase.Idle, session.Progress.Phase);
        Assert.Null(scenes.Active);
        Assert.Equal([(2.0, 0), (4.0, 1), (6.0, 1)], scenes.Recalls); // the last one is the return to BASE
    }

    [AvaloniaFact]
    public async Task Stop_halts_the_drums_returns_to_BASE_and_ignores_later_ticks()
    {
        var (session, clock, scenes, drums) = Session(Sections(("Verse", 0, 2)));
        await session.StartAsync();
        clock.At(3.0);
        await session.TickAsync();
        Assert.Equal(0, scenes.Active);
        await session.StopAsync();
        Assert.False(session.Running);
        Assert.Equal(["start 48 120", "stop"], drums.Calls);
        Assert.Null(scenes.Active);
        int recalls = scenes.Recalls.Count;
        clock.At(10.0);
        await session.TickAsync();
        Assert.Equal(recalls, scenes.Recalls.Count);
        Assert.Equal(PracticePhase.Idle, session.Progress.Phase);
    }

    [AvaloniaFact]
    public async Task Stop_during_the_count_in_stops_the_drums_without_touching_the_scenes()
    {
        var (session, clock, scenes, drums) = Session(Sections(("Verse", 0, 2)));
        await session.StartAsync();
        clock.At(1.0);
        await session.TickAsync();
        await session.StopAsync();
        Assert.Equal(["start 48 120", "stop"], drums.Calls);
        Assert.Empty(scenes.Recalls);
    }

    [AvaloniaFact]
    public async Task Stop_when_not_running_does_nothing_and_a_second_start_is_ignored()
    {
        var (session, _, scenes, drums) = Session(Sections(("Verse", 0, 2)));
        await session.StopAsync();
        Assert.Empty(drums.Calls);
        await session.StartAsync();
        await session.StartAsync();
        Assert.Equal(["start 48 120"], drums.Calls);
        await session.StopAsync();
        await session.StopAsync();
        Assert.Equal(["start 48 120", "stop"], drums.Calls);
        Assert.Empty(scenes.Recalls);
    }

    [AvaloniaFact]
    public async Task Loop_restarts_the_sections_without_a_new_count_in_and_without_stopping_the_drums()
    {
        var (session, clock, scenes, drums) = Session(Sections(("Verse", 0, 2), ("Chorus", 1, 1)), loop: true);
        await session.StartAsync();
        foreach (double second in new[] { 2.0, 6.0, 8.0, 12.0 })
        {
            clock.At(second);
            await session.TickAsync();
            Assert.True(session.Running);
        }
        Assert.Equal(0, session.Progress.Next); // the last section is followed by the first one when looping
        clock.At(14.0);
        await session.TickAsync();
        // Pass 1: A at 2, B at 6. The pass ends at 8: back to A, B at 12, A again at 14.
        Assert.Equal([(2.0, 0), (6.0, 1), (8.0, 0), (12.0, 1), (14.0, 0)], scenes.Recalls);
        Assert.Equal(["start 48 120"], drums.Calls);
        Assert.Equal(PracticePhase.Playing, session.Progress.Phase);
        Assert.Equal(2, session.Progress.Cycle);
    }

    [AvaloniaFact]
    public async Task Turning_loop_off_during_a_run_ends_it_at_the_end_of_the_current_pass_and_turning_it_on_extends_it()
    {
        var (session, clock, _, drums) = Session(Sections(("Verse", 0, 2)), loop: true);
        await session.StartAsync();
        clock.At(5.0);
        await session.TickAsync();
        session.Loop = false;
        clock.At(6.0);
        await session.TickAsync();
        Assert.False(session.Running);
        Assert.Equal(["start 48 120", "stop"], drums.Calls);

        var (again, clock2, _, drums2) = Session(Sections(("Verse", 0, 2)));
        await again.StartAsync();
        clock2.At(5.0);
        await again.TickAsync();
        again.Loop = true;
        clock2.At(6.0);
        await again.TickAsync();
        Assert.True(again.Running);
        Assert.Equal(["start 48 120"], drums2.Calls);
    }

    // ---------- Scheduler: drums seam, failures ----------

    [AvaloniaFact]
    public async Task Without_a_drum_pattern_or_a_drum_port_the_drums_are_never_touched()
    {
        var noPattern = Session(Sections(("Verse", 0, 1)), pattern: null);
        await noPattern.Session.StartAsync();
        noPattern.Clock.At(2.0);
        await noPattern.Session.TickAsync();
        Assert.Single(noPattern.Scenes.Recalls, (2.0, 0));
        await noPattern.Session.StopAsync();
        Assert.Empty(noPattern.Drums.Calls);

        var noPort = Session(Sections(("Verse", 0, 1)), withDrums: false);
        await noPort.Session.StartAsync();
        Assert.True(noPort.Session.Running);
        await noPort.Session.StopAsync();
        Assert.Empty(noPort.Drums.Calls);
    }

    [AvaloniaFact]
    public async Task When_the_drums_fail_to_start_nothing_runs_and_nothing_is_recalled()
    {
        var (session, clock, scenes, drums) = Session(Sections(("Verse", 0, 1)));
        drums.FailStart = new IOException("Selecciona Custom e instala el firmware Drum Live.");
        var error = await Assert.ThrowsAsync<IOException>(session.StartAsync);
        Assert.Contains("Drum Live", error.Message);
        Assert.False(session.Running);
        clock.At(5.0);
        await session.TickAsync();
        Assert.Empty(scenes.Recalls);
        Assert.Equal(PracticePhase.Idle, session.Progress.Phase);
    }

    [AvaloniaFact]
    public async Task A_failing_recall_stops_the_drums_and_the_run_before_the_error_surfaces()
    {
        var (session, clock, scenes, drums) = Session(Sections(("Verse", 0, 1)));
        await session.StartAsync();
        scenes.Fail = new InvalidOperationException("sin conexión");
        clock.At(2.0);
        await Assert.ThrowsAsync<InvalidOperationException>(session.TickAsync);
        Assert.False(session.Running);
        Assert.Equal(["start 48 120", "stop"], drums.Calls);
    }

    [AvaloniaFact]
    public async Task A_drums_stop_that_fails_still_returns_the_pedal_to_BASE_and_reports_the_error()
    {
        var clock = new FakeClock();
        var scenes = new FakeScenes(clock);
        var drums = new ThrowingStopDrums();
        var session = new PracticeSession(Sections(("Verse", 0, 2)), 120, 4, 48, clock, scenes, drums);
        await session.StartAsync();
        clock.At(2.0);
        await session.TickAsync();
        Assert.Equal(0, scenes.Active);
        await Assert.ThrowsAsync<IOException>(session.StopAsync);
        Assert.False(session.Running);
        Assert.Null(scenes.Active);
    }

    sealed class ThrowingStopDrums : IPracticeDrums
    {
        public Task StartAsync(int pattern, int bpm) => Task.CompletedTask;
        public Task StopAsync() => throw new IOException("no se pudo parar");
    }

    // ---------- Live view panel (headless) ----------

    static readonly LiveSceneNote[] Notes =
    [
        new("A", "Dry rhythm: MOD off, DLY Mix 8."), new("B", "Lead line: DST on, DLY Mix 25."),
        new("C", "Big chorus: MOD Depth 65."), new("D", "Solo boost: VOL +10."),
    ];

    sealed class PracticeHost : ILiveHost
    {
        public LiveState State { get; set; } = new("Chocolate", "The 1975 · Chocolate · 100 BPM", Notes, LiveLink.Ready, null, 4, PracticeSong.FromSpec(Spec(Chocolate)));
        public FakeDrums? Drums { get; set; } = new();
        public List<int> Recalls { get; } = [];
        public IPracticeDrums? PracticeDrums => Drums;
        public Task RecallAsync(int scene)
        {
            Recalls.Add(scene);
            State = State with { Active = State.Active == scene ? null : scene };
            return Task.CompletedTask;
        }
    }

    static EditorWindow Open(string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static LiveStageView Show(ILiveHost host, EditorWindow window, FakeClock? clock = null)
    {
        var view = new LiveStageView(host);
        if (clock is not null) view.PracticeClock = clock;
        window.AreaFactoryForTest = key => key == LiveStageView.WindowKey ? view : null;
        Assert.True(window.NavigateAsync(LiveStageView.WindowKey).GetAwaiter().GetResult());
        window.UpdateLayout();
        return view;
    }

    static T Named<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static string? TextOf(Visual root, string name) => Named<TextBlock>(root, name).Text;

    static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    static IEnumerable<string?> Texts(Visual root) => root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text);

    static void Press(Window window, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = window });

    [AvaloniaFact]
    public void The_panel_is_hidden_without_a_song_spec_and_shown_with_one()
    {
        var window = Open();
        var without = Show(new PracticeHost { State = new("Local", null, [], LiveLink.Ready, null, 4) }, window);
        Assert.False(Named<Control>(without, "LivePractice").IsVisible);
        window.Close();

        window = Open();
        var with = Show(new PracticeHost(), window);
        Assert.True(Named<Control>(with, "LivePractice").IsVisible);
        Assert.Contains("Práctica", Texts(with));
        window.Close();
    }

    [AvaloniaFact]
    public void The_panel_lists_the_derived_sections_with_their_label_scene_and_bars()
    {
        var window = Open();
        var view = Show(new PracticeHost(), window);
        Assert.Equal("100 BPM · 4/4 · Batería: patrón 48 «Pop 1»", TextOf(view, "LivePracticeInfo"));
        Assert.Equal(4, view.PracticeSections.Count);
        Assert.Equal("Dry rhythm", Named<TextBox>(view, "LivePracticeLabel0").Text);
        Assert.Equal("A", TextOf(view, "LivePracticeSceneText0"));
        Assert.Equal("8", TextOf(view, "LivePracticeBars0"));
        Assert.Equal("D", TextOf(view, "LivePracticeSceneText3"));
        window.Close();
    }

    [AvaloniaFact]
    public void Bars_scene_and_label_are_editable_and_the_timeline_follows()
    {
        var window = Open();
        var view = Show(new PracticeHost(), window);
        Click(Named<Button>(view, "LivePracticeBarsMore0"));
        Click(Named<Button>(view, "LivePracticeBarsMore0"));
        Assert.Equal("10", TextOf(view, "LivePracticeBars0"));
        for (int i = 0; i < 20; i++) Click(Named<Button>(view, "LivePracticeBarsLess1"));
        Assert.Equal("1", TextOf(view, "LivePracticeBars1")); // never below one bar

        Click(Named<Button>(view, "LivePracticeScene0")); // A -> B
        Assert.Equal("B", TextOf(view, "LivePracticeSceneText0"));
        for (int i = 0; i < 4; i++) Click(Named<Button>(view, "LivePracticeScene3")); // D -> BASE -> A -> B -> C (4 scenes)
        Assert.Equal("C", TextOf(view, "LivePracticeSceneText3"));
        Named<TextBox>(view, "LivePracticeLabel2").Text = "Estribillo";

        Assert.Equal([10, 1, 8, 8], view.PracticeSections.Select(s => s.Bars));
        Assert.Equal<int?>([1, 1, 2, 2], view.PracticeSections.Select(s => s.Scene));
        Assert.Equal("Estribillo", view.PracticeSections[2].Label);
        window.Close();
    }

    [AvaloniaFact]
    public void The_scene_cycle_goes_through_BASE_and_only_the_scenes_the_pedal_has()
    {
        var window = Open();
        var view = Show(new PracticeHost { State = new PracticeHost().State with { SceneCount = 8 } }, window);
        Click(Named<Button>(view, "LivePracticeScene3")); // D -> E on a pedal with eight scenes
        Assert.Equal("E", TextOf(view, "LivePracticeSceneText3"));
        for (int i = 0; i < 4; i++) Click(Named<Button>(view, "LivePracticeScene3"));
        Assert.Equal("BASE", TextOf(view, "LivePracticeSceneText3")); // E F G H, then BASE
        window.Close();
    }

    [AvaloniaFact]
    public void Sections_can_be_added_and_removed_but_not_below_one()
    {
        var window = Open();
        var view = Show(new PracticeHost(), window);
        Click(Named<Button>(view, "LivePracticeAdd"));
        Assert.Equal(5, view.PracticeSections.Count);
        Assert.Equal("Sección 5", view.PracticeSections[4].Label);
        Assert.Equal(PracticePlan.DefaultBars, view.PracticeSections[4].Bars);
        Click(Named<Button>(view, "LivePracticeRemove1"));
        Assert.Equal(["Dry rhythm", "Big chorus", "Solo/level boost", "Sección 5"], view.PracticeSections.Select(s => s.Label));
        for (int i = 0; i < 6; i++) Click(Named<Button>(view, "LivePracticeRemove0"));
        Assert.Single(view.PracticeSections); // the last section stays
        Assert.False(Named<Button>(view, "LivePracticeRemove0").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Empezar_starts_the_drums_at_the_song_pattern_and_bpm_and_counts_in_first()
    {
        var window = Open();
        var clock = new FakeClock();
        var host = new PracticeHost();
        var view = Show(host, window, clock);
        Click(Named<Button>(view, "LivePracticeStart"));
        await Task.Yield();
        await Task.Yield();
        Assert.Equal(["start 48 100"], host.Drums!.Calls);
        Assert.True(view.PracticeRunning);
        Assert.Equal("1", TextOf(view, "LivePracticeCountIn"));
        Assert.True(Named<Control>(view, "LivePracticeCountIn").IsVisible);
        Assert.False(Named<Button>(view, "LivePracticeStart").IsEnabled);
        Assert.True(Named<Button>(view, "LivePracticeStop").IsEnabled);

        // 100 BPM: a beat is 0.6 s, the count-in bar 2.4 s.
        foreach (var (second, beat) in new[] { (0.7, "2"), (1.3, "3"), (1.9, "4") })
        {
            clock.At(second);
            await view.PracticeTickAsync();
            Assert.Equal(beat, TextOf(view, "LivePracticeCountIn"));
        }
        Assert.Empty(host.Recalls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task After_the_count_in_each_section_recalls_through_the_live_hosts_recall_path()
    {
        var window = Open();
        var clock = new FakeClock();
        var host = new PracticeHost();
        var view = Show(host, window, clock);
        for (int i = 0; i < 6; i++) Click(Named<Button>(view, "LivePracticeBarsLess0")); // verse = 2 bars
        await view.StartPracticeAsync();

        clock.At(2.39);
        await view.PracticeTickAsync();
        Assert.Empty(host.Recalls);
        Assert.True(Named<Control>(view, "LivePracticeCountIn").IsVisible); // still the last beat of the count-in bar

        clock.At(2.4);
        await view.PracticeTickAsync();
        Assert.Equal([0], host.Recalls);
        Assert.False(Named<Control>(view, "LivePracticeCountIn").IsVisible);
        Assert.Equal("Dry rhythm", TextOf(view, "LivePracticeNow"));
        Assert.Equal("Lead line", TextOf(view, "LivePracticeNext"));
        Assert.Equal("A", TextOf(view, "LiveCurrentScene")); // the stage view itself followed the recall

        clock.At(2.4 + 2 * 2.4);
        await view.PracticeTickAsync();
        Assert.Equal([0, 1], host.Recalls);
        Assert.Equal("Lead line", TextOf(view, "LivePracticeNow"));
        Assert.Equal("Big chorus", TextOf(view, "LivePracticeNext"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_progress_bar_follows_the_song_and_the_bar_is_shown()
    {
        var window = Open();
        var clock = new FakeClock();
        var view = Show(new PracticeHost(), window, clock);
        await view.StartPracticeAsync();
        var bar = Named<ProgressBar>(view, "LivePracticeProgress");
        Assert.Equal(0, bar.Value, 3);
        // 4 sections x 8 bars at 100 BPM = 32 bars of 2.4 s after the count-in bar.
        clock.At(2.4 + 8 * 2.4);
        await view.PracticeTickAsync();
        Assert.Equal(0.25, bar.Value / bar.Maximum, 3);
        clock.At(2.4 + 8 * 2.4 + 2.4);
        await view.PracticeTickAsync();
        Assert.Equal("Compás 2 de 8", TextOf(view, "LivePracticeBar"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Parar_stops_the_drums_and_returns_to_BASE()
    {
        var window = Open();
        var clock = new FakeClock();
        var host = new PracticeHost();
        var view = Show(host, window, clock);
        await view.StartPracticeAsync();
        clock.At(3.0);
        await view.PracticeTickAsync();
        Assert.Equal(0, host.State.Active);

        Click(Named<Button>(view, "LivePracticeStop"));
        await Task.Yield();
        await Task.Yield();
        Assert.False(view.PracticeRunning);
        Assert.Equal(["start 48 100", "stop"], host.Drums!.Calls);
        Assert.Null(host.State.Active);
        Assert.True(Named<Button>(view, "LivePracticeStart").IsEnabled);
        Assert.False(Named<Button>(view, "LivePracticeStop").IsEnabled);
        Assert.Equal("", TextOf(view, "LivePracticeNow"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_loop_toggle_repeats_the_song_instead_of_finishing()
    {
        var window = Open();
        var clock = new FakeClock();
        var host = new PracticeHost();
        var view = Show(host, window, clock);
        for (int section = 0; section < 4; section++)
            for (int i = 0; i < 7; i++) Click(Named<Button>(view, $"LivePracticeBarsLess{section}")); // 1 bar each
        Named<Avalonia.Controls.Primitives.ToggleButton>(view, "LivePracticeLoop").IsChecked = true;
        await view.StartPracticeAsync();
        // Count-in 2.4 s, then 4 bars of 2.4 s: the first pass ends at 12.0 s and the song starts over.
        foreach (double second in new[] { 2.4, 4.8, 7.2, 9.6, 12.0 })
        {
            clock.At(second);
            await view.PracticeTickAsync();
        }
        Assert.True(view.PracticeRunning);
        Assert.Equal(["start 48 100"], host.Drums!.Calls);
        Assert.Equal([0, 1, 2, 3, 0], host.Recalls);

        Named<Avalonia.Controls.Primitives.ToggleButton>(view, "LivePracticeLoop").IsChecked = false;
        clock.At(21.6);
        await view.PracticeTickAsync();
        Assert.False(view.PracticeRunning);
        Assert.Equal(["start 48 100", "stop"], host.Drums.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Finishing_the_song_returns_the_view_to_idle_with_a_status()
    {
        var window = Open();
        var clock = new FakeClock();
        var host = new PracticeHost();
        var view = Show(host, window, clock);
        await view.StartPracticeAsync();
        clock.At(2.4 + 32 * 2.4);
        await view.PracticeTickAsync();
        Assert.False(view.PracticeRunning);
        Assert.Equal(["start 48 100", "stop"], host.Drums!.Calls);
        Assert.Null(host.State.Active);
        Assert.True(Named<Button>(view, "LivePracticeStart").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_timeline_cannot_be_edited_while_it_runs()
    {
        var window = Open();
        var view = Show(new PracticeHost(), window, new FakeClock());
        await view.StartPracticeAsync();
        Assert.False(Named<Button>(view, "LivePracticeBarsMore0").IsEnabled);
        Assert.False(Named<Button>(view, "LivePracticeScene0").IsEnabled);
        Assert.False(Named<TextBox>(view, "LivePracticeLabel0").IsEnabled);
        Assert.False(Named<Button>(view, "LivePracticeAdd").IsEnabled);
        Assert.False(Named<Button>(view, "LivePracticeRemove0").IsEnabled);
        await view.StopPracticeAsync();
        Assert.True(Named<Button>(view, "LivePracticeBarsMore0").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_song_without_drums_practises_with_scenes_only()
    {
        var window = Open();
        var clock = new FakeClock();
        var song = PracticeSong.FromSpec(Spec("""{ "song": "x", "bpm": 120, "scenes": { "A": { "label": "Verse: a" }, "B": { "label": "Chorus: b" } } }"""));
        var host = new PracticeHost { State = new PracticeHost().State with { Song = song } };
        var view = Show(host, window, clock);
        await view.StartPracticeAsync();
        clock.At(2.0);
        await view.PracticeTickAsync();
        Assert.Empty(host.Drums!.Calls);
        Assert.Equal([0], host.Recalls);
        Assert.Equal("120 BPM · 4/4", TextOf(view, "LivePracticeInfo"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_failing_drum_start_reports_the_error_and_leaves_the_panel_idle()
    {
        var window = Open();
        var host = new PracticeHost();
        host.Drums!.FailStart = new NotSupportedException("Selecciona Custom e instala el firmware Drum Live.");
        var view = Show(host, window, new FakeClock());
        await view.StartPracticeAsync();
        Assert.False(view.PracticeRunning);
        Assert.Empty(host.Recalls);
        Assert.True(Named<Button>(view, "LivePracticeStart").IsEnabled);
        Assert.Contains("Drum Live", TextOf(view, "AreaStatus"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Leaving_the_live_area_stops_the_practice_and_the_drums()
    {
        var window = Open();
        var host = new PracticeHost();
        var view = Show(host, window, new FakeClock());
        await view.StartPracticeAsync();
        Press(window, Key.Escape); // Escape leaves the area
        await Task.Yield();
        await Task.Yield();
        Assert.False(view.PracticeRunning);
        Assert.Equal(["start 48 100", "stop"], host.Drums!.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public void Typing_a_section_name_does_not_trigger_the_scene_shortcuts()
    {
        var window = Open();
        var host = new PracticeHost();
        var view = Show(host, window);
        var label = Named<TextBox>(view, "LivePracticeLabel0");
        label.Focus();
        Assert.False(view.HandleKey(Key.A, KeyModifiers.None));
        Assert.False(view.HandleKey(Key.Right, KeyModifiers.None));
        Assert.Empty(host.Recalls);
        Named<Button>(view, "LivePracticeStart").Focus();
        Assert.True(view.HandleKey(Key.B, KeyModifiers.None)); // anywhere else the shortcut still works
        Assert.Equal([1], host.Recalls);
        window.Close();
    }

    // ---------- Offline and hints ----------

    [AvaloniaFact]
    public void Offline_the_panel_is_disabled_with_a_hint_and_nothing_starts()
    {
        var window = Open();
        var host = new PracticeHost { State = new PracticeHost().State with { Link = LiveLink.Offline } };
        var view = Show(host, window, new FakeClock());
        Assert.True(Named<Control>(view, "LivePractice").IsVisible);
        Assert.False(Named<Button>(view, "LivePracticeStart").IsEnabled);
        Assert.False(Named<Button>(view, "LivePracticeStop").IsEnabled);
        Assert.Equal("Conecta la GP-200 con firmware Custom y activa las escenas para practicar la canción.", TextOf(view, "LivePracticeHint"));
        Assert.True(Named<Control>(view, "LivePracticeHint").IsVisible);
        view.StartPracticeAsync().GetAwaiter().GetResult();
        Assert.False(view.PracticeRunning);
        Assert.Empty(host.Drums!.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public void With_scenes_off_the_panel_is_disabled_and_asks_to_turn_them_on()
    {
        var window = Open();
        var host = new PracticeHost { State = new PracticeHost().State with { Link = LiveLink.ScenesOff } };
        var view = Show(host, window);
        Assert.False(Named<Button>(view, "LivePracticeStart").IsEnabled);
        Assert.Equal("Las escenas están desactivadas. Actívalas en el editor (Activar escenas).", TextOf(view, "LivePracticeHint"));
        window.Close();
    }

    [AvaloniaFact]
    public void A_song_without_tempo_or_without_sections_cannot_start_and_says_why()
    {
        var window = Open();
        var noTempo = PracticeSong.FromSpec(Spec("""{ "song": "x", "scenes": { "A": { "label": "Verse: a" } } }"""));
        var view = Show(new PracticeHost { State = new PracticeHost().State with { Song = noTempo } }, window);
        Assert.False(Named<Button>(view, "LivePracticeStart").IsEnabled);
        Assert.Equal("La canción no tiene tempo (BPM): no se puede practicar.", TextOf(view, "LivePracticeHint"));
        window.Close();

        window = Open();
        var empty = PracticeSong.FromSpec(Spec("""{ "song": "x", "bpm": 100 }"""));
        view = Show(new PracticeHost { State = new PracticeHost().State with { Song = empty } }, window);
        Assert.False(Named<Button>(view, "LivePracticeStart").IsEnabled);
        Click(Named<Button>(view, "LivePracticeAdd")); // the user defines the timeline by hand
        Assert.True(Named<Button>(view, "LivePracticeStart").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void When_ready_the_hint_is_hidden()
    {
        var window = Open();
        var view = Show(new PracticeHost(), window);
        Assert.True(Named<Button>(view, "LivePracticeStart").IsEnabled);
        Assert.False(Named<Control>(view, "LivePracticeHint").IsVisible);
        window.Close();
    }

    // ---------- Languages ----------

    [AvaloniaFact]
    public async Task The_panel_texts_are_translated_to_english()
    {
        var window = Open("en");
        var clock = new FakeClock();
        var host = new PracticeHost();
        var view = Show(host, window, clock);
        Assert.Contains("Practice", Texts(view));
        Assert.Contains("Loop", Texts(view));
        Assert.Equal("100 BPM · 4/4 · Drums: pattern 48 «Pop 1»", TextOf(view, "LivePracticeInfo"));
        Assert.Contains("Start", Texts(view));
        Assert.Contains("Stop", Texts(view));
        Assert.Contains("Add section", Texts(view));
        Click(Named<Button>(view, "LivePracticeAdd"));
        Assert.Equal("Section 5", view.PracticeSections[4].Label);

        await view.StartPracticeAsync();
        clock.At(2.4 + 2.4);
        await view.PracticeTickAsync();
        Assert.Equal("Bar 2 of 8", TextOf(view, "LivePracticeBar"));
        await view.StopPracticeAsync();
        window.Close();

        window = Open("en");
        host = new PracticeHost { State = new PracticeHost().State with { Link = LiveLink.Offline } };
        view = Show(host, window);
        Assert.Equal("Connect the GP-200 with Custom firmware and turn scenes on to practise the song.", TextOf(view, "LivePracticeHint"));
        window.Close();
    }

    [AvaloniaFact]
    public void The_default_practice_clock_is_the_stopwatch_clock()
    {
        var window = Open();
        var view = Show(new PracticeHost(), window);
        Assert.IsType<StopwatchPracticeClock>(view.PracticeClock);
        window.Close();
    }

    // ---------- Through the editor: spec lookup and production seams, no MIDI ----------

    static string ChocolatePreset()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "presets", "the-1975", "01-Chocolate.prst");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("presets/the-1975/01-Chocolate.prst");
    }

    [AvaloniaFact]
    public async Task The_editor_finds_the_song_spec_of_the_open_preset_and_offers_practice_offline_disabled()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([ChocolatePreset()], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        Assert.Null(window.BuildLiveState().Song); // the spec is looked up once, off the UI thread: not there yet
        await window.PracticeLookupIdle();
        var state = window.BuildLiveState();
        Assert.NotNull(state.Song);
        Assert.Equal(100, state.Song!.Bpm);
        Assert.Equal(48, state.Song.Drums!.Pattern);
        Assert.Equal(4, state.Song.Sections.Count);
        Assert.Equal(LiveLink.Offline, state.Link);

        Assert.True(await window.NavigateAsync(LiveStageView.WindowKey));
        window.UpdateLayout();
        var view = Assert.IsType<LiveStageView>(window.ActiveArea);
        Assert.True(Named<Control>(view, "LivePractice").IsVisible);
        Assert.False(Named<Button>(view, "LivePracticeStart").IsEnabled);
        await view.StartPracticeAsync(); // offline: refused, no MIDI
        Assert.False(view.PracticeRunning);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_preset_without_a_spec_has_no_practice_song()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.AddImportedBytes(window.ExportCurrentBytes(), "local.prst");
        window.RenderDocumentForTests();
        Assert.Null(window.BuildLiveState().Song);
        await window.PracticeLookupIdle();
        Assert.Null(window.BuildLiveState().Song);
        window.Close();
    }
}
