// Our own (odd/tasks/docs-screenshots-mcp.md S1): documentation screenshots of GP200 Studio, rendered offscreen.
//
//   cd app && dotnet run --project tools/Screenshots -- ../docs/screenshots [--preset <file.prst>]
//
// Avalonia.Headless with real Skia drawing, a 1440x900 window (one extra capture at 1440x700), Spanish UI, the dark theme the app ships.
// Offline by construction: no MIDI (the editor is created without auto-connect and every device read is a fake), no
// pedal, no network (the update check is stubbed), and HOME is a temp folder so the user's preferences, backups,
// connection log and pedal lock are never read or written.
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gp200.Replica;

namespace Gp200.Replica.Tools.Screenshots;

/// <summary>Entry point the headless session builds the application from.</summary>
public static class ShotApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public static class Program
{
    const int Width = 1440, Height = 900;
    // studio-rail-overflow S1: a short window, where the rail's top group does not fit and the "…" button appears.
    const int CompactHeight = 700;
    const string SamplePreset = "presets/the-1975/01-Chocolate.prst";

    public static int Main(string[] args)
    {
        string? output = null, preset = null; string language = "es";
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--preset" && i + 1 < args.Length) preset = args[++i];
            else if (args[i] == "--lang" && i + 1 < args.Length && args[i + 1] is "es" or "en") language = args[++i];
            else if (output is null && !args[i].StartsWith("--")) output = args[i];
            else return Usage();
        }
        if (output is null) return Usage();
        output = Path.GetFullPath(output);
        preset = Path.GetFullPath(preset ?? FindUp(SamplePreset) ?? "");
        if (!File.Exists(preset)) { Console.Error.WriteLine($"error: sample preset not found: {preset}"); return 2; }

