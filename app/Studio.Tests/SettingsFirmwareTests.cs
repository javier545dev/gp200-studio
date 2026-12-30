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

    EditorWindow Open()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.PersistLanguageChoice = false;
        window.SettingsReadForTest = () => Task.FromResult(SettingsAreaTests.Settings());
        window.UpdateCheckerForTest = new UpdateChecker((_, _) => Task.FromResult("[]"), Path.Combine(folder, "updates.json"), () => DateTime.UtcNow);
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
}
