// Ported from Editor/Source/UI/RotaryKnob.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class RotaryKnob : Slider
{
    internal int? PeqWord { get; init; }

    public RotaryKnob()
    {
        Orientation = Avalonia.Layout.Orientation.Vertical;
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
    }

    void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        var step = TickFrequency > 0 ? TickFrequency : (Maximum - Minimum) / 100d;
        Value = Math.Clamp(Value + e.Delta.Y * step, Minimum, Maximum);
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var center = Bounds.Center;
        var radius = Math.Max(4, Math.Min(Bounds.Width, Bounds.Height) / 2 - 5);
        context.DrawEllipse(Brush.Parse("#19212C"), new Pen(Brush.Parse("#70E0BA"), 2), center, radius, radius);
        var angle = (Value - Minimum) / Math.Max(1, Maximum - Minimum) * Math.PI * 1.5 + Math.PI * .75;
        var tip = new Point(center.X + Math.Cos(angle) * radius * .72, center.Y + Math.Sin(angle) * radius * .72);
        context.DrawLine(new Pen(Brushes.White, 2), center, tip);
    }
}
