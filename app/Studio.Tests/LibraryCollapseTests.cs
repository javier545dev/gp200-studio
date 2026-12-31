using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// studio-header-polish S7 (T3): the "Presets" toggle left the header. The library collapses from the « of its own
/// panel and, collapsed, leaves a slim strip with an expand button in the aside's place.
/// </summary>
[Collection("UiLanguage")]
public sealed class LibraryCollapseTests
{
    static EditorWindow Open(double width = 1440, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = width, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static double Left(Control c, Window window) => c.TranslatePoint(new Point(0, 0), window)!.Value.X;

    static void Collapse(EditorWindow window)
    {
        window.GetVisualDescendants().OfType<LibraryPanel>().Single().RequestCollapse();
        window.UpdateLayout();
    }

    [AvaloniaFact]
    public void The_header_no_longer_has_a_presets_button()
    {
        var window = Open();
        var header = Named<Control>(window, "HeaderBar");
        var names = header.GetVisualDescendants().OfType<Control>().Select(c => c.Name).ToList();
        Assert.DoesNotContain("LibraryToggle", names);
        Assert.DoesNotContain("LibraryIcon", names);
        Assert.DoesNotContain("LibraryLabel", names);
        Assert.DoesNotContain(header.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Presets");
        Assert.Empty(header.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>());
        window.Close();
    }

    // studio-header-polish S8: the cable logo moved to the top of the rail; the header starts with the preset code.
    [AvaloniaFact]
    public void The_header_starts_with_the_preset_code_and_has_no_logo()
    {
        var window = Open();
        var header = Named<Control>(window, "HeaderBar");
        Assert.DoesNotContain(header.GetVisualDescendants().OfType<Control>(), c => c.Name == "AppLogo");
        var chip = Named<TextBlock>(window, "SlotChip");
        var chipBox = (Control)chip.Parent!; // the bordered chip
        var row = Assert.IsType<StackPanel>(chipBox.Parent);
        Assert.Same(chipBox, row.Children[0]); // first element of the header's left group
        double left = chipBox.TranslatePoint(new Point(0, 0), header)!.Value.X;
        Assert.Equal(UiTheme.TrafficLightsWidth + 6, left, 1); // right after the traffic-lights block
        window.Close();
    }

    [AvaloniaFact]
    public void The_library_starts_open_in_a_wide_window_with_no_strip()
    {
        var window = Open();
        Assert.True(Named<Control>(window, "LibraryColumn").IsVisible);
        Assert.True(Named<Control>(window, "LibrarySplitter").IsVisible);
        Assert.False(Named<Control>(window, "LibraryStrip").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_panel_collapse_button_hides_the_library_and_shows_the_strip_in_its_place()
    {
        var window = Open();
        var column = Named<Control>(window, "LibraryColumn");
        var main = Named<Control>(window, "MainArea");
        double openLeft = Left(column, window), mainBefore = main.Bounds.Width;

        Click(Named<Button>(window, "LibraryCollapse"));
        window.UpdateLayout();

        Assert.False(column.IsVisible);
        Assert.False(Named<Control>(window, "LibrarySplitter").IsVisible);
        var strip = Named<Control>(window, "LibraryStrip");
        Assert.True(strip.IsVisible);
        Assert.Equal(openLeft, Left(strip, window), 1); // the aside's position, right after the rail
        Assert.Equal(UiTheme.RailWidth, Left(strip, window), 1);
        Assert.InRange(strip.Bounds.Width, 20, 60);
        Assert.InRange(strip.Bounds.Height, 300, 900); // spans the body height
        Assert.True(main.Bounds.Width > mainBefore + 150, $"main {mainBefore} -> {main.Bounds.Width}");
        window.Close();
    }

    [AvaloniaFact]
    public void The_strip_expand_button_is_an_icon_button_named_and_described_as_show_the_list()
    {
        var window = Open();
        Collapse(window);
        var expand = Named<Button>(window, "LibraryExpand");
        Assert.True(expand.IsVisible);
        Assert.Equal("Mostrar la lista de presets", Avalonia.Automation.AutomationProperties.GetName(expand));
        Assert.Equal("Mostrar la lista de presets", ToolTip.GetTip(expand));
        Assert.Empty(expand.GetVisualDescendants().OfType<TextBlock>()); // icon only
        Assert.Single(expand.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        Assert.True(expand.Focusable);
        window.Close();
    }

    [AvaloniaFact]
    public void The_expand_button_reopens_the_library_with_its_chosen_width()
    {
        var window = Open();
        var splitter = Named<Border>(window, "LibrarySplitter");
        for (int i = 0; i < 2; i++)
            splitter.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Right, KeyModifiers = Avalonia.Input.KeyModifiers.Shift });
        window.UpdateLayout();
        double width = window.LibraryWidth;
        Assert.Equal(384, width, 0.5);
        var main = Named<Control>(window, "MainArea");
        double mainOpen = main.Bounds.Width;

        Collapse(window);
        Click(Named<Button>(window, "LibraryExpand"));
        window.UpdateLayout();

        Assert.True(Named<Control>(window, "LibraryColumn").IsVisible);
        Assert.True(splitter.IsVisible);
        Assert.False(Named<Control>(window, "LibraryStrip").IsVisible);
        Assert.Equal(width, window.LibraryWidth, 0.5);
        Assert.Equal(mainOpen, main.Bounds.Width, 0.5);
        window.Close();
    }

    [AvaloniaFact]
    public void A_narrow_window_starts_collapsed_with_the_strip_and_the_strip_opens_it()
    {
        var window = Open(1080);
        Assert.False(Named<Control>(window, "LibraryColumn").IsVisible);
        Assert.True(Named<Control>(window, "LibraryStrip").IsVisible);
        Click(Named<Button>(window, "LibraryExpand"));
        window.UpdateLayout();
        Assert.True(Named<Control>(window, "LibraryColumn").IsVisible);
        Assert.False(Named<Control>(window, "LibraryStrip").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_library_and_the_strip_both_hide_in_the_areas_and_the_choice_comes_back()
    {
        var window = Open();
        Collapse(window);
        Assert.True(await window.NavigateAsync("SettingsWindow"));
        window.UpdateLayout();
        Assert.False(Named<Control>(window, "LibraryColumn").IsVisible);
        Assert.False(Named<Control>(window, "LibraryStrip").IsVisible);
        Assert.True(await window.NavigateAsync(null));
        window.UpdateLayout();
        Assert.False(Named<Control>(window, "LibraryColumn").IsVisible); // collapsed before leaving: still collapsed
        Assert.True(Named<Control>(window, "LibraryStrip").IsVisible);

        Click(Named<Button>(window, "LibraryExpand"));
        window.UpdateLayout();
        Assert.True(await window.NavigateAsync("SettingsWindow"));
        window.UpdateLayout();
        Assert.False(Named<Control>(window, "LibraryColumn").IsVisible);
        Assert.False(Named<Control>(window, "LibraryStrip").IsVisible);
        Assert.True(await window.NavigateAsync(null));
        window.UpdateLayout();
        Assert.True(Named<Control>(window, "LibraryColumn").IsVisible);
        Assert.False(Named<Control>(window, "LibraryStrip").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_expand_button_text_follows_the_language()
    {
        var window = Open(language: "en");
        try
        {
            Collapse(window);
            var expand = Named<Button>(window, "LibraryExpand");
            Assert.Equal("Show the preset list", Avalonia.Automation.AutomationProperties.GetName(expand));
            Assert.Equal("Show the preset list", ToolTip.GetTip(expand));
        }
        finally
        {
            window.Close();
            MacText.SetLanguage("es", persist: false);
        }
    }
}
