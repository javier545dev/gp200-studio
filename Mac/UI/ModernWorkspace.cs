// Ported from Editor/Source/UI/ModernWorkspace.cs @ aac84f9
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class ModernWorkspace : Grid
{
    // Avalonia styles replace the runtime-parsed WPF ModernStyles dictionary and templates.
    internal ModernWorkspace()
    {
        ColumnDefinitions = new ColumnDefinitions("2*,*");
        var controls = new StackPanel { Spacing = 14, Margin = new Thickness(16) };
        controls.Children.Add(new TextBlock { Text = "Bloque", FontSize = 22, FontWeight = FontWeight.SemiBold });
        controls.Children.Add(new TextBlock { Text = "Selecciona un bloque de la cadena para ajustar sus parámetros.", Foreground = Brush.Parse("#91A1B4") });
        controls.Children.Add(new RotaryKnob { Minimum = 0, Maximum = 100, Value = 50, Width = 96, Height = 96, HorizontalAlignment = HorizontalAlignment.Left });
        Children.Add(controls);

        var graph = new EqGraph { Margin = new Thickness(16), MinHeight = 230 };
        Grid.SetColumn(graph, 1);
        Children.Add(graph);
    }
}
