// Ported from Editor/Source/Infrastructure/Program.cs @ b7c6615
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace Gp200.Replica;

public sealed class App : Application
{
    internal static string[] LaunchPaths { get; set; } = [];
    static bool handlersInstalled;

    internal static void InstallGlobalExceptionHandlers()
    {
        if (handlersInstalled)
            return;
        handlersInstalled = true;
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) => ReportUnhandled(eventArgs.ExceptionObject as Exception ?? new Exception("Unhandled application error."));
        TaskScheduler.UnobservedTaskException += (_, eventArgs) => { ReportUnhandled(eventArgs.Exception); eventArgs.SetObserved(); };
    }

    // Touching Dispatcher.UIThread before AppBuilder.Setup creates a dispatcher without the macOS platform,
    // and StartWithClassicDesktopLifetime then throws PlatformNotSupportedException. Hook it once the platform exists.
    static void InstallDispatcherHandler()
        => Dispatcher.UIThread.UnhandledException += (_, eventArgs) => { ReportUnhandled(eventArgs.Exception); eventArgs.Handled = true; };

    static void ReportUnhandled(Exception error)
    {
        Console.Error.WriteLine(error);
        // Unobserved-task and AppDomain callbacks run off the UI thread; touching the window there would throw again.
        void Show()
        {
            if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: EditorWindow window })
                window.ReportError(error, "GP200 Replica");
        }
        if (Dispatcher.UIThread.CheckAccess())
            Show();
        else
            Dispatcher.UIThread.Post(Show);
    }

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        InstallDispatcherHandler();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new EditorWindow(LaunchPaths);
        base.OnFrameworkInitializationCompleted();
    }
}
