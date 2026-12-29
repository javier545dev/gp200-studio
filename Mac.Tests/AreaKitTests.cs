using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

public sealed class AreaKitTests
{
    sealed class ProfileHost : IProfileHost
    {
        AppPreferences preferences = new();
        public AppPreferences Load() => preferences;
        public void Save(AppPreferences value) => preferences = value;
        public string PedalState => "No conectada";
        public string? Warning => null;
    }

    static T Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    public void An_area_window_has_the_prototype_header_and_status_bar_instead_of_the_grey_title_bar()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new ProfileAreaWindow(new ProfileHost());
        window.Show();
        Assert.IsAssignableFrom<AreaWindow>(window);
        Assert.True(window.ExtendClientAreaToDecorationsHint);
        Assert.Equal(AreaWindow.HeaderHeight, window.ExtendClientAreaTitleBarHeightHint);
        Assert.Equal("Perfil del dispositivo", Named<TextBlock>(window, "AreaTitle").Text);
        // The window's status text lives in the status bar at the bottom.
        var bar = Named<Grid>(window, "AreaStatusBar");
        Assert.Contains(bar.GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "ProfileStatus");
        // The main action is the amber primary button; the pedal state is a chip in the header.
        Assert.Contains("primary", Named<Button>(window, "SaveProfile").Classes);
        Assert.True(Named<Border>(window, "AreaChip").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Area_buttons_use_the_prototype_measures()
    {
        var window = new AreaWindow("T", "", 400, 300) { Body = new Button { Name = "B", Content = "x" } };
        window.Show();
        var button = Named<Button>(window, "B");
        Assert.Equal(30, button.MinHeight);
        Assert.Equal(new Avalonia.CornerRadius(8), button.CornerRadius);
        Assert.Same(UiTheme.Surface2, button.Background);
        Assert.Equal(12.5, button.FontSize);
        window.Close();
    }
}
