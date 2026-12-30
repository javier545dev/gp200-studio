// Our own (odd/tasks/eq-view.md S2, L2): a graphic EQ band as a focusable point on the response curve.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>
/// One graphic band on the curve: a dot in the block colour (amber when the selected scene changes the band) that
/// takes the focus (Tab, left to right, amber ring), moves with the arrows (Shift: five steps), resets with Home or
/// double-click and drags up and down. Its "125Hz · +3" label is a sibling the graph lays out without overlaps.
/// It only asks the graph for values; <see cref="EqView"/> clamps, steps and applies them.
/// </summary>
internal sealed class EqBandPoint : Control
{
    internal const double Extent = 24;
    readonly EqGraphView graph;

    internal EqBandPoint(EqGraphView graph, int index, bool sceneChanged)
    {
        this.graph = graph;
        Index = index;
        SceneChanged = sceneChanged;
        Width = Height = Extent;
        Focusable = true;
        IsTabStop = true;
        TabIndex = index;
        FocusAdorner = null;
        Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        LabelBlock = new TextBlock
        {
            FontSize = 10.5, FontWeight = FontWeight.SemiBold, FontFeatures = InspectorKit.Tabular, IsHitTestVisible = false,
            Foreground = sceneChanged ? UiTheme.Accent : UiTheme.Text, Padding = new Thickness(3, 0), Background = UiTheme.Surface1,
        };
        Refresh();
        DoubleTapped += (_, e) => { graph.RequestReset(Index); e.Handled = true; };
    }

    internal int Index { get; }
    internal bool SceneChanged { get; }
    internal TextBlock LabelBlock { get; }
    internal IBrush Brush => SceneChanged ? UiTheme.Accent : graph.CurveBrush;
    internal string ValueText => EqCurve.Signed(graph.Band(Index).Gain);
    internal string Text => $"{graph.Band(Index).Label} · {ValueText}";

    internal void Refresh()
    {
        LabelBlock.Text = Text;
        Avalonia.Automation.AutomationProperties.SetName(this, Text);
    }

    /// <summary>Up/Down: the band's gain (Shift: five steps); Left/Right: the previous/next band; Home: the default.</summary>
    internal bool KeyStep(Key key, KeyModifiers modifiers)
    {
        graph.Select(Index);
        if (key is Key.Left or Key.Right)
        {
            int next = Index + (key == Key.Right ? 1 : -1);
            if (next >= 0 && next < graph.Handles.Count) graph.Handles[next].Focus(NavigationMethod.Directional);
            return true;
        }
        return graph.KeyStep(key, modifiers);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (KeyStep(e.Key, e.KeyModifiers)) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus(NavigationMethod.Pointer);
        e.Handled = true;
        if (e.ClickCount > 1) return;
        graph.BeginBand(Index);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (graph.Dragging == Index) graph.DragTo(e.GetPosition(graph));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (graph.Dragging != Index) return;
        graph.EndDrag();
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (graph.Dragging == Index) graph.EndDrag();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        graph.Select(Index);
        InvalidateVisual();
    }

    protected override void OnLostFocus(RoutedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        // The whole square takes the pointer; the dot is drawn in its centre, the amber ring while focused.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
        double radius = IsFocused ? 6 : 5;
        context.DrawEllipse(Brush, new Pen(UiTheme.Bg, 2), centre, radius, radius);
        if (IsFocused) context.DrawEllipse(null, new Pen(UiTheme.Accent, 1.5), centre, radius + 3, radius + 3);
    }
}
