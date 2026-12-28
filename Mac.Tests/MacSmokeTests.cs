using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Xunit;

namespace Gp200.Replica;

public sealed class MacSmokeTests
{
    [AvaloniaFact]
    public void Disconnected_editor_window_opens_with_the_eleven_block_chain()
    {
        Assert.IsType<App>(Application.Current);
        var window = new EditorWindow([], autoConnect: false);

        Assert.Equal("GP200 Replica · Editor local", window.Title);
        Assert.NotNull(window.Content);
        Assert.Equal(11, window.ChainBlockCount);
        Assert.NotNull(window.CurrentDocument);
        Render(window);
    }

    [AvaloniaFact]
    public void Scene_toolbar_shows_base_and_scenes_a_through_h()
    {
        var toolbar = new SceneToolbar();

        Assert.Equal("BASE", toolbar.BaseButton.Content);
        Assert.Equal(new object?[] { "A", "B", "C", "D", "E", "F", "G", "H" }, toolbar.Buttons.Select(button => button.Content).ToArray());
    }

    [AvaloniaFact]
    public void Knob_change_updates_the_document_and_undo_restores_it()
    {
        var window = new EditorWindow([], autoConnect: false);
        var before = window.CurrentDocument!.ToBytes();
        var knob = Assert.IsType<RotaryKnob>(window.FirstKnob);
        var step = knob.TickFrequency > 0 ? knob.TickFrequency : 1;
        var next = knob.Value + step <= knob.Maximum ? knob.Value + step : knob.Value - step;

        knob.Value = next;

        Assert.False(before.SequenceEqual(window.CurrentDocument!.ToBytes()));
        Assert.True(window.UndoLastChange());
        Assert.Equal(before, window.CurrentDocument!.ToBytes());
    }

    [AvaloniaFact]
    public void Custom_controls_render_a_frame()
    {
        Render(new EqGraph());
        Render(new RotaryKnob { Minimum = 0, Maximum = 100, Value = 50 });
    }

    static void Render(Control control)
    {
        control.Measure(new Size(1380, 930));
        control.Arrange(new Rect(0, 0, 1380, 930));
        var target = new RenderTargetBitmap(new PixelSize(1380, 930));
        target.Render(control);
    }
}
