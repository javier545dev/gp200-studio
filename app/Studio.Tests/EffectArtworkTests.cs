using System.IO.Compression;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Xunit;
using Xunit.Abstractions;

namespace Gp200.Replica;

/// <summary>A tiny valid PNG writer for tests (solid colour, 8-bit RGB), so own-folder files really exist on disk.</summary>
internal static class TestPng
{
    internal static string Write(string path, int width = 8, int height = 4, byte r = 200, byte g = 90, byte b = 30)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var raw = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < width; x++) raw.Write([r, g, b]);
        }
        var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true)) z.Write(raw.ToArray());
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(file, "IHDR", [.. Int(width), .. Int(height), 8, 2, 0, 0, 0]);
        Chunk(file, "IDAT", compressed.ToArray());
        Chunk(file, "IEND", []);
        return path;
    }

    static byte[] Int(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    static void Chunk(Stream stream, string type, byte[] data)
    {
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(Int(data.Length));
        stream.Write(typeBytes);
        stream.Write(data);
        uint crc = 0xFFFFFFFF;
        foreach (byte value in typeBytes.Concat(data))
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        stream.Write(Int((int)~crc));
    }
}

/// <summary>Points <see cref="EffectArtwork.Shared"/> at a service of the test's own and puts the old one back.</summary>
internal sealed class ArtworkScope : IDisposable
{
    readonly EffectArtwork previous = EffectArtwork.Shared;
    internal ArtworkScope(EffectArtwork artwork) => EffectArtwork.Shared = artwork;
    public void Dispose() => EffectArtwork.Shared = previous;
}

