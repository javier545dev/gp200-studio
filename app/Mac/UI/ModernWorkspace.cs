// Ported from Editor/Source/UI/ModernWorkspace.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>Avalonia counterpart of the WPF modern-shell helpers. Avalonia styles are applied in code
/// instead of the upstream runtime-parsed WPF ResourceDictionary.</summary>
internal sealed class ModernWorkspace : Grid
{
    internal ModernWorkspace(PresetDocument document)
    {
        ColumnDefinitions = new ColumnDefinitions("*,*");
        var overview = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
        overview.Children.Add(new TextBlock { Text = UiText.T("Tu preset"), FontSize = 22, FontWeight = FontWeight.SemiBold });
        overview.Children.Add(Detail(UiText.T("Nombre"), document.Name));
        overview.Children.Add(Detail("VOL", document.Volume.ToString()));
        overview.Children.Add(Detail("PAN", document.Pan.ToString()));
        overview.Children.Add(Detail("BPM", document.Tempo.ToString()));
        Children.Add(overview);

        var notice = new Border
        {
            Margin = new Thickness(16),
            Padding = new Thickness(16),
            Background = Brush.Parse("#19212C"),
            CornerRadius = new CornerRadius(8),
            Child = new TextBlock
            {
                Text = MacText.T("Los cambios locales se conservan en el documento. Conecta la GP-200 para edición en vivo."),
                Foreground = Brush.Parse("#91A1B4"),
                TextWrapping = TextWrapping.Wrap
            }
        };
        Grid.SetColumn(notice, 1);
        Children.Add(notice);
    }

    static Control Detail(string label, string value) => new Border
    {
        Padding = new Thickness(10, 7),
        Background = Brush.Parse("#19212C"),
        CornerRadius = new CornerRadius(5),
        Child = new TextBlock { Text = $"{label} · {value}" }
    };
}
