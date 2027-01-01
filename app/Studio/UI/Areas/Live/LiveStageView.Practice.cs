// "En vivo" practice panel (odd/tasks/roadmap-songs-live.md S8b / T9): when the open preset matches a song spec, a timeline of
// sections (label, scene, bars) that "Empezar" plays with the pedal drums: one bar of count-in, then each section's scene is
// recalled at its bar boundary. The scheduling lives in Practice/ (PracticeSession); this file is the panel and its wiring:
// scenes go through ILiveHost.RecallAsync (the live view's own recall path), the drums through ILiveHost.PracticeDrums.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Gp200.Replica;

internal sealed partial class LiveStageView
{
    /// <summary>Clock of the practice run; tests replace it before starting.</summary>
    internal IPracticeClock PracticeClock { get; set; } = new StopwatchPracticeClock();

    /// <summary>The timeline as edited now (a copy of the song's sections until the user changes it).</summary>
    internal IReadOnlyList<PracticeSection> PracticeSections => sections;

    /// <summary>True from a successful start until the run ends or is stopped.</summary>
    internal bool PracticeRunning => session is not null;

    readonly DispatcherTimer practiceTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    readonly TextBlock practiceInfo = new() { Name = "LivePracticeInfo", FontSize = 14, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock practiceHint = new() { Name = "LivePracticeHint", FontSize = 13, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock countIn = new() { Name = "LivePracticeCountIn", FontSize = 44, LineHeight = 48, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Accent, MinWidth = 44, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock nowText = new() { Name = "LivePracticeNow", FontSize = 20, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock nextText = new() { Name = "LivePracticeNext", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock barText = new() { Name = "LivePracticeBar", FontSize = 14, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly ProgressBar practiceProgress = new() { Name = "LivePracticeProgress", Minimum = 0, Maximum = 1, Height = 8, MinHeight = 8, Foreground = UiTheme.Accent };
    readonly WrapPanel sectionRows = new() { Name = "LivePracticeSections", Orientation = Orientation.Horizontal };
    readonly List<TextBox> labelBoxes = [];
    readonly List<Border> sectionCells = [];
    Border practicePanel = null!;
    ToggleButton loopToggle = null!;
    Button startButton = null!;
    Button stopButton = null!;
    Button addButton = null!;
    List<PracticeSection> sections = [];
    PracticeSong? practiceSong;
    PracticeSession? session;
    bool starting;
    bool finishedByItself;
    bool painting;

    Border BuildPracticePanel()
    {
        startButton = new Button { Name = "LivePracticeStart", Height = 40, MinWidth = 120, Padding = new Thickness(18, 0), FontSize = 15, FontWeight = FontWeight.Bold, Content = MacText.T("Empezar") };
        startButton.Classes.Add("primary");
        startButton.Click += (_, _) => _ = StartPracticeAsync();
        stopButton = new Button { Name = "LivePracticeStop", Height = 40, MinWidth = 100, Padding = new Thickness(18, 0), FontSize = 15, FontWeight = FontWeight.SemiBold, Content = MacText.T("Parar") };
        stopButton.Click += (_, _) => _ = StopPracticeAsync();
        loopToggle = AreaKit.Toggle(MacText.T("Repetir"));
        loopToggle.Name = "LivePracticeLoop";
        loopToggle.IsCheckedChanged += (_, _) =>
        {
            if (session is { } running) running.Loop = loopToggle.IsChecked == true;
        };
        addButton = new Button { Name = "LivePracticeAdd", Height = 32, Padding = new Thickness(12, 0), Content = MacText.T("Añadir sección") };
        addButton.Click += (_, _) => AddSection();
        practiceTimer.Tick += (_, _) => _ = PracticeTickAsync();

        var title = new TextBlock { Text = MacText.T("Práctica"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Children = { loopToggle, stopButton, startButton } };
        var header = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(actions, Dock.Right);
        header.Children.Add(actions);
        header.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { title, practiceInfo } });

        var now = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { CaptionInline(MacText.T("Ahora")), nowText, CaptionInline(MacText.T("Siguiente")), nextText } };
        now.Children[2].Margin = new Thickness(16, 0, 0, 0);
        var progressRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 8, 0, 0) };
        var progressStack = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { now, practiceProgress } };
        Grid.SetColumn(progressStack, 1);
        progressStack.Margin = new Thickness(12, 0);
        Grid.SetColumn(barText, 2);
        progressRow.Children.Add(countIn);
        progressRow.Children.Add(progressStack);
        progressRow.Children.Add(barText);

        practicePanel = new Border
        {
            Name = "LivePractice", Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(16, 12), Background = UiTheme.Surface1, BorderBrush = UiTheme.Line,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), IsVisible = false,
            Child = new StackPanel
            {
                Spacing = 8,
                Children = { header, progressRow, sectionRows, addButtonRow(), practiceHint },
            },
        };
        return practicePanel;

        Control addButtonRow() => new StackPanel { Orientation = Orientation.Horizontal, Children = { addButton } };
    }

