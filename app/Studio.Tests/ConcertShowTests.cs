using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/concert-mode.md T4 / S5: the "Concierto" show mode of "En vivo". The model (navigation, slot check) is pure; the view talks to the
/// pedal only through ILiveHost (select a slot, recall a scene, read the slot names), so a fake host records every pedal call: nothing here
/// opens MIDI, and the interface has no write at all.
/// </summary>
[Collection("UiLanguage")]
public sealed class ConcertShowTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    static ConcertShow Sample() => new("The 1975 example set",
    [
        new ConcertShowSong(36, "10-A", "The Sound", "02 The Sound", 120, "", [new("Verse", "A"), new("Chorus", "B")]),
        new ConcertShowSong(37, "10-B", "Chocolate", "75 Chocolate", 100, "Opener. Count in on the hi-hat.", [new("Intro", "BASE"), new("Verse", "A"), new("Chorus", "C")]),
        new ConcertShowSong(38, "10-C", "Robbers", "03 Robbers", null, "", [new("Intro", "BASE"), new("Chorus", "B")]),
    ]);

    /// <summary>The pedal's 256 slots with the names of <see cref="Sample"/> at 10-A..10-C (slot 37 can be renamed to force a mismatch).</summary>
    static IReadOnlyList<PedalSlot> PedalWith(string second = "75 Chocolate") =>
        [.. Enumerable.Range(0, 256).Select(slot => slot switch
        {
            36 => new PedalSlot(36, "02 The Sound", false),
            37 => new PedalSlot(37, second, false),
            38 => new PedalSlot(38, "03 Robbers", false),
            _ => new PedalSlot(slot, "", true),
        })];

    /// <summary>A pedal stand-in that logs every pedal call; "select" moves the pedal to BASE of that slot, "recall" toggles like the scene bar.</summary>
    sealed class ShowHost : ILiveHost
    {
        public LiveState State { get; set; } = new("Chocolate", null, [], LiveLink.Ready, null, 8, DeviceSlot: 36);
        public List<string> Calls { get; } = [];
        public LiveConcertChoice[] Choices { get; set; } = [new("example", "example.json")];
        public ConcertShow Show { get; set; } = Sample();
        public IReadOnlyList<PedalSlot>? Slots { get; set; } = PedalWith();
        public bool SelectWorks { get; set; } = true;

        public IReadOnlyList<LiveConcertChoice> Concerts => Choices;
        public ConcertShow OpenConcert(LiveConcertChoice choice) => Show;
        public Task<bool> SelectSlotAsync(int slot)
        {
            Calls.Add($"select:{slot}");
            if (!SelectWorks) return Task.FromResult(false);
            State = State with { DeviceSlot = slot, Active = null };
            return Task.FromResult(true);
        }
        public Task RecallAsync(int scene)
        {
            Calls.Add($"recall:{scene}");
            State = State with { Active = State.Active == scene ? null : scene };
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<PedalSlot>?> ReadPedalSlotsAsync()
        {
            Calls.Add("read-slots");
            return Task.FromResult(Slots);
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

    static LiveStageView Show(ILiveHost host, EditorWindow window)
    {
        var view = new LiveStageView(host);
        window.AreaFactoryForTest = key => key == LiveStageView.WindowKey ? view : null;
        Assert.True(window.NavigateAsync(LiveStageView.WindowKey).GetAwaiter().GetResult());
        window.UpdateLayout();
        return view;
    }

    static async Task<LiveStageView> Opened(ShowHost host, EditorWindow window)
    {
        var view = Show(host, window);
        view.SetConcertMode(true);
        await view.OpenConcertAsync(host.Choices[0]);
        window.UpdateLayout();
        return view;
    }

    static T Named<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static string? TextOf(Visual root, string name) => Named<TextBlock>(root, name).Text;

    static List<string> Warnings(Visual root) =>
        [.. root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "LiveConcertWarning").Select(t => t.Text ?? "")];

    static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    static void Press(Window window, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = window });

    // ---------- Model: navigation and bounds ----------

    [Fact]
    public void A_song_starts_on_its_first_section_when_that_is_BASE_else_before_it()
    {
        var show = Sample();
        Assert.Equal(new ShowPosition(0, -1), show.Start(0)); // Verse is scene A: the pedal selects the preset on BASE, so the show starts before it
        Assert.Equal(new ShowPosition(1, 0), show.Start(1));  // Intro is BASE
        Assert.Equal("BASE", show.SceneAt(new ShowPosition(0, -1)));
        Assert.Equal("B", show.SceneAt(new ShowPosition(0, 1)));
    }

    [Theory]
    [InlineData(0, -1, 0, 0)]   // before Verse -> Verse
    [InlineData(0, 0, 0, 1)]
    [InlineData(0, 1, -1, -1)]  // last section: no further section (never crosses into the next song by itself)
    [InlineData(1, 0, 1, 1)]
    [InlineData(1, 2, -1, -1)]
    public void Next_section_stays_inside_the_song_and_stops_at_its_last_section(int song, int section, int expectedSong, int expectedSection)
    {
        var next = Sample().NextSection(new ShowPosition(song, section));
        if (expectedSong < 0) Assert.Null(next);
        else Assert.Equal(new ShowPosition(expectedSong, expectedSection), next);
    }

    [Theory]
    [InlineData(0, 1, 0, 0)]
    [InlineData(0, 0, 0, -1)]   // back to "before the first section" = BASE
    [InlineData(0, -1, -1, -1)]
    [InlineData(1, 1, 1, 0)]
    [InlineData(1, 0, -1, -1)]  // Intro is BASE: nothing before it
    public void Previous_section_stops_at_the_start_of_the_song(int song, int section, int expectedSong, int expectedSection)
    {
        var previous = Sample().PreviousSection(new ShowPosition(song, section));
        if (expectedSong < 0) Assert.Null(previous);
        else Assert.Equal(new ShowPosition(expectedSong, expectedSection), previous);
    }

    [Fact]
    public void Songs_step_and_jump_inside_the_concert_only()
    {
        var show = Sample();
        Assert.Equal(show.Start(1), show.NextSong(new ShowPosition(0, 1)));
        Assert.Null(show.NextSong(new ShowPosition(2, 0)));
        Assert.Equal(show.Start(0), show.PreviousSong(new ShowPosition(1, 2)));
        Assert.Null(show.PreviousSong(new ShowPosition(0, 0)));
        Assert.Equal(show.Start(2), show.JumpTo(2));
        Assert.Null(show.JumpTo(3));
        Assert.Null(show.JumpTo(-1));
    }

    // ---------- Model: slot check ----------

    [Fact]
    public void A_slot_that_does_not_hold_the_song_is_a_mismatch_with_the_documented_text()
    {
        MacText.SetLanguage("es", persist: false);
        var found = ConcertSlotCheck.Mismatches(Sample(), PedalWith("Something else"));
        var one = Assert.Single(found);
        Assert.Equal(1, one.Song);
        Assert.Equal("10-B", one.Position);
        Assert.Equal("Something else", one.Found);
        Assert.Equal("10-B no tiene 75 Chocolate: ¿cargar el concierto?", one.Text());
    }

    [Fact]
    public void The_slot_check_ignores_case_and_outer_spaces_and_counts_an_empty_slot_as_a_mismatch()
    {
        MacText.SetLanguage("es", persist: false);
        Assert.Empty(ConcertSlotCheck.Mismatches(Sample(), PedalWith("  75 CHOCOLATE ")));
        var slots = PedalWith().Select(s => s.Slot == 38 ? new PedalSlot(38, "", true) : s).ToList();
        var one = Assert.Single(ConcertSlotCheck.Mismatches(Sample(), slots));
        Assert.Equal("10-C no tiene 03 Robbers: ¿cargar el concierto?", one.Text());
        Assert.Null(one.Found);
    }

    // ---------- Loader and locator (files) ----------

    static string Repo()
    {
        string root = Path.Combine(Path.GetTempPath(), "concert-show-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "presets", "songs"));
        Directory.CreateDirectory(Path.Combine(root, "presets", "concerts"));
        File.WriteAllText(Path.Combine(root, "presets", "songs", "the-1975.json"), """
            { "author": "t", "songs": [
              { "file": "01-Chocolate", "name": "75 Chocolate", "song": "Chocolate", "bpm": 100, "scenes": { "A": { "label": "Verse: dry" }, "B": { "label": "Lead" } } },
              { "file": "02-The-Sound", "name": "The Sound", "song": "The Sound", "scenes": { "A": { "label": "Verse" } } }
            ] }
            """);
        File.WriteAllText(Path.Combine(root, "presets", "concerts", "show.json"), """
            { "name": "Show", "firstSlot": "10-A", "songs": [
              { "songsFile": "presets/songs/the-1975.json", "song": "01-Chocolate", "notes": "Opener" },
              { "songsFile": "presets/songs/the-1975.json", "song": "02-The-Sound", "slot": "11-B", "sections": [ { "label": "Intro", "scene": "BASE" } ] }
            ] }
            """);
        File.WriteAllText(Path.Combine(root, "presets", "concerts", "README.md"), "docs");
        return root;
    }

    [Fact]
    public void The_loader_resolves_slots_titles_patch_names_bpm_notes_and_sections()
    {
        string root = Repo();
        try
        {
            var show = ConcertShowLoader.Load(Path.Combine(root, "presets", "concerts", "show.json"), root);
            Assert.Equal("Show", show.Name);
            var first = show.Songs[0];
            Assert.Equal((36, "10-A", "Chocolate", "75 Chocolate", 100, "Opener"), (first.Slot, first.Position, first.Title, first.PatchName, first.Bpm, first.Notes));
            Assert.Equal([new ConcertShowSection("Verse: dry", "A"), new ConcertShowSection("Lead", "B")], first.Sections); // the song's own scenes when none are given
            var second = show.Songs[1];
            Assert.Equal((41, "11-B", "The Sound", "The Sound"), (second.Slot, second.Position, second.Title, second.PatchName));
            Assert.Null(second.Bpm);
            Assert.Equal([new ConcertShowSection("Intro", "BASE")], second.Sections);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void The_locator_finds_the_repository_and_lists_concerts_without_the_readme()
    {
        string root = Repo();
        try
        {
            string deep = Path.Combine(root, "app", "bin");
            Directory.CreateDirectory(deep);
            Assert.Equal(root, ConcertShowLocator.RepoRoot(deep));
            var choices = ConcertShowLocator.Choices(root);
            var one = Assert.Single(choices);
            Assert.Equal("show", one.Name);
            Assert.Equal(Path.Combine(root, "presets", "concerts", "show.json"), one.Path);
            Assert.Null(ConcertShowLocator.RepoRoot(Path.GetTempPath() + "no-such-folder-" + Guid.NewGuid().ToString("N")));
            Assert.Empty(ConcertShowLocator.Choices(Path.Combine(root, "nowhere")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    // ---------- View: show ----------

    [AvaloniaFact]
    public async Task Opening_a_concert_shows_the_current_song_slot_bpm_counter_sections_and_the_next_song()
    {
        var window = Open();
        var host = new ShowHost();
        var view = await Opened(host, window);
        Assert.Equal("The Sound", TextOf(view, "LiveConcertSong"));
        Assert.Equal("10-A · 120 BPM", TextOf(view, "LiveConcertSlot"));
        Assert.Equal("Canción 1 de 3", TextOf(view, "LiveConcertCounter"));
        Assert.Equal("Preset guardado", TextOf(view, "LiveConcertSection"));
        Assert.Equal("BASE", TextOf(view, "LiveConcertSectionScene"));
        Assert.Equal("Verse", TextOf(view, "LiveConcertNextSection"));
        Assert.Equal("A", TextOf(view, "LiveConcertNextSectionScene"));
        Assert.Equal("Chocolate · 10-B", TextOf(view, "LiveConcertNextSong"));
        Assert.Equal("The 1975 example set", TextOf(view, "LiveConcertName"));
        Assert.Empty(host.Calls.Where(c => c.StartsWith("select") || c.StartsWith("recall"))); // opening only reads
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_song_notes_are_shown_and_a_song_without_notes_hides_them()
    {
        var window = Open();
        var host = new ShowHost();
        var view = await Opened(host, window);
        Assert.False(Named<Control>(view, "LiveConcertNotesCard").IsVisible);
        await view.ConcertNextSongAsync();
        Assert.True(Named<Control>(view, "LiveConcertNotesCard").IsVisible);
        Assert.Equal("Opener. Count in on the hi-hat.", TextOf(view, "LiveConcertNotes"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_shortcuts_are_documented_in_the_view()
    {
        var window = Open();
        var view = await Opened(new ShowHost(), window);
        string keys = TextOf(view, "LiveConcertKeys")!;
        Assert.Contains("Espacio", keys);
        Assert.Contains("→", keys);
        Assert.Contains("↓", keys);
        Assert.Contains("PageDown", keys);
        window.Close();
    }

    // ---------- View: sections ----------

    [AvaloniaFact]
    public async Task Next_section_recalls_the_scene_and_stops_at_the_end_of_the_song()
    {
        var window = Open();
        var host = new ShowHost();
        var view = await Opened(host, window);
        await view.ConcertNextSectionAsync(); // Verse = A
        Assert.Equal(["read-slots", "recall:0"], host.Calls);
        Assert.Equal("Verse", TextOf(view, "LiveConcertSection"));
        Assert.Equal("A", TextOf(view, "LiveConcertSectionScene"));
        Assert.Equal("Chorus", TextOf(view, "LiveConcertNextSection"));
        await view.ConcertNextSectionAsync(); // Chorus = B
        Assert.Equal("recall:1", host.Calls[^1]);
        Assert.Equal("Fin de la canción", TextOf(view, "LiveConcertNextSection"));
        Assert.False(Named<Button>(view, "LiveConcertNextSectionButton").IsEnabled);
        int calls = host.Calls.Count;
        await view.ConcertNextSectionAsync(); // bound: nothing more
        Assert.Equal(calls, host.Calls.Count);
        Assert.Equal(new ShowPosition(0, 1), view.ConcertPosition);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Previous_section_steps_back_and_returns_to_BASE_before_the_first_section()
    {
        var window = Open();
        var host = new ShowHost();
        var view = await Opened(host, window);
        await view.ConcertNextSectionAsync(); // A active
        await view.ConcertNextSectionAsync(); // B active
        await view.ConcertPreviousSectionAsync();
        Assert.Equal("recall:0", host.Calls[^1]);
        Assert.Equal(0, host.State.Active);
        await view.ConcertPreviousSectionAsync(); // before Verse: BASE = recalling the active scene again
        Assert.Equal("recall:0", host.Calls[^1]);
        Assert.Null(host.State.Active);
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        Assert.False(Named<Button>(view, "LiveConcertPrevSection").IsEnabled);
        int calls = host.Calls.Count;
        await view.ConcertPreviousSectionAsync();
        Assert.Equal(calls, host.Calls.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_section_change_selects_the_song_slot_first_when_the_pedal_is_on_another_preset()
    {
        var window = Open();
        var host = new ShowHost { State = new("Chocolate", null, [], LiveLink.Ready, null, 8, DeviceSlot: 99) };
        var view = await Opened(host, window);
        await view.ConcertNextSectionAsync();
        Assert.Equal(["read-slots", "select:36", "recall:0"], host.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_scene_the_pedal_does_not_have_is_refused_and_the_show_does_not_move()
    {
        var window = Open();
        var host = new ShowHost
        {
            State = new("Chocolate", null, [], LiveLink.Ready, null, 4, DeviceSlot: 36),
            Show = new("Big", [new ConcertShowSong(36, "10-A", "The Sound", "02 The Sound", 120, "", [new("Solo", "E")])]),
        };
        var view = await Opened(host, window);
        await view.ConcertNextSectionAsync();
        Assert.DoesNotContain("recall:4", host.Calls);
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        window.Close();
    }

    // ---------- View: songs ----------

    [AvaloniaFact]
    public async Task Next_song_selects_its_slot_and_starts_on_its_first_section_with_no_write()
    {
        var window = Open();
        var host = new ShowHost();
        var view = await Opened(host, window);
        await view.ConcertNextSongAsync();
        Assert.Equal(["read-slots", "select:37"], host.Calls);
        Assert.Equal("Chocolate", TextOf(view, "LiveConcertSong"));
        Assert.Equal("Canción 2 de 3", TextOf(view, "LiveConcertCounter"));
        Assert.Equal("Intro", TextOf(view, "LiveConcertSection"));
        Assert.Equal("Robbers · 10-C", TextOf(view, "LiveConcertNextSong"));
        Assert.Equal(new ShowPosition(1, 0), view.ConcertPosition);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Previous_song_and_jump_select_their_slots_and_the_ends_are_bounds()
    {
        var window = Open();
        var host = new ShowHost();
        var view = await Opened(host, window);
        await view.ConcertPreviousSongAsync(); // first song: bound
        Assert.Equal(["read-slots"], host.Calls);
        Assert.False(Named<Button>(view, "LiveConcertPrevSong").IsEnabled);
        await view.ConcertJumpAsync(2);
        Assert.Equal("select:38", host.Calls[^1]);
        Assert.Equal("Robbers", TextOf(view, "LiveConcertSong"));
        Assert.Equal("10-C", TextOf(view, "LiveConcertSlot")); // no tempo in the song: no BPM text
        Assert.Equal("—", TextOf(view, "LiveConcertNextSong"));
        Assert.False(Named<Button>(view, "LiveConcertNextSongButton").IsEnabled);
        int calls = host.Calls.Count;
        await view.ConcertNextSongAsync(); // last song: bound
        await view.ConcertJumpAsync(2);    // the same song: nothing to select
        await view.ConcertJumpAsync(7);    // outside the concert
        Assert.Equal(calls, host.Calls.Count);
        await view.ConcertPreviousSongAsync();
        Assert.Equal("select:37", host.Calls[^1]);
        Assert.Equal("Chocolate", TextOf(view, "LiveConcertSong"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_song_list_shows_every_song_and_picking_one_jumps_to_it()
    {
        var window = Open();
        var host = new ShowHost();
        var view = await Opened(host, window);
        var list = Named<ListBox>(view, "LiveConcertSongs");
        Assert.Equal(3, list.ItemCount);
        Assert.Equal(0, list.SelectedIndex);
        list.SelectedIndex = 2;
        await view.ConcertIdle();
        Assert.Equal("select:38", host.Calls[^1]);
        Assert.Equal(new ShowPosition(2, 0), view.ConcertPosition);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_selection_the_pedal_did_not_confirm_keeps_the_show_where_it_was()
    {
        var window = Open();
        var host = new ShowHost { SelectWorks = false };
        var view = await Opened(host, window);
        await view.ConcertNextSongAsync();
        Assert.Equal(["read-slots", "select:37"], host.Calls);
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        Assert.Equal("The Sound", TextOf(view, "LiveConcertSong"));
        Assert.Equal(0, Named<ListBox>(view, "LiveConcertSongs").SelectedIndex);
        window.Close();
    }

    // ---------- View: slot warnings ----------

    [AvaloniaFact]
    public async Task On_opening_each_slot_that_lacks_its_song_gets_a_warning_and_nothing_is_loaded()
    {
        var window = Open();
        var host = new ShowHost { Slots = PedalWith("Other") };
        var view = await Opened(host, window);
        Assert.Equal(["10-B no tiene 75 Chocolate: ¿cargar el concierto?"], Warnings(view));
        Assert.Equal(["read-slots"], host.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Several_mismatches_give_one_warning_each_and_checking_again_clears_them()
    {
        var window = Open();
        var host = new ShowHost { Slots = [.. PedalWith("Other").Select(s => s.Slot == 38 ? new PedalSlot(38, "", true) : s)] };
        var view = await Opened(host, window);
        Assert.Equal(["10-B no tiene 75 Chocolate: ¿cargar el concierto?", "10-C no tiene 03 Robbers: ¿cargar el concierto?"], Warnings(view));
        host.Slots = PedalWith();
        await view.ConcertCheckAsync();
        Assert.Empty(Warnings(view));
        Assert.Equal("Los presets de la GP-200 coinciden con el concierto.", TextOf(view, "LiveConcertCheckResult"));
        Assert.Equal(["read-slots", "read-slots"], host.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_read_that_cannot_run_now_says_so_instead_of_warning()
    {
        var window = Open();
        var host = new ShowHost { Slots = null };
        var view = await Opened(host, window);
        Assert.Empty(Warnings(view));
        Assert.Equal("No se pudieron leer los presets de la GP-200 ahora; vuelve a comprobar.", TextOf(view, "LiveConcertCheckResult"));
        window.Close();
    }

    // ---------- View: offline and scenes off ----------

    [AvaloniaFact]
    public async Task Offline_the_show_is_a_read_only_rehearsal_that_never_calls_the_pedal()
    {
        var window = Open();
        var host = new ShowHost { State = new("Chocolate", null, [], LiveLink.Offline, null, 4) };
        var view = await Opened(host, window);
        Assert.Contains("Sin conexión", TextOf(view, "LiveConcertHint"));
        await view.ConcertNextSectionAsync();
        await view.ConcertNextSongAsync();
        await view.ConcertNextSectionAsync();
        await view.ConcertJumpAsync(2);
        await view.ConcertCheckAsync();
        Assert.Empty(host.Calls);
        Assert.Empty(Warnings(view));
        Assert.Equal(new ShowPosition(2, 0), view.ConcertPosition);
        Assert.Equal("Robbers", TextOf(view, "LiveConcertSong"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task With_scenes_off_songs_select_but_sections_only_move_the_show()
    {
        var window = Open();
        var host = new ShowHost { State = new("Chocolate", null, [], LiveLink.ScenesOff, null, 8, DeviceSlot: 36) };
        var view = await Opened(host, window);
        await view.ConcertNextSectionAsync();
        Assert.Equal(["read-slots"], host.Calls);
        Assert.Equal(new ShowPosition(0, 0), view.ConcertPosition);
        await view.ConcertNextSongAsync();
        Assert.Equal(["read-slots", "select:37"], host.Calls);
        Assert.Contains("escenas están desactivadas", TextOf(view, "LiveConcertHint"));
        window.Close();
    }

    // ---------- Keyboard ----------

    [AvaloniaFact]
    public async Task Keys_move_sections_and_songs_and_letters_do_not_recall_scenes_in_the_show()
    {
        var window = Open();
        var host = new ShowHost();
        var view = await Opened(host, window);
        Press(window, Key.Right);
        await view.ConcertIdle();
        Assert.Equal("recall:0", host.Calls[^1]);
        Press(window, Key.Space);
        await view.ConcertIdle();
        Assert.Equal("recall:1", host.Calls[^1]);
        Press(window, Key.Left);
        await view.ConcertIdle();
        Assert.Equal(new ShowPosition(0, 0), view.ConcertPosition);
        Press(window, Key.Down);
        await view.ConcertIdle();
        Assert.Equal("select:37", host.Calls[^1]);
        Press(window, Key.N);
        await view.ConcertIdle();
        Assert.Equal("select:38", host.Calls[^1]);
        Press(window, Key.PageUp);
        await view.ConcertIdle();
        Assert.Equal("select:37", host.Calls[^1]);
        Press(window, Key.P);
        await view.ConcertIdle();
        Assert.Equal("select:36", host.Calls[^1]);
        Press(window, Key.Up);
        await view.ConcertIdle();
        int calls = host.Calls.Count;
        Press(window, Key.B);
        Press(window, Key.D3);
        Press(window, Key.D0);
        await view.ConcertIdle();
        Assert.Equal(calls, host.Calls.Count);
        window.Close();
    }

    // ---------- Modes and language ----------

    [AvaloniaFact]
    public void The_Concierto_button_swaps_the_stage_for_the_show_and_excludes_Play_View()
    {
        var window = Open();
        var view = Show(new ShowHost(), window);
        var button = Named<Button>(view, "LiveConcert");
        Assert.False(Named<Control>(view, "LiveConcertPanel").IsVisible);
        Click(button);
        window.UpdateLayout();
        Assert.True(view.ConcertOn);
        Assert.True(Named<Control>(view, "LiveConcertPanel").IsVisible);
        Assert.False(Named<Control>(view, "LiveStageRow").IsVisible);
        Assert.False(Named<Control>(view, "LiveScenes").IsVisible);
        Assert.Equal(["example"], Named<ComboBox>(view, "LiveConcertPicker").Items.Cast<LiveConcertChoice>().Select(c => c.Name));
        view.SetPlayView(true);
        Assert.False(view.ConcertOn);
        Assert.False(Named<Control>(view, "LiveConcertPanel").IsVisible);
        view.SetConcertMode(true);
        Assert.False(view.PlayViewOn);
        Click(button);
        Assert.False(view.ConcertOn);
        Assert.True(Named<Control>(view, "LiveStageRow").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_show_and_its_warning_are_translated_to_english()
    {
        var window = Open("en");
        var host = new ShowHost { Slots = PedalWith("Other") };
        var view = await Opened(host, window);
        Assert.Equal("Song 1 of 3", TextOf(view, "LiveConcertCounter"));
        Assert.Equal("Saved preset", TextOf(view, "LiveConcertSection"));
        Assert.Equal(["10-B does not hold 75 Chocolate: load the concert?"], Warnings(view));
        Assert.Equal("Next section", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(view, "LiveConcertNextSectionButton")));
        Assert.Equal("Previous song", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(view, "LiveConcertPrevSong")));
        Assert.Contains("Space", TextOf(view, "LiveConcertKeys"));
        await view.ConcertNextSectionAsync();
        await view.ConcertNextSectionAsync();
        await view.ConcertNextSectionAsync();
        Assert.Equal("End of the song", TextOf(view, "LiveConcertNextSection"));
        window.Close();
    }

    // ---------- Editor wiring (real host, no pedal) ----------

    [AvaloniaFact]
    public async Task The_editor_host_lists_and_opens_concert_files_and_never_touches_a_missing_pedal()
    {
        string root = Repo();
        try
        {
            var window = Open();
            window.ConcertRootForTest = root;
            Assert.True(await window.NavigateAsync(LiveStageView.WindowKey)); // the real view over the editor's own host
            window.UpdateLayout();
            var view = Assert.IsType<LiveStageView>(window.ActiveArea);
            view.SetConcertMode(true);
            window.UpdateLayout();
            var picker = Named<ComboBox>(view, "LiveConcertPicker");
            var choice = Assert.IsType<LiveConcertChoice>(Assert.Single(picker.Items));
            Assert.Equal("show", choice.Name);
            await view.OpenConcertAsync(choice);
            Assert.Equal("Chocolate", TextOf(view, "LiveConcertSong"));
            Assert.Equal("10-A · 100 BPM", TextOf(view, "LiveConcertSlot"));
            Assert.Contains("Sin conexión", TextOf(view, "LiveConcertHint"));
            Assert.False(await window.SelectConcertSlotAsync(36));   // no pedal: reports, selects nothing
            Assert.Null(await window.ReadConcertSlotsAsync());        // no pedal: nothing read
            window.Close();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    // ---------- Pedal presets (odd/tasks/concert-mode.md T8, S7) ----------

    static ConcertShow WithPedalEntry() => new("Mixed",
    [
        new ConcertShowSong(36, "10-A", "The Sound", "02 The Sound", 120, "", [new("Verse", "A")]),
        new ConcertShowSong(176, "45-A", "45-A", "", null, "Solo", [], Pedal: true),
    ]);

    static IReadOnlyList<PedalSlot> PedalNamed(string name) =>
        [.. PedalWith().Select(s => s.Slot == 176 ? new PedalSlot(176, name, false) : s)];

    [Fact]
    public void The_loader_gives_a_pedal_entry_its_position_as_title_and_no_patch_name_or_tempo()
    {
        string root = Repo();
        try
        {
            File.WriteAllText(Path.Combine(root, "presets", "concerts", "mixed.json"), """
                { "name": "Mixed", "songs": [
                  { "pedalSlot": "45-B", "slot": "11-A", "notes": "Pedal one", "sections": [ { "label": "Intro", "scene": "BASE" }, { "label": "Lead", "scene": "C" } ] },
                  { "pedalSlot": "12-D" , "slot": "12-D" } ] }
                """);

            var show = ConcertShowLoader.Load(Path.Combine(root, "presets", "concerts", "mixed.json"), root);

            var copied = show.Songs[0];
            Assert.Equal((40, "11-A", "11-A", "", null, "Pedal one", true), (copied.Slot, copied.Position, copied.Title, copied.PatchName, copied.Bpm, copied.Notes, copied.Pedal));
            Assert.Equal([new ConcertShowSection("Intro", "BASE"), new ConcertShowSection("Lead", "C")], copied.Sections);
            var inPlace = show.Songs[1];
            Assert.Equal((47, "12-D", true), (inPlace.Slot, inPlace.Title.Length > 0 ? inPlace.Position : "", inPlace.Pedal));
            Assert.Empty(inPlace.Sections); // none given: the show uses the preset as it is
            Assert.Empty(ConcertSlotCheck.Mismatches(show, PedalWith())); // nothing to compare a pedal entry with
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void A_pedal_entry_takes_the_name_the_pedal_has_at_its_slot_and_other_songs_and_empty_slots_are_left_alone()
    {
        var show = WithPedalEntry();

        var titled = show.WithPedalNames(PedalNamed("  Mi Preset  "));
        Assert.Equal(["The Sound", "Mi Preset"], titled.Songs.Select(s => s.Title));
        Assert.Equal("45-A", titled.Songs[1].Position);
        Assert.Same(titled, titled.WithPedalNames(PedalNamed("Mi Preset"))); // nothing to change

        Assert.Same(show, show.WithPedalNames(PedalWith())); // the slot is empty: the position stays
        Assert.Same(show, show.WithPedalNames([]));          // the read returned nothing for it
    }

    [AvaloniaFact]
    public async Task Opening_a_concert_titles_its_pedal_entries_with_the_name_read_from_the_pedal()
    {
        var window = Open();
        var host = new ShowHost { Show = WithPedalEntry(), Slots = PedalNamed("Mi Preset") };
        var view = await Opened(host, window);

        await view.ConcertNextSongAsync();
        window.UpdateLayout();

        Assert.Equal("Mi Preset", TextOf(view, "LiveConcertSong"));
        Assert.Equal("45-A", TextOf(view, "LiveConcertSlot"));
        Assert.Equal("Solo", TextOf(view, "LiveConcertNotes"));
        Assert.Empty(Warnings(view)); // no patch name: nothing to compare
        var items = Named<ListBox>(view, "LiveConcertSongs").Items.Cast<string>().ToList();
        Assert.Equal(["1. The Sound  ·  10-A", "2. Mi Preset  ·  45-A"], items);
        Assert.Empty(host.Calls.Where(c => c.StartsWith("recall"))); // reading the names sends nothing
        window.Close();
    }

    [AvaloniaFact]
    public async Task Offline_a_pedal_entry_keeps_its_position_as_title_and_nothing_is_read()
    {
        var window = Open();
        var host = new ShowHost { Show = WithPedalEntry(), Slots = PedalNamed("Mi Preset"), State = new("", null, [], LiveLink.Offline, null, 0) };
        var view = await Opened(host, window);

        await view.ConcertNextSongAsync();
        window.UpdateLayout();

        Assert.Equal("45-A", TextOf(view, "LiveConcertSong"));
        Assert.DoesNotContain("read-slots", host.Calls);
        window.Close();
    }
}
