// Ported from Editor/Source/UI/SettingsWindow.cs (Goaltoday, WPF): explicit, verified writes for corroborated GP-200
// settings; no reset or firmware operation. The footswitch tab and the device profile live in their own rail areas.
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Styling;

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

internal sealed partial class SettingsAreaWindow : AreaView
{
    internal override bool IsBusy => busy;
    internal override string BusyMessage => MacText.T("Espera a que termine la lectura o verificación en curso.");

    // Navigation rows (studio-ai-area.md S2): the «Pedalera» title and its pages, then the «App» title and its pages.
    // Titles are rows too (disabled), so the row index doubles as the page index.
    // studio-settings-firmware.md S1: the firmware assistant is the last page of «Pedalera», after Ritmos.
    const int PedalTitle = 0, General = 1, External = 2, GlobalEq = 3, Midi = 4, MidiList = 5, Drum = 6, FirmwarePage = 7, AppTitle = 8, Language = 9;
    /// <summary>Row (and page) of the firmware assistant.</summary>
    internal const int FirmwareRow = FirmwarePage;
    /// <summary>S16: Ajustes -> Agentes, after Language (only when the app offers agent mode).</summary>
    internal const int AgentsRow = Language + 1;

    readonly ISettingsHost host;
    readonly ListBox nav = new() { Name = "SettingsNav" };
    readonly Grid pages = new() { Name = "SettingsPages" };
    readonly TextBlock status = AreaControls.Status("SettingsStatus");
    readonly Button read = AreaKit.ReloadButton("ReadSettings");
    readonly Control?[] page = new Control?[AgentsRow + 3]; // + the audio page after Agentes, then the images page
    // The firmware assistant is created the first time its page is shown (it checks the releases when it opens) and
    // kept while the pages are rebuilt; a language change drops it so it is rebuilt in the new language.
    readonly Func<FirmwareWindow>? firmwareFactory;
    FirmwareWindow? firmwareView;
    Border? firmwareHost;
    Control? empty;
    Button? readEmpty;
    DeviceSettings? state;
    bool busy;
    Task pending = Task.CompletedTask;

    /// <summary>Completes when the operation started by the last user action has finished (tests await it).</summary>
    internal Task Idle() => pending;

    internal SettingsAreaWindow(ISettingsHost host, IAgentModeHost? agents = null, Func<FirmwareWindow>? firmware = null, AudioMonitor? audio = null,
        EffectArtwork? artwork = null, Func<Window?, string?, Task<string?>>? pickArtworkFolder = null)
        : base(MacText.T("Ajustes"), MacText.T("Ajustes globales de la GP-200. Cada cambio se confirma y se verifica."), 900, 640)
    {
        this.host = host;
        this.agents = agents;
        this.audio = audio;
        this.artwork = artwork ?? EffectArtwork.Shared;
        this.pickArtworkFolder = pickArtworkFolder ?? PickArtworkFolder;
        firmwareFactory = firmware;
        AddHeaderAction(read);
        FullBleed();
        Body = Layout();
        UseStatus(status);
        read.Click += (_, _) => pending = ReadAsync(MacText.T("Estado leído; cada cambio pide confirmación antes de enviarse."));
        nav.SelectionChanged += (_, _) => ShowPage();
        Localize();
        Say(MacText.T("Pulsa Leer GP-200 para cargar los ajustes actuales."));
        HookAudio();
        Opened += (_, _) => pending = Work(async () => { state = await host.ReadAsync(); Render(); return MacText.T("Ajustes leídos de GP-200."); });
    }

    Task ReadAsync(string done) => Work(async () => { state = await host.ReadAsync(); Render(); return done; });

