// "En vivo" rail area (odd/tasks/roadmap-songs-live.md S3 / T3, song-integration S4 / T6): a large, high-contrast stage view.
// It shows the preset or song name, the current and the next scene, eight touch-sized scene buttons, the song's section
// notes (from the song spec labels, hidden when no spec matches) and a full-screen toggle. It never talks to the pedal:
// scene recall goes through ILiveHost, which the editor implements with the scene bar's own command path.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Gp200.Replica;

internal sealed partial class LiveStageView : AreaView
{
    internal const string WindowKey = "LiveWindow";
    /// <summary>Four tiles: the pedal's Play View grid.</summary>
    internal const string PlayViewIcon = "M2.5,2.5h4.5v4.5h-4.5zM9,2.5h4.5v4.5h-4.5zM2.5,9h4.5v4.5h-4.5zM9,9h4.5v4.5h-4.5z";
    internal const string FullScreenIcon = "M2.5,6V2.5H6M10,2.5h3.5V6M13.5,10v3.5H10M6,13.5H2.5V10";
    internal const double SceneButtonHeight = 96;

    readonly ILiveHost host;
    readonly TextBlock presetName = new() { Name = "LivePresetName", FontSize = 56, LineHeight = 64, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock caption = new() { Name = "LiveCaption", FontSize = 22, Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock currentScene = new() { Name = "LiveCurrentScene", FontSize = 96, LineHeight = 104, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Accent, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock currentLabel = new() { Name = "LiveCurrentLabel", FontSize = 34, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock currentDetail = new() { Name = "LiveCurrentDetail", FontSize = 20, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock nextScene = new() { Name = "LiveNextScene", FontSize = 64, LineHeight = 72, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock nextLabel = new() { Name = "LiveNextLabel", FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock hint = new() { Name = "LiveHint", FontSize = 15, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
    readonly Border notesPanel;
    readonly StackPanel notesRows = new() { Spacing = 6 };
    readonly Button baseButton;
    readonly Button[] sceneButtons = new Button[8];
    readonly TextBlock?[] sceneNames = new TextBlock?[8];
    readonly Button fullScreenButton;
    readonly Button playViewButton;
    readonly Control sceneRow, stageRow;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    IReadOnlyList<LiveSceneNote>? shownNotes;
    LiveState state = new(null, null, [], LiveLink.Offline, null, 4);
    bool recalling;
    Window? fullScreenWindow;
    WindowState restoreState = WindowState.Normal;

    internal LiveStageView(ILiveHost host)
        : base(MacText.T("En vivo"), "", 1100, 680)
    {
        this.host = host;
        Title = MacText.T("GP-200 · En vivo");
        MinWidth = 860;
        MinHeight = 480;

        var concertPanelView = BuildConcertPanel(); // adds its header button first: "Concierto", then Play View, then full screen
        playViewButton = AreaKit.IconButton(PlayViewIcon, MacText.T("Play View"), "LivePlayView");
        playViewButton.Click += (_, _) => SetPlayView(!playViewOn);
        AddHeaderAction(playViewButton);
        fullScreenButton = AreaKit.IconButton(FullScreenIcon, MacText.T("Pantalla completa"), "LiveFullScreen");
        fullScreenButton.Click += (_, _) => ToggleFullScreen();
        AddHeaderAction(fullScreenButton);
        Left += LeaveFullScreen;
        Left += () => _ = StopPracticeAsync();
        Left += () => SetStageLock(false);

        // Stage: name and caption, then "Ahora" (big, amber ink) and "Siguiente" side by side.
        var now = new Border
        {
            Name = "LiveNow", Background = UiTheme.Surface2, BorderBrush = UiTheme.Accent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(16), Padding = new Thickness(28, 20),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    Caption(MacText.T("Ahora")),
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 28,
                        Children = { currentScene, new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { currentLabel, currentDetail } } },
                    },
                },
            },
        };
        var next = new Border
        {
            Name = "LiveNext", Background = UiTheme.Surface1, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(24, 20),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    Caption(MacText.T("Siguiente")),
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 20,
                        Children = { nextScene, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { nextLabel } } },
                    },
                },
            },
        };
        var cards = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*"), Margin = new Thickness(0, 28, 0, 0) };
        next.Margin = new Thickness(16, 0, 0, 0);
        Grid.SetColumn(next, 1);
        cards.Children.Add(now);
        cards.Children.Add(next);
        var stage = new StackPanel { Name = "LiveStage", VerticalAlignment = VerticalAlignment.Center, Children = { presetName, caption, cards } };

        notesPanel = new Border
        {
            Name = "LiveNotes", Width = 340, Margin = new Thickness(24, 0, 0, 0), Padding = new Thickness(16), Background = UiTheme.Surface1, BorderBrush = UiTheme.Line,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), IsVisible = false,
            Child = new DockPanel
            {
                LastChildFill = true,
                Children = { Docked(Caption(MacText.T("Notas de la canción")), Avalonia.Controls.Dock.Top), new ScrollViewer { Content = notesRows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } },
            },
        };
        var top = new Grid { Name = "LiveStageRow", ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(new ScrollViewer { Content = stage, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Grid.SetColumn(notesPanel, 1);
        top.Children.Add(notesPanel);

        // Scene buttons: BASE and A-H in one row of equal, big targets.
        var row = new UniformGrid { Name = "LiveScenes", Rows = 1, Columns = 9 };
        baseButton = SceneButton("BASE", "LiveSceneBASE");
        ToolTip.SetTip(baseButton, MacText.T("BASE es el preset guardado."));
        baseButton.Content = new TextBlock { Text = "BASE", FontSize = 20, FontWeight = FontWeight.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        baseButton.Click += (_, _) => _ = GoBaseAsync();
        row.Children.Add(baseButton);
        for (int index = 0; index < sceneButtons.Length; index++)
        {
            int scene = index;
            string letter = LiveScenes.Letter(index);
            var button = SceneButton(letter, $"LiveScene{letter}");
            var name = new TextBlock { FontSize = 12.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 130, IsVisible = false };
            sceneNames[index] = name;
            button.Content = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { new TextBlock { Text = letter, FontSize = 44, LineHeight = 50, FontWeight = FontWeight.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center }, name },
            };
            button.Click += (_, _) => _ = RecallSceneAsync(scene);
            sceneButtons[index] = button;
            row.Children.Add(button);
        }

        sceneRow = row;
        stageRow = top;
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto,Auto") };
        root.Children.Add(top);
        root.Children.Add(BuildPlayViewPanel()); // S7a: the same cell as the stage; shown instead of it while the mode is on
        root.Children.Add(concertPanelView);     // T4 / S5: the same cell again; the concert show
        var practice = BuildPracticePanel();
        Grid.SetRow(practice, 1);
        root.Children.Add(practice);
        hint.Margin = new Thickness(0, 12, 0, 12);
        Grid.SetRow(hint, 2);
        root.Children.Add(hint);
        Grid.SetRow(row, 3);
        root.Children.Add(row);
        Body = root;

        timer.Tick += (_, _) => Refresh();
        Refresh();
    }

    static TextBlock Caption(string text) => new() { Text = text, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text3, Margin = new Thickness(0, 0, 0, 4) };

    static T Docked<T>(T control, Dock dock) where T : Control
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    static Button SceneButton(string letter, string name)
    {
        var button = new Button
        {
            Name = name, Height = SceneButtonHeight, MinHeight = SceneButtonHeight, MinWidth = 72, Margin = new Thickness(4, 0), Padding = new Thickness(6, 4),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2),
        };
        Avalonia.Automation.AutomationProperties.SetName(button, letter == "BASE" ? "BASE" : $"{MacText.T("Escena")} {letter}");
        return button;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (playViewOn) playNeedsRead = true; // assignments may have been changed in the Footswitch area meanwhile
        attached = true;
        SyncConcertFollowing();
        Refresh();
        timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        timer.Stop();
        attached = false;
        SyncConcertFollowing();
        base.OnDetachedFromVisualTree(e);
    }

    internal bool IsFullScreen => fullScreenWindow is { WindowState: WindowState.FullScreen };

    /// <summary>Repaints the whole view from the host's state: cheap, so the editor's polling can call it as often as it likes.</summary>
    internal void Refresh()
    {
        state = host.State;
        bool ready = state.Link == LiveLink.Ready;
        int? active = ready ? state.Active : null;
        var stored = StoredScenes(state.Notes);

        presetName.Text = state.PresetName ?? MacText.T("Sin preset");
        caption.Text = state.Caption ?? "";
        caption.IsVisible = !string.IsNullOrWhiteSpace(state.Caption);

        if (!ready)
        {
            currentScene.Text = "—";
            currentLabel.Text = "";
            currentDetail.Text = "";
            nextScene.Text = "—";
            nextLabel.Text = "";
        }
        else
        {
            var note = active is int a ? NoteFor(a) : null;
            currentScene.Text = active is int shown ? LiveScenes.Letter(shown) : "BASE";
            currentLabel.Text = active is null ? MacText.T("Preset guardado") : ShownName(active.Value) ?? "";
            currentDetail.Text = note is null ? "" : Detail(note.Label);
            int? after = LiveScenes.Next(active, state.SceneCount, stored);
            nextScene.Text = after is int n ? LiveScenes.Letter(n) : "—";
            nextLabel.Text = after is int m ? ShownName(m) ?? "" : "";
        }
        currentLabel.IsVisible = currentLabel.Text.Length > 0;
        currentDetail.IsVisible = currentDetail.Text.Length > 0;
        nextLabel.IsVisible = nextLabel.Text.Length > 0;

        bool canRecall = ready && !recalling;
        Paint(baseButton, active is null && ready, stored: true);
        baseButton.IsEnabled = canRecall;
        for (int index = 0; index < sceneButtons.Length; index++)
        {
            var button = sceneButtons[index];
            var note = NoteFor(index);
            bool known = state.Notes.Count > 0;
            Paint(button, active == index, stored: !known || note is not null);
            button.IsEnabled = canRecall && index < state.SceneCount;
            var name = sceneNames[index]!;
            name.Text = ShownName(index) ?? "";
            name.IsVisible = name.Text.Length > 0;
            name.Foreground = button.Foreground;
            string letter = LiveScenes.Letter(index);
            Avalonia.Automation.AutomationProperties.SetName(button, ShownName(index) is { } shown ? $"{MacText.T("Escena")} {letter} {shown}" : $"{MacText.T("Escena")} {letter}");
            ToolTip.SetTip(button, PedalName(index) is { } pedal
                ? $"{MacText.T("Escena")} {letter}: {pedal}" + (note is null ? "" : $"\n{note.Label}")
                : note is null ? null : $"{MacText.T("Escena")} {letter}: {note.Label}");
        }

        RefreshNotes(active);
        hint.Text = state.Link switch
        {
            LiveLink.Ready => MacText.T("1-8 o A-H recuperan una escena · ←/→ anterior y siguiente · 0 vuelve a BASE · pulsar la escena activa vuelve a BASE"),
            LiveLink.ScenesOff => MacText.T("Las escenas están desactivadas. Actívalas en el editor (Activar escenas)."),
            _ => state.PresetName is null
                ? MacText.T("Abre un preset y conecta la GP-200 con firmware Custom para recuperar escenas.")
                : MacText.T("Conecta la GP-200 con firmware Custom para recuperar escenas desde aquí."),
        };
        hint.IsVisible = !concertOn;
        RefreshPractice();
        RefreshPlayView();
        FollowPedal();
        RefreshConcert();
    }

    /// <summary>The name the pedal stores for scene <paramref name="scene"/> (Custom 0.8.5), or null when it only has its letter or the firmware has none.</summary>
    string? PedalName(int scene) => state.SceneNames is { } names && scene >= 0 && scene < names.Count && !string.IsNullOrWhiteSpace(names[scene]) ? names[scene] : null;

    /// <summary>What names a scene on the stage: the pedal's name first, else the song spec label's short name, else nothing (the letter alone).</summary>
    string? ShownName(int scene) => PedalName(scene) ?? (NoteFor(scene) is { } note ? SceneToolbar.ShortName(note.Label) : null);

    LiveSceneNote? NoteFor(int scene) => state.Notes.FirstOrDefault(note => LiveScenes.IndexOf(note.Id) == scene);

    static int[] StoredScenes(IReadOnlyList<LiveSceneNote> notes) =>
        [.. notes.Select(note => LiveScenes.IndexOf(note.Id)).OfType<int>()];

    static string Detail(string label)
    {
        int cut = label.IndexOfAny([':', '—']);
        return cut > 0 ? label[(cut + 1)..].Trim() : "";
    }

    // Active = amber (the "primary" button class keeps it amber on hover), stored = outlined on s2, others dimmed.
    static void Paint(Button button, bool pressed, bool stored)
    {
        if (pressed) button.Classes.Add("primary"); else button.Classes.Remove("primary");
        button.Background = pressed ? UiTheme.Accent : stored ? UiTheme.Surface2 : Brushes.Transparent;
        button.BorderBrush = pressed ? UiTheme.Accent : stored ? UiTheme.Line2 : UiTheme.Line;
        button.Foreground = pressed ? UiTheme.AccentInk : stored ? UiTheme.Text : UiTheme.Text3;
    }

    void RefreshNotes(int? active)
    {
        var notes = state.Notes;
        notesPanel.IsVisible = notes.Count > 0;
        if (!ReferenceEquals(shownNotes, notes) && (shownNotes is null || !shownNotes.SequenceEqual(notes)))
        {
            shownNotes = notes;
            notesRows.Children.Clear();
            foreach (var note in notes)
            {
                notesRows.Children.Add(new Border
                {
                    Name = $"LiveNote-{note.Id}", Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(8),
                    Child = new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("30,*"),
                        Children =
                        {
                            new TextBlock { Text = note.Id, FontSize = 18, FontWeight = FontWeight.ExtraBold },
                            Place(new TextBlock { Text = note.Label, FontSize = 16, TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text }, 1),
                        },
                    },
                });
            }
        }
        foreach (var row in notesRows.Children.OfType<Border>())
        {
            bool current = active is int index && row.Name == $"LiveNote-{LiveScenes.Letter(index)}";
            row.Background = current ? UiTheme.AccentBg : Brushes.Transparent;
            if (row.Child is Grid { Children: [TextBlock letter, ..] }) letter.Foreground = current ? UiTheme.Accent : UiTheme.Text2;
        }
    }

