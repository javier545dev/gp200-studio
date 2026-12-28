// Ported from Editor/Source/UI/WorkspaceControls.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class ChainBlock : Button
{
    internal ChainBlock(byte module, string label, bool selected)
    {
        Module = module;
        Tag = $"chain-module-{module}";
        Content = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = $"{module + 1:00}", FontSize = 10, Foreground = Brush.Parse("#91A1B4"), HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 11 }
            }
        };
        MinWidth = 72;
        Height = 74;
        Padding = new Thickness(5);
        Background = Brush.Parse(selected ? "#1A4B4E" : "#151E28");
        BorderBrush = Brush.Parse(selected ? "#70E0BA" : "#354456");
        BorderThickness = new Thickness(1);
        Foreground = Brushes.White;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Center;
        AddHandler(PointerPressedEvent, (_, _) => PseudoClasses.Add(":pressed"), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => PseudoClasses.Remove(":pressed"), Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    internal byte Module { get; }
}

internal sealed class WorkspaceSection : StackPanel
{
    internal WorkspaceSection(string title, string description)
    {
        Spacing = 6;
        Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.SemiBold });
        Children.Add(new TextBlock { Text = description, Foreground = Brush.Parse("#91A1B4"), TextWrapping = TextWrapping.Wrap });
    }
}
