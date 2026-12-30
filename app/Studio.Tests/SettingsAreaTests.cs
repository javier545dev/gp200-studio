using System.Buffers.Binary;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/visual-close.md T5 (S1-S4): the Settings area, driven through a fake device host.</summary>
[Collection("UiLanguage")]
public sealed class SettingsAreaTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    internal static DeviceSettings Settings(int fsTemplate = 0, int inputMode = 1, int tempo = 120, Action<int, byte[]>? footswitch = null)
    {
        var globals = new byte[72];
        void Put(int selector, int value)
        {
            var definition = DeviceSettings.Globals.Single(g => g.Selector == selector);
            if (selector is 12 or 40) globals[definition.Offset] = (byte)value;
            else BinaryPrimitives.WriteInt16LittleEndian(globals.AsSpan(definition.Offset), (short)value);
        }
        Put(2, inputMode);
        Put(24, fsTemplate);
        var drum = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(drum.AsSpan(2), (ushort)tempo);
        var templates = Enumerable.Range(0, 3).Select(t =>
        {
            var value = new byte[40];
            footswitch?.Invoke(t, value);
            return new WireRecord(0x100e, value);
        });
        return new DeviceSettings([new(0x1007, globals), new(0x1004, new byte[124]), .. templates, new(0x1002, drum), new(0x1000, new byte[2])]);
    }

    sealed class Host : ISettingsHost
    {
        public bool Connected { get; set; } = true;
        public bool Busy { get; set; }
        public DeviceSettings State { get; set; } = Settings();
        public bool ConfirmAnswer { get; set; } = true;
        public Exception? FailWith { get; set; }
        public int Reads { get; private set; }
        public List<string> Confirmations { get; } = [];
        public List<DeviceSettingChange> Applied { get; } = [];
        public List<string> Languages { get; } = [];
        public Task<DeviceSettings> ReadAsync() { Reads++; return Task.FromResult(State); }
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change)
        {
            if (FailWith is not null) throw FailWith;
            Applied.Add(change);
            return Task.FromResult(State);
        }
        public Task<bool> ConfirmAsync(string message) { Confirmations.Add(message); return Task.FromResult(ConfirmAnswer); }
        public void SetLanguage(string language) { Languages.Add(language); MacText.SetLanguage(language, persist: false); }
    }

    internal static IEnumerable<Control> Controls(Control window)
    {
        var seen = new HashSet<Control>();
        var queue = new Queue<Control>([window]);
        while (queue.Count > 0)
        {
            var control = queue.Dequeue();
            if (!seen.Add(control)) continue;
            foreach (var child in control.GetLogicalChildren().OfType<Control>()) queue.Enqueue(child);
            if (control is ContentControl { Content: Control content }) queue.Enqueue(content);
        }
        return seen;
    }

    internal static T Named<T>(Control window, string name) where T : Control => Controls(window).OfType<T>().Single(c => c.Name == name);
    internal static void Click(Control window, string name) => Named<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    internal static void Commit(TextBox box, string text)
    {
        box.Text = text;
        box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
    }

    static async Task<(SettingsAreaWindow Window, Host Host)> Open(Host? host = null, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        host ??= new Host();
        var window = new SettingsAreaWindow(host);
        window.Show();
        await window.Idle();
        return (window, host);
    }

    static string Status(Control window) => Named<TextBlock>(window, "SettingsStatus").Text ?? "";

    [AvaloniaFact]
    public async Task Opens_reading_the_pedal_with_the_expected_controls()
    {
        var (window, host) = await Open();
        Assert.Equal(1, host.Reads);
        Assert.Equal("GP-200 · Ajustes", window.Title);
        Assert.NotNull(Named<Button>(window, "ReadSettings"));
        Assert.Equal(1, Named<ComboBox>(window, "Global2").SelectedIndex);
        Assert.Equal("120", Named<TextBox>(window, "DrumTempo").Text);
        Assert.NotNull(Named<ComboBox>(window, "Global30"));
        Assert.NotNull(Named<ComboBox>(window, "Global19"));
        Assert.NotNull(Named<Button>(window, "DrumPlay"));
        Assert.Equal(1, Named<ComboBox>(window, "SettingsLanguage").SelectedIndex);
        Assert.Equal("Ajustes leídos de GP-200.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Refuses_without_connection_and_leaves_the_pedal_untouched()
    {
        var (window, host) = await Open(new Host { Connected = false });
        Assert.Equal(0, host.Reads);
        Assert.Equal("Conecta la GP-200 para leer o cambiar los ajustes.", Status(window));
        Click(window, "ReadSettings");
        await window.Idle();
        Assert.Equal(0, host.Reads);
        window.Close();

        (window, host) = await Open();
        host.Connected = false;
        Named<ComboBox>(window, "Global2").SelectedIndex = 2;
        await window.Idle();
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.Applied);
        Assert.Equal("Conecta la GP-200 para leer o cambiar los ajustes.", Status(window));
        Assert.Equal(1, Named<ComboBox>(window, "Global2").SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Refuses_while_a_live_edit_is_running()
    {
        var (window, host) = await Open();
        host.Busy = true;
        Named<ComboBox>(window, "Global2").SelectedIndex = 2;
        await window.Idle();
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.Applied);
        Assert.Equal("Espera a que termine la edición en vivo de la GP-200.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Declined_confirmation_writes_nothing()
    {
        var (window, host) = await Open(new Host { ConfirmAnswer = false });
        Named<ComboBox>(window, "Global2").SelectedIndex = 2;
        await window.Idle();
        Assert.Equal(["¿Enviar a la GP-200: Input Mode = 2?"], host.Confirmations);
        Assert.Empty(host.Applied);
        Assert.Equal("Cambio cancelado; no se envió nada.", Status(window));
        Assert.Equal(1, Named<ComboBox>(window, "Global2").SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Confirmed_write_sends_the_exact_change_and_shows_the_readback()
    {
        var (window, host) = await Open();
        Named<ComboBox>(window, "Global2").SelectedIndex = 2;
        await window.Idle();
        var expected = DeviceSettings.SetGlobal(2, 2);
        var change = Assert.Single(host.Applied);
        Assert.Equal(expected.Description, change.Description);
        Assert.Equal(expected.Record.Type, change.Record.Type);
        Assert.Equal(expected.Record.Value, change.Record.Value);
        Assert.Equal("Verificado: Input Mode = 2", Status(window));

        Commit(Named<TextBox>(window, "DrumTempo"), "140");
        await window.Idle();
        Assert.Equal(DeviceSettings.SetDrum(2, 140).Record.Value, host.Applied[^1].Record.Value);

        Click(window, "DrumPlay");
        await window.Idle();
        Assert.Equal("Drum Play", host.Applied[^1].Description);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_write_is_shown()
    {
        var (window, host) = await Open(new Host { FailWith = new IOException("El estado leído no confirma el ajuste.") });
        Named<ComboBox>(window, "Global2").SelectedIndex = 0;
        await window.Idle();
        Assert.Equal("El estado leído no confirma el ajuste.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Out_of_range_or_invalid_numbers_are_rejected_without_writing()
    {
        var (window, host) = await Open();
        Commit(Named<TextBox>(window, "DrumTempo"), "300");
        await window.Idle();
        Assert.Equal("Introduce un valor entre 40 y 250.", Status(window));
        Commit(Named<TextBox>(window, "DrumTempo"), "abc");
        await window.Idle();
        Assert.Equal("Introduce un valor entre 40 y 250.", Status(window));
        Commit(Named<TextBox>(window, "DrumTempo"), "100.5");
        await window.Idle();
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.Applied);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_language_switch_changes_the_window_text()
    {
        var (window, host) = await Open();
        Named<ComboBox>(window, "SettingsLanguage").SelectedIndex = 0;
        await window.Idle();
        Assert.Equal(["en"], host.Languages);
        Assert.Equal("en", UiText.Language);
        Assert.Equal("GP-200 · Settings", window.Title);
        Assert.Contains(Named<Button>(window, "ReadSettings").GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Read GP-200");
        Assert.Empty(host.Applied);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Settings_use_the_area_window_chrome()
    {
        var (window, _) = await Open();
        Assert.IsAssignableFrom<AreaView>(window);
        Assert.Contains(Named<Grid>(window, "AreaStatusBar").GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "SettingsStatus");
        // The header read button is plain (fable-review-areas.md G3); nothing in Settings is destructive.
        Assert.DoesNotContain("primary", Named<Button>(window, "ReadSettings").Classes);
        Assert.DoesNotContain(Controls(window).OfType<Button>(), b => b.Classes.Contains("danger"));
        Assert.True(Named<Border>(window, "AreaChip").IsVisible);
        window.Close();
    }

    static string[] NavLabels(Control window) =>
        Named<ListBox>(window, "SettingsNav").Items.OfType<ListBoxItem>().Select(i => i.Content as string ?? (i.Content as TextBlock)?.Text ?? "").ToArray();

    static readonly string[] SpanishNav =
        ["PEDALERA", "General", "EXP / Footswitch externo", "EQ global", "MIDI", "Lista MIDI", "Ritmos", "APP", "Idioma"];
    static readonly int[] TitleRows = [0, 7];

    // odd/tasks/fable-review-areas.md 2.9 (G1-G5, G8): header, navigation pane with every group, empty state.
    [AvaloniaFact]
    public async Task Settings_is_a_navigation_pane_with_every_group_and_an_empty_state_until_read()
    {
        var (window, host) = await Open(new Host { Connected = false });
        Assert.Equal("Ajustes", Named<TextBlock>(window, "AreaTitle").Text);
        Assert.Equal("Ajustes globales de la GP-200. Cada cambio se confirma y se verifica.", Named<TextBlock>(window, "AreaSubtitle").Text);
        Assert.NotNull(Named<Viewbox>(window, "AreaIcon"));
        Assert.Equal("GP-200 desconectada", Named<Border>(window, "AreaChip").GetLogicalDescendants().OfType<TextBlock>().Single().Text);
        Assert.Equal(900, window.DesignWidth);
        Assert.Equal(640, window.DesignHeight);

        // G3: header read button is plain with the 14 px read icon.
        var read = Named<Button>(window, "ReadSettings");
        Assert.Contains(Named<Grid>(window, "AreaHeader").GetLogicalDescendants().OfType<Button>(), b => b == read);
        Assert.Equal(14, read.GetLogicalDescendants().OfType<Viewbox>().Single().Width);

        // G1, G5 (S2 of studio-ai-area): the «Pedalera» section, then the «App» section with Language last; no placeholder "Ajustes" tab.
        var labels = NavLabels(window);
        Assert.Equal(SpanishNav, labels);
        var nav = Named<ListBox>(window, "SettingsNav");
        var title = (TextBlock)nav.Items.OfType<ListBoxItem>().ElementAt(0).Content!;
        Assert.Equal(10.5, title.FontSize);
        Assert.Equal(Avalonia.Media.FontWeight.Bold, title.FontWeight);
        Assert.Equal(UiTheme.Text2, title.Foreground);
        Assert.Equal(0.9, title.LetterSpacing);
        var pane = Named<Border>(window, "SettingsNavPane");
        Assert.Equal(UiTheme.Surface1, pane.Background);
        Assert.Equal(new Avalonia.Thickness(0, 0, 1, 0), pane.BorderThickness);
        Assert.Equal(new Avalonia.Thickness(0, 8), pane.Padding);
        Assert.Equal(200, pane.Bounds.Width, 0.5);
        var item = nav.Items.OfType<ListBoxItem>().ElementAt(1);
        Assert.Equal(30, item.Bounds.Height);
        Assert.Equal(12.5, item.FontSize);
        Assert.Equal(Avalonia.Media.FontWeight.SemiBold, item.FontWeight);

        // G4: empty state centred in the detail, with the amber read action (disabled while offline, K6.5).
        Assert.Equal(1, nav.SelectedIndex); // General: a section title is never the initial selection
        var empty = Named<StackPanel>(window, "SettingsEmpty");
        Assert.True(empty.IsEffectivelyVisible);
        Assert.Contains(empty.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Ajustes no leídos");
        var action = Named<Button>(window, "ReadSettingsEmpty");
        Assert.Contains("primary", action.Classes);
        Assert.False(action.IsEnabled);
        Assert.Single(Controls(window).OfType<Button>(), b => b.Classes.Contains("primary"));

        // Language never needs the pedal.
        nav.SelectedIndex = 8;
        Assert.False(empty.IsEffectivelyVisible);
        Assert.True(Named<ComboBox>(window, "SettingsLanguage").IsEffectivelyVisible);
        Assert.Equal(180, Named<ComboBox>(window, "SettingsLanguage").Width);
        window.Close();

        (window, _) = await Open(new Host { Connected = true, State = Settings() });
        Assert.DoesNotContain(Controls(window), c => c.Name == "SettingsEmpty" && c.IsEffectivelyVisible);
        window.Close();
    }

    // G6, G7: rows 32 high with 1 px separators, label left, control right-aligned (select 200, number 88 with its range on the left).
    [AvaloniaFact]
    public async Task Setting_rows_put_the_control_on_the_right()
    {
        var (window, _) = await Open();
        window.UpdateLayout();
        var combo = Named<ComboBox>(window, "Global2");
        Assert.Equal(200, combo.Width);
        var row = combo.FindAncestorOfType<DockPanel>()!;
        Assert.Equal(32, row.Bounds.Height, 0.5);
        Assert.Equal(row.Bounds.Width, combo.TranslatePoint(new Avalonia.Point(combo.Bounds.Width, 0), row)!.Value.X, 0.5);
        var label = row.Children.OfType<TextBlock>().First();
        Assert.Equal(12.5, label.FontSize);
        Assert.Equal(UiTheme.Text2, label.Foreground);
        var rows = (StackPanel)row.Parent!;
        Assert.Contains(rows.Children.OfType<Border>(), b => b.Height == 1 && b.Background == UiTheme.Line);

        Named<ListBox>(window, "SettingsNav").SelectedIndex = 6;
        var tempo = Named<TextBox>(window, "DrumTempo");
        Assert.Equal(88, tempo.Width);
        var host = (StackPanel)tempo.Parent!;
        var range = (TextBlock)host.Children[0];
        Assert.Equal(11, range.FontSize);
        Assert.Equal(UiTheme.Text3, range.Foreground);
        Assert.Equal(1, host.Children.IndexOf(tempo));
        Assert.Equal(Avalonia.Layout.HorizontalAlignment.Right, host.HorizontalAlignment);

        // G7: no action button is pinned to the left.
        Assert.NotEqual(Avalonia.Layout.HorizontalAlignment.Left, AreaControls.Action("X", "x").HorizontalAlignment);
        window.Close();
    }

    // odd/tasks/studio-ai-area.md S2, S3: titled sections instead of a bare separator, in both languages.
    [AvaloniaFact]
    public async Task Nav_groups_the_pages_in_the_Pedalera_and_App_sections()
    {
        var (window, _) = await Open();
        Assert.Equal(SpanishNav, NavLabels(window));
        window.Close();

        (window, _) = await Open(language: "en");
        Assert.Equal(["PEDAL", "General", "EXP / external footswitch", "Global EQ", "MIDI", "MIDI list", "Rhythms", "APP", "Language"], NavLabels(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Nav_section_titles_are_not_selectable_and_selection_skips_them()
    {
        var (window, _) = await Open();
        var nav = Named<ListBox>(window, "SettingsNav");
        var items = nav.Items.OfType<ListBoxItem>().ToArray();
        foreach (int row in TitleRows)
        {
            Assert.False(items[row].IsEnabled);
            Assert.False(items[row].Focusable);
            Assert.IsType<TextBlock>(items[row].Content);
        }
        Assert.All(items.Where((_, i) => !TitleRows.Contains(i)), i => Assert.True(i.IsEnabled && i.Focusable));

        // Forcing the selection onto a title moves it to the first item of that section.
        nav.SelectedIndex = 7;
        Assert.Equal(8, nav.SelectedIndex);
        nav.SelectedIndex = 0;
        Assert.Equal(1, nav.SelectedIndex);

        // Switching the language rebuilds the list and keeps the selection on a real item.
        nav.SelectedIndex = 6;
        Named<ComboBox>(window, "SettingsLanguage").SelectedIndex = 0;
        await window.Idle();
        Assert.Equal(6, nav.SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Every_nav_item_still_opens_its_own_page()
    {
        var (window, _) = await Open();
        var nav = Named<ListBox>(window, "SettingsNav");
        (int Row, string Marker)[] expected =
        [
            (1, "Global2"), (2, "Global12"), (3, "Global30"), (4, "Global14"), (5, "MidiListHint"), (6, "DrumTempo"), (8, "SettingsLanguage"),
        ];
        foreach (var (row, marker) in expected)
        {
            nav.SelectedIndex = row;
            Assert.Equal(row, nav.SelectedIndex);
            Assert.Contains(Controls(window), c => c.IsEffectivelyVisible && (c.Name == marker
                || (marker == "MidiListHint" && c is TextBlock { Text: { } t } && t.StartsWith("Referencia del manual", StringComparison.Ordinal))));
            Assert.Single(Named<Grid>(window, "SettingsPages").Children, c => c.IsVisible);
        }
        window.Close();
    }
}
