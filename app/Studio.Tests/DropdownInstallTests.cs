using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/studio-custom-dropdowns.md S3: the shared ComboBox dropdown style is installed once, app-wide.</summary>
[Collection("UiLanguage")]
public sealed class DropdownInstallTests
{
    [AvaloniaFact]
    public void The_dropdown_styles_live_once_in_the_application_however_many_windows_ask_for_them()
    {
        _ = new EditorWindow([], autoConnect: false);
        _ = new EditorWindow([], autoConnect: false);
        _ = new AreaView("T", "", 400, 300);
        DropdownStyles.Install();
        DropdownStyles.Install();
        Assert.Single(Application.Current!.Styles.OfType<DropdownStyles>());
    }

    [AvaloniaFact]
    public void A_ComboBox_created_after_the_install_gets_the_frame_without_any_window_setup()
    {
        DropdownStyles.Install();
        var combo = new ComboBox { ItemsSource = new[] { "a", "b" }, SelectedIndex = 0 };
        var window = new Window { Content = combo };
        window.Show();
        combo.IsDropDownOpen = true;
        window.UpdateLayout();
        var frame = Assert.IsType<Border>(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(combo).OfType<Avalonia.Controls.Primitives.Popup>().First().Child);
        Assert.Same(UiTheme.Surface1, frame.Background);
        window.Close();
    }
}