    static TextBlock CaptionInline(string text) => new() { Text = text, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center };

    // ---------- Timeline editing ----------

    void AddSection()
    {
        if (session is not null || starting) return;
        var options = SceneOptions();
        int? last = sections.Count > 0 ? sections[^1].Scene : null;
        int at = options.IndexOf(last);
        sections.Add(new PracticeSection($"{MacText.T("Sección")} {sections.Count + 1}", options[at < 0 ? 1 % options.Count : (at + 1) % options.Count], PracticeDefaultBars));
        RebuildSectionRows();
        RefreshPractice();
    }

    const int PracticeDefaultBars = PracticePlan.DefaultBars;

    void RemoveSection(int index)
    {
        if (session is not null || starting || sections.Count <= 1 || index < 0 || index >= sections.Count) return;
        sections.RemoveAt(index);
        RebuildSectionRows();
        RefreshPractice();
    }

    /// <summary>BASE, then every scene the pedal has.</summary>
    List<int?> SceneOptions() => [null, .. Enumerable.Range(0, Math.Max(1, state.SceneCount)).Select(scene => (int?)scene)];

    void CycleScene(int index)
    {
        if (session is not null || starting || index < 0 || index >= sections.Count) return;
        var options = SceneOptions();
        int at = options.IndexOf(sections[index].Scene);
        sections[index] = sections[index] with { Scene = at < 0 ? null : options[(at + 1) % options.Count] };
        RefreshPractice();
    }

    void ChangeBars(int index, int delta)
    {
        if (session is not null || starting || index < 0 || index >= sections.Count) return;
        sections[index] = sections[index] with { Bars = Math.Clamp(sections[index].Bars + delta, PracticePlan.MinBars, PracticePlan.MaxBars) };
        RefreshPractice();
    }

    static string SceneName(int? scene) => scene is int index ? LiveScenes.Letter(index) : "BASE";

    /// <summary>Rebuilds the cells of the timeline (after adding, removing or loading another song); text edits update in place.</summary>
    void RebuildSectionRows()
    {
        painting = true;
        try
        {
            sectionRows.Children.Clear();
            labelBoxes.Clear();
            sectionCells.Clear();
            for (int index = 0; index < sections.Count; index++)
            {
                int at = index;
                var label = new TextBox { Name = $"LivePracticeLabel{at}", Text = sections[at].Label, Width = 150, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 40 };
                label.PropertyChanged += (_, change) =>
                {
                    if (change.Property != TextBox.TextProperty || painting || at >= sections.Count) return;
                    sections[at] = sections[at] with { Label = label.Text ?? "" };
                };
                Avalonia.Automation.AutomationProperties.SetName(label, MacText.T("Nombre de la sección"));
                var scene = new Button
                {
                    Name = $"LivePracticeScene{at}", Width = 64, Height = 32, Padding = new Thickness(4, 0), HorizontalContentAlignment = HorizontalAlignment.Center,
                    Content = new TextBlock { Name = $"LivePracticeSceneText{at}", FontSize = 15, FontWeight = FontWeight.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center },
                };
                scene.Click += (_, _) => CycleScene(at);
                ToolTip.SetTip(scene, MacText.T("Escena de la sección: pulsa para cambiarla (BASE, A, B…)"));
                var less = Step($"LivePracticeBarsLess{at}", "−", MacText.T("Un compás menos"), () => ChangeBars(at, -1));
                var more = Step($"LivePracticeBarsMore{at}", "+", MacText.T("Un compás más"), () => ChangeBars(at, 1));
                var bars = new TextBlock { Name = $"LivePracticeBars{at}", FontSize = 15, FontWeight = FontWeight.SemiBold, MinWidth = 26, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var remove = Step($"LivePracticeRemove{at}", "×", MacText.T("Quitar sección"), () => RemoveSection(at));
                var cell = new Border
                {
                    Margin = new Thickness(0, 0, 10, 8), Padding = new Thickness(8, 6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), BorderBrush = UiTheme.Line,
                    Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 6,
                        Children =
                        {
                            label, scene, less, bars, more,
                            new TextBlock { Text = MacText.T("compases"), FontSize = 12, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center },
                            remove,
                        },
                    },
                };
                labelBoxes.Add(label);
                sectionCells.Add(cell);
                sectionRows.Children.Add(cell);
            }
        }
        finally { painting = false; }
    }

