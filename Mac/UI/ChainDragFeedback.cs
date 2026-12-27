// Ported from Editor/Source/UI/ChainDragFeedback.cs @ aac84f9
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class ChainDragFeedback : Control
{
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(Brush.Parse("#1A4B4E"), new Pen(Brush.Parse("#70E0BA"), 1), Bounds);
    }

    internal static Task<DragDropEffects> StartAsync(PointerEventArgs trigger, IDataObject data)
        => DragDrop.DoDragDrop(trigger, data, DragDropEffects.Move);
}