        // Everything the app derives from the user's home (Application Support, Documents, Library/Logs) lands in a
        // throwaway folder. Set before the first use of Environment.GetFolderPath.
        var sandbox = Directory.CreateTempSubdirectory("gp200-screenshots-").FullName;
        Environment.SetEnvironmentVariable("HOME", sandbox);
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(sandbox, ".local", "share"));
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(sandbox, ".config"));
        ConnectionLog.Path = Path.Combine(sandbox, "conexion.log");
        RailLayoutStore.DefaultPath = Path.Combine(sandbox, RailLayoutStore.FileName);
        PedalLock.DefaultPath = Path.Combine(sandbox, "pedal.lock");
        AgentMode.DefaultJournal = Path.Combine(sandbox, "diario");
        Directory.CreateDirectory(output);

        try
        {
            using var session = HeadlessUnitTestSession.StartNew(typeof(ShotApp));
            return session.Dispatch(() => RunAsync(output, preset, sandbox, language), CancellationToken.None).GetAwaiter().GetResult();
        }
        finally
        {
            try { Directory.Delete(sandbox, recursive: true); } catch (IOException) { }
        }
    }

    static int Usage()
    {
        Console.Error.WriteLine("usage: Screenshots <output-folder> [--preset <file.prst>] [--lang es|en]");
        return 2;
    }

    static string? FindUp(string relative)
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, relative))) return Path.Combine(dir.FullName, relative);
        return null;
    }

    static async Task<int> RunAsync(string output, string preset, string sandbox, string language)
    {
        MacText.SetLanguage(language, persist: false);
        var window = new EditorWindow([preset], autoConnect: false) { Width = Width, Height = Height };
        window.PersistLanguageChoice = false;
        window.UpdateCheckerForTest = new UpdateChecker((_, _) => Task.FromResult("[]"), Path.Combine(sandbox, "updates.json"), () => DateTime.UtcNow);
        window.Show();
        Settle(window);

        var results = new List<Shot>();
        // The rail is the app's own list: one button per area, in order, named by its label.
        var rail = window.GetVisualDescendants().OfType<Control>().First(c => c.Name == "AreaRail");
        var labels = rail.GetVisualDescendants().OfType<Button>()
            .Select(b => (Button: b, Label: Avalonia.Automation.AutomationProperties.GetName(b) ?? ""))
            .Where(e => e.Label.Length > 0).ToList();
        string? settingsLabel = null;
        foreach (var (button, label) in labels)
        {
            if (!button.IsEnabled) { Console.Error.WriteLine($"skip: rail entry '{label}' is disabled"); continue; }
            string key = Slug(label);
            if (key == "ajustes") { settingsLabel = label; continue; } // done below with a fake connected host
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Pump(window);
            results.Add(Save(window, Path.Combine(output, $"area-{key}.png")));
        }

        // Ajustes: the real view over a fake connected host, so the device pages show data instead of the empty state.
        if (settingsLabel is not null)
        {
            var host = new FakeSettingsHost();
            window.AreaFactoryForTest = key => key == "SettingsWindow"
                ? new SettingsAreaWindow(host, new FakeAgents(), () => new FirmwareWindow(new FakeFirmware(sandbox)))
                : null;
            var rowButton = labels.First(e => e.Label == settingsLabel).Button;
            rowButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Pump(window);
            if (window.ActiveArea is not SettingsAreaWindow settings) { Console.Error.WriteLine("error: Ajustes did not open"); return 1; }
            await settings.Idle();
            await Pump(window);
            results.Add(Save(window, Path.Combine(output, "area-ajustes.png")));

            var nav = settings.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "SettingsNav");
            for (int row = 0; row < nav.ItemCount; row++)
            {
                if (nav.Items[row] is not ListBoxItem { IsEnabled: true } item) continue; // section titles are disabled rows
                string page = Slug(Avalonia.Automation.AutomationProperties.GetName(item) ?? $"row{row}");
                nav.SelectedIndex = row;
                await settings.Idle();
                await Pump(window);
                results.Add(Save(window, Path.Combine(output, $"settings-{page}.png")));
            }
        }

        // The same editor in a short window: the rail moves what does not fit into the "…" button. MinHeight (760) is lifted
        // for the capture, as on a small screen; the rail layout file lives in the sandbox like everything else.
        if (!await window.NavigateAsync(null)) { Console.Error.WriteLine("error: could not go back to the editor"); return 1; }
        window.MinHeight = 0;
        window.Height = CompactHeight;
        await Pump(window);
        if (!window.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "RailMore")) { Console.Error.WriteLine("error: no \"…\" button at the compact height"); return 1; }
        results.Add(Save(window, Path.Combine(output, "area-editor-compacto.png")));

        window.Close();
        Console.WriteLine();
        Console.WriteLine($"{results.Count} screenshots in {output}");
        foreach (var shot in results)
            Console.WriteLine($"{(shot.Ok ? "ok   " : "BLANK")} {Path.GetFileName(shot.Path),-34} {shot.Width}x{shot.Height} {shot.Bytes,8} B  colors={shot.Colors,-6} stddev={shot.StdDev:F1}");
        return results.All(s => s.Ok) && results.Count > 0 ? 0 : 1;
    }

    /// <summary>Lets layout, animations and the render timer run so the captured frame is the settled one.</summary>
    static async Task Pump(Window window)
    {
        for (int i = 0; i < 4; i++)
        {
            await Task.Delay(30);
            Settle(window);
        }
    }

    static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    record Shot(string Path, int Width, int Height, long Bytes, int Colors, double StdDev)
    {
        // A flat image has one color; a real screen has thousands (text, icons, gradients, anti-aliasing).
        internal bool Ok => Colors > 50 && StdDev > 1;
    }

    static Shot Save(Window window, string path)
    {
        Settle(window);
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("the window produced no frame (is Skia drawing active?)");
        frame.Save(path);
        var (colors, stddev) = Measure(frame);
        Console.WriteLine($"wrote {path}");
        return new Shot(path, frame.PixelSize.Width, frame.PixelSize.Height, new FileInfo(path).Length, colors, stddev);
    }

    /// <summary>Distinct colors and the standard deviation of the luma over all pixels.</summary>
    static (int Colors, double StdDev) Measure(WriteableBitmap bitmap)
    {
        using var fb = bitmap.Lock();
        int w = fb.Size.Width, h = fb.Size.Height;
        var row = new byte[fb.RowBytes];
        var colors = new HashSet<uint>();
        double sum = 0, sumSquares = 0;
        for (int y = 0; y < h; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(fb.Address + y * fb.RowBytes, row, 0, fb.RowBytes);
            for (int x = 0; x < w; x++)
            {
                uint pixel = BitConverter.ToUInt32(row, x * 4);
                colors.Add(pixel);
                // Luma from the channel bytes; BGRA and RGBA only swap the 0.299 and 0.114 weights, irrelevant to variance.
                double luma = 0.299 * row[x * 4] + 0.587 * row[x * 4 + 1] + 0.114 * row[x * 4 + 2];
                sum += luma;
                sumSquares += luma * luma;
            }
        }
        double n = (double)w * h, mean = sum / n;
        return (colors.Count, Math.Sqrt(Math.Max(0, sumSquares / n - mean * mean)));
    }

    /// <summary>File-name key: lower case, no diacritics, anything else collapsed to '-' ("Batería" -> "bateria").</summary>
    internal static string Slug(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsAsciiLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        return sb.ToString().Trim('-');
    }

    /// <summary>A connected pedal that answers the same fixed settings every time; writes are accepted and ignored.</summary>
    sealed class FakeSettingsHost : ISettingsHost
    {
        readonly DeviceSettings state = Settings();
        public bool Connected => true;
        public bool Busy => false;
        public Task<DeviceSettings> ReadAsync() => Task.FromResult(state);
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change) => Task.FromResult(state);
        public Task<bool> ConfirmAsync(string message) => Task.FromResult(false);
        public void SetLanguage(string language) { }

        static DeviceSettings Settings()
        {
            var globals = new byte[72];
            var drum = new byte[6];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(drum.AsSpan(2), 120);
            var templates = Enumerable.Range(0, 3).Select(_ => new WireRecord(0x100e, new byte[40]));
            // A realistic global EQ (the user's pedal, 2026-12-30) so the EQ page shows a meaningful curve.
            var eq = new byte[124];
            float[] hz = [110, 1200, 2000, 3900], db = [0, 0, 0, -2], q = [0.7f, 0.71f, 0.71f, 10];
            int band = -1;
            foreach (var d in DeviceSettings.Equalizer)
            {
                float value = d.Default ?? 50;
                if (d.Selector == 1) value = 80;
                else if (d.Selector == 28) value = 9500;
                else if (d.Name.EndsWith("Hz")) value = hz[++band];
                else if (d.Name.EndsWith("dB")) value = db[band];
                else if (d.Name.EndsWith("Q")) value = q[band];
                System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(eq.AsSpan(d.Selector * 4), value);
            }
            return new DeviceSettings([new(0x1007, globals), new(0x1004, eq), .. templates, new(0x1002, drum), new(0x1000, new byte[2])]);
        }
    }

    /// <summary>Agent mode is never started: the page only describes it.</summary>
    sealed class FakeAgents : IAgentModeHost
    {
        public bool IsOn => false;
        public string? Start(IReadOnlyList<string> actions, IReadOnlyList<SlotRange> slots) => "offline";
        public void Stop() { }
    }

    /// <summary>The firmware assistant without a network, a pedal or the user's folders.</summary>
    sealed class FakeFirmware(string sandbox) : IFirmwareHost
    {
        public UpdateChecker Updates { get; } = new((_, _) => Task.FromResult("[]"), Path.Combine(sandbox, "fw-updates.json"), () => DateTime.UtcNow);
        public string PedalState => "No conectada";
        public string DownloadRoot => Path.Combine(sandbox, "firmware");
        public string? ValetonApp => null;
        public Task<string> GetAsync(Uri uri, CancellationToken token) => Task.FromResult("");
        public Task<string?> BackupAllAsync() => Task.FromResult<string?>(null);
        public void Launch(string target, string? application = null) { }
    }
}