    static Button Step(string name, string glyph, string tip, Action click)
    {
        var button = new Button { Name = name, Width = 32, Height = 32, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, Content = new TextBlock { Text = glyph, FontSize = 16, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center } };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => click();
        return button;
    }

    // ---------- Painting ----------

    /// <summary>Repaints the panel from <see cref="state"/>, the timeline and the run; cheap enough for every tick.</summary>
    void RefreshPractice()
    {
        var song = state.Song;
        practicePanel.IsVisible = song is not null && !concertOn;
        if (!ReferenceEquals(song, practiceSong))
        {
            if (session is not null) _ = StopPracticeAsync();
            practiceSong = song;
            sections = song?.Sections.ToList() ?? [];
            RebuildSectionRows();
        }
        if (song is null) return;

        bool ready = state.Link == LiveLink.Ready;
        bool idle = session is null && !starting;
        bool tempo = song.Bpm is not null;
        practiceInfo.Text = Info(song);
        startButton.IsEnabled = ready && idle && tempo && sections.Count > 0;
        stopButton.IsEnabled = session is not null;
        addButton.IsEnabled = ready && idle;
        practiceHint.Text = !ready
            ? state.Link == LiveLink.ScenesOff
                ? MacText.T("Las escenas están desactivadas. Actívalas en el editor (Activar escenas).")
                : MacText.T("Conecta la GP-200 con firmware Custom y activa las escenas para practicar la canción.")
            : !tempo ? MacText.T("La canción no tiene tempo (BPM): no se puede practicar.")
            : sections.Count == 0 ? MacText.T("Añade al menos una sección para practicar.") : "";
        practiceHint.IsVisible = practiceHint.Text.Length > 0;

        var progress = session?.Progress ?? PracticeProgress.Idle;
        painting = true;
        try
        {
            for (int index = 0; index < sections.Count && index < sectionCells.Count; index++)
            {
                var section = sections[index];
                var cell = sectionCells[index];
                var row = (StackPanel)cell.Child!;
                if (labelBoxes[index].Text != section.Label) labelBoxes[index].Text = section.Label;
                ((TextBlock)((Button)row.Children[1]).Content!).Text = SceneName(section.Scene);
                ((TextBlock)row.Children[3]).Text = section.Bars.ToString(System.Globalization.CultureInfo.InvariantCulture);
                foreach (var control in row.Children.OfType<Control>().Where(control => control is TextBox or Button)) control.IsEnabled = ready && idle;
                bool current = progress.Phase == PracticePhase.Playing && progress.Section == index;
                cell.Background = current ? UiTheme.AccentBg : Brushes.Transparent;
                cell.BorderBrush = current ? UiTheme.Accent : UiTheme.Line;
            }
            if (sections.Count == 1 && sectionCells.Count == 1) ((Button)((StackPanel)sectionCells[0].Child!).Children[6]).IsEnabled = false;
        }
        finally { painting = false; }

        countIn.IsVisible = progress.Phase == PracticePhase.CountIn;
        countIn.Text = progress.Phase == PracticePhase.CountIn ? progress.CountInBeat.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
        nowText.Text = LabelAt(progress.Section);
        nextText.Text = progress.Next is int next ? LabelAt(next) : "";
        barText.Text = progress.Phase == PracticePhase.Playing
            ? string.Format(MacText.T("Compás {0} de {1}"), progress.Bar, progress.Bars)
            : "";
        practiceProgress.Value = progress.Phase == PracticePhase.Playing ? progress.Overall : 0;
    }

