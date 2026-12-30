// Ported from Editor/Source/UI/ChainControls.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class ChainEndpointHandle : Border
{
    internal ChainEndpointHandle(bool isReturn, double size)
    {
        Width = Height = size;
        Background = Brush.Parse(isReturn ? "#BD9EFF" : "#70E0BA");
        CornerRadius = new CornerRadius(size / 2);
        Child = new TextBlock { Text = isReturn ? "R" : "S", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
    }
}

internal sealed class ChainSplitHandle : Border
{
    internal ChainSplitHandle()
    {
        Background = Brush.Parse("#137F77");
        Child = new TextBlock { Text = "◆", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
    }
}
