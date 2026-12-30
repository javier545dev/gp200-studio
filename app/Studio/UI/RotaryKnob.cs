// Ported from Editor/Source/UI/RotaryKnob.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>Presentation-only rotary slider; document and live-edit handlers remain shared by its host.</summary>
internal sealed class RotaryKnob : Slider
{
    internal int? PeqWord { get; init; }
    /// <summary>Colour of the value arc: the block's category colour, amber when a scene changes the value.</summary>
    internal IBrush ArcBrush { get; set; } = Accent;
    /// <summary>Artboard .btk: a tick outside the arc at another value of the same parameter (the one the shown scene sets); null = no tick.</summary>
    internal double? MarkValue { get; set; }
    Point origin;
    double initial;
    bool dragging;
    static readonly IBrush Ring = Brush.Parse("#37434F");
    static readonly IBrush Accent = Brush.Parse("#31D8CA");

    public RotaryKnob()
    {
        Orientation = Avalonia.Layout.Orientation.Vertical;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        AddHandler(PointerWheelChangedEvent, OnWheel, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    internal double Constrain(double value)
    {
        if (IsSnapToTickEnabled && TickFrequency > 0)
        {
            var start = PeqWord.HasValue && dragging ? initial : Minimum;
            value = start + Math.Round((value - start) / TickFrequency) * TickFrequency;
        }
        return Math.Clamp(value, Minimum, Maximum);
    }

    internal void BeginDrag(Point point) { origin = point; initial = Value; dragging = true; }

    internal void DragTo(Point point)
    {
        if (!dragging)
            return;
        if (PeqWord is int word)
        {
            var delta = (int)(origin.Y - point.Y + (point.X - origin.X) * .25);
            if (delta != 0)
            {
                Value = Catalog.PeqStep(word, Value, delta);
                origin = point;
            }
            return;
        }
        Value = Constrain(initial + (origin.Y - point.Y + (point.X - origin.X) * .25) * (Maximum - Minimum) / 180);
    }

    internal void EndDrag() => dragging = false;

    internal bool KeyStep(Key key)
    {
        var step = TickFrequency > 0 ? TickFrequency : 1;
        switch (key)
        {
            case Key.Home: Value = Minimum; break;
            case Key.End: Value = Maximum; break;
            case Key.Up:
            case Key.Right: Value = Constrain(Value + step); break;
            case Key.Down:
            case Key.Left: Value = Constrain(Value - step); break;
            default: return false;
        }
        return true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            Focus();
            BeginDrag(e.GetPosition(this));
            e.Pointer.Capture(this);
            e.Handled = true;
        }
        base.OnPointerPressed(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (dragging)
        {
            DragTo(e.GetPosition(this));
            e.Handled = true;
        }
        base.OnPointerMoved(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (dragging)
        {
            EndDrag();
            e.Pointer.Capture(null);
            e.Handled = true;
        }
        base.OnPointerReleased(e);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        EndDrag();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (KeyStep(e.Key))
        {
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        var step = TickFrequency > 0 ? TickFrequency : 1;
        Value = PeqWord is int word ? Catalog.PeqStep(word, Value, Math.Sign(e.Delta.Y)) : Constrain(Value + Math.Sign(e.Delta.Y) * step);
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        // Artboard 04 .knob (60x60 viewBox): track arc r 23 from 135° to 405°, value arc in the category colour, cap r 15, pointer r 6-13.
        // Render works in local coordinates: Bounds.Center is in the parent's space and shifts the drawing.
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var scale = Math.Max(.2, Math.Min(Bounds.Width, Bounds.Height) / 60);
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        var fraction = Maximum > Minimum ? Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0, 1) : 0;
        var angleAtValue = 135 + fraction * 270;
        context.DrawGeometry(null, new Pen(UiTheme.Line2, 5 * scale, lineCap: PenLineCap.Round), Arc(23 * scale, 135, 405));
        if (angleAtValue > 135.5)
            context.DrawGeometry(null, new Pen(IsEnabled ? ArcBrush : Ring, 5 * scale, lineCap: PenLineCap.Round), Arc(23 * scale, 135, angleAtValue));
        context.DrawEllipse(UiTheme.Surface3, new Pen(UiTheme.Line2, 1), center, 15 * scale, 15 * scale);
        context.DrawLine(new Pen(UiTheme.Text, 2.5 * scale, lineCap: PenLineCap.Round), At(6 * scale, angleAtValue), At(13 * scale, angleAtValue));
        if (MarkValue is { } mark && Maximum > Minimum)
        {
            var markAngle = 135 + Math.Clamp((mark - Minimum) / (Maximum - Minimum), 0, 1) * 270;
            context.DrawLine(new Pen(UiTheme.Text, 2 * scale, lineCap: PenLineCap.Round), At(26.5 * scale, markAngle), At(30 * scale, markAngle));
        }
        if (IsKeyboardFocusWithin)
            context.DrawEllipse(null, new Pen(UiTheme.Text2, 1), center, 29.5 * scale, 29.5 * scale);

        Point At(double distance, double degrees) =>
            new(center.X + Math.Cos(degrees * Math.PI / 180) * distance, center.Y + Math.Sin(degrees * Math.PI / 180) * distance);
        Geometry Arc(double radius, double from, double to)
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(At(radius, from), false);
                path.ArcTo(At(radius, to), new Size(radius, radius), 0, to - from > 180, SweepDirection.Clockwise);
                path.EndFigure(false);
            }
            return geometry;
        }
    }
}
