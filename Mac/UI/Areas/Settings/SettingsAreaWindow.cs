// Ported from Editor/Source/UI/SettingsWindow.cs (Goaltoday, WPF): explicit, verified writes for corroborated GP-200
// settings; no reset or firmware operation. The footswitch tab and the device profile live in their own rail areas.
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Gp200.Replica;

/// <summary>What the Settings window needs from the app (and tests replace).</summary>
internal interface ISettingsHost
{
    bool Connected { get; }
    /// <summary>A live edit or connection is running in the editor.</summary>
    bool Busy { get; }
    Task<DeviceSettings> ReadAsync();
    /// <summary>Sends one change and returns the state read back (upstream <see cref="DeviceSettings.ApplyAsync"/>).</summary>
    Task<DeviceSettings> ApplyAsync(DeviceSettingChange change);
    Task<bool> ConfirmAsync(string message);
    /// <summary>Switches the editor language ("es" or "en") the same way as the ES/EN button of the main window.</summary>
    void SetLanguage(string language);
}

internal sealed class SettingsAreaWindow : Window
{
    readonly ISettingsHost host;
    readonly TabControl tabs = new() { Name = "SettingsTabs", TabStripPlacement = Dock.Left, Background = UiTheme.Surface1 };
    readonly TextBlock status = AreaControls.Status("SettingsStatus");
    readonly Button read = AreaControls.Action("ReadSettings", "", primary: true);
    DeviceSettings? state;
    bool busy;
    Task pending = Task.CompletedTask;

    /// <summary>Completes when the operation started by the last user action has finished (tests await it).</summary>
    internal Task Idle() => pending;

    internal SettingsAreaWindow(ISettingsHost host)
    {
        this.host = host;
        AreaControls.Style(this, 900, 640);
        read.Margin = new Thickness(14, 12, 14, 4);
        var layout = new DockPanel();
        DockPanel.SetDock(read, Dock.Top);
        layout.Children.Add(read);
        var footer = new Border { Background = UiTheme.Surface2, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = status };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(tabs);
        Content = layout;
        Localize();
        status.Text = MacText.T("Pulsa Leer GP-200 para cargar los ajustes actuales.");
        read.Click += (_, _) => pending = Work(async () => { state = await host.ReadAsync(); Render(); return MacText.T("Estado leído; cada cambio pide confirmación antes de enviarse."); });
        Opened += (_, _) => pending = Work(async () => { state = await host.ReadAsync(); Render(); return MacText.T("Ajustes leídos de GP-200."); });
        Closing += (_, e) =>
        {
            if (!busy) return;
            e.Cancel = true;
            status.Text = MacText.T("Espera a que termine la lectura o verificación en curso.");
        };
    }

    void Localize()
    {
        Title = MacText.T("GP-200 · Ajustes");
        read.Content = MacText.T("Leer GP-200");
        Render();
    }

    async Task Work(Func<Task<string>> action)
    {
        if (busy) return;
        if (AreaControls.Refusal(host.Connected, host.Busy) is { } refusal) { status.Text = refusal; return; }
        busy = true;
        read.IsEnabled = tabs.IsEnabled = false;
        status.Text = MacText.T("Comunicando con GP-200…");
        try { status.Text = await action(); }
        catch (Exception ex)
        {
            // As upstream: after a failure the shown state is no longer trusted until it is read again.
            state = null;
            Render();
            status.Text = ex.Message;
        }
        finally
        {
            busy = false;
            read.IsEnabled = tabs.IsEnabled = true;
        }
    }

    void Request(Func<DeviceSettingChange> make) => pending = Apply(make);

    async Task Apply(Func<DeviceSettingChange> make)
    {
        await Task.Yield(); // leave the control's change event before the tabs are rebuilt
        if (busy) return;
        if (AreaControls.Refusal(host.Connected, host.Busy) is { } refusal) { Render(); status.Text = refusal; return; }
        DeviceSettingChange change;
        try { change = make(); }
        catch (ArgumentOutOfRangeException ex) { Render(); status.Text = ex.Message; return; }
        if (!await host.ConfirmAsync(AreaControls.Confirm(change.Description))) { Render(); status.Text = AreaControls.Cancelled; return; }
        await Work(async () => { state = await host.ApplyAsync(change); Render(); return MacText.T("Verificado: ") + change.Description; });
    }

