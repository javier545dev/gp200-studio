// Ported from Editor/Source/UI/EditorWindow.cs @ aac84f9
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

public sealed partial class EditorWindow : Window
{
    static readonly IBrush BackgroundBrush = Brush.Parse("#10151C");
    static readonly IBrush TextBrush = Brush.Parse("#EAF0F7");
    static readonly IBrush Muted = Brush.Parse("#91A1B4");
    readonly TextBlock status = new() { Foreground = Muted, TextWrapping = TextWrapping.Wrap };
    readonly SceneToolbar sceneToolbar = new();

    public EditorWindow(string[] paths, bool autoConnect = true)
    {
        Title = "GP200 Replica · Editor local";
        Width = 1380;
        Height = 930;
        MinWidth = 1080;
        MinHeight = 760;
        Background = BackgroundBrush;
        Foreground = TextBrush;
        Content = BuildModernShell(paths);
    }

    Control BuildModernShell(string[] paths)
    {
        var root = new DockPanel { Margin = new Thickness(24), LastChildFill = true };
        var footer = new Border
        {
            Padding = new Thickness(12, 10),
            Background = Brush.Parse("#19212C"),
            Child = status
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        var header = new StackPanel { Spacing = 8 };
        header.Children.Add(new TextBlock { Text = "GP200 Replica · Editor local", FontSize = 28, FontWeight = FontWeight.SemiBold });
        header.Children.Add(new TextBlock { Text = "Un espacio para tu sonido", FontSize = 20, Foreground = Muted });
        header.Children.Add(new TextBlock { Text = "Abre tus presets para explorar bloques, parámetros y asignaciones.", Foreground = Muted });
        header.Children.Add(sceneToolbar);
        header.Children.Add(new UnavailableWindows(this));
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var workspace = new EditorWorkspace();
        root.Children.Add(workspace);
        status.Text = paths.Length == 0 ? "Sin dispositivo conectado. Importa un preset para comenzar." : $"{paths.Length} presets abiertos. Los originales se conservan.";
        return root;
    }

    internal Task ShowUnavailableWindowAsync(string windowName) => MacUnavailableDialog.ShowAsync(this, windowName);
}
