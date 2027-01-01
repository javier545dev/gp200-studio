using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/studio-effect-artwork.md S7: the legend row under the signal-flow canvas is gone from the layout; the same four items live in a
/// compact popover opened by a small "Leyenda" button inside the flow, so the canvas keeps the height.
/// </summary>
[Collection("UiLanguage")]
public sealed class FlowLegendTests : IDisposable
{
    readonly string original = UiText.Language;

    public void Dispose() => UiText.Language = original;

    static readonly string[] Spanish =
    [
        "De izquierda a derecha: el orden en que suena", "Punteado: apagado, la señal pasa igual", "Ámbar: lo cambia la escena (antes→ahora)",
        "Arrastra para reordenar · con teclado, ⌥ y flechas",
    ];

    static readonly string[] English =
    [
        "Left to right: the order it plays in", "Dotted: off, the signal passes through", "Amber: the scene changes it (before→now)",
        "Drag to reorder · with the keyboard, ⌥ and arrows",
    ];

    static (EditorWindow Window, SignalFlowView Flow) Open(string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return (window, window.GetVisualDescendants().OfType<SignalFlowView>().Single());
    }

    static Rect RectIn(Visual root, Control control) => new(control.TranslatePoint(default, root) ?? default, control.Bounds.Size);

    static Button LegendButton(SignalFlowView flow) => flow.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "FlowLegendButton");

    static Popup LegendPopup(SignalFlowView flow) => flow.GetLogicalDescendants().OfType<Popup>().Single(p => p.Name == "FlowLegendPopup");

    static List<string> ItemTexts(Popup popup) =>
        popup.Child!.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Name == "FlowLegendText").Select(t => t.Text ?? "").ToList();

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static void Escape(Control target) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = target });

    [AvaloniaFact]
    public void The_legend_row_is_gone_from_the_layout_and_the_canvas_reaches_the_bottom_of_the_flow()
    {
        var (window, flow) = Open();
        // two rows now: the header and the canvas; nothing is laid out below the viewport
        Assert.Equal(2, flow.RowDefinitions.Count);
        var viewport = flow.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "FlowViewport");
        Assert.Equal(flow.Bounds.Height, RectIn(flow, viewport).Bottom, 0.5);
        // none of the four legend sentences is visible in the flow any more (they are in the closed popover only)
        var visible = flow.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.All(Spanish, sentence => Assert.DoesNotContain(sentence, visible));
        Assert.DoesNotContain("Arrastra para reordenar", visible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_legend_button_sits_inside_the_flow_is_named_Leyenda_and_is_reachable_by_keyboard()
    {
        var (window, flow) = Open();
        var button = LegendButton(flow);
        Assert.Equal("Leyenda", Avalonia.Automation.AutomationProperties.GetName(button));
        Assert.Equal("Leyenda", ToolTip.GetTip(button));
        Assert.True(button.Focusable && button.IsTabStop && button.IsEffectivelyEnabled);
        var area = RectIn(flow, button);
        Assert.True(new Rect(flow.Bounds.Size).Contains(area), $"{area} is not inside the flow {flow.Bounds}");
        Assert.InRange(area.Width, 20, 40);
        var viewport = flow.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "FlowViewport");
        Assert.True(area.Bottom <= RectIn(flow, viewport).Bottom + 0.5, "the button is not in a row below the canvas");
        window.Close();
    }

    [AvaloniaFact]
    public void The_popover_lists_the_four_items_in_order_and_they_are_not_clickable()
    {
        var (window, flow) = Open();
        var popup = LegendPopup(flow);
        Assert.False(popup.IsOpen);
        Click(LegendButton(flow));
        Assert.True(popup.IsOpen);
        Assert.Equal(Spanish, ItemTexts(popup));
        Assert.Equal(Spanish, flow.LegendItems);
        // the frame has the HeaderMenu's look and no row is a button
        var frame = Assert.IsType<Border>(popup.Child);
        Assert.Equal("FlowLegendFrame", frame.Name);
        Assert.Equal(UiTheme.Surface1, frame.Background);
        Assert.Equal(UiTheme.Line2, frame.BorderBrush);
        Assert.Equal(new CornerRadius(10), frame.CornerRadius);
        Assert.Equal(HeaderMenu.Shadow, frame.BoxShadow);
        Assert.Empty(frame.GetLogicalDescendants().OfType<Button>());
        Assert.True(popup.IsLightDismissEnabled); // an outside click closes it
        Assert.Equal("Leyenda", Avalonia.Automation.AutomationProperties.GetName(frame));
        window.Close();
    }

    [AvaloniaFact]
    public void The_popover_texts_follow_the_language()
    {
        var (window, flow) = Open("en");
        Click(LegendButton(flow));
        Assert.Equal(English, ItemTexts(LegendPopup(flow)));
        // the name goes through MacText; its English pair ("Leyenda" -> "Legend") belongs in Studio/Infrastructure/Text/MacText.Flow.cs, outside T3's edit surface
        Assert.Equal(MacText.T("Leyenda"), Avalonia.Automation.AutomationProperties.GetName(LegendButton(flow)));
        window.Close();
    }

    [AvaloniaFact]
    public void The_popover_opens_and_closes_with_the_button_and_with_escape()
    {
        var (window, flow) = Open();
        var button = LegendButton(flow);
        var popup = LegendPopup(flow);
        Click(button);
        Assert.True(popup.IsOpen);
        Click(button);
        Assert.False(popup.IsOpen);
        Click(button);
        Assert.True(popup.IsOpen);
        Escape(Assert.IsAssignableFrom<Control>(popup.Child));
        Assert.False(popup.IsOpen);
        Dispatcher.UIThread.RunJobs();
        Click(button); // it opens again after closing
        Assert.True(popup.IsOpen);
        popup.IsOpen = false; // a light dismiss
        Assert.False(popup.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void The_zoom_message_that_used_to_replace_the_legend_row_shows_as_a_toast_inside_the_canvas()
    {
        var (window, flow) = Open();
        var toast = flow.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "FlowMessage");
        Assert.False(toast.IsVisible);
        flow.ZoomOut();
        window.UpdateLayout();
        Assert.Equal("Zoom de la ruta: 90 %.", flow.Message);
        Assert.True(toast.IsVisible);
        var viewport = flow.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "FlowViewport");
        Assert.True(RectIn(flow, viewport).Contains(RectIn(flow, toast)), "the toast is inside the canvas");
        window.Close();
    }
}