    /// <summary>
    /// A section's name on the stage. When its scene has a name on the pedal (Custom 0.8.5) that name wins over a label that is only the scene's
    /// own spec label (or its letter); a label the song author wrote for the section keeps its words and gets the scene's name after it.
    /// </summary>
    string LabelAt(int index)
    {
        if (index < 0 || index >= sections.Count) return "";
        var section = sections[index];
        if (section.Scene is not int scene || PedalName(scene) is not { } pedal) return section.Label;
        string? spec = NoteFor(scene) is { } note ? SceneToolbar.ShortName(note.Label) : null;
        bool own = section.Label.Length == 0 || section.Label == LiveScenes.Letter(scene)
            || (spec is not null && section.Label.Equals(spec, StringComparison.OrdinalIgnoreCase)) || section.Label.Equals(pedal, StringComparison.OrdinalIgnoreCase);
        return own ? pedal : $"{section.Label} · {pedal}";
    }

    static string Info(PracticeSong song)
    {
        if (song.Bpm is not int bpm) return "";
        string text = $"{bpm} BPM · {song.BeatsPerBar}/4";
        return song.Drums is { } drums ? $"{text} · {string.Format(MacText.T("Batería: patrón {0} «{1}»"), drums.Pattern, drums.Name)}" : text;
    }

    // ---------- Run ----------

    /// <summary>The scene recall path of the live view, as the scheduler sees it. A recall the pedal cannot take ends the run with a message.</summary>
    sealed class PracticeScenes(LiveStageView view) : IPracticeScenes
    {
        public int? Active => view.host.State is { Link: LiveLink.Ready } ready ? ready.Active : null;

        public async Task RecallAsync(int scene)
        {
            var current = view.host.State;
            if (current.Link != LiveLink.Ready) throw new InvalidOperationException(MacText.T("Se perdió la conexión con la GP-200."));
            if (scene < 0 || scene >= current.SceneCount) throw new InvalidOperationException(string.Format(MacText.T("Esta GP-200 no tiene la escena {0}."), LiveScenes.Letter(scene)));
            await view.host.RecallAsync(scene);
        }
    }

    /// <summary>Empezar: starts the drums at the song's pattern and bpm (live, nothing saved), counts one bar in and begins the timeline.</summary>
    internal async Task StartPracticeAsync()
    {
        state = host.State;
        if (session is not null || starting || state.Link != LiveLink.Ready || state.Song is not { Bpm: int bpm } song || sections.Count == 0) return;
        starting = true;
        RefreshPractice();
        var run = new PracticeSession([.. sections], bpm, song.BeatsPerBar, song.Drums?.Pattern, PracticeClock, new PracticeScenes(this), host.PracticeDrums, loopToggle.IsChecked == true);
        run.Finished += () => finishedByItself = true;
        try
        {
            await run.StartAsync();
            finishedByItself = false;
            session = run;
            practiceTimer.Start();
            SetStatus(MacText.T("Práctica en marcha"));
        }
        catch (Exception error) { SetStatus(error.Message, error: true); }
        finally
        {
            starting = false;
            state = host.State;
            RefreshPractice();
        }
    }

    /// <summary>Parar: stops the drums and returns the pedal to BASE.</summary>
    internal async Task StopPracticeAsync()
    {
        if (session is not { } run) return;
        try
        {
            await run.StopAsync();
            SetStatus(MacText.T("Práctica parada"));
        }
        catch (Exception error) { SetStatus(error.Message, error: true); }
        Settle(run);
    }

    /// <summary>One scheduler step (the 50 ms timer calls it; tests call it after moving their fake clock).</summary>
    internal async Task PracticeTickAsync()
    {
        if (session is not { } run) return;
        state = host.State;
        int? before = state.Active;
        try
        {
            if (state.Link != LiveLink.Ready)
            {
                await run.StopAsync();
                SetStatus(MacText.T("Práctica parada: se perdió la conexión con la GP-200."), error: true);
            }
            else await run.TickAsync();
        }
        catch (Exception error) { SetStatus(error.Message, error: true); }
        if (!run.Running) Settle(run);
        else
        {
            state = host.State;
            if (state.Active != before) Refresh(); // the stage view follows the recall
            else RefreshPractice();
        }
    }

    /// <summary>The run ended (finished, stopped or failed): forget it, stop the timer and repaint everything.</summary>
    void Settle(PracticeSession run)
    {
        if (!ReferenceEquals(session, run)) return;
        session = null;
        practiceTimer.Stop();
        if (finishedByItself)
        {
            finishedByItself = false;
            SetStatus(MacText.T("Práctica terminada"));
        }
        Refresh();
    }
}
