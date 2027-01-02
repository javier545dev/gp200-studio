using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/studio-settings-firmware.md S1: the firmware assistant left the rail and lives in Ajustes → Firmware; every
/// entry point that opened the old area (status bar update button, Cmd+number) lands there. The assistant itself is
/// unchanged (FirmwareWindowTests, FirmwareWindowGatingTests).
/// </summary>
[Collection("UiLanguage")]
public sealed class SettingsFirmwareTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string folder = Directory.CreateTempSubdirectory("gp200-settings-firmware-").FullName;

    public void Dispose()
    {
        UiText.Language = original;
        Directory.Delete(folder, recursive: true);
    }

    UpdateChecker checker = null!;

    EditorWindow Open(Func<Uri, CancellationToken, Task<string>>? get = null)
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.PersistLanguageChoice = false;
        window.SettingsReadForTest = () => Task.FromResult(SettingsAreaTests.Settings());
        window.UpdateCheckerForTest = checker = new UpdateChecker(get ?? ((_, _) => Task.FromResult("[]")), Path.Combine(folder, "updates.json"), () => DateTime.UtcNow);
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static readonly UpdateNotice NewFirmware = new(UpdateFeed.FirmwareFrom("GP200_Custom_0.9.0.html"), null, false, false);

    static Control Rail(Window window) => window.GetVisualDescendants().OfType<Control>().First(c => c.Name == "AreaRail");

    static string[] MarkedEntries(Window window) =>
        [.. Rail(window).GetVisualDescendants().OfType<Grid>()
            .Where(g => g.Children.OfType<Border>().Any(b => b.Classes.Contains("rail-bar") && b.IsVisible))
            .Select(g => Avalonia.Automation.AutomationProperties.GetName(g.Children.OfType<Button>().Single()) ?? "")];

    static ListBox Nav(SettingsAreaWindow view) => SettingsAreaTests.Named<ListBox>(view, "SettingsNav");

    [AvaloniaFact]
    public void The_status_bar_update_button_opens_Ajustes_on_the_Firmware_page()
    {
        var window = Open();
        window.ShowUpdateNotice(NewFirmware);
        Assert.True(window.UpdateBanner.IsVisible);
        window.UpdateBanner.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();

        var settings = Assert.IsType<SettingsAreaWindow>(window.ActiveArea);
        Assert.Equal(SettingsAreaWindow.FirmwareRow, Nav(settings).SelectedIndex);
        var assistant = Assert.Single(SettingsAreaTests.Controls(settings).OfType<FirmwareWindow>());
        Assert.True(assistant.IsEffectivelyVisible);
        Assert.Equal(["Ajustes"], MarkedEntries(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Opening_firmware_while_Ajustes_is_shown_selects_its_page_in_the_same_view()
    {
        var window = Open();
        Assert.True(await window.NavigateAsync("SettingsWindow"));
        var settings = Assert.IsType<SettingsAreaWindow>(window.ActiveArea);
        Nav(settings).SelectedIndex = SettingsAreaWindow.AgentsRow - 1; // Idioma
        Assert.NotEqual(SettingsAreaWindow.FirmwareRow, Nav(settings).SelectedIndex);

        window.ShowUpdateNotice(NewFirmware);
        window.UpdateBanner.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.Same(settings, window.ActiveArea);
        Assert.Equal(SettingsAreaWindow.FirmwareRow, Nav(settings).SelectedIndex);
        Assert.True(Assert.Single(SettingsAreaTests.Controls(settings).OfType<FirmwareWindow>()).IsEffectivelyVisible);
        window.Close();
    }

    static DetectedFirmware Pedal(bool? sceneNames) => DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot, 1024, true, true, 7, [], sceneNames);
    static readonly UpdateNotice Firmware085 = new(UpdateFeed.FirmwareFrom("GP200_Custom_0.8.5.html"), null, false, false);

    [AvaloniaFact]
    public void Connecting_a_0_8_5_pedal_removes_the_new_firmware_notice_and_marks_it_installed()
    {
        var window = Open();
        window.ShowUpdateNotice(Firmware085);
        Assert.True(window.UpdateBanner.IsVisible);
        window.RecordDetectedFirmware(Pedal(sceneNames: true));
        Assert.False(window.UpdateBanner.IsVisible);
        Assert.Equal("Custom 0.8.5", checker.MarkedFirmware!.Label);
        window.Close();
    }

    [AvaloniaFact]
    public void Connecting_a_0_8_4_pedal_keeps_the_new_firmware_notice()
    {
        var window = Open();
        window.ShowUpdateNotice(Firmware085);
        window.RecordDetectedFirmware(Pedal(sceneNames: false));
        Assert.True(window.UpdateBanner.IsVisible);
        Assert.Equal("Nuevo firmware disponible: Custom 0.8.5", window.UpdateBanner.Content);
        Assert.Null(checker.MarkedFirmware);
        window.Close();
    }

    [AvaloniaFact]
    public void Connecting_a_0_8_5_pedal_keeps_the_notice_of_a_newer_firmware_and_of_an_editor_release()
    {
        var window = Open();
        window.ShowUpdateNotice(NewFirmware); // 0.9.0
        window.RecordDetectedFirmware(Pedal(sceneNames: true));
        Assert.True(window.UpdateBanner.IsVisible);
        Assert.Equal("Nuevo firmware disponible: Custom 0.9.0", window.UpdateBanner.Content);

        window.ShowUpdateNotice(new UpdateNotice(UpdateFeed.FirmwareFrom("GP200_Custom_0.8.5.html"), new EditorRelease(new Version(0, 9, 0), "0.9.0", "https://example.invalid"), false, false));
        window.RecordDetectedFirmware(Pedal(sceneNames: true));
        Assert.True(window.UpdateBanner.IsVisible);
        Assert.Equal("Nueva versión del editor de Goaltoday: 0.9.0", window.UpdateBanner.Content);
        window.Close();
    }

    [AvaloniaFact]
    public void An_editor_release_notice_still_opens_the_browser_and_not_Ajustes()
    {
        var window = Open();
        window.ShowUpdateNotice(new UpdateNotice(null, new EditorRelease(new Version(0, 9, 0), "0.9.0", "https://example.invalid"), false, false));
        Assert.Null(window.ActiveArea);
        Assert.True(window.UpdateBanner.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Turning_automatic_checks_off_in_the_embedded_assistant_still_hides_the_update_button()
    {
        var window = Open();
        window.ShowUpdateNotice(NewFirmware);
        Assert.True(await window.OpenFirmwareAsync());
        var settings = Assert.IsType<SettingsAreaWindow>(window.ActiveArea);
        var toggle = SettingsAreaTests.Named<Avalonia.Controls.Primitives.ToggleButton>(settings, "AutoCheck");
        toggle.IsChecked = true;
        Assert.True(window.UpdateBanner.IsVisible);
        toggle.IsChecked = false;
        Assert.False(window.UpdateBanner.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task There_is_no_Firmware_area_any_more_but_Cmd_9_follows_the_rail_order()
    {
        var window = Open();
        Assert.DoesNotContain(Rail(window).GetVisualDescendants().OfType<Button>(), b => Avalonia.Automation.AutomationProperties.GetName(b) == "Firmware");
        Assert.Throws<InvalidOperationException>(() => window.RailButtonForTest("FirmwareWindow"));
        // Cmd+9 is the ninth rail entry: IA (Firmware used to be there); nothing opens Firmware by number.
        window.AreaFactoryForTest = key => new AreaView(key, "", 600, 400);
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.D9, KeyModifiers = KeyModifiers.Meta, Source = window });
        await Task.Yield();
        Assert.Equal("AiDraftWindow", ((AreaView)window.ActiveArea!).Title);
        window.Close();
    }

    // odd/tasks/roadmap-songs-live.md S7: one header only. The embedded page keeps its content, not its title bar.
    [AvaloniaFact]
    public async Task The_embedded_firmware_page_has_no_header_of_its_own()
    {
        var window = Open();
        Assert.True(await window.OpenFirmwareAsync());
        var settings = Assert.IsType<SettingsAreaWindow>(window.ActiveArea);
        var assistant = Assert.Single(SettingsAreaTests.Controls(settings).OfType<FirmwareWindow>());
        Assert.True(assistant.IsEffectivelyVisible);

        var all = SettingsAreaTests.Controls(settings).ToList();
        var shownHeaders = all.OfType<Grid>().Where(g => g.Name == "AreaHeader" && g.IsEffectivelyVisible).ToList();
        Assert.Single(shownHeaders);
        // The one visible title and subtitle are Ajustes' own.
        Assert.Equal(["Ajustes"], all.OfType<TextBlock>().Where(t => t.Name == "AreaTitle" && t.IsEffectivelyVisible).Select(t => t.Text).ToArray());
        Assert.DoesNotContain(all.OfType<TextBlock>(), t => t.Name == "AreaSubtitle" && t.IsEffectivelyVisible && t.Text == "Guía para instalar el firmware Custom");
        // The page content is still there.
        Assert.Contains(all.OfType<Border>(), b => b.Name == "FirmwareNotice" && b.IsEffectivelyVisible);
        Assert.Contains(all.OfType<Control>(), c => c.Name == "FirmwareSteps" && c.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Buscar_ahora_sits_in_the_page_body_and_still_checks()
    {
        int calls = 0;
        var window = Open((_, _) => { calls++; return Task.FromResult("[]"); });
        Assert.True(await window.OpenFirmwareAsync());
        var settings = Assert.IsType<SettingsAreaWindow>(window.ActiveArea);
        var assistant = Assert.Single(SettingsAreaTests.Controls(settings).OfType<FirmwareWindow>());
        await assistant.Loaded;
        window.UpdateLayout();

        var check = SettingsAreaTests.Named<Button>(settings, "CheckFirmware");
        Assert.True(check.IsEffectivelyVisible);
        Assert.True(check.IsEnabled);
        Assert.Contains("Buscar ahora", check.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
        // Not in any header: inside the scrolling body of the page.
        Assert.DoesNotContain(check.GetLogicalAncestors().OfType<Grid>(), g => g.Name == "AreaHeader");
        Assert.Contains(check.GetLogicalAncestors().OfType<ScrollViewer>(), s => s.Name == "AreaScroll");

        int before = calls;
        check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await assistant.Idle();
        Assert.True(calls > before, "the button runs a forced release check");
        window.Close();
    }
}
