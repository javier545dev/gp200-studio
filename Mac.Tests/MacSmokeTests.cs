using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Xunit;

namespace Gp200.Replica;

public sealed class MacSmokeTests
{
    [AvaloniaFact]
    public void App_starts_and_editor_window_constructs_without_a_device()
    {
        Assert.IsType<App>(Application.Current);
        var window = new EditorWindow([]);
        Assert.Equal("GP200 Replica · Editor local", window.Title);
        Assert.NotNull(window.Content);
    }

    [AvaloniaFact]
    public void Editor_window_and_custom_controls_render_a_frame()
    {
        Render(new EditorWindow([]));
        Render(new EqGraph());
        Render(new RotaryKnob { Minimum = 0, Maximum = 100, Value = 50 });
    }

    [AvaloniaFact]
    public void Scene_toolbar_shows_base_and_scenes_a_through_d()
    {
        var toolbar = new SceneToolbar();
        Assert.Equal("BASE", toolbar.BaseButton.Content);
        Assert.Equal(new object?[] { "A", "B", "C", "D" }, toolbar.Buttons.Select(button => button.Content).ToArray());
    }

    static void Render(Control control)
    {
        control.Measure(new Size(640, 480));
        control.Arrange(new Rect(0, 0, 640, 480));
        var target = new RenderTargetBitmap(new PixelSize(640, 480));
        target.Render(control);
    }
}
