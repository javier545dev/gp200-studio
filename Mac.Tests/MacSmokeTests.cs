using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
        Assert.Contains("Sin dispositivo conectado", window.StatusText);
        Assert.NotNull(window.Content);
        Assert.Equal(11, window.ChainBlockCount);
        Assert.NotNull(window.CurrentDocument);
        Render(window);
    }

    [AvaloniaFact]
    public void Scene_toolbar_maps_recall_and_capture_commands_for_eight_scenes()
    {
        Assert.Equal(new[] { 3, 4, 5, 6, 11, 12, 13, 14 }, Enumerable.Range(0, 8).Select(SceneToolbar.RecallCommandFor));
        Assert.Equal(new[] { 7, 8, 9, 10, 15, 16, 17, 18 }, Enumerable.Range(0, 8).Select(SceneToolbar.CaptureCommandFor));
    }

    [AvaloniaFact]
    public void Exported_prst_bytes_can_be_imported_as_the_same_document()
    {
        var window = new EditorWindow([], autoConnect: false);
        var bytes = window.ExportCurrentBytes();

        window.AddImportedBytes(bytes, "round-trip.prst");

        Assert.Equal(bytes, window.CurrentDocument!.ToBytes());
    }

    [AvaloniaFact]
    public void Drag_reorder_changes_the_document_chain_order()
    {
        var window = new EditorWindow([], autoConnect: false);
        var first = window.CurrentDocument!.Chain[0];

        window.RequestDragReorderForTest(first, 10);

        Assert.Equal(first, window.CurrentDocument!.Chain[10]);
    }

    [AvaloniaFact]
    public void Knob_keyboard_steps_respect_tick_frequency_and_bounds()
    {
        var knob = new RotaryKnob { Minimum = 0, Maximum = 10, Value = 5, TickFrequency = 2, IsSnapToTickEnabled = true };

        Assert.True(knob.KeyStep(Key.Right));
        Assert.Equal(8, knob.Value);
        Assert.True(knob.KeyStep(Key.Left));
        Assert.Equal(6, knob.Value);
        Assert.True(knob.KeyStep(Key.Home));
        Assert.Equal(0, knob.Value);
        Assert.True(knob.KeyStep(Key.End));
        Assert.Equal(10, knob.Value);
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