    /// <summary>Navigation pane (200, s1, right line, padding 0 8) and the detail area.</summary>
    Control Layout()
    {
        nav.FontSize = 12.5;
        nav.FontWeight = Avalonia.Media.FontWeight.SemiBold;
        nav.Foreground = UiTheme.Text2;
        ScrollViewer.SetHorizontalScrollBarVisibility(nav, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        var pane = new Border
        {
            Name = "SettingsNavPane", Child = nav, Background = UiTheme.Surface1, BorderBrush = UiTheme.Line,
            BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(0, 8),
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("200,*") };
        grid.Children.Add(pane);
        Grid.SetColumn(pages, 1);
        grid.Children.Add(pages);
        return grid;
    }

    void Say(string text, bool error = false) => SetStatus(text, error);

    void Localize()
    {
        Title = MacText.T("GP-200 · Ajustes"); // window list name; the header shows the short title
        if (this.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "AreaTitle") is { } heading) heading.Text = MacText.T("Ajustes");
        SetSubtitle(MacText.T("Ajustes globales de la GP-200. Cada cambio se confirma y se verifica."));
        AreaKit.RelabelReload(read);
        int selected = nav.SelectedIndex < 0 ? General : nav.SelectedIndex;
        nav.Items.Clear();
        firmwareView = null;
        nav.Items.Add(SectionTitle(MacText.T("Pedalera")));
        (string Icon, string Label)[] pedal =
        [
            (Icons.Settings, "General"), (Icons.Footswitch, MacText.T("EXP / Footswitch externo")), (Icons.Eq, MacText.T("EQ global")),
            (Icons.Midi, "MIDI"), (Icons.MidiList, MacText.T("Lista MIDI")), (Icons.Drums, MacText.T("Ritmos")), (Icons.Firmware, "Firmware"),
        ];
        foreach (var (icon, text) in pedal) nav.Items.Add(NavItem(icon, text));
        nav.Items.Add(SectionTitle(MacText.T("App")));
        nav.Items.Add(NavItem(Icons.Language, MacText.T("Idioma")));
        if (agents is not null) nav.Items.Add(NavItem(Icons.Agent, MacText.T("Agentes")));
        if (audio is not null) nav.Items.Add(NavItem(Icons.Laptop, "Audio"));
        nav.Items.Add(NavItem(Icons.Effects, MacText.T("Imágenes")));
        ShowConnection();
        Render();
        nav.SelectedIndex = selected is PedalTitle or AppTitle ? selected + 1 : selected;
    }

