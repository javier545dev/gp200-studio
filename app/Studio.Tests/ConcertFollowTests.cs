using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/concert-mode.md T5 / S6 (option A, "el show sigue al pedal"): the Live concert show follows the slot and the scene the app already
/// observes. The decision is a pure model question (<see cref="ConcertShow.Follow"/>); the view only applies it and repaints, so a fake host records
/// every pedal call and must stay empty: a follow never sends a slot or a scene. Nothing here opens MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class ConcertFollowTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    static ConcertShow Sample() => new("The 1975 example set",
    [
        new ConcertShowSong(36, "10-A", "The Sound", "02 The Sound", 120, "", [new("Verse", "A"), new("Chorus", "B")]),
        new ConcertShowSong(37, "10-B", "Chocolate", "75 Chocolate", 100, "", [new("Intro", "BASE"), new("Verse", "A"), new("Chorus", "C")]),
        new ConcertShowSong(38, "10-C", "Robbers", "03 Robbers", null, "", [new("Intro", "BASE"), new("Chorus", "B")]),
    ]);

    /// <summary>The same song twice (slot 36 at 0 and 2) and a song whose scenes repeat (A, B, A, B).</summary>
    static ConcertShow Repeating() => new("Repeats",
    [
        new ConcertShowSong(36, "10-A", "Opener", "", null, "", [new("One", "A")]),
        new ConcertShowSong(37, "10-B", "Middle", "", null, "", [new("V1", "A"), new("C1", "B"), new("V2", "A"), new("C2", "B")]),
        new ConcertShowSong(36, "10-A", "Opener again", "", null, "", [new("One", "A")]),
    ]);

    // ---------- Model: Follow (pure, no pedal, no sends) ----------

    [Fact]
    public void A_slot_equal_to_another_song_moves_to_that_song_at_its_start()
    {
        var show = Sample();
        var result = show.Follow(show.Start(0), 37, "BASE");
        Assert.Equal(show.Start(1), result.Move);
        Assert.Null(result.Hint);
        Assert.Equal(show.Start(0), show.Follow(show.Start(2), 36, null).Move); // the scene is unknown: the slot alone decides
        Assert.Equal(new ShowPosition(0, -1), show.Follow(show.Start(1), 36, "BASE").Move); // a song that starts before its first scene
    }

    [Fact]
    public void A_repeated_song_moves_to_the_next_matching_one_after_the_current_and_wraps()
    {
        var show = Repeating();
        Assert.Equal(show.Start(2), show.Follow(show.Start(1), 36, "BASE").Move); // after the middle one: the second opener
        Assert.Null(show.Follow(show.Start(2), 36, "BASE").Move);                  // the current song already matches: no move
        Assert.Equal(show.Start(1), show.Follow(show.Start(2), 37, "BASE").Move);  // nothing after it matches: the search wraps around
        Assert.Equal(show.Start(0), Sample().Follow(Sample().Start(2), 36, "BASE").Move); // and a distant song is found from the end
    }

    [Fact]
    public void A_pedal_already_on_the_current_song_and_scene_is_no_move_and_no_hint()
    {
        var show = Repeating();
        var current = new ShowPosition(0, 0);
        var result = show.Follow(current, 36, "A");
        Assert.Null(result.Move);
        Assert.Null(result.Hint);
        var sample = Sample();
        Assert.Null(sample.Follow(sample.Start(1), 37, "BASE").Move); // BASE is the first section (Intro)
        Assert.Null(sample.Follow(new ShowPosition(0, -1), 36, "BASE").Move); // before the first scene is BASE too
        Assert.Null(sample.Follow(sample.Start(1), null, "A").Move); // no slot observed: nothing to decide
    }

    [Fact]
    public void A_scene_moves_to_the_section_of_the_current_song_forward_first_then_the_closest_before()
    {
        var sample = Sample();
        Assert.Equal(new ShowPosition(1, 2), sample.Follow(new ShowPosition(1, 0), 37, "C").Move);
        Assert.Equal(new ShowPosition(1, 1), sample.Follow(new ShowPosition(1, 2), 37, "A").Move); // none forward: the closest before
        var show = Repeating();
        Assert.Equal(new ShowPosition(1, 2), show.Follow(new ShowPosition(1, 1), 37, "A").Move);  // V1 C1 [V2] C2: forward first
        Assert.Equal(new ShowPosition(1, 2), show.Follow(new ShowPosition(1, 3), 37, "A").Move);  // none forward from C2: the closest before is V2
        Assert.Equal(new ShowPosition(1, 1), show.Follow(new ShowPosition(1, 0), 37, "B").Move);  // from V1 the next B is C1, not C2
        Assert.Null(show.Follow(new ShowPosition(1, 1), 37, "B").Move);                           // the current section already has that scene
    }

    [Fact]
    public void BASE_goes_to_the_BASE_section_or_to_before_the_first_scene()
    {
        var sample = Sample();
        Assert.Equal(new ShowPosition(0, -1), sample.Follow(new ShowPosition(0, 1), 36, "BASE").Move); // song 0 starts on a scene: BASE is before it
        Assert.Equal(new ShowPosition(1, 0), sample.Follow(new ShowPosition(1, 2), 37, "BASE").Move);   // song 1 has a BASE section
        Assert.Equal(new ShowPosition(2, 0), sample.Follow(new ShowPosition(2, 1), 38, "BASE").Move);
    }

    [Fact]
    public void A_scene_the_song_does_not_have_stays_and_asks_for_a_hint_with_the_documented_text()
    {
        var sample = Sample();
        var result = sample.Follow(new ShowPosition(2, 0), 38, "H");
        Assert.Null(result.Move);
        Assert.Equal(ConcertFollowHintKind.SceneNotInSong, result.Hint!.Kind);
        MacText.SetLanguage("es", persist: false);
        Assert.Equal("La escena H no está en el orden de secciones de esta canción", result.Hint.Text());
        MacText.SetLanguage("en", persist: false);
        Assert.Equal("Scene H is not in this song's section order", result.Hint.Text());
    }

    [Fact]
    public void A_slot_outside_the_concert_keeps_the_song_and_names_the_real_position()
    {
        var sample = Sample();
        var result = sample.Follow(new ShowPosition(1, 2), 46, "B"); // 12-C: the scene of another preset means nothing here
        Assert.Null(result.Move);
        Assert.Equal(ConcertFollowHintKind.SlotNotInConcert, result.Hint!.Kind);
        MacText.SetLanguage("es", persist: false);
        Assert.Equal("La GP-200 está en 12-C, que no es parte del concierto", result.Hint.Text());
        MacText.SetLanguage("en", persist: false);
        Assert.Equal("The GP-200 is on 12-C, which is not part of the concert", result.Hint.Text());
    }

    // ---------- View: the show follows, read-only ----------

    /// <summary>A pedal stand-in that logs every pedal call. "select" leaves BASE (or, when asked, the previous scene: a stale status).</summary>
    sealed class FollowHost : ILiveHost
    {
        public LiveState State { get; set; } = new("Chocolate", null, [], LiveLink.Ready, null, 8, DeviceSlot: 36);
        public List<string> Calls { get; } = [];
        public List<bool> Following { get; } = [];
        public ConcertShow Show { get; set; } = Sample();
        public bool StaleSceneOnSelect { get; set; }
        public TaskCompletionSource? SelectGate { get; set; }

        public IReadOnlyList<LiveConcertChoice> Concerts => [new("example", "example.json")];
        public ConcertShow OpenConcert(LiveConcertChoice choice) => Show;
        public void SetConcertFollowing(bool on) => Following.Add(on);
        public async Task<bool> SelectSlotAsync(int slot)
        {
            Calls.Add($"select:{slot}");
            if (SelectGate is { } gate) await gate.Task;
            State = State with { DeviceSlot = slot, Active = StaleSceneOnSelect ? State.Active : null };
            return true;
        }
        public Task RecallAsync(int scene)
        {
            Calls.Add($"recall:{scene}");
            State = State with { Active = scene };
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

    static async Task<LiveStageView> Opened(FollowHost host, EditorWindow window)
    {
        var view = new LiveStageView(host);
        window.AreaFactoryForTest = key => key == LiveStageView.WindowKey ? view : null;
        Assert.True(await window.NavigateAsync(LiveStageView.WindowKey));
        window.UpdateLayout();
        view.SetConcertMode(true);
        await view.OpenConcertAsync(host.Concerts[0]);
        window.UpdateLayout();
        return view;
    }

    static T Named<T>(Visual root, string name) where T : Control => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static string? TextOf(Visual root, string name) => Named<TextBlock>(root, name).Text;

    static bool Shown(Visual root, string name) => Named<TextBlock>(root, name).IsVisible;

    static void Observe(FollowHost host, LiveStageView view, int? slot, int? active = null, LiveLink link = LiveLink.Ready)
    {
        host.State = host.State with { DeviceSlot = slot, Active = active, Link = link };
        view.Refresh();
    }

    [AvaloniaFact]
    public async Task The_active_slot_of_another_concert_song_moves_the_show_without_sending_anything()
    {
        var window = Open();
        var host = new FollowHost();
        var view = await Opened(host, window);
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        Observe(host, view, 38);
        Assert.Equal(new ShowPosition(2, 0), view.ConcertPosition);
        Assert.Equal("Robbers", TextOf(view, "LiveConcertSong"));
        Assert.Equal("Canción 3 de 3", TextOf(view, "LiveConcertCounter"));
        Assert.Empty(host.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_active_scene_moves_the_show_to_the_section_of_the_current_song_and_BASE_goes_back()
    {
        var window = Open();
        var host = new FollowHost();
        var view = await Opened(host, window);
        Observe(host, view, 37);                           // the pedal walks to song 2 (Patch +): its Intro on BASE
        Assert.Equal(new ShowPosition(1, 0), view.ConcertPosition);
        Observe(host, view, 37, active: 2);                // scene C
        Assert.Equal(new ShowPosition(1, 2), view.ConcertPosition);
        Assert.Equal("Chorus", TextOf(view, "LiveConcertSection"));
        Assert.Equal("C", TextOf(view, "LiveConcertSectionScene"));
        Observe(host, view, 37, active: 0);                // scene A: none forward, the closest before
        Assert.Equal(new ShowPosition(1, 1), view.ConcertPosition);
        Observe(host, view, 37, active: null);             // back to BASE
        Assert.Equal(new ShowPosition(1, 0), view.ConcertPosition);
        Assert.Empty(host.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_move_the_show_sent_does_not_trigger_a_second_move_even_with_a_stale_scene()
    {
        var window = Open();
        var host = new FollowHost { State = new("Chocolate", null, [], LiveLink.Ready, 1, 8, DeviceSlot: 37) };
        var view = await Opened(host, window);           // the pedal was on 10-B with scene B when the show opened: that is not a change
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        view.Refresh();
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition); // opening never jumps to the pedal's song
        host.StaleSceneOnSelect = true;                   // the status of the old preset is still reported after a selection
        await view.ConcertJumpAsync(1);
        await view.ConcertPreviousSongAsync();            // song 1 starts on BASE: select 37 then select 36, the pedal still says "scene B"
        Assert.Equal(["select:37", "select:36"], host.Calls);
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        for (int i = 0; i < 3; i++) view.Refresh();       // a scene-B echo of the show's own move would have landed on "Chorus"
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        Observe(host, view, 36, active: null);            // the fresh status (BASE) is no move either
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        Assert.Null(host.Calls.FirstOrDefault(c => c.StartsWith("recall", StringComparison.Ordinal)));
        Observe(host, view, 36, active: 1);               // a real footswitch press later does follow
        Assert.Equal(new ShowPosition(0, 1), view.ConcertPosition);
        Assert.Equal(2, host.Calls.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_show_sections_it_recalls_do_not_come_back_as_follows()
    {
        var window = Open();
        var host = new FollowHost();
        var view = await Opened(host, window);
        await view.ConcertJumpAsync(1);
        await view.ConcertNextSectionAsync();             // Verse (scene A) recalled by the show
        Assert.Equal(["select:37", "recall:0"], host.Calls);
        for (int i = 0; i < 3; i++) view.Refresh();
        Assert.Equal(new ShowPosition(1, 1), view.ConcertPosition);
        Assert.Equal(["select:37", "recall:0"], host.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task While_the_show_moves_the_pedal_does_not_drag_it_and_its_own_target_wins()
    {
        var window = Open();
        var host = new FollowHost { SelectGate = new TaskCompletionSource() };
        var view = await Opened(host, window);
        var pending = view.ConcertNextSongAsync();        // waits for the pedal to confirm 10-B
        host.State = host.State with { DeviceSlot = 38 }; // a footswitch press meanwhile
        view.Refresh();
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        host.SelectGate.SetResult();
        await pending;
        Assert.Equal(new ShowPosition(1, 0), view.ConcertPosition);
        view.Refresh();
        Assert.Equal(new ShowPosition(1, 0), view.ConcertPosition);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_repeated_song_is_followed_to_the_next_matching_one()
    {
        var window = Open();
        var host = new FollowHost { Show = Repeating() };
        var view = await Opened(host, window);
        Observe(host, view, 37);
        Assert.Equal(1, view.ConcertPosition.Song);
        Observe(host, view, 36);
        Assert.Equal(2, view.ConcertPosition.Song); // the opener again, not the first one
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_slot_outside_the_concert_shows_a_hint_until_the_pedal_returns_and_a_missing_scene_shows_its_own()
    {
        var window = Open();
        var host = new FollowHost();
        var view = await Opened(host, window);
        Assert.False(Shown(view, "LiveConcertFollowHint"));
        Observe(host, view, 46);                           // 12-C
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        Assert.True(Shown(view, "LiveConcertFollowHint"));
        Assert.Equal("La GP-200 está en 12-C, que no es parte del concierto", TextOf(view, "LiveConcertFollowHint"));
        Observe(host, view, 36);                           // back on a concert slot
        Assert.False(Shown(view, "LiveConcertFollowHint"));
        Observe(host, view, 36, active: 5);                // scene F: song 1 has A and B only
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        Assert.Equal("La escena F no está en el orden de secciones de esta canción", TextOf(view, "LiveConcertFollowHint"));
        Observe(host, view, 36, active: 1);                // scene B exists: moves and clears
        Assert.Equal(new ShowPosition(0, 1), view.ConcertPosition);
        Assert.False(Shown(view, "LiveConcertFollowHint"));
        Assert.Empty(host.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_hints_are_translated_to_english()
    {
        var window = Open("en");
        var host = new FollowHost();
        var view = await Opened(host, window);
        Observe(host, view, 46);
        Assert.Equal("The GP-200 is on 12-C, which is not part of the concert", TextOf(view, "LiveConcertFollowHint"));
        Observe(host, view, 36, active: 5);
        Assert.Equal("Scene F is not in this song's section order", TextOf(view, "LiveConcertFollowHint"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task With_scenes_off_only_the_slot_is_followed_and_offline_nothing_moves()
    {
        var window = Open();
        var host = new FollowHost();
        var view = await Opened(host, window);
        Observe(host, view, 37, active: 2, link: LiveLink.ScenesOff); // the scene is not reliable: ignored
        Assert.Equal(new ShowPosition(1, 0), view.ConcertPosition);
        Observe(host, view, null, link: LiveLink.Offline);
        Assert.Equal(new ShowPosition(1, 0), view.ConcertPosition);
        Assert.False(Shown(view, "LiveConcertFollowHint"));
        Assert.Empty(host.Calls);
        window.Close();
    }

    // ---------- Scene status cadence while the show is open ----------

    [Fact]
    public void The_scene_status_is_polled_every_half_second_while_the_show_is_open_else_every_two_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(2), EditorWindow.SceneStatusInterval(concertFollowing: false));
        Assert.Equal(TimeSpan.FromMilliseconds(500), EditorWindow.SceneStatusInterval(concertFollowing: true));
    }

    [AvaloniaFact]
    public async Task The_view_tells_the_host_while_the_show_is_open_and_the_editor_polls_faster()
    {
        var window = Open();
        var host = new FollowHost();
        var view = await Opened(host, window);
        Assert.True(host.Following[^1]);
        view.SetConcertMode(false);
        Assert.False(host.Following[^1]);
        view.SetConcertMode(true);
        Assert.True(host.Following[^1]);
        window.Close();

        using var repo = new ConcertRepo();
        repo.WriteValid("show.json", "Show");
        var real = Open();
        real.ConcertRootForTest = repo.Root;
        Assert.Equal(TimeSpan.FromSeconds(2), real.SceneStatusPollInterval);
        Assert.True(await real.NavigateAsync(LiveStageView.WindowKey));
        real.UpdateLayout();
        var live = Assert.IsType<LiveStageView>(real.ActiveArea);
        live.SetConcertMode(true);
        real.UpdateLayout();
        Assert.Equal(TimeSpan.FromSeconds(2), real.SceneStatusPollInterval);          // no concert opened yet
        await live.OpenConcertAsync(Assert.IsType<LiveConcertChoice>(Assert.Single(Named<ComboBox>(live, "LiveConcertPicker").Items)));
        Assert.Equal(TimeSpan.FromMilliseconds(500), real.SceneStatusPollInterval);
        live.SetConcertMode(false);
        Assert.Equal(TimeSpan.FromSeconds(2), real.SceneStatusPollInterval);
        real.Close();
    }
}
