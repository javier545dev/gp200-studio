using Avalonia.Controls;

namespace Gp200.Replica;

/// <summary>
/// Area views live in the main window's content area; the area behaviour tests host each view in a test window of
/// the size the area was designed for (its former window size).
/// </summary>
internal static class AreaTestHost
{
    internal static Window Show(this AreaView view)
    {
        var window = new Window { Width = view.DesignWidth, Height = view.DesignHeight, Content = view };
        window.Show();
        return window;
    }
}
