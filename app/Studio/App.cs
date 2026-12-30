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
                window.ReportError(error, MacText.T("GP200 Studio"));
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
        // System font (SF Pro) as in the artboard, not Avalonia's bundled Inter.
        Styles.Add(new Avalonia.Styling.Style(x => x!.OfType<Avalonia.Controls.Window>())
        {
            Setters = { new Avalonia.Styling.Setter(Avalonia.Controls.TopLevel.FontFamilyProperty, new Avalonia.Media.FontFamily(".AppleSystemUIFont, Helvetica Neue, Inter")) },
        });
        AddUiButtonStyles();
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

    /// <summary>Colours of the factory buttons (class "ui", see UiButtons): .btn of the artboard.</summary>
    void AddUiButtonStyles()
    {
        static Avalonia.Styling.Selector Presenter(Avalonia.Styling.Selector? x, string? cls, string pseudo)
        {
            var s = x!.OfType<Avalonia.Controls.Button>().Class("ui");
            if (cls is not null) s = s.Class(cls);
            return s.Class(pseudo).Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter");
        }
        void Add(Func<Avalonia.Styling.Selector?, Avalonia.Styling.Selector> selector, params (Avalonia.AvaloniaProperty Property, object? Value)[] setters)
        {
            var style = new Avalonia.Styling.Style(selector);
            foreach (var (property, value) in setters) style.Setters.Add(new Avalonia.Styling.Setter(property, value));
            Styles.Add(style);
        }
        var bg = Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty;
        var border = Avalonia.Controls.Primitives.TemplatedControl.BorderBrushProperty;
        var fg = Avalonia.Controls.Primitives.TemplatedControl.ForegroundProperty;
        var pbg = Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty;
        var pborder = Avalonia.Controls.Presenters.ContentPresenter.BorderBrushProperty;
        var pfg = Avalonia.Controls.Presenters.ContentPresenter.ForegroundProperty;
        var accentHover = Avalonia.Media.Brush.Parse("#F7C661");
        Add(x => x!.OfType<Avalonia.Controls.Button>().Class("ui"), (bg, UiTheme.Surface2), (border, UiTheme.Line2), (fg, UiTheme.Text));
        Add(x => Presenter(x, null, ":pointerover"), (pbg, UiTheme.Surface3), (pborder, UiTheme.Line2), (pfg, UiTheme.Text));
        Add(x => Presenter(x, null, ":pressed"), (pbg, UiTheme.Line), (pfg, UiTheme.Text));
        Add(x => Presenter(x, null, ":disabled"), (pbg, Avalonia.Media.Brushes.Transparent), (pborder, UiTheme.Line), (pfg, UiTheme.Text3));
        Add(x => x!.OfType<Avalonia.Controls.Button>().Class("ui").Class("primary"), (bg, UiTheme.Accent), (border, UiTheme.Accent), (fg, UiTheme.AccentInk));
        Add(x => Presenter(x, "primary", ":pointerover"), (pbg, accentHover), (pborder, accentHover), (pfg, UiTheme.AccentInk));
        Add(x => Presenter(x, "primary", ":pressed"), (pbg, Avalonia.Media.Brush.Parse("#D99E2B")), (pfg, UiTheme.AccentInk));
        Add(x => x!.OfType<Avalonia.Controls.Button>().Class("ui").Class("selected"), (bg, UiTheme.Surface3), (fg, UiTheme.Text));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        InstallDispatcherHandler();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new EditorWindow(LaunchPaths);
        base.OnFrameworkInitializationCompleted();
    }
}