    void Reject(string message) => status.Text = message;

    StackPanel Tab(string title)
    {
        var panel = new StackPanel { Margin = new Thickness(16, 6, 16, 16) };
        tabs.Items.Add(new TabItem
        {
            Header = new TextBlock { Text = title, FontSize = 13 },
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto },
        });
        return panel;
    }

    void Render()
    {
        int selected = tabs.SelectedIndex;
        tabs.Items.Clear();
        if (state is { } s)
        {
            var general = Tab("General");
            general.Children.Add(AreaControls.Heading(MacText.T("Entrada / salida")));
            Globals(general, s, [2, 1, 3, 4]);
            general.Children.Add(AreaControls.Heading(MacText.T("Audio USB")));
            Globals(general, s, [5, 6, 7, 8, 9]);
            general.Children.Add(AreaControls.Heading("Auto Cab Match"));
            Globals(general, s, [36]);
            general.Children.Add(AreaControls.Heading(MacText.T("Pantalla del equipo")));
            Globals(general, s, [40]);

            var external = Tab(MacText.T("EXP / Footswitch externo"));
            Globals(external, s, [12]);
            if (s.Global(12) > 0)
            {
                Globals(external, s, [31]);
                if (s.Global(12) > 1) Globals(external, s, [33]);
            }
            external.Children.Add(AreaControls.Note(MacText.T("Las asignaciones de los footswitch del equipo están en el área Footswitch.")));

            var eq = Tab(MacText.T("EQ global"));
            Globals(eq, s, [30]);
            foreach (var item in DeviceSettings.Equalizer)
                eq.Children.Add(AreaControls.Number($"Eq{item.Selector}", UiText.T(item.Name), s.Eq(item.Selector), item.Minimum, item.Maximum, false,
                    v => Request(() => DeviceSettings.SetEq(item.Selector, v)), Reject));

            var midi = Tab("MIDI");
            midi.Children.Add(AreaControls.Heading(MacText.T("Entrada MIDI")));
            Globals(midi, s, [14, 15, 16]);
            midi.Children.Add(AreaControls.Heading(MacText.T("Salida MIDI")));
            Globals(midi, s, [17, 18]);
            midi.Children.Add(AreaControls.Heading(MacText.T("Reloj MIDI")));
            Globals(midi, s, [19, 20, 21]);
            midi.Children.Add(AreaControls.Note(MacText.T("Omni recibe en todos los canales. DIN Only, USB Only y External usan reloj externo; en esos modos TAP Tempo no controla el tempo. Clock Out habilita la salida de reloj del equipo.")));

            var drum = Tab(MacText.T("Ritmos"));
            drum.Children.Add(AreaControls.Choice("DrumPattern", MacText.T("Patrón"), DeviceSettings.DrumPatterns, s.Drum(0), 0, v => Request(() => DeviceSettings.SetDrum(0, v))));
            drum.Children.Add(AreaControls.Number("DrumVolume", MacText.T("Volumen"), s.Drum(1), 0, 100, true, v => Request(() => DeviceSettings.SetDrum(1, (int)v)), Reject));
            drum.Children.Add(AreaControls.Number("DrumTempo", MacText.T("Tempo en BPM"), s.Drum(2), 40, 250, true, v => Request(() => DeviceSettings.SetDrum(2, (int)v)), Reject));
            var play = AreaControls.Action("DrumPlay", s.DrumPlaying ? MacText.T("Parar ritmo") : MacText.T("Reproducir ritmo"));
            play.Margin = new Thickness(0, 10, 0, 0);
            bool playing = s.DrumPlaying;
            play.Click += (_, _) => Request(() => DeviceSettings.SetDrumPlaying(!playing));
            drum.Children.Add(play);
            drum.Children.Add(AreaControls.Note(MacText.T("El editor de patrones está en el área Batería.")));

            MidiReference(Tab(MacText.T("Lista MIDI")));
        }
        else
        {
            var empty = Tab(MacText.T("Ajustes"));
            empty.Children.Add(AreaControls.Note(MacText.T("Pulsa Leer GP-200 para cargar los ajustes actuales.")));
        }
        LanguageTab(Tab(MacText.T("Idioma")));
        tabs.SelectedIndex = Math.Clamp(selected, 0, tabs.Items.Count - 1);
    }

    void Globals(StackPanel panel, DeviceSettings s, int[] selectors)
    {
        foreach (int selector in selectors)
        {
            var item = DeviceSettings.Globals.Single(g => g.Selector == selector);
            int value = s.Global(selector);
            if (item.Choices is { } choices)
                panel.Children.Add(AreaControls.Choice($"Global{selector}", UiText.T(item.Name), choices.Select(UiText.T).ToArray(), value, item.Minimum,
                    v => Request(() => DeviceSettings.SetGlobal(selector, v))));
            else
                panel.Children.Add(AreaControls.Number($"Global{selector}", UiText.T(item.Name), value, item.Minimum, item.Maximum, true,
                    v => Request(() => DeviceSettings.SetGlobal(selector, checked((int)v))), Reject));
        }
    }

    void LanguageTab(StackPanel panel)
    {
        var language = AreaControls.Combo("SettingsLanguage", ["English", "Español"], UiText.Language == "en" ? 0 : 1, 180);
        language.SelectionChanged += (_, _) =>
        {
            string chosen = language.SelectedIndex == 0 ? "en" : "es";
            if (language.SelectedIndex < 0 || chosen == UiText.Language) return;
            pending = SwitchLanguage(chosen);
        };
        panel.Children.Add(AreaControls.Row(MacText.T("Idioma del editor"), language));
        panel.Children.Add(AreaControls.Note(MacText.T("Es el mismo cambio que el botón ES/EN de la ventana principal: se guarda y se aplica al momento.")));
    }

    async Task SwitchLanguage(string language)
    {
        await Task.Yield();
        try
        {
            host.SetLanguage(language);
            Localize();
            status.Text = MacText.T("Idioma cambiado.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Render();
            status.Text = ex.Message;
        }
    }

    sealed record MidiControl(int Controller, string Range, string Meaning);

    static void MidiReference(StackPanel panel)
    {
        panel.Children.Add(AreaControls.Note(MacText.T("Referencia del manual suministrado, páginas PDF 76–78. Consulta; no envía mensajes MIDI.")));
        List<MidiControl> rows;
        try
        {
            rows = JsonSerializer.Deserialize<List<MidiControl>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "midi-control-list.json"))) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            panel.Children.Add(AreaControls.Note(MacText.T("No se pudo leer la lista MIDI: ") + ex.Message));
            return;
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("56,72,*") };
        void Cell(string text, int row, int column, bool header = false)
        {
            var block = new TextBlock
            {
                Text = text, FontSize = 12, Margin = new Thickness(0, 2, 8, 2), TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Foreground = header ? UiTheme.Accent : UiTheme.Text, VerticalAlignment = VerticalAlignment.Top,
            };
            Grid.SetRow(block, row);
            Grid.SetColumn(block, column);
            grid.Children.Add(block);
        }
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Cell("CC", 0, 0, true);
        Cell(MacText.T("Rango"), 0, 1, true);
        Cell(MacText.T("Función"), 0, 2, true);
        for (int i = 0; i < rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Cell(rows[i].Controller.ToString(System.Globalization.CultureInfo.InvariantCulture), i + 1, 0);
            Cell(rows[i].Range, i + 1, 1);
            Cell(UiText.T(rows[i].Meaning), i + 1, 2);
        }
        panel.Children.Add(grid);
    }
}
