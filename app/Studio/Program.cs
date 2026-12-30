// Ported from Editor/Source/Infrastructure/Program.cs @ b7c6615
using Avalonia;

namespace Gp200.Replica;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            var unknown = args.FirstOrDefault(argument => argument.StartsWith("--", StringComparison.Ordinal) && argument is not ("--english" or "--spanish"));
            if (unknown is not null)
            {
                Console.Error.WriteLine("Unsupported command-line option.");
                return 2;
            }
            UiText.Language = args.Contains("--spanish") ? "es" : args.Contains("--english") ? "en" : AppPreferences.Load().Language;
            App.InstallGlobalExceptionHandlers();
            App.LaunchPaths = args.Where(path => path.EndsWith(".prst", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".gpscene", StringComparison.OrdinalIgnoreCase)).ToArray();
            SignalFlowView.FitOnFirstView = true; // open the chain fitted
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .LogToTrace();
}
