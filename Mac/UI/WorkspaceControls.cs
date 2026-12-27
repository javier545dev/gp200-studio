// Ported from Editor/Source/UI/WorkspaceControls.cs @ aac84f9
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class ChainBlock : Button
{
    internal ChainBlock(string label)
    {
        Content = label;
        MinWidth = 72;
        Height = 52;
        Background = Brush.Parse("#273647");
        Foreground = Brushes.White;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        AddHandler(PointerPressedEvent, (_, _) => PseudoClasses.Add(":pressed"), RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => PseudoClasses.Remove(":pressed"), RoutingStrategies.Tunnel);
    }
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
