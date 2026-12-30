// Ported from Editor/Source/UI/UiDialogs.cs @ b7c6615
using Avalonia.Controls;
using Avalonia.Layout;

namespace Gp200.Replica;

internal static class UiDialogs
{
    internal static Task Show(Window owner, string text, string title) => ShowAsync(owner, text, title);

    internal static async Task ShowAsync(Window owner, string text, string title)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 420,
            Height = 180,
            CanResize = false,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(20),
                Spacing = 18,
                Children =
                {
                    new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right }
                }
            }
        };
        ((Button)((StackPanel)dialog.Content).Children[1]).Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
    }
}

internal static class MacUnavailableDialog
{
    internal static Task ShowAsync(Window owner, string windowName) => UiDialogs.ShowAsync(owner, "This window is not yet available on macOS.", windowName);
}
