using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Redesign T1 (odd/tasks/ui-redesign.md S8, S9): shell measured at real window sizes.</summary>
[Collection("UiLanguage")]
public sealed class ShellLayoutTests
{
    static EditorWindow Open(double width, double height)
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = width, Height = height };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    public void The_library_spans_the_full_height_between_header_and_status_bar()
    {
        var window = Open(1440, 900);
        var library = Named<Control>(window, "LibraryColumn");
        var header = Named<Control>(window, "HeaderBar");
        var statusBar = Named<Control>(window, "StatusBar");
        var top = library.TranslatePoint(new Point(0, 0), window)!.Value.Y;
        var bottom = top + library.Bounds.Height;
        var headerBottom = header.TranslatePoint(new Point(0, header.Bounds.Height), window)!.Value.Y;
        var statusTop = statusBar.TranslatePoint(new Point(0, 0), window)!.Value.Y;
        Assert.True(Math.Abs(top - headerBottom) <= 2, $"library top {top}, header bottom {headerBottom}");
        Assert.True(Math.Abs(bottom - statusTop) <= 2, $"library bottom {bottom}, status top {statusTop}");
        Assert.True(library.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_presets_button_hides_and_shows_the_library_and_the_workspace_takes_the_space()
    {
        var window = Open(1440, 900);
        var toggle = Named<ToggleButton>(window, "LibraryToggle");
        var main = Named<Control>(window, "MainArea");
        double before = main.Bounds.Width;
        Assert.True(toggle.IsChecked);

        toggle.IsChecked = false;
        window.UpdateLayout();
        Assert.False(Named<Control>(window, "LibraryColumn").IsVisible);
        Assert.True(main.Bounds.Width > before + 200, $"main {before} -> {main.Bounds.Width}");

        toggle.IsChecked = true;
        window.UpdateLayout();
        Assert.True(Named<Control>(window, "LibraryColumn").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void A_narrow_window_starts_with_the_library_hidden()
    {
        var window = Open(1080, 760);
        Assert.False(Named<ToggleButton>(window, "LibraryToggle").IsChecked);
        Assert.False(Named<Control>(window, "LibraryColumn").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_rail_reaches_every_area_and_the_status_bar_explains_the_dsp_load()
    {
        var window = Open(1440, 900);
        var rail = Named<Control>(window, "AreaRail");
        var labels = rail.GetVisualDescendants().OfType<Button>().Select(b => Avalonia.Automation.AutomationProperties.GetName(b)).ToList();
        Assert.Equal(["Editor", "NAM", "IR", "SnapTone", "FX Lab", "Footswitch", "Batería", "Efectos", "Firmware", "Perfil", "Ajustes"], labels);
        var statusText = string.Join(" ", Named<Control>(window, "StatusBar").GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        Assert.Contains("Carga de DSP: en la pantalla de la GP-200", statusText);
        window.Close();
    }

    [AvaloniaFact]
    public void The_header_replaces_the_grey_title_bar_and_leaves_room_for_the_window_buttons()
    {
        var window = Open(1440, 900);
        Assert.True(window.ExtendClientAreaToDecorationsHint);
        Assert.Equal(UiTheme.HeaderHeight, window.ExtendClientAreaTitleBarHeightHint);
        var header = (Grid)Named<Control>(window, "HeaderBar");
        // Fable review H1: the traffic lights take the brand block's place: 72 px, right border 1 px line (the rail's edge).
        Assert.Equal(72, header.ColumnDefinitions[0].ActualWidth, 1);
        var edge = Assert.IsType<Border>(Assert.Single(header.Children, c => Grid.GetColumn(c) == 0));
        Assert.Equal(new Thickness(0, 0, 1, 0), edge.BorderThickness);
        Assert.Same(UiTheme.Line, edge.BorderBrush);
        Assert.False(edge.IsHitTestVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_header_shows_the_connection_state()
    {
        var window = Open(1440, 900);
        var pill = Named<TextBlock>(window, "ConnectionPill");
        Assert.Equal("GP-200 desconectada", pill.Text);
        window.Close();
    }

    // Main window fidelity T1 (odd/tasks/main-fidelity.md S2, S7).
    [AvaloniaFact]
    public void The_header_shows_the_slot_chip_the_preset_title_and_the_save_state()
    {
        var window = Open(1440, 900);
        Assert.Matches(@"^\d\d-[A-D]$", Named<TextBlock>(window, "SlotChip").Text);
        Assert.Contains(Named<TextBlock>(window, "SlotChip").FontFeatures!, f => f.Tag == "tnum"); // Fable review H3
        var title = Named<TextBlock>(window, "PresetTitle");
        Assert.Equal(19, title.FontSize); // Fable review H4
        Assert.Equal(0.1, title.LetterSpacing, 3);
        Assert.Equal(Avalonia.Media.FontWeight.Bold, title.FontWeight);
        Assert.Equal(window.CurrentDocument!.Name, title.Text);
        Assert.Contains("BPM", Named<TextBlock>(window, "PresetSubtitle").Text);
        Assert.Equal("Guardado", Named<TextBlock>(window, "SaveChip").Text);

        var knob = window.FirstKnob!;
        knob.Value = knob.Value + 1 <= knob.Maximum ? knob.Value + 1 : knob.Value - 1;
        window.UpdateLayout();
        Assert.Equal("Sin guardar", Named<TextBlock>(window, "SaveChip").Text);
        Assert.Equal(window.CurrentDocument!.Name, Named<TextBlock>(window, "PresetTitle").Text);
        window.Close();
    }

    [AvaloniaFact]
    public void The_header_right_side_has_connect_ai_save_the_language_switch_and_a_more_menu_with_file_and_history()
    {
        var window = Open(1440, 900);
        var header = Named<Control>(window, "HeaderBar");
        var visible = header.GetVisualDescendants().OfType<Button>().Where(b => b.IsVisible && b is not ToggleButton).ToList();
        var buttons = visible.Select(SceneBarTests.TextOf).OfType<string>().ToList();
        Assert.Equal(["Conectar", "Preset con IA", "Guardar", "EN"], buttons);
        // Fable review H10: "More" is an icon button placed before the language switch, which stays last.
        Assert.Equal("MoreMenu", visible[^2].Name);
        Assert.Same(window.LanguageButton, visible[^1]);
        Assert.DoesNotContain("Archivo", buttons);
        Assert.Contains(header.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "ES");
        Assert.Single(header.GetVisualDescendants().OfType<Control>(), c => c.Name == "HeaderSeparator");
        var more = Named<Button>(window, "MoreMenu");
        var items = ((MenuFlyout)more.Flyout!).Items.OfType<MenuItem>().Select(i => i.Header as string).ToList();
        Assert.Equal(["Importar", "Guardar como", "Exportar", "Deshacer", "Rehacer"], items);
        window.Close();
    }

    [AvaloniaFact]
    public void The_presets_button_has_its_icon_and_the_connect_button_is_amber()
    {
        var window = Open(1440, 900);
        var toggle = Named<ToggleButton>(window, "LibraryToggle");
        Assert.Contains(toggle.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Presets");
        Assert.Single(toggle.GetVisualDescendants().OfType<Control>(), c => c.Name == "LibraryIcon");
        var connect = Named<Button>(window, "ConnectButton");
        Assert.Same(UiTheme.Accent, connect.Background);
        window.Close();
    }

    [AvaloniaFact]
    public void The_status_bar_right_side_names_the_dsp_load_the_firmware_and_the_chain_mode()
    {
        var window = Open(1440, 900);
        var right = Named<TextBlock>(window, "StatusRight").Text;
        Assert.Matches(@"^Carga de DSP: en la pantalla de la GP-200 · Firmware sin detectar · cadena (en serie|doble)$", right);
        window.Close();
    }

    [AvaloniaFact]
    public void A_new_firmware_or_editor_release_shows_a_status_bar_button()
    {
        var window = Open(1440, 900);
        Assert.False(window.UpdateBanner.IsVisible);
        window.ShowUpdateNotice(new UpdateNotice(null, new EditorRelease(new Version(0, 9, 0), "0.9.0", "https://example.invalid"), false, false));
        Assert.True(window.UpdateBanner.IsVisible);
        Assert.Equal("Nueva versión del editor de Goaltoday: 0.9.0", window.UpdateBanner.Content);
        window.ShowUpdateNotice(new UpdateNotice(UpdateFeed.FirmwareFrom("GP200_Custom_0.9.0.html"), null, false, false));
        Assert.Equal("Nuevo firmware disponible: Custom 0.9.0", window.UpdateBanner.Content);
        window.ShowUpdateNotice(new UpdateNotice(null, null, false, false));
        Assert.False(window.UpdateBanner.IsVisible);
        Assert.Contains(window.GetLogicalDescendants().OfType<Button>(), b => Avalonia.Automation.AutomationProperties.GetName(b) == "Firmware");
        window.Close();
    }

    [AvaloniaFact]
    public void Turning_automatic_checks_off_hides_the_update_button()
    {
        var window = Open(1440, 900);
        window.ShowUpdateNotice(new UpdateNotice(UpdateFeed.FirmwareFrom("GP200_Custom_0.9.0.html"), null, false, false));
        Assert.True(window.UpdateBanner.IsVisible);
        window.ApplyAutoCheck(false);
        Assert.False(window.UpdateBanner.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Status_messages_are_announced_politely()
    {
        var window = Open(1440, 900);
        var status = Named<TextBlock>(window, "StatusText");
        Assert.Equal(Avalonia.Automation.AutomationLiveSetting.Polite, Avalonia.Automation.AutomationProperties.GetLiveSetting(status));
        window.Close();
    }

    [AvaloniaFact]
    public void Selected_list_items_use_the_amber_accent()
    {
        var list = new ListBox { ItemsSource = new[] { "Uno", "Dos" } };
        var window = new Window { Width = 300, Height = 200, Content = list };
        window.Show();
        list.SelectedIndex = 0;
        window.UpdateLayout();
        var item = list.GetVisualDescendants().OfType<ListBoxItem>().First();
        var presenter = item.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
        Assert.Same(UiTheme.AccentBg, presenter.Background);
        window.Close();
    }

    // Artboard 04 src=mac: the window's presets on this Mac in two groups; AI drafts are the ones added from the AI panel.
    [AvaloniaFact]
    public void The_Mac_tab_lists_files_and_AI_drafts_and_a_click_opens_the_preset()
    {
        var window = Open(1440, 900);
        var first = window.ExportCurrentBytes();
        window.AddAiDraft(first, "Funk limpio.prst");
        window.RenderDocumentForTests();
        window.UpdateLayout();
        Named<ToggleButton>(window, "SourceMac").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();

        var column = Named<Border>(window, "LibraryColumn");
        List<string> Texts(Control c) => c.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text ?? "").ToList();
        var note = Named<Panel>(window, "LibraryNotice").GetLogicalDescendants().OfType<TextBlock>().Single();
        Assert.Equal("2 en este Mac", note.Inlines!.OfType<Avalonia.Controls.Documents.Run>().First().Text);
        Assert.Contains("ARCHIVOS .PRST · 1", Texts(column));
        Assert.Contains("BORRADORES DE IA · 1", Texts(column));
        var rows = column.GetVisualDescendants().OfType<ListBoxItem>().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(".prst", Texts(rows[0])[0]);
        Assert.Equal("IA", Texts(rows[1])[0]);
        Assert.Equal("hoy", Texts(rows[1])[^1]);
        Assert.True(rows[1].IsSelected); // the draft was just opened
        Assert.All(rows, r => Assert.True(r.GetVisualDescendants().OfType<Button>().Single().IsEnabled));

        // Clicking the file row opens it; the draft row is no longer the current one.
        var lists = column.GetVisualDescendants().OfType<ListBox>().ToList();
        lists[0].SelectedIndex = 0;
        window.UpdateLayout();
        rows = column.GetVisualDescendants().OfType<ListBoxItem>().ToList();
        Assert.True(rows[0].IsSelected);
        Assert.False(rows[1].IsSelected);

        // Select mode: the bottom bar offers sending (needs the pedal) and exporting.
        Named<ToggleButton>(window, "LibrarySelect").IsChecked = true;
        window.UpdateLayout();
        Assert.Equal(2, column.GetVisualDescendants().OfType<CheckBox>().Count());
        Assert.True(Named<Border>(window, "LibraryPickBar").IsVisible);
        Assert.False(Named<Button>(window, "LibrarySelSend").IsEnabled);
        window.Close();
    }

    [Fact]
    public void Every_rail_area_has_its_window()
    {
        // An unimplemented partial method is removed by the compiler, so a missing area would leave no method here.
        string[] areas = ["Nam", "Ir", "SnapTone", "FxLab", "Footswitch", "Drum", "Settings", "Profile"];
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        Assert.All(areas, area => Assert.NotNull(typeof(EditorWindow).GetMethod($"Create{area}Area", flags)));
    }

    [AvaloniaFact]
    public void Fluent_accent_controls_use_the_amber_accent()
    {
        var resources = Avalonia.Application.Current!.Resources;
        foreach (var key in new[] { "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorDark1" })
        {
            Assert.True(resources.TryGetResource(key, Avalonia.Styling.ThemeVariant.Dark, out var value), key);
            var color = Assert.IsType<Avalonia.Media.Color>(value);
            Assert.True(color.R > color.B + 80, $"{key} is not amber: {color}"); // amber: strong red/green, little blue
        }
    }

    static Button Area(Control rail, string name) =>
        rail.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);

    // Fable review R3, R5, R6, R7: one top-aligned stack, 6 px top padding, 50 px full-width items, three 36 px rules.
    [AvaloniaFact]
    public void The_rail_stacks_every_area_from_the_top_with_three_separators()
    {
        var window = Open(1440, 900);
        var rail = Named<Control>(window, "AreaRail");
        double Top(Control c) => c.TranslatePoint(new Point(0, 0), rail)!.Value.Y;
        Assert.Equal(6, Top(Area(rail, "Editor")), 1);
        string[] order = ["Editor", "NAM", "IR", "SnapTone", "FX Lab", "Footswitch", "Batería", "Efectos", "Firmware", "Perfil", "Ajustes"];
        for (int i = 1; i < order.Length; i++) Assert.True(Top(Area(rail, order[i])) > Top(Area(rail, order[i - 1])), order[i]);
        foreach (var name in order)
        {
            var button = Area(rail, name);
            Assert.Equal(50, button.Bounds.Height, 1);
            Assert.True(button.Bounds.Width >= UiTheme.RailWidth - 1, $"{name} is {button.Bounds.Width} wide");
            Assert.Equal(50, button.MinHeight);
            Assert.Equal(new Thickness(2, 7), button.Padding);
        }
        var rules = rail.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("rail-rule")).ToList();
        Assert.Equal(3, rules.Count);
        Assert.All(rules, r => { Assert.Equal(36, r.Bounds.Width, 1); Assert.Equal(1, r.Bounds.Height, 1); Assert.Same(UiTheme.Line, r.Background); });
        double Bottom(string name) => Top(Area(rail, name)) + 50;
        Assert.InRange(Top(rules[0]), Bottom("Editor"), Top(Area(rail, "NAM")));
        Assert.InRange(Top(rules[1]), Bottom("FX Lab"), Top(Area(rail, "Footswitch")));
        Assert.InRange(Top(rules[2]), Bottom("Batería"), Top(Area(rail, "Efectos")));
        // User (L7 of visual-close, again 2026-12-29): Perfil and Ajustes docked at the bottom, Ajustes last.
        Assert.Equal(rail.Bounds.Height - 6, Top(Area(rail, "Ajustes")) + 50, 1);
        Assert.Equal(Top(Area(rail, "Ajustes")) - 2, Top(Area(rail, "Perfil")) + 50, 1);
        Assert.True(Top(Area(rail, "Perfil")) - Bottom("Firmware") > 40, "Perfil and Ajustes are not apart from the editing areas");
        window.Close();
    }

    // Fable review R1, R4: vector line icons 20x20 (stroke 1.6, viewBox 24), SemiBold 10 px labels, no text glyphs.
    [AvaloniaFact]
    public void Rail_items_draw_a_20_px_vector_icon_over_a_semibold_label()
    {
        var window = Open(1440, 900);
        var rail = Named<Control>(window, "AreaRail");
        foreach (var button in rail.GetVisualDescendants().OfType<Button>())
        {
            var viewbox = Assert.Single(button.GetVisualDescendants().OfType<Viewbox>());
            Assert.Equal(20, viewbox.Bounds.Width, 1);
            Assert.Equal(20, viewbox.Bounds.Height, 1);
            var path = Assert.Single(button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
            Assert.Equal(1.6, path.StrokeThickness, 3);
            Assert.Equal(Avalonia.Media.PenLineCap.Round, path.StrokeLineCap);
            Assert.Null(path.Fill);
            var label = Assert.Single(button.GetVisualDescendants().OfType<TextBlock>());
            Assert.Equal(Avalonia.Automation.AutomationProperties.GetName(button), label.Text);
            Assert.Equal(10, label.FontSize);
            Assert.Equal(Avalonia.Media.FontWeight.SemiBold, label.FontWeight);
        }
        window.Close();
    }

    // Fable review R2: the selected area has no box; a 3 px amber bar sits on the rail's left edge, 8 px inset.
    [AvaloniaFact]
    public void The_selected_rail_item_is_marked_by_an_edge_bar_without_a_background()
    {
        var window = Open(1440, 900);
        var rail = Named<Control>(window, "AreaRail");
        var editor = Area(rail, "Editor");
        Assert.Same(Avalonia.Media.Brushes.Transparent, editor.Background);
        Assert.Equal(new Thickness(0), editor.BorderThickness);
        var bars = rail.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("rail-bar") && b.IsVisible).ToList();
        var bar = Assert.Single(bars);
        Assert.Equal(3, bar.Bounds.Width, 1);
        Assert.Equal(new CornerRadius(0, 3, 3, 0), bar.CornerRadius);
        Assert.Same(UiTheme.Accent, bar.Background);
        var at = bar.TranslatePoint(new Point(0, 0), rail)!.Value;
        Assert.Equal(0, at.X, 1);
        double editorTop = editor.TranslatePoint(new Point(0, 0), rail)!.Value.Y;
        Assert.Equal(editorTop + 8, at.Y, 1);
        Assert.Equal(50 - 16, bar.Bounds.Height, 1);
        Assert.Same(UiTheme.Text, editor.Foreground);
        Assert.Same(UiTheme.Text2, Area(rail, "NAM").Foreground);
        window.Close();
    }

    // Fable review H2: the Presets toggle draws its 16 px vector icon (stroke 1.5); the left pane fills while the library shows.
    [AvaloniaFact]
    public void The_presets_toggle_has_a_vector_icon_whose_left_pane_fills_while_the_library_shows()
    {
        var window = Open(1440, 900);
        var toggle = Named<ToggleButton>(window, "LibraryToggle");
        var icon = Named<Control>(window, "LibraryIcon");
        Assert.Equal(16, icon.Bounds.Width, 1);
        Assert.Equal(16, icon.Bounds.Height, 1);
        var paths = icon.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().ToList();
        Assert.Equal(2, paths.Count);
        Assert.Equal(1.5, paths[0].StrokeThickness, 3);
        var pane = icon.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "LibraryPane");
        Assert.True(pane.IsVisible);
        toggle.IsChecked = false;
        window.UpdateLayout();
        Assert.False(pane.IsVisible);
        Assert.Equal(30, toggle.Height);
        Assert.Equal(30, toggle.MinHeight);
        Assert.Equal(new Thickness(8, 0, 10, 0), toggle.Padding);
        Assert.Equal(Avalonia.Layout.HorizontalAlignment.Center, toggle.HorizontalContentAlignment);
        window.Close();
    }

    // Fable review H7 / section 10: header buttons are 30 high (Height = MinHeight), padding 0 12, centred on both axes.
    [AvaloniaFact]
    public void Header_buttons_follow_the_button_rules()
    {
        var window = Open(1440, 900);
        var header = Named<Control>(window, "HeaderBar");
        foreach (var label in new[] { "Conectar", "Preset con IA", "Guardar" })
        {
            var button = header.GetVisualDescendants().OfType<Button>().Single(b => SceneBarTests.TextOf(b) == label);
            Assert.Equal(30, button.Bounds.Height, 1);
            Assert.Equal(30, button.MinHeight);
            Assert.Equal(new Thickness(12, 0), button.Padding);
            Assert.Equal(Avalonia.Layout.HorizontalAlignment.Center, button.HorizontalContentAlignment);
            Assert.Equal(Avalonia.Layout.VerticalAlignment.Center, button.VerticalContentAlignment);
        }
        Assert.Contains("primary", Named<Button>(window, "ConnectButton").Classes);
        window.Close();
    }

    // Fable review H10: the More menu is a 30x30 icon button with a 16 px three-dot vector, no text glyph.
    [AvaloniaFact]
    public void The_more_menu_is_an_icon_button()
    {
        var window = Open(1440, 900);
        var more = Named<Button>(window, "MoreMenu");
        Assert.Equal(30, more.Bounds.Width, 1);
        Assert.Equal(30, more.Bounds.Height, 1);
        Assert.Equal(new Thickness(0), more.Padding);
        Assert.Equal(new CornerRadius(8), more.CornerRadius);
        Assert.Empty(more.GetVisualDescendants().OfType<TextBlock>());
        var viewbox = Assert.Single(more.GetVisualDescendants().OfType<Viewbox>());
        Assert.Equal(16, viewbox.Bounds.Width, 1);
        Assert.NotNull(Assert.Single(more.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>()).Fill);
        window.Close();
    }

    // Fable review H9: the language segment has a 1 px line2 border, radius 7, clipped; each half is 22 high.
    [AvaloniaFact]
    public void The_language_switch_is_a_bordered_segment_of_22_px_halves()
    {
        var window = Open(1440, 900);
        var segment = (Border)window.LanguageButton.Parent!.Parent!;
        Assert.Equal(new Thickness(1), segment.BorderThickness);
        Assert.Same(UiTheme.Line2, segment.BorderBrush);
        Assert.Equal(new CornerRadius(7), segment.CornerRadius);
        Assert.True(segment.ClipToBounds);
        Assert.Equal(24, segment.Bounds.Height, 1);
        foreach (var half in ((Panel)segment.Child!).Children)
            Assert.Equal(22, half.Bounds.Height, 1);
        Assert.Equal(22, window.LanguageButton.MinHeight);
        window.Close();
    }

    [AvaloniaFact]
    public void The_header_shows_the_cable_logo_right_before_the_presets_button()
    {
        var window = Open(1440, 900);
        var header = Named<Control>(window, "HeaderBar");
        var logo = Named<Control>(window, "AppLogo");
        double Left(Control c) => c.TranslatePoint(new Point(0, 0), header)!.Value.X;
        Assert.Equal(22, logo.Bounds.Height, 1);
        Assert.Equal(Left(window.LibraryToggle) - 10, Left(logo) + logo.Bounds.Width, 1);
        Assert.True(Left(logo) >= UiTheme.TrafficLightsWidth - 1, "the logo must not sit under the window buttons");
        Assert.Equal("GP-200 Editor", Avalonia.Automation.AutomationProperties.GetName(logo));
        window.Close();
    }

    [AvaloniaFact]
    public void A_narrow_window_keeps_a_20_px_logo_and_an_icon_only_presets_button()
    {
        var wide = Open(1440, 900);
        Assert.Equal(22, Named<Control>(wide, "AppLogo").Bounds.Height, 1);
        Assert.True(Named<Control>(wide, "LibraryLabel").IsVisible);
        wide.Close();

        var narrow = Open(1100, 760);
        narrow.UpdateLayout(); // the header adapts on the size change; measure after that pass
        var logo = Named<Control>(narrow, "AppLogo");
        Assert.True(logo.IsVisible);
        Assert.Equal(20, logo.Bounds.Height, 1);
        Assert.False(Named<Control>(narrow, "LibraryLabel").IsVisible); // "Presets" keeps only its icon
        narrow.Close();
    }
}