/// <summary>odd/tasks/studio-effect-artwork.md S1/S2/S3: path rules, own-folder priority, the bounded cache, never throwing, coverage.</summary>
public sealed class EffectArtworkTests(ITestOutputHelper output) : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), $"gp200-artwork-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
    }

    string Folder(string name) => Path.Combine(temp, name);

    EffectArtwork Service(string root, string? own = null, int capacity = EffectArtwork.DefaultCapacity, long maxBytes = EffectArtwork.DefaultMaxBytes)
    {
        var preferences = new EffectArtworkPreferences(Folder("prefs-" + Guid.NewGuid().ToString("N")[..6] + ".json"));
        if (own is not null) preferences.SaveOwnFolder(own);
        return new EffectArtwork(root, preferences, capacity, maxBytes);
    }

    static AlgorithmInfo Model(string module, string name, string? resource = null) =>
        new(module, 1, name, [], null) { ResourceName = resource ?? name };

    // ── path rules (identical to upstream Editor/Source/UI/EffectArtwork.cs) ────────────────────────────────────────────

    [Fact]
    public void A_module_model_lives_under_effects_bg_module_resource_png()
    {
        Assert.Equal(Path.Combine("effects_bg", "AMP", "J-120 CL.png"), EffectArtwork.RelativePath(Model("AMP", "Display", "J-120 CL")));
        Assert.Equal(Path.Combine("effects_bg", "CAB", "Studio.png"), EffectArtwork.RelativePath(Model("CAB", "Studio")));
    }

    [Fact]
    public void A_NAM_model_is_prefixed_NAM_underscore_in_the_NAM_folder()
    {
        Assert.Equal(Path.Combine("effects_bg", "NAM", "NAM_SnapTone.png"), EffectArtwork.RelativePath(Model("NAM", "SnapTone")));
    }

    [Theory]
    [InlineData("a/b")]
    [InlineData("..")]
    [InlineData("a\\b")]
    [InlineData("")]
    public void A_resource_name_that_is_not_a_plain_file_name_has_no_artwork(string resource)
    {
        Assert.Null(EffectArtwork.RelativePath(Model("AMP", "X", resource)));
        var service = Service(Folder("root"));
        Assert.Null(service.ResolvePath(Model("AMP", "X", resource)));
    }

    [Fact]
    public void The_standard_root_resolves_when_the_file_exists_and_a_missing_file_is_null()
    {
        var root = Folder("root");
        var present = Model("AMP", "Present");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(present)!));
        var service = Service(root);
        Assert.Equal(Path.Combine(root, "effects_bg", "AMP", "Present.png"), service.ResolvePath(present));
        Assert.Null(service.ResolvePath(Model("AMP", "Absent")));
        Assert.Null(service.ResolvePath(null));
    }

    [Fact]
    public void The_NAM_standard_path_resolves()
    {
        var root = Folder("root");
        var nam = Model("NAM", "Crunch");
        TestPng.Write(Path.Combine(root, "effects_bg", "NAM", "NAM_Crunch.png"));
        Assert.Equal(Path.Combine(root, "effects_bg", "NAM", "NAM_Crunch.png"), Service(root).ResolvePath(nam));
    }

    [Fact]
    public void The_own_folder_wins_over_the_standard_root_for_the_same_relative_name()
    {
        var root = Folder("root");
        var own = Folder("own");
        var model = Model("AMP", "Both");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(model)!));
        TestPng.Write(Path.Combine(own, EffectArtwork.RelativePath(model)!));
        var service = Service(root, own);
        Assert.Equal(Path.Combine(own, "effects_bg", "AMP", "Both.png"), service.ResolvePath(model));
        // and for NAM
        var nam = Model("NAM", "Both");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(nam)!));
        TestPng.Write(Path.Combine(own, EffectArtwork.RelativePath(nam)!));
        Assert.Equal(Path.Combine(own, "effects_bg", "NAM", "NAM_Both.png"), service.ResolvePath(nam));
    }

    [Fact]
    public void A_model_missing_in_the_own_folder_falls_back_to_the_standard_root_and_a_vanished_folder_is_ignored()
    {
        var root = Folder("root");
        var model = Model("DLY", "OnlyRoot");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(model)!));
        var own = Folder("own");
        Directory.CreateDirectory(own);
        var service = Service(root, own);
        Assert.Equal(Path.Combine(root, "effects_bg", "DLY", "OnlyRoot.png"), service.ResolvePath(model));
        var gone = Service(root, Folder("never-created"));
        Assert.Equal(Path.Combine(root, "effects_bg", "DLY", "OnlyRoot.png"), gone.ResolvePath(model));
        Assert.False(gone.OwnFolderExists);
        Assert.Null(gone.ResolvePath(Model("DLY", "Nowhere")));
    }

    // ── own folder: choose / clear / persist ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Choosing_and_clearing_the_own_folder_persists_it_and_raises_Changed()
    {
        var prefs = Folder("prefs.json");
        var service = new EffectArtwork(Folder("root"), new EffectArtworkPreferences(prefs));
        int changed = 0;
        service.Changed += () => changed++;
        Assert.Null(service.OwnFolder);

        Assert.True(service.SetOwnFolder(Folder("mine")));
        Assert.Equal(Folder("mine"), service.OwnFolder);
        Assert.Equal(1, changed);
        // a new service over the same file starts with the folder (it survives a restart)
        Assert.Equal(Folder("mine"), new EffectArtwork(Folder("root"), new EffectArtworkPreferences(prefs)).OwnFolder);

        Assert.True(service.SetOwnFolder(null));
        Assert.Null(service.OwnFolder);
        Assert.Equal(2, changed);
        Assert.Null(new EffectArtwork(Folder("root"), new EffectArtworkPreferences(prefs)).OwnFolder);
    }

    [Fact]
    public void A_corrupt_or_odd_preferences_file_means_no_own_folder()
    {
        var prefs = Folder("prefs.json");
        Directory.CreateDirectory(temp);
        foreach (var text in new[] { "", "{ not json", "[1,2]", "{\"ownFolder\": 5}", "{\"ownFolder\": \"\"}" })
        {
            File.WriteAllText(prefs, text);
            Assert.Null(new EffectArtworkPreferences(prefs).LoadOwnFolder());
        }
    }

    [Fact]
    public void A_preference_that_cannot_be_written_is_reported_and_the_choice_still_applies_in_memory()
    {
        Directory.CreateDirectory(temp);
        var blocker = Path.Combine(temp, "file");
        File.WriteAllText(blocker, "x");
        var service = new EffectArtwork(Folder("root"), new EffectArtworkPreferences(Path.Combine(blocker, "sub", "prefs.json")));
        Assert.False(service.SetOwnFolder(Folder("mine")));
        Assert.Equal(Folder("mine"), service.OwnFolder);
    }

    [AvaloniaFact]
    public void Changing_the_own_folder_drops_what_was_cached()
    {
        var root = Folder("root");
        var own = Folder("own");
        var model = Model("AMP", "Swap");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(model)!));
        var service = Service(root);
        var first = service.Load(model, ArtworkSize.ToWidth(64));
        Assert.NotNull(first);
        Assert.Equal(1, service.CachedCount);
        TestPng.Write(Path.Combine(own, EffectArtwork.RelativePath(model)!));
        service.SetOwnFolder(own);
        Assert.Equal(0, service.CachedCount);
        Assert.NotSame(first, service.Load(model, ArtworkSize.ToWidth(64)));
    }

    // ── cache ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void The_same_file_at_the_same_size_is_decoded_once_and_another_size_is_another_entry()
    {
        var root = Folder("root");
        var model = Model("MOD", "Once");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(model)!));
        var service = Service(root);
        var a = service.Load(model, ArtworkSize.ToWidth(100));
        Assert.Same(a, service.Load(model, ArtworkSize.ToWidth(100)));
        Assert.NotSame(a, service.Load(model, ArtworkSize.ToWidth(200)));
        Assert.NotSame(a, service.Load(model, ArtworkSize.ToHeight(100)));
        Assert.Equal(3, service.CachedCount);
    }

    [AvaloniaFact]
    public void The_cache_is_bounded_by_entries_and_evicts_the_least_recently_used()
    {
        var root = Folder("root");
        var models = Enumerable.Range(0, 6).Select(i => Model("PRE", "M" + i)).ToArray();
        foreach (var m in models) TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(m)!));
        var service = Service(root, capacity: 3);
        var a = service.Load(models[0], ArtworkSize.ToWidth(16))!;
        var b = service.Load(models[1], ArtworkSize.ToWidth(16))!;
        service.Load(models[2], ArtworkSize.ToWidth(16));
        Assert.Same(a, service.Load(models[0], ArtworkSize.ToWidth(16))); // touch a: b is now the oldest
        service.Load(models[3], ArtworkSize.ToWidth(16));
        Assert.Equal(3, service.CachedCount);
        Assert.Same(a, service.Load(models[0], ArtworkSize.ToWidth(16))); // a survived
        Assert.NotSame(b, service.Load(models[1], ArtworkSize.ToWidth(16))); // b was evicted and decoded again
        for (int i = 0; i < 6; i++) service.Load(models[i], ArtworkSize.ToWidth(16));
        Assert.True(service.CachedCount <= 3);
    }

    [AvaloniaFact]
    public void The_cache_is_bounded_by_pixel_bytes_too()
    {
        var root = Folder("root");
        var models = Enumerable.Range(0, 5).Select(i => Model("PRE", "B" + i)).ToArray();
        foreach (var m in models) TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(m)!));
        // the headless decoder makes 100x100 bitmaps (40 000 bytes each); a budget of 100 000 keeps two
        var service = Service(root, maxBytes: 100_000);
        foreach (var m in models) Assert.NotNull(service.Load(m, ArtworkSize.ToWidth(100)));
        Assert.True(service.CachedBytes <= 100_000, service.CachedBytes.ToString());
        Assert.InRange(service.CachedCount, 1, 2);
    }

    [AvaloniaFact]
    public async Task Many_threads_loading_the_same_files_never_throw_and_keep_the_bound()
    {
        var root = Folder("root");
        var models = Enumerable.Range(0, 10).Select(i => Model("DST", "T" + i)).ToArray();
        foreach (var m in models) TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(m)!));
        var service = Service(root, capacity: 4);
        var failures = new List<Exception>();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(t => Task.Run(() =>
        {
            try
            {
                for (int i = 0; i < 200; i++)
                {
                    var model = models[(i * 7 + t) % models.Length];
                    service.Load(model, ArtworkSize.ToWidth(24 + i % 3));
                    if (i % 50 == 0) service.SetOwnFolder(i % 100 == 0 ? Folder("own") : null);
                }
            }
            catch (Exception e) { lock (failures) failures.Add(e); }
        })));
        Assert.Empty(failures);
        Assert.True(service.CachedCount <= 4);
    }

    [AvaloniaFact]
    public void A_missing_file_gives_null_and_does_not_throw()
    {
        var service = Service(Folder("root"));
        Assert.Null(service.Load(Model("AMP", "Nope"), ArtworkSize.ToWidth(100)));
        Assert.Null(service.Load(Path.Combine(temp, "nothing.png"), ArtworkSize.ToWidth(100)));
        Assert.Null(service.Load(Model("AMP", "Nope"), ArtworkSize.ToWidth(0)));
        Assert.Null(service.Load((AlgorithmInfo?)null, ArtworkSize.ToWidth(100)));
    }

    // ── contrast guard (S1: "WCAG-ish contrast on the labels") ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Tile")]
    [InlineData("Panel")]
    [InlineData("Row")]
    public void Over_the_brightest_possible_picture_the_labels_keep_at_least_4_5_to_1(string styleName)
    {
        var style = Enum.Parse<ArtworkStyle>(styleName);
        var text = (Avalonia.Media.Color)Avalonia.Media.Color.Parse("#EEF2F7"); // UiTheme.Text
        var text2 = (Avalonia.Media.Color)Avalonia.Media.Color.Parse("#AAB8C8"); // UiTheme.Text2
        var accent = (Avalonia.Media.Color)Avalonia.Media.Color.Parse("#F5B942"); // UiTheme.Accent (current model)
        double worstText = ArtworkBackdrop.WorstCaseContrast(style, text);
        double worstText2 = ArtworkBackdrop.WorstCaseContrast(style, text2);
        double worstAccent = ArtworkBackdrop.WorstCaseContrast(style, accent);
        output.WriteLine($"{style}: Text {worstText:0.0}:1, Text2 {worstText2:0.0}:1, Accent {worstAccent:0.0}:1 over pure white");
        Assert.True(worstText >= 4.5, $"Text {worstText}");
        Assert.True(worstText2 >= 4.5, $"Text2 {worstText2}");
        Assert.True(worstAccent >= 4.5, $"Accent {worstAccent}");
    }

    [Fact]
    public void Over_pure_white_the_inspector_panel_shade_keeps_main_text_at_7_to_1_and_secondary_at_4_5_to_1_with_and_without_a_card()
    {
        var text = (Avalonia.Media.Color)Avalonia.Media.Color.Parse("#EEF2F7"); // UiTheme.Text: titles, values
        var text2 = (Avalonia.Media.Color)Avalonia.Media.Color.Parse("#AAB8C8"); // UiTheme.Text2: captions, hint, tags
        var text3 = (Avalonia.Media.Color)Avalonia.Media.Color.Parse("#8797AA"); // UiTheme.Text3: the range line, only on cards
        var accent = (Avalonia.Media.Color)Avalonia.Media.Color.Parse("#F5B942"); // UiTheme.Accent: scene values, ON in scenes
        double Worst(Avalonia.Media.Color c, bool card) => ArtworkBackdrop.WorstCaseContrast(ArtworkStyle.Panel, c, card);
        output.WriteLine($"panel, no card: Text {Worst(text, false):0.0}, Text2 {Worst(text2, false):0.0}, Accent {Worst(accent, false):0.0}; " +
            $"on a card: Text {Worst(text, true):0.0}, Text2 {Worst(text2, true):0.0}, Text3 {Worst(text3, true):0.0}, Accent {Worst(accent, true):0.0}");
        Assert.True(Worst(text, false) >= 7, $"Text {Worst(text, false)}");
        Assert.True(Worst(accent, false) >= 4.5, $"Accent {Worst(accent, false)}"); // amber values live on cards; bare, it is a secondary colour
        Assert.True(Worst(text2, false) >= 4.5, $"Text2 {Worst(text2, false)}");
        Assert.True(Worst(text, true) >= 7, $"Text on card {Worst(text, true)}");
        Assert.True(Worst(accent, true) >= 7, $"Accent on card {Worst(accent, true)}");
        Assert.True(Worst(text2, true) >= 4.5, $"Text2 on card {Worst(text2, true)}");
        Assert.True(Worst(text3, true) >= 4.5, $"Text3 on card {Worst(text3, true)}");
        // the guard is not vacuous: the dimmest text colour without a card would fail it, and a lighter shade would too
        Assert.True(Worst(text3, false) < Worst(text2, false));
        Assert.All(ArtworkBackdrop.Stops(ArtworkStyle.Panel), stop => Assert.True(stop.Alpha >= 0.8, $"shade alpha {stop.Alpha} at {stop.Offset}"));
    }

    [Fact]
    public void The_panel_shade_is_a_vertical_gradient_over_the_whole_panel_and_the_cards_are_slightly_translucent()
    {
        Assert.Equal([(0.0, 1.0)], ArtworkBackdrop.TextZones(ArtworkStyle.Panel).Select(z => (z.From, z.To)));
        var shade = Assert.IsType<Avalonia.Media.LinearGradientBrush>(ArtworkBackdrop.Shade(ArtworkStyle.Panel));
        Assert.Equal(0, shade.StartPoint.Point.X);
        Assert.Equal(0, shade.EndPoint.Point.X);
        Assert.Equal(1, shade.EndPoint.Point.Y);
        var card = Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(ArtworkBackdrop.CardSurface);
        Assert.InRange(card.Color.A, 150, 240);
        var changed = Assert.IsAssignableFrom<Avalonia.Media.IGradientBrush>(ArtworkBackdrop.ChangedCardSurface);
        Assert.All(changed.GradientStops, stop => Assert.InRange(stop.Color.A, 150, 240));
    }

    [Theory]
    [InlineData(0, 0, 864)]      // not laid out yet: a middle step
    [InlineData(300, 180, 384)]
    [InlineData(1000, 300, 1148)]
    [InlineData(700, 260, 864)]  // 700 px of panel at 1x
    [InlineData(1400, 300, 1148)] // never past the upstream width
    [InlineData(400, 400, 864)]   // tall panel: UniformToFill needs the width that covers its height (400 * 1.98 = 792)
    public void The_panel_picture_is_decoded_at_the_smallest_step_that_covers_the_panel(double width, double height, int expected)
    {
        Assert.Equal(expected, ArtworkPanelLayer.WantedWidth(new Avalonia.Size(width, height), 1));
    }

    [Fact]
    public void The_panel_picture_follows_the_display_scale_and_decodes_again_only_on_large_resizes()
    {
        Assert.Equal(576, ArtworkPanelLayer.WantedWidth(new Avalonia.Size(280, 120), 2));
        // grows at once when the panel outgrows the decoded picture (it would be upscaled) ...
        Assert.True(ArtworkPanelLayer.NeedsDecode(576, 864));
        // ... shrinks only when more than 1.5x the needed width is held ...
        Assert.False(ArtworkPanelLayer.NeedsDecode(864, 576));
        Assert.False(ArtworkPanelLayer.NeedsDecode(576, 384));
        Assert.True(ArtworkPanelLayer.NeedsDecode(1148, 576));
        Assert.True(ArtworkPanelLayer.NeedsDecode(864, 384));
        // ... and never for the same size
        Assert.False(ArtworkPanelLayer.NeedsDecode(864, 864));
        Assert.True(ArtworkPanelLayer.NeedsDecode(0, 384));
    }

    // ── S3 coverage report ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Coverage_of_the_default_MX42_catalog_is_reported_per_module_and_a_large_majority_has_artwork()
    {
        var catalog = Catalog.Configured(new AppPreferences());
        Assert.True(catalog.IsMx42);
        var service = new EffectArtwork(EffectArtwork.DefaultRoot, new EffectArtworkPreferences(Folder("prefs.json")));
        Assert.True(Directory.Exists(service.Root), "the build must copy Data/OfficialImages next to the test assembly: " + service.Root);

        int total = 0, found = 0;
        var missingByModule = new SortedDictionary<string, List<string>>();
        var totalByModule = new SortedDictionary<string, int>();
        var seen = new HashSet<(string Module, string Resource)>();
        // every block type's own models, plus the NAM family the AMP block can hold (ForFamily(slot, 11))
        var models = Enumerable.Range(0, 11).SelectMany(slot => catalog.ForModule(slot))
            .Concat(Enumerable.Range(0, 11).SelectMany(slot => catalog.ForFamily(slot, 11)));
        foreach (var model in models)
        {
            if (!seen.Add((model.Module, model.ResourceName))) continue; // the same picture serves the same model in two slots
            total++;
            totalByModule[model.Module] = totalByModule.GetValueOrDefault(model.Module) + 1;
            if (service.ResolvePath(model) is not null) { found++; continue; }
            if (!missingByModule.TryGetValue(model.Module, out var list)) missingByModule[model.Module] = list = [];
            list.Add(model.ResourceName);
        }

        output.WriteLine($"ARTWORK COVERAGE (default MX42 catalog, Data/OfficialImages): {found}/{total} models have a picture ({100.0 * found / total:0.0} %)");
        foreach (var (module, count) in totalByModule)
        {
            var missing = missingByModule.GetValueOrDefault(module) ?? [];
            output.WriteLine($"  {module,-4} {count - missing.Count,3}/{count,3}" + (missing.Count == 0 ? "" : $"  missing: {string.Join(", ", missing)}"));
        }

        // Gaps are shown above on purpose; CI only fails when the resolver finds almost nothing (a broken path rule or a missing copy step).
        Assert.True(total > 250, $"catalog walk found only {total} models");
        Assert.True(found >= total * 0.8, $"only {found}/{total} models resolve to a picture");
    }

    [Fact]
    public void Every_shipped_picture_is_a_png_with_a_png_signature()
    {
        var files = Directory.EnumerateFiles(Path.Combine(EffectArtwork.DefaultRoot, "effects_bg"), "*", SearchOption.AllDirectories).ToList();
        Assert.NotEmpty(files);
        byte[] signature = [0x89, 0x50, 0x4E, 0x47];
        foreach (var file in files)
        {
            Assert.EndsWith(".png", file);
            using var stream = File.OpenRead(file);
            var head = new byte[4];
            stream.ReadExactly(head);
            Assert.Equal(signature, head);
        }
        output.WriteLine($"{files.Count} files under effects_bg");
    }
}

