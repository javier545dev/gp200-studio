// Our own (odd/tasks/live-studio-ideas.md T2, S1): the "Nivelar volumen" dialog over a LevelSession. One row per preset: position, name, the level on the pedal, a
// slider for the wanted level, "Escuchar" (selects the slot, never a write) and, when the USB audio can be measured, a "Medir" with its peak. Below: the optional
// "Sugerir niveles" (relative to the quietest or the loudest measured preset), "Deshacer nivelado", "Aplicar" (ONE guarded write of the changed levels only) and
// "Cerrar". The dialog only gathers choices; everything that talks to the pedal is the session, so the tests replace the host and never open a real window.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;

namespace Gp200.Replica;

internal sealed class LevelerDialog : Window
{
    readonly LevelSession session;
    readonly StackPanel rowsPanel = new() { Name = "LevelRows", Spacing = 2 };
    readonly TextBlock hint = new() { Name = "LevelHint", TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text2, FontSize = 12 };
    readonly TextBlock status = new() { Name = "LevelStatus", TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text2, FontSize = 12 };
    readonly Button apply, undo, close, suggest;
    readonly ComboBox reference = new() { Name = "LevelReference", MinWidth = 190 };
    readonly Dictionary<int, (Slider Slider, TextBlock Value)> sliders = [];
    bool busy, building;
    CancellationTokenSource? measuring;

    /// <summary>How long a measurement listens (the guitar has to be played meanwhile).</summary>
    internal static readonly TimeSpan MeasureSeconds = TimeSpan.FromSeconds(4);

    /// <summary>The result dialog (title, text); tests replace it.</summary>
    internal Func<string, string, Task> Info { get; set; }

    internal Task IdleForTest { get; private set; } = Task.CompletedTask;
    internal LevelSession Session => session;

