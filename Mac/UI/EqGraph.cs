// Ported from Editor/Source/UI/EqGraph.cs @ aac84f9
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class EqGraph : Control
{
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(Brush.Parse("#19212C"), null, Bounds);
        var grid = new Pen(Brush.Parse("#354456"), 1);
        for (var x = 0d; x < Bounds.Width; x += 32) context.DrawLine(grid, new Point(x, 0), new Point(x, Bounds.Height));
        for (var y = 0d; y < Bounds.Height; y += 32) context.DrawLine(grid, new Point(0, y), new Point(Bounds.Width, y));
        var curve = new StreamGeometry();
        using (var geometry = curve.Open())
        {
            geometry.BeginFigure(new Point(0, Bounds.Height / 2), false);
            geometry.CubicBezierTo(new Point(Bounds.Width * .25, Bounds.Height * .15), new Point(Bounds.Width * .65, Bounds.Height * .85), new Point(Bounds.Width, Bounds.Height * .35));
            geometry.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(Brush.Parse("#70E0BA"), 2), curve);
    }
}
