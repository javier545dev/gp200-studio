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
        Assert.Equal(["Editor", "NAM", "IR", "SnapTone", "FX Lab", "Footswitch", "Batería", "Firmware", "Perfil", "Ajustes"], labels);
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
        Assert.True(header.ColumnDefinitions[0].ActualWidth >= 76, $"left space {header.ColumnDefinitions[0].ActualWidth}");
        Assert.DoesNotContain(header.Children, c => Grid.GetColumn(c) == 0);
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
        var title = Named<TextBlock>(window, "PresetTitle");
        Assert.Equal(18, title.FontSize);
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
        var buttons = header.GetVisualDescendants().OfType<Button>().Where(b => b.IsVisible).Select(b => b.Content as string).OfType<string>().ToList();
        Assert.Equal(["Conectar", "Preset con IA", "Guardar", "EN", "⋯"], buttons);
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
        Assert.Matches(@"^Carga de DSP: en la pantalla de la GP-200 · Firmware (Custom|Stock) · cadena (en serie|doble)$", right);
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

    [Fact]
    public void Every_rail_area_has_its_window()
    {
        // An unimplemented partial method is removed by the compiler, so a missing area would leave no method here.
        string[] areas = ["Nam", "Ir", "SnapTone", "FxLab", "Footswitch", "Drum", "Settings", "Profile"];
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        Assert.All(areas, area => Assert.NotNull(typeof(EditorWindow).GetMethod($"Open{area}Area", flags)));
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

    [AvaloniaFact]
    public void Profile_and_settings_sit_at_the_bottom_of_the_rail_below_the_editing_areas()
    {
        var window = Open(1440, 900);
        var rail = Named<Control>(window, "AreaRail");
        Button Area(string name) => rail.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
        double Top(string name) => Area(name).TranslatePoint(new Point(0, 0), rail)!.Value.Y;
        double Bottom(string name) => Top(name) + Area(name).Bounds.Height;
        Assert.True(Bottom("Ajustes") > rail.Bounds.Height - 24, "Ajustes is not at the bottom");
        Assert.True(Top("Ajustes") > Top("Perfil"));
        Assert.True(Top("Perfil") - Bottom("Firmware") > 100, "the editing areas are not separated from profile and settings");
        window.Close();
    }
}
