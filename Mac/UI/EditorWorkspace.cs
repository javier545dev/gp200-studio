// Ported from Editor/Source/UI/EditorWorkspace.cs @ aac84f9
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Gp200.Replica;

internal sealed class EditorWorkspace : Grid
{
    internal EditorWorkspace()
    {
        RowDefinitions = new RowDefinitions("Auto,*");
        var chain = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 20, 0, 14) };
        foreach (var label in new[] { "INPUT", "FX", "AMP", "EQ", "IR", "OUTPUT" })
            chain.Children.Add(new ChainBlock(label));
        Children.Add(chain);

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Bloque", Content = new ModernWorkspace() });
        tabs.Items.Add(new TabItem { Header = "General", Content = new TextBlock { Text = "Edita una copia local. Exporta el resultado a un archivo nuevo cuando quieras conservarlo.", Margin = new Thickness(16) } });
        Grid.SetRow(tabs, 1);
        Children.Add(tabs);
    }
}
