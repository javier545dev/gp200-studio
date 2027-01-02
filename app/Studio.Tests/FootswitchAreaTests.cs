using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Xunit;
using static Gp200.Replica.SettingsAreaTests;

namespace Gp200.Replica;

/// <summary>odd/tasks/visual-close.md T5 (S1-S4): footswitch assignments, driven through a fake device host.</summary>
[Collection("UiLanguage")]
public sealed class FootswitchAreaTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    sealed class Host : IFootswitchHost
    {
        public bool Connected { get; set; } = true;
        public bool Busy { get; set; }
        public bool IsMx42 { get; set; }
        public bool FollowTemplate { get; set; } = true;
        public DeviceSettings State { get; set; } = Settings(footswitch: (t, v) => { v[20] = 1; v[21] = 7; });
        public SceneTable Table { get; set; } = new(Enumerable.Range(0, 16).Select(i => i % 2 == 0 ? 27 : 0).ToArray(), 0);
        public int? SceneStatus { get; set; }
        public bool ConfirmAnswer { get; set; } = true;
        public Exception? FailWith { get; set; }
        public int Reads { get; private set; }
        public List<string> Confirmations { get; } = [];
        public List<string> Calls { get; } = [];
        public List<DeviceSettingChange> Applied { get; } = [];

        // odd/tasks/firmware-0.8.5.md T3: footswitch colors. null = the firmware has none (Custom 0.8.4).
        public PedalFootswitchColors? Colors { get; set; }
        public Exception? ColorReadFails { get; set; }
        public Exception? ColorWriteFails { get; set; }
        public int ColorReads { get; private set; }
        public List<byte[]> ColorWrites { get; } = [];

        public Task<bool> ConfirmAsync(string message) { Confirmations.Add(message); return Task.FromResult(ConfirmAnswer); }
        public Task<DeviceSettings> ReadSettingsAsync() { Reads++; return Task.FromResult(State); }
        public Task<SceneTable> ReadSceneTableAsync() => Task.FromResult(Table);
        public Task<int?> ReadSceneStatusAsync() => Task.FromResult(SceneStatus);
        public Task<int> SetSceneModeAsync(bool scenes)
        {
            Calls.Add($"scene-mode {scenes}");
            SceneStatus = scenes ? 0 : 4;
            return Task.FromResult(SceneStatus.Value);
        }
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change)
        {
            if (FailWith is not null) throw FailWith;
            Applied.Add(change);
            if (FollowTemplate && change.Record.Type == 0x1008 && change.Record.Value[0] == 24) State = Settings(fsTemplate: change.Record.Value[2]);
            return Task.FromResult(State);
        }
        public Task<DeviceSettings> ResetTemplateAsync(int template)
        {
            if (FailWith is not null) throw FailWith;
            Calls.Add($"reset {template}");
            return Task.FromResult(State);
        }
        public Task<PedalFootswitchColors?> ReadColorsAsync()
        {
            ColorReads++;
            if (ColorReadFails is not null) throw ColorReadFails;
            return Task.FromResult(Colors);
        }
        public Task<PedalFootswitchColors> ApplyColorsAsync(PedalFootswitchColors before, byte[] pairs)
        {
            if (ColorWriteFails is not null) throw ColorWriteFails;
            ColorWrites.Add(pairs);
            Colors = new PedalFootswitchColors(pairs, 0);
            return Task.FromResult(Colors);
        }
        public Task<SceneTable> SetSceneAsync(int slot, int action)
        {
            Calls.Add($"scene {slot} {action}");
            var actions = Table.Actions.ToArray();
            actions[slot] = action;
            Table = Table with { Actions = actions };
            return Task.FromResult(Table);
        }
    }

    static async Task<(FootswitchAreaWindow Window, Host Host)> Open(Host? host = null, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        host ??= new Host();
        var window = new FootswitchAreaWindow(host);
        window.Show();
        await window.Idle();
        return (window, host);
    }

    static string Status(Control window) => Named<TextBlock>(window, "FootswitchStatus").Text ?? "";

    [AvaloniaFact]
    public async Task Opens_a_stock_template_with_its_assignments()
    {
        var (window, host) = await Open();
        Assert.Equal(1, host.Reads);
        Assert.Equal("GP-200 · Asignación de footswitch", window.Title);
        var template = Named<ComboBox>(window, "FootswitchTemplate");
        Assert.Equal(3, template.ItemCount);
        Assert.Equal(0, template.SelectedIndex);
        Assert.Equal(1, Named<ComboBox>(window, "Fs0Tap").SelectedIndex);
        Assert.Equal(7, Named<ComboBox>(window, "Fs0Hold").SelectedIndex);
        Assert.NotNull(Named<ComboBox>(window, "Fs7Hold"));
        Assert.NotNull(Named<ComboBox>(window, "Combo3"));
        Assert.NotNull(Named<ComboBox>(window, "Global35"));
        Assert.NotNull(Named<Button>(window, "ResetTemplate"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Opens_scene_assignments_on_the_custom_profile()
    {
        var (window, _) = await Open(new Host { IsMx42 = true, SceneStatus = 0 });
        var template = Named<ComboBox>(window, "FootswitchTemplate");
        Assert.Equal(4, template.ItemCount);
        Assert.Equal(3, template.SelectedIndex);
        Assert.Equal(27, Named<ComboBox>(window, "Scene0Tap").SelectedIndex);
        Assert.DoesNotContain(SettingsAreaTests.Controls(window), c => c.Name == "ResetTemplate");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Refuses_without_connection_and_leaves_the_pedal_untouched()
    {
        var (window, host) = await Open(new Host { Connected = false });
        Assert.Equal(0, host.Reads);
        Assert.Equal("GP-200 desconectada.", Status(window));
        window.Close();

        (window, host) = await Open();
        host.Connected = false;
        Named<ComboBox>(window, "Fs0Tap").SelectedIndex = 7;
        Click(window, "ResetTemplate");
        await window.Idle();
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.Applied);
        Assert.Empty(host.Calls);
        Assert.Equal("Conecta la GP-200 para leer o cambiar los ajustes.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Refuses_while_a_live_edit_is_running()
    {
        var (window, host) = await Open();
        host.Busy = true;
        Named<ComboBox>(window, "Fs0Tap").SelectedIndex = 7;
        await window.Idle();
        Assert.Empty(host.Applied);
        Assert.Equal("Espera a que termine la edición en vivo de la GP-200.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Declined_confirmation_writes_nothing()
    {
        var (window, host) = await Open(new Host { ConfirmAnswer = false });
        Named<ComboBox>(window, "Fs0Tap").SelectedIndex = 7;
        await window.Idle();
        Click(window, "ResetTemplate");
        await window.Idle();
        Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex = 1;
        await window.Idle();
        Assert.Equal(3, host.Confirmations.Count);
        Assert.Equal("¿Enviar a la GP-200: FS 1/1 = Tuner?", host.Confirmations[0]);
        Assert.Equal("¿Restablecer las asignaciones de Modo Patch? Se guardará una copia previa en Backups.", host.Confirmations[1]);
        Assert.Equal("¿Cambiar la plantilla de footswitch a Modo Stomp?", host.Confirmations[2]);
        Assert.Empty(host.Applied);
        Assert.Empty(host.Calls);
        Assert.Equal(1, Named<ComboBox>(window, "Fs0Tap").SelectedIndex);
        Assert.Equal(0, Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Confirmed_writes_call_the_services_with_the_exact_arguments()
    {
        var (window, host) = await Open();
        Named<ComboBox>(window, "Fs0Tap").SelectedIndex = 7;
        await window.Idle();
        var expected = DeviceSettings.SetFootswitch(0, 0, 7);
        Assert.Equal(expected.Record.Value, Assert.Single(host.Applied).Record.Value);
        Assert.Equal("Verificado: FS 1/1 = Tuner", Status(window));

        Click(window, "ResetTemplate");
        await window.Idle();
        Assert.Equal(["reset 0"], host.Calls);

        Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex = 2;
        await window.Idle();
        Assert.Equal(DeviceSettings.SetGlobal(24, 2).Record.Value, host.Applied[^1].Record.Value);
        Assert.Equal("Modo Footswitch confirmado.", Status(window));
        Assert.Equal(2, Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Scene_mode_and_scene_assignments_use_the_scene_services()
    {
        var (window, host) = await Open(new Host { IsMx42 = true, SceneStatus = 4 });
        Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex = 3;
        await window.Idle();
        Assert.Equal(["scene-mode True"], host.Calls);
        Assert.Empty(host.Applied);
        Assert.Equal(3, Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex);

        Named<ComboBox>(window, "Scene0Hold").SelectedIndex = 28;
        await window.Idle();
        Assert.Equal("scene 1 28", host.Calls[^1]);
        Assert.Equal("Asignación comprobada.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Failures_and_unconfirmed_readback_are_shown()
    {
        var (window, host) = await Open(new Host { FailWith = new IOException("Otra plantilla cambió durante el reset.") });
        Click(window, "ResetTemplate");
        await window.Idle();
        Assert.Equal("Otra plantilla cambió durante el reset.", Status(window));
        window.Close();

        (window, host) = await Open(new Host { FollowTemplate = false });
        Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex = 1;
        await window.Idle();
        Assert.Equal("La plantilla releída no coincide con el modo pedido.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Shows_english_text_when_the_editor_is_in_english()
    {
        var (window, _) = await Open(language: "en");
        Assert.Equal("GP-200 · Footswitch assignments", window.Title);
        Assert.Equal("Patch Mode", Named<ComboBox>(window, "FootswitchTemplate").SelectedItem);
        window.Close();
    }

    // The drum pattern actions read "Patrón +/−" upstream, easy to confuse with Preset +/− (Patch +/−): Studio says "Patrón de batería".
    [Theory]
    [InlineData("es", "Drum Patch +", "Patrón de batería +")]
    [InlineData("es", "Drum Patch −", "Patrón de batería −")]
    [InlineData("es", "Patch +", "Preset +")]
    [InlineData("en", "Drum Patch +", "Drum Patch +")]
    [InlineData("en", "Drum Patch −", "Drum Patch −")]
    public void The_drum_pattern_actions_are_told_apart_from_the_preset_actions(string language, string action, string expected)
    {
        MacText.SetLanguage(language, persist: false);
        Assert.Equal(expected, MacText.FootswitchAction(action));
    }

    [AvaloniaFact]
    public async Task The_assignment_and_scene_pickers_show_the_drum_pattern_texts()
    {
        var (window, _) = await Open(new Host { IsMx42 = true, SceneStatus = 0 });
        var scene = Named<ComboBox>(window, "Scene0Tap");
        Assert.Contains(scene.Items.Cast<object>().Select(i => i.ToString()), t => t!.Contains("Patrón de batería +", StringComparison.Ordinal));
        Assert.Contains(scene.Items.Cast<object>().Select(i => i.ToString()), t => t!.Contains("Patrón de batería −", StringComparison.Ordinal));
        Assert.DoesNotContain(scene.Items.Cast<object>().Select(i => i.ToString()), t => t == "Patrón +" || t!.Contains("Patrón +)", StringComparison.Ordinal));
        Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex = 0;
        await window.Idle();
        var fs = Named<ComboBox>(window, "Fs0Tap");
        Assert.Equal("Patrón de batería +", fs.Items.Cast<object>().ElementAt(18));
        Assert.Equal("Patrón de batería −", fs.Items.Cast<object>().ElementAt(19));
        Assert.Equal("Preset +", fs.Items.Cast<object>().ElementAt(11));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_english_pickers_keep_the_drum_pattern_texts()
    {
        var (window, _) = await Open(language: "en");
        var fs = Named<ComboBox>(window, "Fs0Tap");
        Assert.Equal("Drum Patch +", fs.Items.Cast<object>().ElementAt(18));
        Assert.Equal("Drum Patch −", fs.Items.Cast<object>().ElementAt(19));
        window.Close();
    }

    static IEnumerable<string?> Texts(Control root) => root.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text);

    [AvaloniaFact]
    public async Task Before_reading_the_body_is_one_empty_state_with_the_amber_read()
    {
        // W1 + W3 offline: empty state with a disabled amber read and the connect text; status "GP-200 desconectada.".
        var (window, host) = await Open(new Host { Connected = false });
        Assert.Equal("Footswitch", Named<TextBlock>(window, "AreaTitle").Text);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Viewbox>(), v => v.Name == "AreaIcon");
        Assert.Equal("Qué hace cada footswitch en TAP y en HOLD", Named<TextBlock>(window, "AreaSubtitle").Text);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Border>(), b => b.Name == "AreaChip");
        var empty = Named<StackPanel>(window, "FootswitchEmpty");
        Assert.Equal(320, empty.MaxWidth);
        Assert.Equal(HorizontalAlignment.Center, empty.HorizontalAlignment);
        Assert.Equal(VerticalAlignment.Center, empty.VerticalAlignment);
        Assert.Equal(["Ajustes no leídos", "Conecta la GP-200 en la ventana principal primero."], empty.Children.OfType<TextBlock>().Select(t => t.Text));
        var action = Named<Button>(window, "ReadFootswitchEmpty");
        Assert.Contains("primary", action.Classes);
        Assert.False(action.IsEnabled);
        Assert.Equal("Leer GP-200", action.Content);
        Assert.DoesNotContain(Controls(window).OfType<Border>(), b => b.CornerRadius.TopLeft == 10 && b.Background == UiTheme.Surface1 && b.Name != "AreaFooter");
        Assert.Equal("GP-200 desconectada.", Status(window));
        Assert.Equal(0, host.Reads);
        window.Close();

        // W3 connected and not read yet: "Ajustes no leídos." and the read text; the amber read reads.
        MacText.SetLanguage("es", persist: false);
        host = new Host();
        var unread = new FootswitchAreaWindow(host);
        Assert.Equal("Ajustes no leídos.", Status(unread));
        Assert.Contains("Lee la GP-200 para ver y cambiar sus footswitches.", Texts(Named<StackPanel>(unread, "FootswitchEmpty")));
        Assert.True(Named<Button>(unread, "ReadFootswitchEmpty").IsEnabled);
        Click(unread, "ReadFootswitchEmpty");
        await unread.Idle();
        Assert.Equal(1, host.Reads);
        Assert.DoesNotContain(Controls(unread), c => c.Name == "FootswitchEmpty");
        unread.Close();
    }

    [AvaloniaFact]
    public async Task After_reading_a_toolbar_row_and_tiles_that_are_the_cards()
    {
        var (window, _) = await Open();
        Assert.NotNull(Named<ScrollViewer>(window, "AreaScroll"));
        // W7: toolbar row, height 30, FS Mode (120), Template (160), Reset on the right; no card around it.
        var toolbar = Named<Grid>(window, "FootswitchToolbar");
        Assert.Equal(30, toolbar.Height);
        Assert.Equal(120, Named<ComboBox>(window, "Global35").Width);
        Assert.Equal(160, Named<ComboBox>(window, "FootswitchTemplate").Width);
        var reset = Named<Button>(window, "ResetTemplate");
        Assert.Equal(toolbar.ColumnDefinitions.Count - 1, Grid.GetColumn(reset));
        Assert.Same(toolbar, reset.Parent);
        Assert.IsNotType<Border>(toolbar.Parent);
        // W4: 4 star columns, gap 10; each tile is a card (s1, line, radius 10, padding 12).
        var tiles = Named<Grid>(window, "FootswitchTiles");
        Assert.Equal("1*,1*,1*,1*", tiles.ColumnDefinitions.ToString());
        Assert.Equal((10, 10), (tiles.ColumnSpacing, tiles.RowSpacing));
        Assert.Equal(8, tiles.Children.Count);
        var tile = Assert.IsType<Border>(tiles.Children[0]);
        Assert.Equal((UiTheme.Surface1, UiTheme.Line, 10.0, 12.0), (tile.Background, tile.BorderBrush, tile.CornerRadius.TopLeft, tile.Padding.Left));
        Assert.IsNotType<Border>(tiles.Parent);
        // W5: title and TAP/HOLD as caps; the select stretches.
        var caps = tile.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.FontSize == 10.5).ToList();
        Assert.Equal(["FS 1", "TAP", "HOLD"], caps.Select(t => t.Text));
        Assert.Equal(40, caps[1].Width);
        var tap = Named<ComboBox>(window, "Fs0Tap");
        Assert.True(double.IsNaN(tap.Width));
        Assert.Equal(HorizontalAlignment.Stretch, tap.HorizontalAlignment);
        Assert.Equal("1*,1*,1*,1*", Named<Grid>(window, "FootswitchCombinations").ColumnDefinitions.ToString());
        Assert.Contains("FOOTSWITCHES", Texts(window));
        Assert.Contains("COMBINACIONES", Texts(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_scene_hint_is_a_notice()
    {
        var (window, _) = await Open(new Host { IsMx42 = true, SceneStatus = 0 });
        var hint = Controls(window).OfType<TextBlock>().Single(t => t.Text?.StartsWith("Scene FS · ", StringComparison.Ordinal) == true);
        var notice = Assert.IsType<Border>(hint.Parent);
        Assert.Equal(7, notice.CornerRadius.TopLeft);
        Assert.Equal(11, hint.FontSize);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Footswitch_uses_the_area_window_chrome()
    {
        var (window, _) = await Open();
        Assert.IsAssignableFrom<AreaView>(window);
        Assert.Contains(Named<Grid>(window, "AreaStatusBar").GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "FootswitchStatus");
        // W2 + studio-area-header-cleanup.md S3: the header reload is plain, icon-only (14 px), named «Recargar».
        var read = Named<Button>(window, "ReadFootswitch");
        Assert.DoesNotContain("primary", read.Classes);
        Assert.Equal(14, Assert.Single(read.GetLogicalDescendants().OfType<Viewbox>()).Width);
        Assert.Empty(read.GetLogicalDescendants().OfType<TextBlock>());
        Assert.Equal("Recargar", ToolTip.GetTip(read));
        Assert.Equal("Recargar", Avalonia.Automation.AutomationProperties.GetName(read));
        // W6: resetting a template opens a confirmation, so the button is red text, not the solid danger.
        Assert.Contains("danger-text", Named<Button>(window, "ResetTemplate").Classes);
        Assert.DoesNotContain("danger", Named<Button>(window, "ResetTemplate").Classes);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Border>(), b => b.Name == "AreaChip");
        window.Close();
    }

    // studio-area-header-cleanup.md S3: icon-only reload in both languages, same action as the former «Leer GP-200».
    [AvaloniaTheory]
    [InlineData("es", "Recargar")]
    [InlineData("en", "Reload")]
    public async Task The_header_reload_is_icon_only_with_a_localized_name_and_reads_again(string language, string name)
    {
        var (window, host) = await Open(language: language);
        var read = Named<Button>(window, "ReadFootswitch");
        Assert.Contains(Named<Grid>(window, "AreaHeader").GetLogicalDescendants().OfType<Button>(), b => b == read);
        Assert.Empty(read.GetLogicalDescendants().OfType<TextBlock>());
        Assert.Equal(name, ToolTip.GetTip(read));
        Assert.Equal(name, Avalonia.Automation.AutomationProperties.GetName(read));
        int reads = host.Reads;
        read.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await window.Idle();
        Assert.Equal(reads + 1, host.Reads);
        window.Close();
    }

    // ---------- odd/tasks/firmware-0.8.5.md T3 (S4, S5): footswitch ON/OFF colors ----------

    static SceneTable Wide(int? value = null, int at = 0)
    {
        var actions = Enumerable.Range(0, 22).Select(i => i % 2 == 0 ? 27 : 0).ToArray();
        if (value is { } v) actions[at] = v;
        return new SceneTable(actions, 0);
    }

    /// <summary>A Custom pedal with universal scenes (22 assignments) and, when <paramref name="pairs"/> is given, the 0.8.5 colors.</summary>
    static Host Custom(byte[]? pairs = null, int status = 0) => new()
    {
        IsMx42 = true, SceneStatus = 4, Table = Wide(),
        Colors = pairs is null ? null : new PedalFootswitchColors(pairs, status),
    };

    static IReadOnlyList<string> Names(ComboBox combo) => [.. combo.Items.Cast<FootswitchColorChoice>().Select(c => c.Name)];

    [AvaloniaFact]
    public async Task Custom_0_8_4_has_no_color_pickers_and_nothing_is_written()
    {
        // The pedal answers the color question like upstream's assignment-only SFU2: null. The area is the 0.8.4 area.
        var (window, host) = await Open(Custom());
        Assert.Equal(1, host.ColorReads);
        Assert.DoesNotContain(SettingsAreaTests.Controls(window), c => c.Name is { } n && n.StartsWith("Led", StringComparison.Ordinal));
        Assert.DoesNotContain(Texts(window), t => t?.Contains("LED", StringComparison.Ordinal) == true);
        Assert.Empty(host.ColorWrites);
        Assert.Equal("Asignaciones leídas de GP-200.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Colors_are_only_asked_when_upstream_asks_them()
    {
        // UI/FootswitchColorSettings.cs:28: only on a Custom pedal whose Scene FS table is ready with 22 assignments.
        var (window, host) = await Open(new Host { IsMx42 = true, SceneStatus = 4, Colors = new PedalFootswitchColors(new byte[8], 0) }); // 16 assignments
        Assert.Equal(0, host.ColorReads);
        Assert.DoesNotContain(SettingsAreaTests.Controls(window), c => c.Name is { } n && n.StartsWith("Led", StringComparison.Ordinal));
        window.Close();

        (window, host) = await Open(new Host { IsMx42 = false, Table = Wide(), Colors = new PedalFootswitchColors(new byte[8], 0) }); // Stock profile
        Assert.Equal(0, host.ColorReads);
        window.Close();

        var notReady = Custom([0, 0, 0, 0, 0, 0, 0, 0]);
        notReady.Table = new SceneTable(Wide().Actions, 3); // Scene FS not ready
        (window, host) = await Open(notReady);
        Assert.Equal(0, host.ColorReads);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Custom_0_8_5_shows_each_footswitch_ON_and_OFF_color_read_from_the_pedal()
    {
        byte[] pairs = [0x12, 0x53, 0x00, 0x08, 0x91, 0, 0, 0x87];
        var (window, host) = await Open(Custom(pairs));
        Assert.Equal(1, host.ColorReads);
        for (int i = 0; i < 8; i++)
        {
            Assert.Equal(pairs[i] & 15, Named<ComboBox>(window, $"Led{i}On").SelectedIndex);
            Assert.Equal(pairs[i] >> 4, Named<ComboBox>(window, $"Led{i}Off").SelectedIndex);
        }
        Assert.Equal(["Por defecto", "Apagado", "Rojo", "Verde", "Amarillo", "Azul", "Magenta", "Cian", "Blanco"], Names(Named<ComboBox>(window, "Led0On")));
        // OFF "Auto" (9) is shown where the pedal has it, and only there.
        Assert.Equal(10, Named<ComboBox>(window, "Led4Off").ItemCount);
        Assert.Equal("Auto", Names(Named<ComboBox>(window, "Led4Off"))[9]);
        Assert.Equal(9, Named<ComboBox>(window, "Led4Off").SelectedIndex);
        Assert.Equal(9, Named<ComboBox>(window, "Led0Off").ItemCount);
        Assert.Equal(0xff8077u, Assert.IsType<FootswitchColorChoice>(Named<ComboBox>(window, "Led0On").Items.Cast<object>().ElementAt(2)).Rgb);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_color_pickers_follow_the_footswitch_in_every_template_and_say_they_are_shared()
    {
        var (window, host) = await Open(Custom(new byte[8]));
        Assert.Equal(0, Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex);
        Assert.NotNull(Named<ComboBox>(window, "Led7On"));
        Assert.Contains(Texts(window), t => t?.Contains("comunes a todos los modos", StringComparison.Ordinal) == true);
        window.Close();

        var scenes = Custom(new byte[8]);
        scenes.SceneStatus = 0;
        (window, _) = await Open(scenes);
        Assert.Equal(3, Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex);
        Assert.NotNull(Named<ComboBox>(window, "Led0On"));
        Assert.NotNull(Named<ComboBox>(window, "Scene0Tap"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Changing_a_color_asks_writes_every_pair_once_and_shows_the_verified_result()
    {
        byte[] pairs = [0x12, 0x53, 0, 0, 0, 0, 0, 0];
        var (window, host) = await Open(Custom(pairs));
        Named<ComboBox>(window, "Led2On").SelectedIndex = 5; // Blue
        await window.Idle();
        Assert.Equal("¿Enviar a la GP-200: Color ON de FS 3: Azul?", Assert.Single(host.Confirmations));
        Assert.Equal([0x12, 0x53, 0x05, 0, 0, 0, 0, 0], Assert.Single(host.ColorWrites));
        Assert.Equal("Verificado: Color ON de FS 3: Azul", Status(window));
        Assert.Equal(5, Named<ComboBox>(window, "Led2On").SelectedIndex);
        Assert.Equal(0x12, host.Colors!.Pairs[0]);

        Named<ComboBox>(window, "Led0Off").SelectedIndex = 4; // Yellow
        await window.Idle();
        Assert.Equal([0x42, 0x53, 0x05, 0, 0, 0, 0, 0], host.ColorWrites[^1]);
        Assert.Equal(2, host.ColorWrites.Count);
        Assert.Empty(host.Applied);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_declined_color_change_sends_nothing_and_puts_the_picker_back()
    {
        var host = Custom([0x12, 0, 0, 0, 0, 0, 0, 0]);
        host.ConfirmAnswer = false;
        var (window, _) = await Open(host);
        Named<ComboBox>(window, "Led0On").SelectedIndex = 7;
        await window.Idle();
        Assert.Single(host.Confirmations);
        Assert.Empty(host.ColorWrites);
        Assert.Equal("Cambio cancelado; no se envió nada.", Status(window));
        Assert.Equal(2, Named<ComboBox>(window, "Led0On").SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Color_changes_are_refused_while_a_live_edit_runs()
    {
        var host = Custom(new byte[8]);
        var (window, _) = await Open(host);
        host.Busy = true;
        Named<ComboBox>(window, "Led0On").SelectedIndex = 3;
        await window.Idle();
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.ColorWrites);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_color_write_is_shown_and_asks_for_a_new_read_without_retrying()
    {
        var host = Custom(new byte[8]);
        host.ColorWriteFails = new IOException("La lectura de colores LED no coincide. Vuelve a leer antes de reintentar.");
        var (window, _) = await Open(host);
        Named<ComboBox>(window, "Led1Off").SelectedIndex = 2;
        await window.Idle();
        Assert.Equal("La lectura de colores LED no coincide. Vuelve a leer antes de reintentar.", Status(window));
        Assert.Empty(host.ColorWrites);
        Assert.Equal(1, host.ColorReads); // never re-read or re-sent on its own
        Assert.DoesNotContain(SettingsAreaTests.Controls(window), c => c.Name == "Led1Off"); // the area asks to read again first
        window.Close();
    }

    [AvaloniaFact]
    public async Task Colors_busy_on_the_pedal_show_a_notice_and_no_pickers()
    {
        var (window, host) = await Open(Custom(new byte[8], status: 3));
        Assert.DoesNotContain(SettingsAreaTests.Controls(window), c => c.Name is { } n && n.StartsWith("Led", StringComparison.Ordinal));
        Assert.Contains(Texts(window), t => t?.StartsWith("Colores no disponibles.", StringComparison.Ordinal) == true);
        Assert.Empty(host.ColorWrites);
        window.Close();

        var broken = Custom(new byte[8]);
        broken.ColorReadFails = new InvalidDataException("Respuesta de colores LED inválida.");
        (window, _) = await Open(broken);
        Assert.Contains(Texts(window), t => t?.StartsWith("No se pudieron leer los colores LED. Respuesta de colores LED inválida.", StringComparison.Ordinal) == true);
        Assert.NotNull(Named<ComboBox>(window, "Fs0Tap"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_color_picker_texts_are_translated()
    {
        var (window, host) = await Open(Custom([0x12, 0, 0, 0, 0, 0, 0, 0]), language: "en");
        Assert.Equal(["Default", "Off", "Red", "Green", "Yellow", "Blue", "Magenta", "Cyan", "White"], Names(Named<ComboBox>(window, "Led0On")));
        Assert.Contains(Texts(window), t => t?.Contains("shared by every mode", StringComparison.Ordinal) == true);
        Named<ComboBox>(window, "Led0On").SelectedIndex = 3;
        await window.Idle();
        Assert.Equal("Send to the GP-200: ON color of FS 1: Green?", Assert.Single(host.Confirmations));
        Assert.Equal("Verified: ON color of FS 1: Green", Status(window));
        window.Close();
    }

    // Upstream 0.8.5 no longer writes "Inherit" (63): SceneFootswitchProtocol.Request refuses it. A stored 63 is shown as the assignment it inherits.
    [AvaloniaFact]
    public async Task An_inherited_scene_assignment_shows_the_assignment_it_inherits_and_inherit_is_not_offered()
    {
        var host = Custom(null);
        host.SceneStatus = 0;
        host.Table = Wide(63, at: 0);
        var (window, _) = await Open(host);
        var tap = Named<ComboBox>(window, "Scene0Tap");
        Assert.Equal("Usuario · CTRL 1", tap.SelectedItem);
        Assert.DoesNotContain("Heredar", tap.Items.Cast<object>().Select(i => i?.ToString()));
        Assert.True(tap.IsEnabled);
        Named<ComboBox>(window, "Scene0Hold").SelectedIndex = 28;
        await window.Idle();
        Assert.Equal("scene 1 28", host.Calls[^1]); // other slots still write

        tap.SelectedIndex = tap.ItemCount - 1; // the display row is not a choice
        await window.Idle();
        Assert.DoesNotContain(host.Calls, c => c == "scene 0 63");
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_inherited_EXT_assignment_names_the_EXT_footswitch_and_english_is_translated()
    {
        var host = Custom(null);
        host.SceneStatus = 0;
        host.Table = Wide(63, at: 20);
        var (window, _) = await Open(host, language: "en");
        Assert.Equal("EXT · None", Named<ComboBox>(window, "SceneExtra4").SelectedItem);
        window.Close();
    }
}
