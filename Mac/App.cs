using Avalonia.Styling;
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
        // Fluent's accent (check boxes, toggles, tab indicators, sliders) follows the redesign's amber, not macOS blue.
        var amber = Avalonia.Media.Color.Parse("#F5B942");
        Resources["SystemAccentColor"] = amber;
        Resources["SystemAccentColorLight1"] = Avalonia.Media.Color.Parse("#F7C661");
        Resources["SystemAccentColorLight2"] = Avalonia.Media.Color.Parse("#F9D384");
        Resources["SystemAccentColorLight3"] = Avalonia.Media.Color.Parse("#FBE1A8");
        Resources["SystemAccentColorDark1"] = Avalonia.Media.Color.Parse("#D99E2B");
        Resources["SystemAccentColorDark2"] = Avalonia.Media.Color.Parse("#B8821C");
        Resources["SystemAccentColorDark3"] = Avalonia.Media.Color.Parse("#946710");
        // Lists select in the amber accent of the redesign instead of Fluent's blue.
        foreach (var state in new[] { ":selected", ":selected:pointerover", ":selected:pressed", ":selected:focus" })
        {
            Styles.Add(new Avalonia.Styling.Style(x => state.Split(':', StringSplitOptions.RemoveEmptyEntries)
                .Aggregate(x!.OfType<Avalonia.Controls.ListBoxItem>(), (selector, pseudo) => selector.Class(":" + pseudo)).Template()
                .OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters =
                {
                    new Avalonia.Styling.Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, UiTheme.AccentBg),
                    new Avalonia.Styling.Setter(Avalonia.Controls.Presenters.ContentPresenter.ForegroundProperty, UiTheme.Text),
                },
            });
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        InstallDispatcherHandler();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new EditorWindow(LaunchPaths);
        base.OnFrameworkInitializationCompleted();
    }
}
