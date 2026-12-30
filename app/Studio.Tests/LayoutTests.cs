using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Real layout at the default window size: what the user sees, not just which controls exist.</summary>
public sealed class LayoutTests
{
    [AvaloniaFact]
    public void The_workspace_gets_most_of_the_width_and_the_library_shows_preset_names()
    {
        var window = new EditorWindow([], autoConnect: false);
        window.Show();
        window.UpdateLayout();

        var host = window.GetVisualDescendants().OfType<ContentControl>().Single(c => Equals(c.Tag, "workspace-host"));
        // Offline the library opens on "En la GP-200" (Fable review L6); measure the column itself.
        var library = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LibraryColumn");
        // Upstream ModernWorkspace: columns 4* | 12 | 1.3* -> the editing area is about three times the library.
        Assert.True(host.Bounds.Width > 2.5 * library.Bounds.Width, $"workspace {host.Bounds.Width}, library {library.Bounds.Width}");

        var local = window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().FirstOrDefault(t => Avalonia.Automation.AutomationProperties.GetName(t) is "En este Mac" or "On this Mac")
            ?? window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(t => t.Content?.ToString()?.Contains("Mac") == true || t.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text is "En este Mac" or "On this Mac"));
        local.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        window.UpdateLayout();
        var labels = window.GetVisualDescendants().OfType<ListBoxItem>().Select(i => i.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text).ToList();
        Assert.NotEmpty(labels);
        Assert.All(labels, text => Assert.False(string.IsNullOrWhiteSpace(text)));
        window.Close();
    }
}
