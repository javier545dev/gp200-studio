// Ported from Editor/Source/Infrastructure/Program.cs @ b7c6615
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace Gp200.Replica;

public sealed class App : Application
{
    internal static string[] LaunchPaths { get; set; } = [];

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new EditorWindow(LaunchPaths);
        base.OnFrameworkInitializationCompleted();
    }
}
