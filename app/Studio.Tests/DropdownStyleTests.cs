using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/studio-custom-dropdowns.md S3/S4: every ComboBox dropdown looks like <see cref="HeaderMenu"/> (surface 1, 1 px
/// line 2 border, radius 10, the same shadow, 30 px rows, hover/selected colours of the HeaderMenu rows); behaviour unchanged.
/// </summary>
[Collection("UiLanguage")]
public sealed class DropdownStyleTests
{
    static (Window Window, Border Frame, List<ComboBoxItem> Items) Open(ComboBox combo, Window? window = null)
    {
        window ??= new Window { Width = 400, Height = 300, Content = combo };
        window.Show();
        combo.IsDropDownOpen = true;
        window.UpdateLayout();
        var popup = combo.GetVisualDescendants().OfType<Popup>().First();
        var frame = Assert.IsType<Border>(popup.Child);
        return (window, frame, frame.GetVisualDescendants().OfType<ComboBoxItem>().ToList());
    }

    static void AssertLooksLikeHeaderMenu(Border frame, List<ComboBoxItem> items)
    {
        Assert.Equal("PopupBorder", frame.Name);
        Assert.Same(UiTheme.Surface1, frame.Background);
        Assert.Same(UiTheme.Line2, frame.BorderBrush);
        Assert.Equal(new Thickness(1), frame.BorderThickness);
        Assert.Equal(new CornerRadius(10), frame.CornerRadius);
        Assert.Equal(new Thickness(4), frame.Padding);
        Assert.Equal(1, frame.BoxShadow.Count);
        var shadow = frame.BoxShadow[0];
        Assert.Equal(12, shadow.OffsetY);
        Assert.Equal(32, shadow.Blur);
        Assert.Equal(Color.FromArgb(0x8C, 0, 0, 0), shadow.Color);
        Assert.NotEmpty(items);
        Assert.All(items, i =>
        {
            Assert.Equal(HeaderMenu.RowHeight, i.MinHeight);
            Assert.Equal(HeaderMenu.RowHeight, i.Bounds.Height, 0.5);
            Assert.Equal(new CornerRadius(6), i.CornerRadius);
            Assert.Equal(12.5, i.FontSize);
            Assert.Equal(FontWeight.SemiBold, i.FontWeight);
        });
    }

    [AvaloniaFact]
    public void The_dropdown_of_any_ComboBox_uses_the_HeaderMenu_look_once_the_app_styles_are_installed()
    {
        var main = new EditorWindow([], autoConnect: false); // the app's style setup runs with the main window
        var (window, frame, items) = Open(new ComboBox { ItemsSource = new[] { "a", "b", "c" }, SelectedIndex = 1 });
        AssertLooksLikeHeaderMenu(frame, items);
        window.Close();
    }

    [AvaloniaFact]
    public void The_ComboBoxes_of_an_area_use_it_and_keep_their_behaviour()
    {
        MacText.SetLanguage("es", persist: false);
        var combo = new ComboBox { ItemsSource = new[] { "4/4", "3/4", "6/8" }, SelectedIndex = 0, Width = 84 };
        var window = new AreaView("T", "", 400, 300) { Body = combo }.Show();
        var (_, frame, items) = Open(combo, window);
        AssertLooksLikeHeaderMenu(frame, items);
        // Behaviour unchanged: the same three entries, the chosen one selected, closing keeps the selection.
        Assert.Equal(["4/4", "3/4", "6/8"], items.Select(i => i.Content));
        Assert.True(items[0].IsSelected);
        combo.SelectedIndex = 2;
        combo.IsDropDownOpen = false;
        Assert.Equal("6/8", combo.SelectedItem);
        Assert.False(combo.IsDropDownOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void Rows_take_the_HeaderMenu_row_colours_for_hover_and_the_selected_row()
    {
        var main = new EditorWindow([], autoConnect: false);
        var (window, _, items) = Open(new ComboBox { ItemsSource = new[] { "a", "b", "c" }, SelectedIndex = 1 });
        ContentPresenter Presenter(ComboBoxItem item) => item.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
        void Set(ComboBoxItem item, string pseudo, bool on) => ((IPseudoClasses)item.Classes).Set(pseudo, on);

        // Plain row: transparent, text 2. Hover: surface 3 and text, as a HeaderMenu row.
        Assert.Equal(Colors.Transparent, Assert.IsAssignableFrom<ISolidColorBrush>(Presenter(items[0]).Background).Color);
        Set(items[0], ":pointerover", true);
        window.UpdateLayout();
        Assert.Same(UiTheme.Surface3, Presenter(items[0]).Background);
        Assert.Same(UiTheme.Text, Presenter(items[0]).Foreground);
        Set(items[0], ":pointerover", false);

        // The chosen row is lifted (surface 2) with the 3 px amber edge, as HeaderMenuItem.Selected.
        window.UpdateLayout();
        Assert.True(items[1].IsSelected);
        Assert.Same(UiTheme.Surface2, Presenter(items[1]).Background);
        Assert.Same(UiTheme.Accent, Presenter(items[1]).BorderBrush);
        Assert.Equal(new Thickness(3, 0, 0, 0), Presenter(items[1]).BorderThickness);
        Assert.Same(UiTheme.Text, Presenter(items[1]).Foreground);
        window.Close();
    }
}