    static T Place<T>(T control, int column) where T : Control
    {
        Grid.SetColumn(control, column);
        return control;
    }

    // ---------- Recall ----------

    /// <summary>Recalls scene <paramref name="scene"/> (0-7) when the pedal is ready and has it; one command at a time.</summary>
    internal async Task RecallSceneAsync(int scene)
    {
        state = host.State;
        if (recalling || state.Link != LiveLink.Ready || scene < 0 || scene >= state.SceneCount) return;
        recalling = true;
        Refresh();
        try { await host.RecallAsync(scene); }
        catch (Exception error) { SetStatus(error.Message, error: true); }
        finally
        {
            recalling = false;
            Refresh();
        }
    }

    /// <summary>BASE: the pedal's own gesture is to recall the active scene again, so that is what is sent (nothing at BASE).</summary>
    internal Task GoBaseAsync()
    {
        state = host.State;
        return state.Link == LiveLink.Ready && state.Active is int active ? RecallSceneAsync(active) : Task.CompletedTask;
    }

    internal Task GoNextAsync()
    {
        state = host.State;
        return LiveScenes.Next(state.Active, state.SceneCount, StoredScenes(state.Notes)) is int next ? RecallSceneAsync(next) : Task.CompletedTask;
    }

    internal Task GoPreviousAsync()
    {
        state = host.State;
        return LiveScenes.Previous(state.Active, state.SceneCount, StoredScenes(state.Notes)) switch
        {
            -1 => GoBaseAsync(),
            int previous => RecallSceneAsync(previous),
            _ => Task.CompletedTask,
        };
    }

