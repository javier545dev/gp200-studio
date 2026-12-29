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
        // Render works in local coordinates: Bounds.Center is in the parent's space and shifts the drawing.
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = Math.Max(4, Math.Min(Bounds.Width, Bounds.Height) * .34);
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        for (var index = 0; index <= 10; index++)
        {
            var angle = (135 + index * 27) * Math.PI / 180;
            context.DrawLine(new Pen(Ring, 1.4), At(radius + 8, angle), At(radius + 12, angle));
        }
        context.DrawEllipse(Brush.Parse("#060A0F"), null, new Point(center.X, center.Y + 3), radius + 4, radius + 4);
        context.DrawEllipse(Brush.Parse("#1E2731"), new Pen(Ring, 1), center, radius, radius);
        var fraction = Maximum > Minimum ? Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0, 1) : 0;
        var angleAtValue = (135 + fraction * 270) * Math.PI / 180;
        context.DrawLine(new Pen(IsEnabled ? Accent : Ring, 3), At(radius * .43, angleAtValue), At(radius * .79, angleAtValue));
        if (IsKeyboardFocusWithin)
            context.DrawEllipse(null, new Pen(Accent, 1), center, radius + 16, radius + 16);

        Point At(double distance, double angle) => new(center.X + Math.Cos(angle) * distance, center.Y + Math.Sin(angle) * distance);
    }
}
