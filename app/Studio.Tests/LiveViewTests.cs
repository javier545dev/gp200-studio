using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/roadmap-songs-live.md S3 / T3 (song-integration S4, T6): the "En vivo" rail area, a stage view with the
/// preset or song name, the current and next scene, big A-H buttons that recall through the scene bar's path, keyboard
/// shortcuts, song notes and a full-screen toggle. Nothing here opens MIDI: a fake host or the scene bar's own seam.
/// </summary>
[Collection("UiLanguage")]
public sealed class LiveViewTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    static readonly LiveSceneNote[] Notes =
    [
        new("A", "Dry rhythm: MOD off, DLY Mix 8."), new("B", "Lead line: DST on, DLY Mix 25."),
        new("D", "Solo boost: VOL +10."),
    ];

    /// <summary>A pedal stand-in: recalling a scene selects it, recalling the active one returns to BASE (like the scene bar).</summary>
    sealed class FakeHost : ILiveHost
    {
        public LiveState State { get; set; } = new("Chocolate", "The 1975 · Chocolate · 100 BPM", Notes, LiveLink.Ready, null, 4);
        public List<int> Recalls { get; } = [];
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

    static LiveStageView Show(ILiveHost host, EditorWindow window)
    {
        var view = new LiveStageView(host);
        window.AreaFactoryForTest = key => key == LiveStageView.WindowKey ? view : null;
        Assert.True(window.NavigateAsync(LiveStageView.WindowKey).GetAwaiter().GetResult());
        window.UpdateLayout();
        return view;
    }

    static T Named<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static string? TextOf(Visual root, string name) => Named<TextBlock>(root, name).Text;

    static Button SceneButton(Visual root, string letter) => Named<Button>(root, $"LiveScene{letter}");

    static Control Rail(Window window) => Named<Control>(window, "AreaRail");

    static Button RailItem(Window window) =>
        Rail(window).GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "En vivo");

    static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    static void Press(Window window, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = window });

    // ---------- Rail item ----------

    [AvaloniaFact]
    public void The_rail_has_an_En_vivo_item_after_IA_with_a_line_icon()
    {
        var window = Open();
        var item = RailItem(window);
        Assert.Equal("En vivo", Assert.Single(item.GetVisualDescendants().OfType<TextBlock>()).Text);
        var viewbox = Assert.Single(item.GetVisualDescendants().OfType<Viewbox>());
        Assert.Equal(20, viewbox.Bounds.Width, 1);
        var path = Assert.Single(item.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        Assert.Equal(1.6, path.StrokeThickness, 3);
        Assert.Null(path.Fill);
        Assert.Equal(50, item.Bounds.Height, 1);
        double Top(Control c) => c.TranslatePoint(new Point(0, 0), Rail(window))!.Value.Y;
        var ia = Rail(window).GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "IA");
        var perfil = Rail(window).GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Perfil");
        Assert.True(Top(item) > Top(ia), "En vivo follows IA");
        Assert.True(Top(perfil) - Top(item) > 40, "En vivo sits with the editing areas, apart from Perfil and Ajustes");
        window.Close();
    }

    [AvaloniaFact]
    public void The_En_vivo_label_is_translated_to_Live_in_english()
    {
        var window = Open("en");
        Assert.Equal("Live", Assert.Single(RailItem(window).GetVisualDescendants().OfType<TextBlock>()).Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Selecting_En_vivo_hosts_the_stage_view_inside_the_main_window()
    {
        var window = Open();
        Click(RailItem(window));
        await Task.Yield();
        window.UpdateLayout();
        var view = Assert.IsType<LiveStageView>(window.ActiveArea);
        Assert.False(typeof(Window).IsAssignableFrom(view.GetType()), "the live view is an area view, not a window");
        Assert.Same(window, TopLevel.GetTopLevel(view));
        var marked = Rail(window).GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("rail-bar") && b.IsVisible).ToList();
        Assert.Single(marked);
        Assert.Same(UiTheme.Text, RailItem(window).Foreground);
        window.Close();
    }

    // ---------- Layout ----------

    [AvaloniaFact]
    public void The_stage_shows_the_name_current_and_next_scene_and_eight_big_scene_buttons()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", "The 1975 · Chocolate · 100 BPM", Notes, LiveLink.Ready, 0, 8) };
        var view = Show(host, window);

        Assert.Equal("Chocolate", TextOf(view, "LivePresetName"));
        Assert.True(Named<TextBlock>(view, "LivePresetName").FontSize >= 48, "the name is large");
        Assert.Equal("The 1975 · Chocolate · 100 BPM", TextOf(view, "LiveCaption"));
        Assert.Equal("A", TextOf(view, "LiveCurrentScene"));
        Assert.Equal("Dry rhythm", TextOf(view, "LiveCurrentLabel"));
        Assert.Equal("MOD off, DLY Mix 8.", TextOf(view, "LiveCurrentDetail"));
        Assert.Equal("B", TextOf(view, "LiveNextScene"));
        Assert.Equal("Lead line", TextOf(view, "LiveNextLabel"));
        Assert.Contains("Ahora", Texts(view));
        Assert.Contains("Siguiente", Texts(view));

        foreach (char letter in "ABCDEFGH")
        {
            var button = SceneButton(view, letter.ToString());
            Assert.True(button.Bounds.Height >= 72, $"{letter} is {button.Bounds.Height} high: touch-friendly");
            Assert.True(button.Bounds.Width >= 72, $"{letter} is {button.Bounds.Width} wide");
            Assert.True(button.IsEnabled, letter.ToString());
        }
        Assert.Equal("BASE", SceneBase(view).Content is TextBlock t ? t.Text : null);
        Assert.Same(UiTheme.Accent, SceneButton(view, "A").Background); // the active scene is amber
        Assert.NotSame(UiTheme.Accent, SceneButton(view, "B").Background);
        Assert.True(Named<Button>(view, "LiveFullScreen").IsVisible);
        window.Close();
    }

    static Button SceneBase(Visual root) => Named<Button>(root, "LiveSceneBASE");

    static List<string> Texts(Visual root) => root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).OfType<string>().ToList();

    [AvaloniaFact]
    public void At_BASE_the_current_scene_is_BASE_and_the_next_is_the_first_scene()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", null, [], LiveLink.Ready, null, 4) };
        var view = Show(host, window);
        Assert.Equal("BASE", TextOf(view, "LiveCurrentScene"));
        Assert.Equal("A", TextOf(view, "LiveNextScene"));
        Assert.False(Named<TextBlock>(view, "LiveCaption").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Scenes_the_pedal_lacks_are_disabled_and_the_next_scene_ends_at_the_last()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", null, [], LiveLink.Ready, 3, 4) };
        var view = Show(host, window);
        Assert.True(SceneButton(view, "D").IsEnabled);
        Assert.False(SceneButton(view, "E").IsEnabled);
        Assert.False(SceneButton(view, "H").IsEnabled);
        Assert.Equal("—", TextOf(view, "LiveNextScene"));
        window.Close();
    }

    [AvaloniaFact]
    public void Song_notes_list_the_scene_labels_and_are_hidden_when_no_song_matches()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", null, Notes, LiveLink.Ready, 1, 4) };
        var view = Show(host, window);
        var notes = Named<Control>(view, "LiveNotes");
        Assert.True(notes.IsVisible);
        var rows = notes.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Dry rhythm: MOD off, DLY Mix 8.", rows);
        Assert.Contains("Solo boost: VOL +10.", rows);
        Assert.Equal(3, notes.GetVisualDescendants().OfType<Control>().Count(c => c.Name?.StartsWith("LiveNote-") == true));
        Assert.Same(UiTheme.AccentBg, Named<Border>(notes, "LiveNote-B").Background); // the current scene is marked

        host.State = host.State with { Notes = [] };
        view.Refresh();
        Assert.False(notes.IsVisible);
        window.Close();
    }

    // ---------- Next-scene logic ----------

    [Theory]
    [InlineData(null, 4, "", 0)]
    [InlineData(0, 4, "", 1)]
    [InlineData(2, 4, "", 3)]
    [InlineData(3, 4, "", null)]
    [InlineData(3, 8, "", 4)]
    [InlineData(7, 8, "", null)]
    [InlineData(0, 8, "ABD", 1)]
    [InlineData(1, 8, "ABD", 3)]
    [InlineData(null, 8, "BD", 1)]
    [InlineData(3, 8, "ABD", null)]
    [InlineData(2, 8, "AB", null)]
    [InlineData(1, 4, "ABEF", null)] // stored scenes the pedal cannot reach are skipped
    public void Next_scene_follows_the_stored_scenes_or_every_available_one(int? active, int count, string stored, int? expected) =>
        Assert.Equal(expected, LiveScenes.Next(active, count, stored.Select(c => c - 'A').ToArray()));

    [Theory]
    [InlineData(null, 4, "", null)]
    [InlineData(0, 4, "", -1)]
    [InlineData(3, 4, "", 2)]
    [InlineData(3, 8, "ABD", 1)]
    [InlineData(1, 8, "BD", -1)]
    [InlineData(2, 8, "ABD", 1)]
    public void Previous_scene_steps_back_and_reaches_BASE(int? active, int count, string stored, int? expected) =>
        Assert.Equal(expected, LiveScenes.Previous(active, count, stored.Select(c => c - 'A').ToArray()));

    // ---------- Recall ----------

    [AvaloniaFact]
    public async Task A_scene_button_recalls_its_own_index()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", null, [], LiveLink.Ready, null, 8) };
        var view = Show(host, window);
        Click(SceneButton(view, "C"));
        await Task.Yield();
        Click(SceneButton(view, "H"));
        await Task.Yield();
        Assert.Equal([2, 7], host.Recalls);
        Assert.Equal("H", TextOf(view, "LiveCurrentScene"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_BASE_button_recalls_the_active_scene_to_return_to_BASE_like_the_scene_bar()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", null, [], LiveLink.Ready, 1, 4) };
        var view = Show(host, window);
        Click(SceneBase(view));
        await Task.Yield();
        Assert.Equal([1], host.Recalls);
        Assert.Equal("BASE", TextOf(view, "LiveCurrentScene"));
        // Already at BASE: nothing to recall.
        Click(SceneBase(view));
        await Task.Yield();
        Assert.Equal([1], host.Recalls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_failing_recall_leaves_the_view_usable()
    {
        var window = Open();
        var host = new ThrowingHost();
        var view = Show(host, window);
        await view.RecallSceneAsync(1);
        Assert.Equal(1, host.Attempts);
        Assert.True(SceneButton(view, "B").IsEnabled);
        await view.RecallSceneAsync(2);
        Assert.Equal(2, host.Attempts);
        window.Close();
    }

    sealed class ThrowingHost : ILiveHost
    {
        public int Attempts { get; private set; }
        public LiveState State { get; } = new("Chocolate", null, [], LiveLink.Ready, null, 4);
        public Task RecallAsync(int scene)
        {
            Attempts++;
            throw new InvalidOperationException("pedal said no");
        }
    }

    // ---------- Keyboard ----------

    [AvaloniaFact]
    public async Task Number_and_letter_keys_recall_scenes_and_zero_returns_to_BASE()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", null, [], LiveLink.Ready, null, 8) };
        Show(host, window);
        Press(window, Key.D3);
        await Task.Yield();
        Press(window, Key.NumPad8);
        await Task.Yield();
        Press(window, Key.B);
        await Task.Yield();
        Press(window, Key.H);
        await Task.Yield();
        Assert.Equal([2, 7, 1, 7], host.Recalls);
        // 0 = BASE: recalls the active scene (H), which the pedal turns into BASE.
        Press(window, Key.D0);
        await Task.Yield();
        Assert.Equal([2, 7, 1, 7, 7], host.Recalls);
        Assert.Null(host.State.Active);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Left_and_right_step_to_the_previous_and_next_scene()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", null, Notes, LiveLink.Ready, null, 8) };
        Show(host, window);
        Press(window, Key.Right); // BASE -> A
        await Task.Yield();
        Press(window, Key.Right); // A -> B
        await Task.Yield();
        Press(window, Key.Right); // B -> D (C has no song scene)
        await Task.Yield();
        Press(window, Key.Right); // D is the last stored scene: nothing
        await Task.Yield();
        Assert.Equal([0, 1, 3], host.Recalls);
        Press(window, Key.Left); // D -> B
        await Task.Yield();
        Assert.Equal([0, 1, 3, 1], host.Recalls);
        window.Close();
    }

    // Arrow keys would otherwise move the focus between the big buttons (Avalonia's directional focus): the live view takes them first.
    [AvaloniaFact]
    public async Task Arrow_keys_step_scenes_while_a_scene_button_has_the_focus()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", null, [], LiveLink.Ready, 1, 4) };
        var view = Show(host, window);
        var focused = SceneButton(view, "B");
        focused.Focus();
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.None, Source = focused };
        focused.RaiseEvent(args);
        await Task.Yield();
        Assert.True(args.Handled);
        Assert.Equal([2], host.Recalls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Left_from_the_first_scene_returns_to_BASE_and_does_nothing_at_BASE()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", null, [], LiveLink.Ready, 0, 4) };
        Show(host, window);
        Press(window, Key.Left);
        await Task.Yield();
        Assert.Equal([0], host.Recalls);
        Assert.Null(host.State.Active);
        Press(window, Key.Left);
        await Task.Yield();
        Assert.Equal([0], host.Recalls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Shortcuts_ignore_modifiers_and_scenes_the_pedal_lacks_and_Cmd_numbers_still_navigate()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", null, [], LiveLink.Ready, null, 4) };
        Show(host, window);
        Press(window, Key.D2, KeyModifiers.Shift);
        Press(window, Key.D5); // scene E on a four-scene pedal
        Press(window, Key.C, KeyModifiers.Control);
        await Task.Yield();
        Assert.Empty(host.Recalls);
        Press(window, Key.D1, KeyModifiers.Meta); // Cmd+1 is the rail's Editor, not scene A
        await Task.Yield();
        Assert.Empty(host.Recalls);
        Assert.Null(window.ActiveArea);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Keys_do_nothing_outside_the_live_view()
    {
        var window = Open();
        var other = new AreaView("IR", "", 600, 400);
        window.AreaFactoryForTest = key => key == "IrWindow" ? other : null;
        await window.NavigateAsync("IrWindow");
        Press(window, Key.D2);
        Press(window, Key.Right);
        Press(window, Key.F11);
        await Task.Yield();
        Assert.Same(other, window.ActiveArea);
        Assert.Equal(WindowState.Normal, window.WindowState);
        window.Close();
    }

    // ---------- Offline ----------

    [AvaloniaFact]
    public async Task Offline_shows_the_open_preset_with_recall_disabled_and_a_hint()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", "The 1975 · Chocolate · 100 BPM", Notes, LiveLink.Offline, null, 4) };
        var view = Show(host, window);
        Assert.Equal("Chocolate", TextOf(view, "LivePresetName"));
        Assert.Equal("—", TextOf(view, "LiveCurrentScene"));
        Assert.Equal("—", TextOf(view, "LiveNextScene"));
        foreach (char letter in "ABCDEFGH") Assert.False(SceneButton(view, letter.ToString()).IsEnabled, letter.ToString());
        Assert.False(SceneBase(view).IsEnabled);
        var hint = Named<TextBlock>(view, "LiveHint");
        Assert.True(hint.IsVisible);
        Assert.Equal("Conecta la GP-200 con firmware Custom para recuperar escenas desde aquí.", hint.Text);

        Click(SceneButton(view, "A"));
        Press(window, Key.D1);
        Press(window, Key.Right);
        await view.RecallSceneAsync(0);
        await Task.Yield();
        Assert.Empty(host.Recalls);
        window.Close();
    }

    [AvaloniaFact]
    public void Scenes_off_asks_to_turn_them_on_and_keeps_the_buttons_disabled()
    {
        var window = Open();
        var host = new FakeHost { State = new("Chocolate", null, [], LiveLink.ScenesOff, null, 4) };
        var view = Show(host, window);
        Assert.False(SceneButton(view, "A").IsEnabled);
        Assert.Equal("Las escenas están desactivadas. Actívalas en el editor (Activar escenas).", TextOf(view, "LiveHint"));
        window.Close();
    }

    [AvaloniaFact]
    public void Ready_shows_the_shortcut_hint_and_no_preset_shows_a_placeholder()
    {
        var window = Open();
        var host = new FakeHost();
        var view = Show(host, window);
        Assert.Equal("1-8 o A-H recuperan una escena · ←/→ anterior y siguiente · 0 vuelve a BASE · pulsar la escena activa vuelve a BASE", TextOf(view, "LiveHint"));

        host.State = new(null, null, [], LiveLink.Offline, null, 4);
        view.Refresh();
        Assert.Equal("Sin preset", TextOf(view, "LivePresetName"));
        Assert.Contains("Abre un preset", TextOf(view, "LiveHint"));
        window.Close();
    }

    [AvaloniaFact]
    public void The_texts_are_translated_in_english()
    {
        var window = Open("en");
        var host = new FakeHost { State = new("Chocolate", null, Notes, LiveLink.Offline, null, 4) };
        var view = Show(host, window);
        Assert.Equal("Connect the GP-200 with Custom firmware to recall scenes from here.", TextOf(view, "LiveHint"));
        Assert.Contains("Now", Texts(view));
        Assert.Contains("Next", Texts(view));
        Assert.Contains("Song notes", Texts(view));
        Assert.Equal("Full screen", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(view, "LiveFullScreen")));
        window.Close();
    }

    // ---------- Practice panel (S8b / T9): the rest lives in PracticeTests ----------

    [AvaloniaFact]
    public void A_host_without_a_song_spec_or_drums_shows_no_practice_panel()
    {
        var window = Open();
        var host = new FakeHost();
        Assert.Null(((ILiveHost)host).PracticeDrums); // the default: scenes-only hosts need nothing new
        var view = Show(host, window);
        Assert.False(Named<Control>(view, "LivePractice").IsVisible);
        Assert.False(view.PracticeRunning);
        window.Close();
    }

    [AvaloniaFact]
    public void With_a_song_the_practice_panel_sits_between_the_stage_and_the_scene_buttons_without_squeezing_them()
    {
        var window = Open();
        var host = new FakeHost { State = new FakeHost().State with { Song = PracticeSong.FromSpec((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(
            """{ "bpm": 100, "scenes": { "A": { "label": "Dry rhythm: x" }, "B": { "label": "Lead: y" }, "C": { "label": "Chorus: z" }, "D": { "label": "Solo: w" } } }""")!) } };
        var view = Show(host, window);
        var panel = Named<Control>(view, "LivePractice");
        var scenes = Named<Control>(view, "LiveScenes");
        Assert.True(panel.IsVisible);
        double Top(Control c) => c.TranslatePoint(new Point(0, 0), view)!.Value.Y;
        Assert.True(Top(panel) + panel.Bounds.Height <= Top(scenes) + 0.5, "the panel ends above the scene buttons");
        Assert.Equal(LiveStageView.SceneButtonHeight, SceneButton(view, "A").Bounds.Height, 1);
        Assert.True(Named<Control>(view, "LiveStage").Bounds.Height > 100, "the stage keeps room");
        window.Close();
    }

    // ---------- Full screen ----------

    [AvaloniaFact]
    public void The_full_screen_toggle_enters_and_leaves_full_screen_and_leaving_the_area_restores_the_window()
    {
        var window = Open();
        var view = Show(new FakeHost(), window);
        Assert.Equal(WindowState.Normal, window.WindowState);
        Click(Named<Button>(view, "LiveFullScreen"));
        Assert.Equal(WindowState.FullScreen, window.WindowState);
        Assert.True(view.IsFullScreen);
        Assert.Equal("Salir de pantalla completa", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(view, "LiveFullScreen")));
        Click(Named<Button>(view, "LiveFullScreen"));
        Assert.Equal(WindowState.Normal, window.WindowState);

        Press(window, Key.F11);
        Assert.Equal(WindowState.FullScreen, window.WindowState);
        Press(window, Key.Escape); // Escape leaves the area and with it full screen
        Assert.Null(window.ActiveArea);
        Assert.Equal(WindowState.Normal, window.WindowState);
        window.Close();
    }

    // ---------- Through the editor: scene bar path, no MIDI ----------

    [AvaloniaFact]
    public async Task The_editor_host_recalls_through_the_scene_bar_command_path_and_reads_its_state()
    {
        var window = Open();
        var song = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("""
            { "artist": "The 1975", "song": "Chocolate", "bpm": 100,
              "blocks": { "DST": { "on": false, "params": { "Gain": 40 } }, "DLY": { "on": true, "params": { "Mix": 20 } } },
              "scenes": { "A": { "label": "Dry rhythm: DLY Mix 8.", "changes": { "DLY": { "params": { "Mix": 8 } } } },
                          "C": { "label": "Lead: DST on.", "changes": { "DST": { "on": true } } } } }
            """)!;
        window.AddImportedSong(window.ExportCurrentBytes(), "chocolate.prst", song);
        window.RenderDocumentForTests();
        var commands = new List<int>();
        var toolbar = window.SceneToolbar;
        toolbar.Session(custom: true, ready: true, slot: 0);
        toolbar.Confirm(EditorWindow.SceneStatus(0));
        toolbar.Execute = command => { commands.Add(command); return Task.FromResult(EditorWindow.SceneStatus(command < 7 ? command - 3 : command - 7)); };

        Assert.True(await window.NavigateAsync(LiveStageView.WindowKey));
        window.UpdateLayout();
        var view = Assert.IsType<LiveStageView>(window.ActiveArea);
        Assert.Equal("The 1975 · Chocolate · 100 BPM", TextOf(view, "LiveCaption"));
        Assert.Equal("A", TextOf(view, "LiveCurrentScene"));
        Assert.Equal("C", TextOf(view, "LiveNextScene")); // B has no scene in the song
        Assert.Equal("Dry rhythm", TextOf(view, "LiveCurrentLabel"));
        Assert.True(Named<Control>(view, "LiveNotes").IsVisible);

        await view.RecallSceneAsync(2);
        Assert.Equal([SceneToolbar.RecallCommandFor(2)], commands);
        Assert.Equal("C", TextOf(view, "LiveCurrentScene"));
        Assert.Equal(EditorWindow.SceneStatus(2), toolbar.Status);

        Press(window, Key.D2);
        await Task.Yield();
        await Task.Yield();
        Assert.Equal([SceneToolbar.RecallCommandFor(2), SceneToolbar.RecallCommandFor(1)], commands);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_editor_host_is_offline_without_a_pedal_and_never_sends_a_command()
    {
        var window = Open();
        window.AddImportedBytes(window.ExportCurrentBytes(), "local.prst");
        window.RenderDocumentForTests();
        var commands = new List<int>();
        window.SceneToolbar.Execute = command => { commands.Add(command); return Task.FromResult(5); };

        Assert.True(await window.NavigateAsync(LiveStageView.WindowKey));
        window.UpdateLayout();
        var view = Assert.IsType<LiveStageView>(window.ActiveArea);
        Assert.NotEqual("Sin preset", TextOf(view, "LivePresetName"));
        Assert.False(SceneButton(view, "A").IsEnabled);
        await view.RecallSceneAsync(0);
        Press(window, Key.D1);
        await Task.Yield();
        Assert.Empty(commands);
        window.Close();
    }
}
