// Our own (odd/tasks/docs-screenshots-mcp.md S1): documentation screenshots of GP200 Studio, rendered offscreen.
//
//   cd app && dotnet run --project tools/Screenshots -- ../docs/screenshots [--preset <file.prst>]
//
// Avalonia.Headless with real Skia drawing, a 1440x900 window (one extra capture at 1440x700), Spanish UI, the dark theme the app ships.
// Offline by construction: no MIDI (the editor is created without auto-connect and every device read is a fake), no
// pedal, no network (the update check is stubbed), and HOME plus every data root the app has a seam for (backups and journal,
// sync queue, scene counts, rail layout, audio preferences, connection log, pedal lock) point into a sandbox that is filled with
// fixed demo data (Demo.cs) and deleted at the end, so the user's real folders are never read, written or shown. Privacy.Find
// checks the text of every capture for the real home path or user name and refuses to write an image that shows one.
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

        // The process that runs the capture must START with HOME pointing at the sandbox: .NET resolves Documents and
        // Application Support (AppPaths.Root, the backups folder, the AI drafts folder, the preferences file) once from the real
        // home at startup, and setting HOME later changes nothing for them. So the first process only creates the sandbox and
        // runs this same program again with HOME there.
        if (Environment.GetEnvironmentVariable(SandboxVariable) is not { Length: > 0 } sandbox) return Relaunch(args);
        Privacy.Capture(Environment.GetEnvironmentVariable(RealHomeVariable));

        // Whatever the app still derives from the home folder lands in the sandbox; the seams below cover the paths it lets
        // us set. Both are the same folder, deleted by the first process at the end.
        ConnectionLog.Path = Path.Combine(sandbox, "conexion.log");
        RailLayoutStore.DefaultPath = Path.Combine(sandbox, RailLayoutStore.FileName);
        PedalLock.DefaultPath = Path.Combine(sandbox, "pedal.lock");
        AgentMode.DefaultJournal = Path.Combine(sandbox, "diario");
        SceneBadgeFile.DefaultPath = Path.Combine(sandbox, "scene-counts.json");
        SyncQueue.DefaultRoot = Path.Combine(sandbox, "sync-queue");
        HistoryStore.DefaultRoot = Path.Combine(sandbox, "Documents", "GP200 Respaldos");
        EffectArtworkPreferences.DefaultPath = Path.Combine(sandbox, EffectArtworkPreferences.FileName);
        Directory.CreateDirectory(output);
        // studio-effect-artwork S4: the block pictures come from this tool's own build output (Data/OfficialImages, copied from Editor/Data
        // by the Core project, next to the executable), never from the user's folder. No pictures = the captures would silently lack them.
        if (!Directory.Exists(Path.Combine(EffectArtwork.DefaultRoot, "effects_bg")))
        {
            Console.Error.WriteLine($"error: effect pictures not found in the build output: {EffectArtwork.DefaultRoot}");
            return 2;
        }
        Console.WriteLine($"effect pictures: {EffectArtwork.DefaultRoot}");

        try
        {
            // The seams above cover what the app has one for; these are the folders it still derives from HOME. If HOME did not
            // take effect (a cached home folder), stop before anything is read or drawn.
            bool bad = false;
            foreach (var (what, path) in new[] { ("app data folder", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)), ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                                                  ("home", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) })
                if (!Privacy.Inside(sandbox, path)) { Console.Error.WriteLine($"error: {what} is outside the sandbox; refusing to run"); bad = true; }
            if (bad) return 2;
            string presetsDir = Path.GetDirectoryName(FindUp("presets/the-1975/02-The-Sound.prst") ?? preset)!;
            Demo.SeedHistory(HistoryStore.DefaultRoot, presetsDir);

            using var session = HeadlessUnitTestSession.StartNew(typeof(ShotApp));
            return session.Dispatch(() => RunAsync(output, preset, presetsDir, sandbox, language), CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Console.Error.WriteLine($"error: could not prepare the demo data: {error.Message}");
            return 2;
        }
    }

    const string SandboxVariable = "GP200_SHOTS_SANDBOX", RealHomeVariable = "GP200_SHOTS_REAL_HOME";

    /// <summary>Creates the sandbox and runs this program again inside it (HOME and the folders derived from it redirected); deletes it afterwards.</summary>
    static int Relaunch(string[] args)
    {
        string realHome = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var sandbox = CreateSandbox();
        try
        {
            // .NET answers "" for a special folder that does not exist: give the sandbox the ones the app looks up.
            foreach (string folder in new[] { "Documents", "Library/Application Support", ".local/share", ".config" }) Directory.CreateDirectory(Path.Combine(sandbox, folder));
            var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            // Started through the dotnet host (dotnet run): the program is the assembly; as an apphost it is the process itself.
            if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") start.ArgumentList.Add(typeof(Program).Assembly.Location);
            foreach (string arg in args) start.ArgumentList.Add(arg);
            start.Environment[SandboxVariable] = sandbox;
            start.Environment[RealHomeVariable] = realHome;
            start.Environment["HOME"] = sandbox;
            start.Environment["CFFIXED_USER_HOME"] = sandbox;
            start.Environment["XDG_DATA_HOME"] = Path.Combine(sandbox, ".local", "share");
            start.Environment["XDG_CONFIG_HOME"] = Path.Combine(sandbox, ".config");
            using var child = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("could not start the capture process");
            child.WaitForExit();
            return child.ExitCode;
        }
        finally
        {
            try { Directory.Delete(sandbox, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// A short, neutral folder: /tmp/gp200-demo, so the paths the History and SnapTone areas print are the same on every run (a
    /// random suffix only when that name is taken). The system temp folder is long and per-user.
    /// </summary>
    static string CreateSandbox()
    {
        if (!Directory.Exists("/tmp")) return Directory.CreateTempSubdirectory("gp200-demo-").FullName;
        string path = Path.Combine("/tmp", "gp200-demo");
        if (Directory.Exists(path) || File.Exists(path)) path += "-" + Guid.NewGuid().ToString("N")[..6];
        Directory.CreateDirectory(path);
        return path;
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

    static async Task<int> RunAsync(string output, string preset, string presetsDir, string sandbox, string language)
    {
        MacText.SetLanguage(language, persist: false);
        var window = new EditorWindow([preset], autoConnect: false) { Width = Width, Height = Height };
        window.PersistLanguageChoice = false;
        window.UpdateCheckerForTest = new UpdateChecker((_, _) => Task.FromResult("[]"), Path.Combine(sandbox, "updates.json"), () => DateTime.UtcNow);
        window.AudioPreferencesForTest = Path.Combine(sandbox, "audio-monitor.json");
        window.Show();
        Settle(window);
        // The song spec of the preset (scene names, per-scene table, "The 1975 · Chocolate · 100 BPM") is looked up off the UI thread
        // and the editor redrawn when it ends: wait for it, or the capture shows the preset without its scenes.
        await window.SceneLookupIdle();
        await Pump(window);

        // Areas the tool builds itself, over the same seams the tests use: the live view with a scene playing (no pedal), the AI
        // area with a finished draft (no network, no key), and Ajustes over a fake connected host.
        var settingsHost = new FakeSettingsHost();
        var songsFile = FindUp("presets/songs/the-1975.json");
        var draft = songsFile is null ? null : Demo.Draft(songsFile);
        Func<Gp200.Ai.Providers.DraftRequest, Task<Gp200.Ai.Providers.DraftResult>>? aiRun = draft is null ? null : _ => Task.FromResult(draft);
        Func<string, AreaView?> demoAreas = key => key switch
        {
            LiveStageView.WindowKey => new LiveStageView(new DemoLive(window)),
            AiAreaView.WindowKey => window.CreateAiDraftView(new Gp200.Ai.Providers.AiDraftService(environment: _ => null), Path.Combine(sandbox, "ai-drafts"), aiRun),
            "SettingsWindow" => new SettingsAreaWindow(settingsHost, new FakeAgents(), () => new FirmwareWindow(new FakeFirmware(sandbox))),
            _ => null,
        };
        // The factory replaces the app's own for every area, so it is only installed for the three areas that need it.
        var demoButtons = new[] { LiveStageView.WindowKey, AiAreaView.WindowKey, "SettingsWindow" }.Select(window.RailButtonForTest).ToHashSet();

        var results = new List<Shot>();
        // The rail is the app's own list: one button per area, in order, named by its label.
        var rail = window.GetVisualDescendants().OfType<Control>().First(c => c.Name == "AreaRail");
        var labels = rail.GetVisualDescendants().OfType<Button>()
            .Select(b => (Button: b, Label: Avalonia.Automation.AutomationProperties.GetName(b) ?? ""))
            .Where(e => e.Label.Length > 0).ToList();
        var syncButton = window.RailButtonForTest(SyncAreaView.WindowKey);
        string? settingsLabel = null;
        foreach (var (button, label) in labels)
        {
            if (!button.IsEnabled) { Console.Error.WriteLine($"skip: rail entry '{label}' is disabled"); continue; }
            string key = Slug(label);
            if (key == "ajustes") { settingsLabel = label; continue; } // done below with a fake connected host
            // The queue only holds the demo items while the Sync area is on screen, so the header badge ("3 pending changes")
            // does not show in the other captures.
            var queued = button == syncButton ? Demo.SeedSync(window.SyncQueue, presetsDir) : [];
            window.AreaFactoryForTest = demoButtons.Contains(button) ? demoAreas : null;
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Pump(window);
            await PrepareAsync(window);
            results.Add(Save(window, Path.Combine(output, $"area-{key}.png")));
            if (window.ActiveArea is HistoryAreaView history) results.Add(await JournalAsync(window, history, output, key));
            foreach (string id in queued) window.SyncQueue.Remove(id);
        }

        // Ajustes: the real view over a fake connected host, so the device pages show data instead of the empty state.
        if (settingsLabel is not null)
        {
            var rowButton = labels.First(e => e.Label == settingsLabel).Button;
            window.AreaFactoryForTest = demoAreas;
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
            Console.WriteLine($"{(shot.Leak is not null ? "LEAK " : shot.Ok ? "ok   " : "BLANK")} {Path.GetFileName(shot.Path),-34} {shot.Width}x{shot.Height} {shot.Bytes,8} B  colors={shot.Colors,-6} stddev={shot.StdDev:F1}");
        return results.All(s => s.Ok) && results.Count > 0 ? 0 : 1;
    }

    /// <summary>What an area shows once opened, where the demo needs more than the area's own default state.</summary>
    static async Task PrepareAsync(EditorWindow window)
    {
        switch (window.ActiveArea)
        {
            case HistoryAreaView history:
                // The newest backup selected, with its slot list and the first preset highlighted.
                Select(history, "BackupList", 0);
                await Pump(window);
                Select(history, "SlotList", 0);
                break;
            case LiveStageView live:
                live.Refresh();
                break;
            case AiAreaView ai:
                ai.RequestBox.Text = "Chocolate - The 1975";
                await ai.GenerateAsync(refine: false);
                break;
        }
        await Pump(window);
    }

    /// <summary>The Diario tab of the History area: its first entry selected so the detail and the change lines show.</summary>
    static async Task<Shot> JournalAsync(EditorWindow window, HistoryAreaView history, string output, string key)
    {
        history.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "HistoryTabs").SelectedIndex = 1;
        await Pump(window);
        Select(history, "JournalList", 0);
        await Pump(window);
        return Save(window, Path.Combine(output, $"area-{key}-diario.png"));
    }

    static void Select(Visual root, string name, int index) =>
        root.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == name).SelectedIndex = index;

    /// <summary>The live view without a pedal: the open preset and its song notes as the editor builds them, with scene A playing (so B is next).</summary>
    sealed class DemoLive(EditorWindow editor) : ILiveHost
    {
        public LiveState State => editor.BuildLiveState() with { Link = LiveLink.Ready, Active = 0, Song = null }; // no practice panel: it squeezes the Now/Next cards
        public Task RecallAsync(int scene) => Task.CompletedTask;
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

    record Shot(string Path, int Width, int Height, long Bytes, int Colors, double StdDev, string? Leak = null)
    {
        // A flat image has one color; a real screen has thousands (text, icons, gradients, anti-aliasing).
        internal bool Ok => Leak is null && Colors > 50 && StdDev > 1;
    }

    static Shot Save(Window window, string path)
    {
        Settle(window);
        // Privacy guard: the real home folder or user name in any text of the view stops the image from being written.
        if (Privacy.Find(window) is { } leak)
        {
            Console.Error.WriteLine($"error: {System.IO.Path.GetFileName(path)}: {leak}; not written");
            return new Shot(path, 0, 0, 0, 0, 0, leak);
        }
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
            // Global EQ switched ON (the page's on/off selector), so the EQ page draws the curve instead of showing it disabled.
            var eqSwitch = DeviceSettings.Globals.Single(g => g.Selector == 30);
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(globals.AsSpan(eqSwitch.Offset), 1);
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