    /// <summary>A page row (studio-settings-firmware.md S2): a 16 px line icon, then the label; the icon follows the row's foreground.</summary>
    static ListBoxItem NavItem(string icon, string label)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(Icons.Small(icon));
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var item = new ListBoxItem { Content = row };
        Avalonia.Automation.AutomationProperties.SetName(item, label); // the icon row has no text of its own for screen readers
        return item;
    }

    /// <summary>A section title row: the small capital caption, neither selectable nor focusable.</summary>
    static ListBoxItem SectionTitle(string text) => new()
    {
        Content = AreaKit.SectionLabel(text), IsEnabled = false, Focusable = false, Height = 36, // 4-pt scale: 12 above (sections stay apart), 8 below the caption
        Padding = new Thickness(12, 12, 12, 8), VerticalContentAlignment = VerticalAlignment.Bottom,
    };

    void ShowConnection()
    {
        if (readEmpty is not null) readEmpty.IsEnabled = host.Connected && !busy;
    }

    /// <summary>Shows the page of the selected row; a device group not read yet shows the empty state.</summary>
    void ShowPage()
    {
        int selected = nav.SelectedIndex;
        if (selected is PedalTitle or AppTitle) { nav.SelectedIndex = selected + 1; return; }
        if (selected == FirmwarePage) EnsureFirmware();
        bool unread = state is null && selected is >= General and <= Drum && selected != MidiList;
        if (empty is not null) empty.IsVisible = unread;
        for (int i = 0; i < page.Length; i++)
            if (page[i] is { } p) p.IsVisible = i == selected && !unread;
    }

    /// <summary>Opens the firmware page (the update button and the other entry points that used to open the Firmware area).</summary>
    internal void ShowFirmware() => nav.SelectedIndex = FirmwarePage;

    /// <summary>Builds the assistant on first use; it only guides, so nothing here touches the pedal.</summary>
    void EnsureFirmware()
    {
        if (firmwareView is not null || firmwareFactory is null || firmwareHost is null) return;
        firmwareView = firmwareFactory();
        firmwareView.Embed(Say);
        firmwareHost.Child = firmwareView;
    }

    async Task Work(Func<Task<string>> action)
    {
        if (busy) return;
        if (AreaControls.Refusal(host.Connected, host.Busy) is { } refusal) { Say(refusal); return; }
        busy = true;
        read.IsEnabled = nav.IsEnabled = pages.IsEnabled = false;
        if (readEmpty is not null) readEmpty.IsEnabled = false;
        Say(MacText.T("Comunicando con GP-200…"));
        try { Say(await action()); }
        catch (Exception ex)
        {
            // As upstream: after a failure the shown state is no longer trusted until it is read again.
            state = null;
            Render();
            Say(ex.Message, error: true);
        }
        finally
        {
            busy = false;
            read.IsEnabled = nav.IsEnabled = pages.IsEnabled = true;
            ShowConnection();
        }
    }

    void Request(Func<DeviceSettingChange> make) => pending = Apply(make);

    /// <summary>Several settings changed by one gesture (a node dragged sideways and up): one confirmation, each written and verified in turn.</summary>
    void RequestAll(Func<IReadOnlyList<DeviceSettingChange>> make) => pending = ApplyAll(make);

    Task Apply(Func<DeviceSettingChange> make) => ApplyAll(() => [make()]);

    async Task ApplyAll(Func<IReadOnlyList<DeviceSettingChange>> make)
    {
        await Task.Yield(); // leave the control's change event before the pages are rebuilt
        if (busy) return;
        if (AreaControls.Refusal(host.Connected, host.Busy) is { } refusal) { Render(); Say(refusal); return; }
        IReadOnlyList<DeviceSettingChange> changes;
        try { changes = make(); }
        catch (ArgumentOutOfRangeException ex) { Render(); Say(ex.Message, error: true); return; }
        string description = string.Join("; ", changes.Select(c => c.Description));
        if (!await host.ConfirmAsync(AreaControls.Confirm(description))) { Render(); Say(AreaControls.Cancelled); return; }
        await Work(async () =>
        {
            foreach (var change in changes) state = await host.ApplyAsync(change);
            Render();
            return MacText.T("Verificado: ") + description;
        });
    }

    void Reject(string message) => Say(message, error: true);

    /// <summary>A detail page with the ScrollBody rules: padding 16,16,0,16 and a 16 px gutter right of the content.</summary>
    StackPanel Page(int index)
    {
        var column = new StackPanel { Spacing = 16, Margin = new Thickness(0, 0, 16, 0) };
        var host = new Border
        {
            Padding = new Thickness(16, 16, 0, 16),
            Child = new ScrollViewer { Content = column, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
        };
        page[index] = host;
        pages.Children.Add(host);
        return column;
    }

    /// <summary>A capital-titled card in <paramref name="tab"/>; returns the card's row stack (rows divided after Render).</summary>
    static StackPanel Group(StackPanel tab, string title)
    {
        var rows = new StackPanel();
        var section = (StackPanel)AreaKit.Section(title, rows);
        ((Border)section.Children[1]).Padding = new Thickness(12, 4);
        tab.Children.Add(section);
        return rows;
    }

    void Render()
    {
        if (firmwareHost is not null) firmwareHost.Child = null; // a view has one parent: free it before the pages are rebuilt
        pages.Children.Clear();
        Array.Clear(page);
        var cards = new List<StackPanel>();
        StackPanel Card(StackPanel tab, string title) { var rows = Group(tab, title); cards.Add(rows); return rows; }
        if (state is { } s)
        {
            var general = Page(General);
            Globals(Card(general, MacText.T("Entrada / salida")), s, [2, 1, 3, 4]);
            Globals(Card(general, MacText.T("Audio USB")), s, [5, 6, 7, 8, 9]);
            Globals(Card(general, "Auto Cab Match"), s, [36]);
            Globals(Card(general, MacText.T("Pantalla del equipo")), s, [40]);
            if (DisplayHint(DeviceSettings.Globals.Single(g => g.Selector == 40)) is { } displayHint)
            {
                var hint = AreaKit.Hint(displayHint);
                hint.Name = "DisplayHint";
                general.Children.Add(hint);
            }

            string externalTitle = MacText.T("EXP / Footswitch externo");
            var externalTab = Page(External);
            var external = Card(externalTab, externalTitle);
            Globals(external, s, [12]);
            if (s.Global(12) > 0)
            {
                Globals(external, s, [31]);
                if (s.Global(12) > 1) Globals(external, s, [33]);
            }
            externalTab.Children.Add(AreaKit.Hint(MacText.T("Las asignaciones de los footswitch del equipo están en el área Footswitch.")));

            var eq = Card(Page(GlobalEq), MacText.T("EQ global"));
            Globals(eq, s, [30]);
            // studio-global-eq-graph.md S1-S2: the inspector's EQ graph with the four bands and both cuts, then the master volume.
            eq.Children.Add(new GlobalEqView(s, UiTheme.Category[Array.IndexOf(PresetDocument.Modules, "EQ")],
                changes => RequestAll(() => changes.Select(c => DeviceSettings.SetEq(c.Selector, c.Value)).ToList()), Reject));
            var master = DeviceSettings.Equalizer.Single(d => d.Selector == 30);
            eq.Children.Add(AreaControls.Number("Eq30", MacText.T("Volumen maestro"), s.Eq(30), master.Minimum, master.Maximum, false,
                v => Request(() => DeviceSettings.SetEq(30, v)), Reject));

            var midi = Page(Midi);
            Globals(Card(midi, MacText.T("Entrada MIDI")), s, [14, 15, 16]);
            Globals(Card(midi, MacText.T("Salida MIDI")), s, [17, 18]);
            Globals(Card(midi, MacText.T("Reloj MIDI")), s, [19, 20, 21]);
            midi.Children.Add(AreaKit.Hint(MacText.T("Omni recibe en todos los canales. DIN Only, USB Only y External usan reloj externo; en esos modos TAP Tempo no controla el tempo. Clock Out habilita la salida de reloj del equipo.")));

            var drumTab = Page(Drum);
            var drum = Card(drumTab, MacText.T("Ritmos"));
            drum.Children.Add(AreaControls.Choice("DrumPattern", MacText.T("Patrón"), DeviceSettings.DrumPatterns, s.Drum(0), 0, v => Request(() => DeviceSettings.SetDrum(0, v))));
            drum.Children.Add(AreaControls.Number("DrumVolume", MacText.T("Volumen"), s.Drum(1), 0, 100, true, v => Request(() => DeviceSettings.SetDrum(1, (int)v)), Reject));
            drum.Children.Add(AreaControls.Number("DrumTempo", MacText.T("Tempo en BPM"), s.Drum(2), 40, 250, true, v => Request(() => DeviceSettings.SetDrum(2, (int)v)), Reject));
            bool playing = s.DrumPlaying;
            var play = AreaKit.IconButton(playing ? AreaKit.StopIcon : AreaKit.PlayIcon, playing ? MacText.T("Parar ritmo") : MacText.T("Reproducir ritmo"), "DrumPlay");
            play.Click += (_, _) => Request(() => DeviceSettings.SetDrumPlaying(!playing));
            var playRow = new DockPanel { Height = 40 };
            play.HorizontalAlignment = HorizontalAlignment.Right;
            play.VerticalAlignment = VerticalAlignment.Center;
            playRow.Children.Add(play);
            drum.Children.Add(playRow);
            drumTab.Children.Add(AreaKit.Hint(MacText.T("El editor de patrones está en el área Batería.")));
        }
        else
        {
            readEmpty = AreaKit.Primary(new Button { Name = "ReadSettingsEmpty", Content = MacText.T("Leer GP-200") });
            readEmpty.Click += (_, _) => pending = ReadAsync(MacText.T("Estado leído; cada cambio pide confirmación antes de enviarse."));
            var text = host.Connected ? MacText.T("Lee la GP-200 para ver y cambiar este grupo.") : MacText.T("Conecta la GP-200 por USB para ver y cambiar este grupo.");
            var view = (StackPanel)AreaKit.Empty(Icons.Settings, MacText.T("Ajustes no leídos"), text, readEmpty);
            view.Name = "SettingsEmpty";
            empty = view;
            pages.Children.Add(view);
        }
        if (state is not null) { empty = null; readEmpty = null; }
        MidiReference(Page(MidiList));
        firmwareHost = new Border { Name = "SettingsFirmwarePage", Child = firmwareView };
        page[FirmwarePage] = firmwareHost;
        pages.Children.Add(firmwareHost);
        LanguagePage(Page(Language), Card);
        if (agents is not null) AgentsPage(Page(AgentsRow), Card);
        if (audio is not null) AudioPage(Page(AudioRow), Card);
        ArtworkPage(Page(ImagesRow), Card);
        foreach (var rows in cards) AreaControls.Divide(rows);
        ShowConnection();
        ShowPage();
    }

    /// <summary>
    /// odd/tasks/firmware-0.8.5.md S7c: GLOBAL → Display (selector 40) gets a fourth view, "Play View", on Custom 0.8.5. Upstream
    /// <see cref="DeviceSettings.Globals"/> adds it only for a session that supports it (universal Custom with scene names, or a pedal
    /// already showing it), so the row needs no gate of ours; where it is missing this says why.
    /// </summary>
    internal static string? DisplayHint(GlobalSettingDefinition display) =>
        display.Choices?.Contains("Play View") == true
            ? null
            : MacText.T("Play View (los 8 footswitches y la escena activa en la pantalla) necesita el firmware Custom 0.8.5.");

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

    void LanguagePage(StackPanel panel, Func<StackPanel, string, StackPanel> card)
    {
        var language = AreaControls.Combo("SettingsLanguage", ["English", "Español"], UiText.Language == "en" ? 0 : 1, 180);
        language.SelectionChanged += (_, _) =>
        {
            string chosen = language.SelectedIndex == 0 ? "en" : "es";
            if (language.SelectedIndex < 0 || chosen == UiText.Language) return;
            pending = SwitchLanguage(chosen);
        };
        card(panel, MacText.T("Idioma")).Children.Add(AreaControls.Row(MacText.T("Idioma del editor"), language));
        panel.Children.Add(AreaKit.Hint(MacText.T("Es el mismo cambio que el botón ES/EN de la ventana principal: se guarda y se aplica al momento.")));
    }

    async Task SwitchLanguage(string language)
    {
        await Task.Yield();
        try
        {
            host.SetLanguage(language);
            Localize();
            Say(MacText.T("Idioma cambiado."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Render();
            Say(ex.Message, error: true);
        }
    }

    sealed record MidiControl(int Controller, string Range, string Meaning);

    static void MidiReference(StackPanel panel)
    {
        panel.Children.Add(AreaKit.Hint(MacText.T("Referencia del manual suministrado, páginas PDF 76–78. Consulta; no envía mensajes MIDI.")));
        List<MidiControl> rows;
        try
        {
            rows = JsonSerializer.Deserialize<List<MidiControl>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "midi-control-list.json"))) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            panel.Children.Add(AreaKit.Hint(MacText.T("No se pudo leer la lista MIDI: ") + ex.Message));
            return;
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("56,72,*") };
        void Cell(string text, int row, int column, bool header = false)
        {
            var block = new TextBlock
            {
                Text = header ? text.ToUpper(System.Globalization.CultureInfo.CurrentCulture) : text, FontSize = header ? 11 : 12.5,
                FontWeight = header ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal, Margin = new Thickness(0, 3, 8, 3),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = header ? UiTheme.Text3 : UiTheme.Text, VerticalAlignment = VerticalAlignment.Top,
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
        panel.Children.Add(AreaKit.Section(MacText.T("Lista MIDI"), grid));
    }
}