    // ---------- Keyboard ----------

    /// <summary>
    /// Shortcuts of the live view, forwarded by the main window while it is shown: 1-8 or A-H recall a scene, 0 returns to
    /// BASE, Left and Right step to the previous and next scene, F11 toggles full screen (in the "Concierto" show: see <see cref="HandleConcertKey"/>). Only without modifiers (Cmd+number
    /// keeps navigating the rail). True when the key was ours.
    /// </summary>
    internal bool HandleKey(Key key, KeyModifiers modifiers)
    {
        if (HandleLockKey(key, modifiers)) return true; // Cmd+L (StageLock): lock or unlock the concert show
        if (concertOn && stageLocked) return true;      // locked: every other key is swallowed, nothing reaches the pedal
        if (modifiers != KeyModifiers.None) return false;
        if (key == Key.F11)
        {
            ToggleFullScreen();
            return true;
        }
        // Typing a section name must not recall scenes (a letter is a scene) nor step them (arrows move the caret).
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return false;
        // The show (T4 / S5) has its own keys; scene letters and digits do nothing there so that a stray key cannot leave the show's place.
        if (concertOn) return TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is ComboBox ? false : HandleConcertKey(key);
        int? scene = key switch
        {
            >= Key.D1 and <= Key.D8 => key - Key.D1,
            >= Key.NumPad1 and <= Key.NumPad8 => key - Key.NumPad1,
            >= Key.A and <= Key.H => key - Key.A,
            _ => null,
        };
        if (scene is int index)
        {
            _ = RecallSceneAsync(index);
            return true;
        }
        switch (key)
        {
            case Key.D0 or Key.NumPad0: _ = GoBaseAsync(); return true;
            case Key.Right: _ = GoNextAsync(); return true;
            case Key.Left: _ = GoPreviousAsync(); return true;
            default: return false;
        }
    }

    // ---------- Full screen ----------

    void ToggleFullScreen()
    {
        if (fullScreenWindow is { } entered)
        {
            LeaveFullScreen();
            return;
        }
        if (TopLevel.GetTopLevel(this) is not Window window) return;
        fullScreenWindow = window;
        restoreState = window.WindowState == WindowState.FullScreen ? WindowState.Normal : window.WindowState;
        window.WindowState = WindowState.FullScreen;
        PaintFullScreenButton();
    }

    void LeaveFullScreen()
    {
        if (fullScreenWindow is { } window)
        {
            fullScreenWindow = null;
            window.WindowState = restoreState;
        }
        PaintFullScreenButton();
    }

    void PaintFullScreenButton()
    {
        string text = fullScreenWindow is null ? MacText.T("Pantalla completa") : MacText.T("Salir de pantalla completa");
        if (fullScreenButton.Content is StackPanel { Children: [_, TextBlock label] }) label.Text = text;
        Avalonia.Automation.AutomationProperties.SetName(fullScreenButton, text);
    }
}