/// <summary>Real Skia decoding (the default headless test platform draws nothing and accepts any bytes): sizes and corrupt files.</summary>
public sealed class SkiaApp : Application
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<SkiaApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class EffectArtworkDecodeTests : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), $"gp200-artwork-skia-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
    }

    static async Task OnSkia(Action action)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(SkiaApp));
        await session.Dispatch(() => { action(); return 0; }, CancellationToken.None);
    }

    [Fact]
    public async Task A_shipped_picture_decodes_at_the_requested_width_or_height_keeping_its_aspect()
    {
        await OnSkia(() =>
        {
            var service = new EffectArtwork(EffectArtwork.DefaultRoot, new EffectArtworkPreferences(Path.Combine(temp, "p.json")));
            var model = new AlgorithmInfo("AMP", 1, "x", [], null) { ResourceName = Path.GetFileNameWithoutExtension(Directory.EnumerateFiles(Path.Combine(service.Root, "effects_bg", "AMP"), "*.png").First()) };
            var wide = service.Load(model, ArtworkSize.ToWidth(300))!;
            Assert.Equal(300, wide.PixelSize.Width);
            Assert.InRange(wide.PixelSize.Height, 145, 155); // 1148 x 580 shipped
            var tall = service.Load(model, ArtworkSize.ToHeight(256))!;
            Assert.Equal(256, tall.PixelSize.Height);
            Assert.InRange(tall.PixelSize.Width, 500, 515);
        });
    }

    [Fact]
    public async Task A_corrupt_empty_or_truncated_file_gives_null_never_an_exception()
    {
        Directory.CreateDirectory(temp);
        var junk = Path.Combine(temp, "junk.png");
        File.WriteAllText(junk, "this is not a png");
        var empty = Path.Combine(temp, "empty.png");
        File.WriteAllBytes(empty, []);
        var valid = TestPng.Write(Path.Combine(temp, "valid.png"), 16, 8);
        var truncated = Path.Combine(temp, "cut.png");
        File.WriteAllBytes(truncated, File.ReadAllBytes(valid)[..20]);
        await OnSkia(() =>
        {
            var service = new EffectArtwork(temp, new EffectArtworkPreferences(Path.Combine(temp, "p.json")));
            Assert.Null(service.Load(junk, ArtworkSize.ToWidth(64)));
            Assert.Null(service.Load(empty, ArtworkSize.ToWidth(64)));
            Assert.Null(service.Load(truncated, ArtworkSize.ToWidth(64)));
            Assert.NotNull(service.Load(valid, ArtworkSize.ToWidth(64))); // a good file next to them still loads
            // the failure is remembered (not decoded again) until the folder setting changes
            Assert.Null(service.Load(junk, ArtworkSize.ToWidth(64)));
        });
    }

    [Fact]
    public async Task A_corrupt_file_in_the_own_folder_resolves_but_loads_as_null_so_the_caller_falls_back()
    {
        var model = new AlgorithmInfo("AMP", 1, "Broken", [], null);
        var own = Path.Combine(temp, "own");
        Directory.CreateDirectory(Path.Combine(own, "effects_bg", "AMP"));
        File.WriteAllText(Path.Combine(own, "effects_bg", "AMP", "Broken.png"), "garbage");
        await OnSkia(() =>
        {
            var service = new EffectArtwork(Path.Combine(temp, "root"), new EffectArtworkPreferences(Path.Combine(temp, "p.json")));
            service.SetOwnFolder(own);
            Assert.NotNull(service.ResolvePath(model));
            Assert.Null(service.Load(model, ArtworkSize.ToWidth(64)));
        });
    }
}
