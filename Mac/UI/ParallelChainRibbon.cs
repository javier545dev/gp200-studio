// Ported from Editor/Source/Services/ParallelChainRibbon.cs @ aac84f9
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class ParallelChainRibbon : Grid
{
    internal ParallelChainRibbon()
    {
        ColumnDefinitions = new ColumnDefinitions("*,*");
        Children.Add(new Border { Background = Brush.Parse("#1A4B4E"), Padding = new Avalonia.Thickness(8), Child = new TextBlock { Text = "A", HorizontalAlignment = HorizontalAlignment.Center } });
        var b = new Border { Background = Brush.Parse("#392E52"), Padding = new Avalonia.Thickness(8), Child = new TextBlock { Text = "B", HorizontalAlignment = HorizontalAlignment.Center } };
        Grid.SetColumn(b, 1);
        Children.Add(b);
    }
}
