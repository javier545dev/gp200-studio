// Ported from Editor/Source/UI/ChainDragFeedback.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class ChainDragFeedback : Control
{
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(Brush.Parse("#1A4B4E"), new Pen(Brush.Parse("#70E0BA"), 1), Bounds);
    }

}
