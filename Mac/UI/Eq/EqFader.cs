// Our own (odd/tasks/eq-view.md S2): one vertical band fader of a graphic EQ, in the artboard 04 language.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>
/// Vertical fader centred on 0. It only asks for values (<see cref="Requested"/>, <see cref="ResetRequested"/>);
/// <see cref="EqView"/> clamps, steps and sends them through the parameter path, then sets <see cref="Value"/>.
/// </summary>
internal sealed class EqFader : Control
{
    const double ThumbHeight = 10, Inset = 2;
    double value;
    bool dragging;

    internal EqFader(string label, double minimum, double maximum, double step, string unit, IBrush brush)
    {
        Label = label;
        Minimum = minimum;
        Maximum = maximum;
        Step = step > 0 ? step : 1;
        Unit = unit;
        Brush = brush;
        Width = 30;
        MinHeight = 24;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        DoubleTapped += (_, e) => { ResetRequested?.Invoke(); e.Handled = true; };
    }

    internal string Label { get; }
    internal double Minimum { get; }
    internal double Maximum { get; }
    internal double Step { get; }
    internal string Unit { get; }
    internal IBrush Brush { get; set; }
    internal double Value
    {
        get => value;
        set { this.value = value; InvalidateVisual(); }
    }
    internal string ValueText => EqCurve.Signed(Value, Unit);

    internal event Action<double>? Requested;
    internal event Action? ResetRequested;

    /// <summary>Top and bottom of the thumb's travel, in local coordinates.</summary>
    internal (double Top, double Bottom) Track => (ThumbHeight / 2 + Inset, Math.Max(ThumbHeight / 2 + Inset + 1, Bounds.Height - ThumbHeight / 2 - Inset));

    double YOf(double v)
    {
        var (top, bottom) = Track;
        return Maximum > Minimum ? bottom - (Math.Clamp(v, Minimum, Maximum) - Minimum) / (Maximum - Minimum) * (bottom - top) : (top + bottom) / 2;
    }

    /// <summary>The value under <paramref name="y"/>, with a detent of 2 % of the range around 0.</summary>
    internal void DragTo(double y)
    {
        var (top, bottom) = Track;
        double requested = Maximum - (y - top) / (bottom - top) * (Maximum - Minimum);
        if (Minimum < 0 && Maximum > 0 && Math.Abs(requested) < (Maximum - Minimum) * .02) requested = 0;
        Requested?.Invoke(requested);
    }

    /// <summary>Arrows move one step (Shift: five), Home asks for the default.</summary>
    internal bool KeyStep(Key key, KeyModifiers modifiers)
    {
        double step = Step * (modifiers.HasFlag(KeyModifiers.Shift) ? 5 : 1);
        switch (key)
        {
            case Key.Up or Key.Right: Requested?.Invoke(Value + step); return true;
            case Key.Down or Key.Left: Requested?.Invoke(Value - step); return true;
            case Key.Home: ResetRequested?.Invoke(); return true;
            default: return false;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.ClickCount > 1) return;
        Focus();
        dragging = true;
        e.Pointer.Capture(this);
        DragTo(e.GetPosition(this).Y);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (dragging) DragTo(e.GetPosition(this).Y);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!dragging) return;
        dragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        dragging = false;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (KeyStep(e.Key, e.KeyModifiers)) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(GotFocusEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double centre = Bounds.Width / 2;
        var (top, bottom) = Track;
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        // Track (artboard --s3 groove), the centre detent, the bar from 0 to the value in the block colour, the thumb.
        context.DrawRectangle(UiTheme.Surface3, null, new Rect(centre - 2, top, 4, bottom - top), 2, 2);
        double zero = YOf(Math.Clamp(0, Minimum, Maximum));
        context.DrawLine(new Pen(UiTheme.Line2, 1), new Point(centre - 8, zero), new Point(centre + 8, zero));
        double at = YOf(Value);
        if (Math.Abs(at - zero) > .5)
            context.DrawRectangle(Brush, null, new Rect(centre - 2, Math.Min(at, zero), 4, Math.Abs(at - zero)), 2, 2);
        var thumb = new Rect(centre - 11, at - ThumbHeight / 2, 22, ThumbHeight);
        context.DrawRectangle(UiTheme.Text, new Pen(IsFocused ? UiTheme.Accent : UiTheme.Line2, IsFocused ? 2 : 1), thumb, 3, 3);
        context.DrawLine(new Pen(UiTheme.Bg, 1), new Point(centre - 6, at), new Point(centre + 6, at));
    }
}
