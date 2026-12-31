using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>main-fidelity L6: the library column is resized with a vertical splitter like the flow / inspector one.</summary>
[Collection("UiLanguage")]
public sealed class LibraryResizeTests
{
    sealed class Area(string key) : AreaView(key, "", 600, 400);

    static EditorWindow Open(double width = 1600)
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = width, Height = 900 };
        window.AreaFactoryForTest = key => new Area(key);
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    // The column's width: the library and the splitter bar that closes it, up to the content.
    static double LibraryWidth(Window window) =>
        Named<Control>(window, "MainArea").TranslatePoint(default, window)!.Value.X - Named<Control>(window, "LibraryColumn").TranslatePoint(default, window)!.Value.X;

    static Point Centre(Window window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    [AvaloniaFact]
    public void The_splitter_looks_like_the_flow_splitter_and_sits_between_the_library_and_the_content()
    {
        var window = Open();
        Assert.Equal(UiTheme.LibraryWidth, LibraryWidth(window), 0.5);
        var splitter = Named<Border>(window, "LibrarySplitter");
        Assert.True(splitter.IsVisible);
        Assert.True(splitter.Focusable);
        Assert.Same(UiTheme.Surface1, splitter.Background);
        Assert.Same(UiTheme.Line, splitter.BorderBrush);
        Assert.NotNull(splitter.Cursor);
        var grip = Assert.IsType<Border>(splitter.Child);
        Assert.Equal(3, grip.Width);
        Assert.Equal(40, grip.Height);
        Assert.Same(UiTheme.Line2, grip.Background);
        var library = Named<Control>(window, "LibraryColumn");
        double libraryRight = library.TranslatePoint(new Point(library.Bounds.Width, 0), window)!.Value.X;
        double splitterLeft = splitter.TranslatePoint(default, window)!.Value.X;
        double mainLeft = Named<Control>(window, "MainArea").TranslatePoint(default, window)!.Value.X;
        Assert.Equal(libraryRight, splitterLeft, 0.5);
        Assert.Equal(splitterLeft + splitter.Bounds.Width, mainLeft, 0.5);
        Assert.InRange(splitter.Bounds.Width, 6, 10);
        // The hit area is wider than the bar.
        var hit = Named<Control>(window, "LibrarySplitterHit");
        Assert.True(hit.Bounds.Width >= 16, $"hit {hit.Bounds.Width}");
        window.Close();
    }

    [AvaloniaFact]
    public void Dragging_changes_the_width_between_240_and_480_and_a_double_click_resets_it()
    {
        var window = Open();
        var splitter = Named<Border>(window, "LibrarySplitter");
        var start = Centre(window, splitter);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Point(60, 0));
        window.MouseUp(start + new Point(60, 0), MouseButton.Left);
        window.UpdateLayout();
        Assert.Equal(348, LibraryWidth(window), 0.5);

        start = Centre(window, splitter);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Point(400, 0));
        window.MouseUp(start + new Point(400, 0), MouseButton.Left);
        window.UpdateLayout();
        Assert.Equal(480, LibraryWidth(window), 0.5);

        start = Centre(window, splitter);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start - new Point(600, 0));
        window.MouseUp(start - new Point(600, 0), MouseButton.Left);
        window.UpdateLayout();
        Assert.Equal(240, LibraryWidth(window), 0.5);

        start = Centre(window, splitter);
        window.MouseDown(start, MouseButton.Left);
        window.MouseUp(start, MouseButton.Left);
        window.MouseDown(start, MouseButton.Left);
        window.MouseUp(start, MouseButton.Left);
        window.UpdateLayout();
        Assert.Equal(UiTheme.LibraryWidth, LibraryWidth(window), 0.5);
        window.Close();
    }

    [AvaloniaFact]
    public void The_splitter_works_with_the_keyboard()
    {
        var window = Open();
        var splitter = Named<Border>(window, "LibrarySplitter");
        void Press(Key key, KeyModifiers modifiers = KeyModifiers.None)
        {
            splitter.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
            window.UpdateLayout();
        }
        Press(Key.Right);
        Assert.Equal(304, LibraryWidth(window), 0.5);
        Press(Key.Right, KeyModifiers.Shift);
        Assert.Equal(352, LibraryWidth(window), 0.5);
        Press(Key.Left);
        Assert.Equal(336, LibraryWidth(window), 0.5);
        Press(Key.Left, KeyModifiers.Shift);
        Assert.Equal(288, LibraryWidth(window), 0.5);
        for (int i = 0; i < 5; i++) Press(Key.Left, KeyModifiers.Shift);
        Assert.Equal(240, LibraryWidth(window), 0.5);
        for (int i = 0; i < 8; i++) Press(Key.Right, KeyModifiers.Shift);
        Assert.Equal(480, LibraryWidth(window), 0.5);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_width_survives_the_collapse_and_the_area_views()
    {
        var window = Open();
        var splitter = Named<Border>(window, "LibrarySplitter");
        var main = Named<Control>(window, "MainArea");
        for (int i = 0; i < 2; i++)
            splitter.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift });
        window.UpdateLayout();
        Assert.Equal(384, LibraryWidth(window), 0.5);
        double mainWidth = main.Bounds.Width;

        Named<Button>(window, "LibraryCollapse").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Assert.False(splitter.IsVisible);
        Assert.Equal(mainWidth + 384 - EditorWindow.LibraryStripWidth, main.Bounds.Width, 0.5); // the slim strip keeps its column
        Named<Button>(window, "LibraryExpand").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Assert.True(splitter.IsVisible);
        Assert.Equal(384, LibraryWidth(window), 0.5);
        Assert.Equal(mainWidth, main.Bounds.Width, 0.5);

        Assert.True(await window.NavigateAsync("SettingsWindow"));
        window.UpdateLayout();
        Assert.False(splitter.IsVisible);
        Assert.True(await window.NavigateAsync(null));
        window.UpdateLayout();
        Assert.True(splitter.IsVisible);
        Assert.Equal(384, LibraryWidth(window), 0.5);
        window.Close();
    }

    // The compact size set follows the content width: a wider library makes the content compact.
    [AvaloniaFact]
    public void A_wider_library_switches_the_content_to_the_compact_size_set()
    {
        var window = Open(1600);
        var bar = (Border)Named<Control>(window, "SceneBar");
        double main = Named<Control>(window, "MainArea").Bounds.Width;
        Assert.True(main >= UiTheme.CompactWidth, $"main {main}");
        Assert.Equal(16, ((Control)bar.Child!).Margin.Left);
        var splitter = Named<Border>(window, "LibrarySplitter");
        for (int i = 0; i < 4; i++)
            splitter.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift });
        window.UpdateLayout();
        Assert.True(Named<Control>(window, "MainArea").Bounds.Width < UiTheme.CompactWidth);
        Assert.Equal(12, ((Control)bar.Child!).Margin.Left);
        window.Close();
    }
}
