using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/studio-header-polish.md T1 (S1-S5): grouped header, Guardar icon, no language switch, custom "…" dropdown.</summary>
[Collection("UiLanguage")]
public sealed class HeaderPolishTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly List<string> temp = [];
    public void Dispose()
    {
        UiText.Language = original;
        foreach (var path in temp) if (File.Exists(path)) File.Delete(path);
    }

    static EditorWindow Open(double width = 1440, double height = 900, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = width, Height = height };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static void Press(Control target, Key key) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = target });

    static string LabelOf(Button row) => row.GetVisualDescendants().OfType<TextBlock>().First().Text!;

    static double Left(Control c, Control relativeTo) => c.TranslatePoint(new Point(0, 0), relativeTo)!.Value.X;
    static double Right(Control c, Control relativeTo) => Left(c, relativeTo) + c.Bounds.Width;
    static double CenterY(Control c, Control relativeTo) => c.TranslatePoint(new Point(0, c.Bounds.Height / 2), relativeTo)!.Value.Y;

    string TempPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gp200-header-{Guid.NewGuid():N}.prst");
        temp.Add(path);
        return path;
    }

    static async Task<bool> WaitFor(Func<bool> condition)
    {
        for (int i = 0; i < 100 && !condition(); i++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
        return condition();
    }

    // ---- S1: groups ---------------------------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_header_right_side_is_two_groups_split_by_one_separator()
    {
        var window = Open();
        var header = Named<Control>(window, "HeaderBar");
        var connection = Named<Panel>(window, "HeaderConnectionGroup");
        var separator = Named<Control>(window, "HeaderSeparator");
        var document = Named<Panel>(window, "HeaderDocumentGroup");

        // Connection: the one status + Conectar control, Reiniciar ahora; document: Guardar, the "…" button. In that order.
        Assert.Equal(["ConnectButton", "RestartNow"],
            connection.GetVisualDescendants().OfType<Control>().Select(c => c.Name).Where(n => n is "ConnectionChip" or "ConnectionPill" or "ConnectButton" or "RestartNow").ToList());
        Assert.Equal(["SaveButton", "MoreMenu"],
            document.GetVisualDescendants().OfType<Button>().Select(c => c.Name).Where(n => !string.IsNullOrEmpty(n)).ToList());
        Assert.DoesNotContain(document.GetVisualDescendants().OfType<Control>(), c => c.Name is "ConnectButton" or "ConnectionChip" or "ConnectionPill");

        // Left to right: connection | separator | document, the separator between them and nothing else after the document.
        Assert.True(Right(connection, header) <= Left(separator, header) + 0.5, "connection group must end before the separator");
        Assert.True(Right(separator, header) <= Left(document, header) + 0.5, "document group must start after the separator");
        Assert.Equal(1, separator.Bounds.Width, 1);
        Assert.Single(header.GetVisualDescendants().OfType<Control>(), c => c.Name == "HeaderSeparator");
        Assert.True(Right(document, header) <= header.Bounds.Width, "the document group stays inside the header");
        window.Close();
    }

    [AvaloniaFact]
    public void Header_actions_share_the_same_height_and_centre_line()
    {
        var window = Open();
        var header = Named<Control>(window, "HeaderBar");
        var controls = new Control[]
        {
            Named<Control>(window, "ConnectButton"), Named<Control>(window, "SaveButton"), Named<Control>(window, "MoreMenu"),
        };
        foreach (var button in controls) Assert.Equal(30, button.Bounds.Height, 1);
        var centre = CenterY(controls[0], header);
        foreach (var control in controls.Concat([Named<Control>(window, "HeaderSeparator")]))
            Assert.Equal(centre, CenterY(control, header), 1);
        // One gap rule inside the document group (8); the connection group is a single control + Reiniciar ahora.
        var gapDocument = Left(controls[2], header) - Right(controls[1], header);
        Assert.Equal(8, gapDocument, 1);
        window.Close();
    }

    // ---- S2: Guardar icon ---------------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Guardar_shows_a_save_line_icon_and_its_label()
    {
        var window = Open();
        var save = Named<Button>(window, "SaveButton");
        Assert.Equal("Guardar", SceneBarTests.TextOf(save));
        var viewbox = Assert.Single(save.GetVisualDescendants().OfType<Viewbox>());
        Assert.Equal(16, viewbox.Bounds.Width, 1);
        var path = Assert.Single(viewbox.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        Assert.Equal(Geometry.Parse(Icons.Save).Bounds, path.Data!.Bounds);
        Assert.Equal(1.5, path.StrokeThickness);
        Assert.Null(path.Fill); // a line icon, like the rest of Icons
        // Same button rules as the other header buttons (section 10): 30 high, not amber.
        Assert.Equal(30, save.Bounds.Height, 1);
        Assert.DoesNotContain("primary", save.Classes);
        Assert.True(Left(viewbox, save) < Left(save.GetVisualDescendants().OfType<TextBlock>().Single(), save), "the icon comes before the label");
        window.Close();
    }

    [AvaloniaFact]
    public void Guardar_keeps_its_icon_after_switching_to_english()
    {
        var window = Open();
        window.SwitchLanguageForTest();
        window.UpdateLayout();
        var save = Named<Button>(window, "SaveButton");
        Assert.Equal("Save", SceneBarTests.TextOf(save));
        Assert.Single(save.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        window.Close();
    }

    // ---- S3: language lives in Settings -------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_header_has_no_language_switch()
    {
        var window = Open();
        var header = Named<Control>(window, "HeaderBar");
        Assert.DoesNotContain(header.GetVisualDescendants().OfType<Button>(), b => SceneBarTests.TextOf(b) is "ES" or "EN");
        Assert.DoesNotContain(header.GetVisualDescendants().OfType<TextBlock>(), t => t.Text is "ES" or "EN");
        Assert.DoesNotContain(header.GetVisualDescendants().OfType<Control>(), c => Avalonia.Automation.AutomationProperties.GetName(c) is "Idioma" or "Language");
        Assert.Null(typeof(EditorWindow).GetField("LanguageButton", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Ajustes_Idioma_still_switches_the_whole_window_live()
    {
        var window = Open();
        window.PersistLanguageChoice = false; // never write the user's real preferences
        window.SettingsReadForTest = () => Task.FromResult(SettingsAreaTests.Settings()); // never open MIDI
        Assert.Equal("Guardar", SceneBarTests.TextOf(Named<Button>(window, "SaveButton")));
        Assert.True(await window.NavigateAsync("SettingsWindow"));
        var settings = Assert.IsType<SettingsAreaWindow>(window.ActiveArea);
        await settings.Idle();
        var combo = SettingsAreaTests.Named<ComboBox>(settings, "SettingsLanguage");
        Assert.Equal(1, combo.SelectedIndex); // Español

        combo.SelectedIndex = 0; // English
        await settings.Idle();
        window.UpdateLayout();

        Assert.Equal("en", UiText.Language);
        Assert.Equal("Save", SceneBarTests.TextOf(Named<Button>(window, "SaveButton")));
        Assert.Equal("Connect", SceneBarTests.TextOf(Named<Button>(window, "ConnectButton")));
        window.Close();
    }

    // ---- S4: custom dropdown ------------------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_more_menu_has_no_native_flyout_and_opens_a_custom_dropdown()
    {
        var window = Open();
        var more = Named<Button>(window, "MoreMenu");
        Assert.Null(more.Flyout);
        var menu = Assert.IsType<HeaderMenu>(window.MoreMenuControl);
        Assert.False(menu.IsOpen);

        Click(more);

        Assert.True(menu.IsOpen);
        Assert.True(menu.Popup.IsOpen);
        Assert.Same(menu.Frame, menu.Popup.Child);
        Assert.Same(more, menu.Popup.PlacementTarget ?? menu.Anchor);
        Assert.Equal(Avalonia.Controls.PlacementMode.BottomEdgeAlignedRight, menu.Popup.Placement);
        Assert.True(menu.Popup.IsLightDismissEnabled);
        Assert.Empty(menu.Frame.GetVisualDescendants().OfType<MenuItem>()); // no native menu parts
        window.Close();
    }

    [AvaloniaFact]
    public void The_dropdown_is_drawn_with_the_app_theme()
    {
        var window = Open();
        Click(Named<Button>(window, "MoreMenu"));
        var frame = window.MoreMenuControl!.Frame;
        Assert.Same(UiTheme.Surface1, frame.Background);
        Assert.Same(UiTheme.Line2, frame.BorderBrush);
        Assert.Equal(new Thickness(1), frame.BorderThickness);
        Assert.True(frame.CornerRadius.TopLeft >= 8);
        Assert.Equal(1, frame.BoxShadow.Count);
        Assert.Equal("Más acciones", AutomationNameOf(frame));
        window.Close();
    }

    static string? AutomationNameOf(Control control) => Avalonia.Automation.AutomationProperties.GetName(control);

    [AvaloniaFact]
    public void The_dropdown_lists_the_seven_items_in_order_with_icons_and_two_separators()
    {
        var window = Open();
        var menu = window.MoreMenuControl!;
        Click(Named<Button>(window, "MoreMenu"));
        Assert.Equal(["Importar", "Guardar como", "Exportar", "Deshacer", "Rehacer", "Respaldar los 256 presets", "Restaurar un respaldo…"], menu.Rows.Select(LabelOf).ToList());
        Assert.Equal(7, menu.Items.Count);
        // Every row: a 16 px line icon before its label. No shortcut hint column text: none of these actions has a real shortcut.
        foreach (var row in menu.Rows)
        {
            var viewbox = Assert.Single(row.GetVisualDescendants().OfType<Viewbox>());
            Assert.Equal(16, viewbox.Width);
            Assert.Single(row.GetVisualDescendants().OfType<TextBlock>());
        }
        // A separator sits between Exportar and Deshacer, another one before the backup group.
        var stack = Assert.IsAssignableFrom<Panel>(menu.Rows[0].Parent);
        var kinds = stack.Children.Select(c => c is Button b ? LabelOf(b) : c.Name).ToList();
        Assert.Equal(["Importar", "Guardar como", "Exportar", "HeaderMenuSeparator", "Deshacer", "Rehacer", "HeaderMenuSeparator", "Respaldar los 256 presets", "Restaurar un respaldo…"], kinds);
        Assert.Equal([Icons.Import, Icons.Save, Icons.Export, Icons.Undo, Icons.Redo, Icons.Backup, Icons.Import], menu.Items.Select(i => i.Icon));
        window.Close();
    }

    [AvaloniaFact]
    public void The_dropdown_follows_the_language()
    {
        var window = Open(language: "en");
        var menu = window.MoreMenuControl!;
        Click(Named<Button>(window, "MoreMenu"));
        Assert.Equal(["Import", "Save as", "Export", "Undo", "Redo", "Back up all 256 presets", "Restore a backup…"], menu.Rows.Select(LabelOf).ToList());
        window.Close();
    }

    [AvaloniaFact]
    public void Rows_have_hover_and_pressed_states_from_the_theme()
    {
        var window = Open();
        Click(Named<Button>(window, "MoreMenu"));
        foreach (var row in window.MoreMenuControl!.Rows)
        {
            Assert.Equal(30, row.Height);
            Assert.Same(UiTheme.Surface3, row.Resources["ButtonBackgroundPointerOver"]);
            Assert.Same(UiTheme.Surface2, row.Resources["ButtonBackgroundPressed"]);
            Assert.Equal(new Thickness(0), row.BorderThickness);
            Assert.Equal(Avalonia.Layout.HorizontalAlignment.Stretch, row.HorizontalAlignment);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void Deshacer_and_Rehacer_run_their_actions_and_close_the_dropdown()
    {
        var window = Open();
        var menu = window.MoreMenuControl!;
        var before = window.CurrentDocument!.ToBytes();
        var knob = Assert.IsType<RotaryKnob>(window.FirstKnob);
        var step = knob.TickFrequency > 0 ? knob.TickFrequency : 1;
        knob.Value = knob.Value + step <= knob.Maximum ? knob.Value + step : knob.Value - step;
        var edited = window.CurrentDocument!.ToBytes();
        Assert.NotEqual(before, edited);

        Click(Named<Button>(window, "MoreMenu"));
        Click(menu.Rows.Single(r => LabelOf(r) == "Deshacer"));
        Assert.Equal(before, window.CurrentDocument!.ToBytes());
        Assert.False(menu.IsOpen);

        Click(Named<Button>(window, "MoreMenu"));
        Click(menu.Rows.Single(r => LabelOf(r) == "Rehacer"));
        Assert.Equal(edited, window.CurrentDocument!.ToBytes());
        Assert.False(menu.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Guardar_como_and_Exportar_run_the_save_paths()
    {
        foreach (var (label, adopts) in new[] { ("Guardar como", true), ("Exportar", false) })
        {
            var window = Open();
            var path = TempPath();
            window.SavePathForTest = path;
            var source = window.CurrentPath;
            Click(Named<Button>(window, "MoreMenu"));
            Click(window.MoreMenuControl!.Rows.Single(r => LabelOf(r) == label));
            Assert.False(window.MoreMenuControl.IsOpen);
            Assert.True(await WaitFor(() => File.Exists(path) && new FileInfo(path).Length == 1224), label);
            await WaitFor(() => adopts == (window.CurrentPath == Path.GetFullPath(path)));
            Assert.Equal(adopts, window.CurrentPath == Path.GetFullPath(path));
            if (!adopts) Assert.Equal(source, window.CurrentPath);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Importar_runs_the_import_action_and_closes_the_dropdown()
    {
        var window = Open();
        int imports = 0;
        window.ImportOverrideForTest = () => { imports++; return Task.CompletedTask; };
        Click(Named<Button>(window, "MoreMenu"));
        Click(window.MoreMenuControl!.Rows.Single(r => LabelOf(r) == "Importar"));
        Assert.True(await WaitFor(() => imports == 1));
        Assert.False(window.MoreMenuControl.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void The_backup_group_runs_the_panels_backup_and_restore_and_closes_the_dropdown()
    {
        var window = Open();
        var menu = window.MoreMenuControl!;
        var ran = new List<string>();
        window.BackupOverrideForTest = () => { ran.Add("backup"); return Task.CompletedTask; };
        window.RestoreOverrideForTest = () => { ran.Add("restore"); return Task.CompletedTask; };

        Click(Named<Button>(window, "MoreMenu"));
        Click(menu.Rows.Single(r => LabelOf(r) == "Respaldar los 256 presets"));
        Assert.False(menu.IsOpen);
        Click(Named<Button>(window, "MoreMenu"));
        Click(menu.Rows.Single(r => LabelOf(r) == "Restaurar un respaldo…"));
        Assert.False(menu.IsOpen);
        Assert.Equal(["backup", "restore"], ran);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Without_overrides_the_backup_group_reaches_the_library_panel_and_its_connection_guard()
    {
        foreach (var label in new[] { "Respaldar los 256 presets", "Restaurar un respaldo…" })
        {
            var window = Open(); // one window per row: the status line keeps the last message
            Assert.False(window.StatusText.StartsWith("Conecta la GP-200", StringComparison.Ordinal));
            Click(Named<Button>(window, "MoreMenu"));
            Click(window.MoreMenuControl!.Rows.Single(r => LabelOf(r) == label));
            // No pedal here: the panel's own guard answers, nothing is read, written or created.
            Assert.True(await WaitFor(() => window.StatusText.StartsWith("Conecta la GP-200", StringComparison.Ordinal)), label);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Escape_closes_the_dropdown_and_returns_to_the_button()
    {
        var window = Open();
        var menu = window.MoreMenuControl!;
        Click(Named<Button>(window, "MoreMenu"));
        Assert.True(menu.IsOpen);
        Press(menu.Frame, Key.Escape);
        Assert.False(menu.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void Clicking_the_button_again_closes_the_dropdown()
    {
        var window = Open();
        var menu = window.MoreMenuControl!;
        var more = Named<Button>(window, "MoreMenu");
        Click(more);
        Assert.True(menu.IsOpen);
        Click(more);
        Assert.False(menu.IsOpen);
        Click(more);
        Assert.True(menu.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_click_outside_closes_the_dropdown_through_light_dismiss()
    {
        var window = Open();
        var menu = window.MoreMenuControl!;
        var more = Named<Button>(window, "MoreMenu");
        Click(more);
        Assert.True(menu.Popup.IsLightDismissEnabled);
        // Light dismiss ends in the popup closing itself: the menu stays consistent with that.
        menu.Popup.IsOpen = false;
        Assert.False(menu.IsOpen);
        // The press on the anchor that dismissed it is followed by its own Click: that one must not reopen the menu...
        Click(more);
        Assert.False(menu.IsOpen);
        // ...but the next, deliberate click does.
        await Task.Delay(300);
        Click(more);
        Assert.True(menu.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void The_dropdown_is_keyboard_navigable()
    {
        var window = Open();
        var menu = window.MoreMenuControl!;
        Click(Named<Button>(window, "MoreMenu"));
        Assert.Equal(0, menu.Highlighted); // Enter right away would pick Importar, never a destructive item

        Press(menu.Frame, Key.Down);
        Assert.Equal(1, menu.Highlighted);
        for (int i = 0; i < 8; i++) Press(menu.Frame, Key.Down);
        Assert.Equal(6, menu.Highlighted); // stops at the last item (Restaurar un respaldo…)
        Press(menu.Frame, Key.Down);
        Assert.Equal(6, menu.Highlighted);
        Press(menu.Frame, Key.Up);
        Assert.Equal(5, menu.Highlighted);
        Press(menu.Frame, Key.Home);
        Assert.Equal(0, menu.Highlighted);
        Press(menu.Frame, Key.End);
        Assert.Equal(6, menu.Highlighted);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Enter_on_the_highlighted_row_runs_it_once()
    {
        var window = Open();
        int imports = 0;
        window.ImportOverrideForTest = () => { imports++; return Task.CompletedTask; };
        var menu = window.MoreMenuControl!;
        Click(Named<Button>(window, "MoreMenu"));
        Press(menu.Frame, Key.Enter);
        Assert.True(await WaitFor(() => imports >= 1));
        await Task.Delay(50);
        Assert.Equal(1, imports);
        Assert.False(menu.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void The_dropdown_survives_a_language_rebuild_of_the_shell()
    {
        var window = Open();
        window.SwitchLanguageForTest();
        window.UpdateLayout();
        var menu = Assert.IsType<HeaderMenu>(window.MoreMenuControl);
        Click(Named<Button>(window, "MoreMenu"));
        Assert.Equal(["Import", "Save as", "Export", "Undo", "Redo", "Back up all 256 presets", "Restore a backup…"], menu.Rows.Select(LabelOf).ToList());
        Assert.Same(Named<Button>(window, "MoreMenu"), menu.Anchor);
        window.Close();
    }
}