    internal LevelerDialog(LevelSession session)
    {
        this.session = session;
        DropdownStyles.Install();
        Styles.Add(AreaKit.CreateStyles());
        Title = $"{MacText.T("Nivelar volumen")} · {session.Title}";
        Width = 760;
        MinHeight = 260;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        Background = UiTheme.Surface1;
        Foreground = UiTheme.Text;
        FontSize = 13;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Info = (title, text) => LibraryDialogs.InfoAsync(this, title, text);

        apply = Choice(MacText.T("Aplicar"), "LevelApply", primary: true);
        undo = Choice(MacText.T("Deshacer nivelado"), "LevelUndo");
        close = Choice(MacText.T("Cerrar"), "LevelClose");
        suggest = Choice(MacText.T("Sugerir niveles"), "LevelSuggest");
        apply.Click += (_, _) => Run(ApplyAsync);
        undo.Click += (_, _) => Run(UndoAsync);
        close.Click += (_, _) => Close();
        suggest.Click += (_, _) => Suggest();
        reference.ItemsSource = new[] { MacText.T("Igualar al más bajo"), MacText.T("Igualar al más fuerte") };
        reference.SelectedIndex = 0;
        Avalonia.Automation.AutomationProperties.SetName(reference, MacText.T("Igualar a"));

        var intro = new TextBlock
        {
            Text = MacText.T("Nivel = el volumen del preset (0–100). Escucha cada preset, ajusta su nivel y aplica: solo se escriben los presets cuyo nivel cambió."),
            TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text2, FontSize = 12,
        };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { reference, suggest } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { undo, close, apply } };
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footer.Children.Add(tools);
        Grid.SetColumn(buttons, 1);
        footer.Children.Add(buttons);
        Content = new StackPanel
        {
            Margin = new Thickness(18), Spacing = 10,
            Children = { intro, hint, new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = rowsPanel }, status, footer },
        };
        Closing += (_, _) => measuring?.Cancel();
        Rebuild();
    }

    static Button Choice(string text, string name, bool primary = false)
    {
        var button = new Button { Name = name, Content = text };
        if (primary) AreaKit.Primary(button);
        ToolTip.SetShowOnDisabled(button, true);
        return button;
    }

    /// <summary>Opens the dialog over <paramref name="owner"/> and returns when it is closed.</summary>
    internal Task ShowAsync(Window owner) => ShowDialog(owner);

    // ---------- rows ----------

    void Rebuild()
    {
        building = true;
        try
        {
            rowsPanel.Children.Clear();
            sliders.Clear();
            foreach (var row in session.Rows) rowsPanel.Children.Add(RowView(row));
        }
        finally { building = false; }
        UpdateButtons();
    }

    Control RowView(LevelRow row)
    {
        var grid = new Grid { Name = $"LevelRow{row.Slot}", ColumnDefinitions = new ColumnDefinitions("56,*,40,220,40,Auto,64,Auto"), Margin = new Thickness(0, 3) };
        void Put(Control control, int column) { Grid.SetColumn(control, column); grid.Children.Add(control); }
        TextBlock Text(string text, string? name = null, IBrush? brush = null) =>
            new() { Name = name, Text = text, Foreground = brush ?? UiTheme.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

        Put(Text(row.Position, brush: UiTheme.Text3), 0);
        if (row.Skip is { } skip)
        {
            var reason = Text(row.Name.Length > 0 ? $"«{row.Name}» · {skip}" : skip, $"LevelSkip{row.Slot}", UiTheme.Text3);
            reason.FontStyle = FontStyle.Italic;
            ToolTip.SetTip(reason, skip);
            Grid.SetColumnSpan(reason, 7);
            Put(reason, 1);
            return grid;
        }
        Put(Text(row.Name), 1);
        Put(Text(row.Original!.Value.ToString(), $"LevelNow{row.Slot}", UiTheme.Text3), 2);
        var slider = new Slider { Name = $"LevelSlider{row.Slot}", Minimum = LevelRow.Min, Maximum = LevelRow.Max, Value = row.Level!.Value, SmallChange = 1, LargeChange = 5, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(8, 0) };
        Avalonia.Automation.AutomationProperties.SetName(slider, $"{MacText.T("Nivel de")} {row.Label}");
        var value = Text(row.Level!.Value.ToString(), $"LevelValue{row.Slot}");
        value.FontWeight = row.Changed ? FontWeight.Bold : FontWeight.Normal;
        slider.ValueChanged += (_, e) =>
        {
            if (building) return;
            session.SetLevel(row.Slot, (int)Math.Round(e.NewValue));
            value.Text = row.Level!.Value.ToString();
            value.FontWeight = row.Changed ? FontWeight.Bold : FontWeight.Normal;
            UpdateButtons();
        };
        sliders[row.Slot] = (slider, value);
        Put(slider, 3);
        Put(value, 4);
        var listen = Choice(MacText.T("Escuchar"), $"LevelListen{row.Slot}");
        listen.Click += (_, _) => Run(() => ListenAsync(row));
        Put(listen, 5);
        Put(Text(row.MeasuredDb is double db ? $"{db:0.0} dB" : "", $"LevelMeasured{row.Slot}", UiTheme.Text2), 6);
        if (session.CanMeasure)
        {
            var measure = Choice(MacText.T("Medir"), $"LevelMeasure{row.Slot}");
            ToolTip.SetTip(measure, MacText.T("Escucha el preset unos segundos: toca la guitarra mientras mide."));
            measure.Click += (_, _) => Run(() => MeasureAsync(row));
            Put(measure, 7);
        }
        return grid;
    }

    // ---------- state ----------

    void UpdateButtons()
    {
        string? offline = session.OfflineHint;
        hint.Text = offline ?? "";
        hint.IsVisible = offline is not null;
        bool connected = offline is null;
        apply.IsEnabled = connected && !busy && session.Changes.Count > 0;
        ToolTip.SetTip(apply, offline ?? (session.Changes.Count == 0 ? MacText.T("Mueve algún nivel para poder aplicar.") : MacText.T("Escribe en la GP-200 solo los presets cuyo nivel cambió (pide confirmación y hace un respaldo antes).")));
        undo.IsEnabled = connected && !busy && session.CanUndo;
        ToolTip.SetTip(undo, offline ?? (session.CanUndo ? MacText.T("Devuelve los niveles del último nivelado (pide confirmación).") : MacText.T("No hay un nivelado que deshacer.")));
        bool measurable = session.CanMeasure;
        suggest.IsVisible = reference.IsVisible = measurable;
        suggest.IsEnabled = connected && !busy && session.Rows.Count(r => r.MeasuredDb is not null) >= 2;
        ToolTip.SetTip(suggest, MacText.T("Propone niveles a partir de los picos medidos (necesita medir al menos dos presets). Es una aproximación: vuelve a medir y ajusta."));
        foreach (var row in session.Rows.Where(r => r.Original is not null))
        {
            if (FindName<Button>($"LevelListen{row.Slot}") is { } listen) listen.IsEnabled = connected && !busy;
            if (FindName<Button>($"LevelMeasure{row.Slot}") is { } measure) measure.IsEnabled = connected && !busy;
            if (sliders.TryGetValue(row.Slot, out var pair)) pair.Slider.IsEnabled = connected && !busy;
        }
    }

    T? FindName<T>(string name) where T : Control => rowsPanel.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => c.Name == name);

    void SetStatus(string text) => status.Text = text;

    // ---------- actions ----------

    Task Run(Func<Task> work) => IdleForTest = RunCoreAsync(work);

    async Task RunCoreAsync(Func<Task> work)
    {
        if (busy) return;
        busy = true;
        UpdateButtons();
        try { await work(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write("leveler dialog", error);
            SetStatus(error.Message);
        }
        finally
        {
            busy = false;
            UpdateButtons();
        }
    }

    async Task ListenAsync(LevelRow row)
    {
        SetStatus(string.Format(MacText.T("Escuchando {0}…"), row.Label));
        await session.ListenAsync(row.Slot);
        SetStatus(string.Format(MacText.T("{0} está activo en la GP-200."), row.Label));
    }

    async Task MeasureAsync(LevelRow row)
    {
        SetStatus(string.Format(MacText.T("Midiendo {0}: toca la guitarra durante unos segundos…"), row.Label));
        measuring = new CancellationTokenSource();
        LevelMeasure measure;
        try { measure = await session.MeasureAsync(row.Slot, measuring.Token); }
        finally { measuring = null; }
        if (measure.Db is double db)
        {
            SetStatus(string.Format(MacText.T("{0}: pico de {1:0.0} dB."), row.Label, db));
            if (FindName<TextBlock>($"LevelMeasured{row.Slot}") is { } text) text.Text = $"{db:0.0} dB";
        }
        else SetStatus(measure.Problem ?? MacText.T("No se pudo medir."));
    }

    void Suggest()
    {
        int differing = session.Suggest(reference.SelectedIndex == 1 ? LevelReference.Loudest : LevelReference.Quietest);
        foreach (var row in session.Rows.Where(r => r.Level is not null))
            if (sliders.TryGetValue(row.Slot, out var pair))
            {
                pair.Slider.Value = row.Level!.Value; // raises ValueChanged, which keeps the labels and buttons
                pair.Value.Text = row.Level.Value.ToString();
                pair.Value.FontWeight = row.Changed ? FontWeight.Bold : FontWeight.Normal;
            }
        SetStatus(differing == 0 ? MacText.T("La sugerencia no cambia ningún nivel.") : string.Format(MacText.T("Niveles sugeridos para {0} presets (aproximados: revísalos y vuelve a medir). Aún no se escribió nada."), differing));
        UpdateButtons();
    }

    async Task ApplyAsync() => await FinishAsync(MacText.T("Nivelar volumen"), await session.ApplyAsync());

    async Task UndoAsync() => await FinishAsync(MacText.T("Deshacer nivelado"), await session.UndoAsync());

    async Task FinishAsync(string caption, LevelResult result)
    {
        string text = LevelSession.Describe(result);
        SetStatus(text.Split('\n', 2)[0].TrimEnd());
        if (result.Cancelled) return;
        if (result.Ran || result.Skipped.Count > 0 || result.Refusal is null) await session.LoadAsync(); // reread what the pedal holds now
        Rebuild();
        await Info(caption, text);
    }
}
