using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/studio-effect-artwork.md S8: the inspector has no picture tile any more; the selected block's picture is a blurred, faded,
/// low-opacity background behind the whole panel, shown whole (contain, never cover) and centred. The knob cards and labels stay where they were.
/// </summary>
[Collection("UiLanguage")]
public sealed class InspectorBackgroundTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string temp = Path.Combine(Path.GetTempPath(), $"gp200-inspector-bg-{Guid.NewGuid():N}");

    public InspectorBackgroundTests() => MacText.SetLanguage("es", persist: false);

    public void Dispose()
    {
        UiText.Language = original;
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
    }

    string Folder(string name) => Path.Combine(temp, name);

    EffectArtwork Shipped() => new(EffectArtwork.DefaultRoot, new EffectArtworkPreferences(Folder("prefs.json")));
    EffectArtwork Empty() => new(Folder("empty-root"), new EffectArtworkPreferences(Folder("prefs-empty.json")));

    static string Chocolate()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "presets", "the-1975", "01-Chocolate.prst");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("presets/the-1975/01-Chocolate.prst");
    }

    static EditorWindow Open(double width = 1440)
    {
        EditorWorkspace.ResetRememberedFlowHeights();
        var window = new EditorWindow([Chocolate()], autoConnect: false) { Width = width, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static EditorWorkspace Workspace(Window window) => window.GetVisualDescendants().OfType<EditorWorkspace>().Single();

    static Rect RectIn(Visual root, Control control) => new(control.TranslatePoint(default, root) ?? default, control.Bounds.Size);

    static AlgorithmInfo? ModelOf(EditorWindow window, byte module) =>
        CatalogRuntime.Current.Find(module, window.CurrentDocument!.GetEffect(module).Code);

    static void Select(EditorWindow window, byte module)
    {
        Workspace(window).Refresh(module);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    static List<byte> PicturedModules(EditorWindow window) =>
        Enumerable.Range(0, 11).Select(m => (byte)m).Where(m => EffectArtwork.Shared.ResolvePath(ModelOf(window, m)) is not null).ToList();

    static List<T> Named<T>(Visual root, params string[] names) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Where(c => c.Name is { } n && names.Contains(n)).ToList();

    static Control Stage(EditorWindow window) => Assert.Single(Named<Control>(window, "InspectorArtBackground"));

    // ── the tile is gone ──────────────────────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void The_inspector_tile_of_S6_is_gone()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        Select(window, PicturedModules(window).First());
        Assert.Empty(Named<Control>(window, "InspectorArtTile", "InspectorArtShade", "InspectorHeader"));
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        Assert.Null(typeof(EditorWorkspace).GetProperty("InspectorArtTile", all));
        Assert.Null(typeof(EditorWorkspace).GetMethod("WithArtTile", all));
        window.Close();
    }

    // ── the background layer ──────────────────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void The_picture_is_a_blurred_low_opacity_faded_layer_behind_the_inspector_box()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        Select(window, PicturedModules(window).First());
        var stage = Stage(window);

        var blur = Assert.IsType<BlurEffect>(stage.Effect);
        Assert.InRange(blur.Radius, 16, 24);
        Assert.InRange(stage.Opacity, 0.18, 0.30);
        // a soft fade: opaque in the middle, fully transparent at the edge, so no hard edge or file-edge cut shows
        var mask = Assert.IsAssignableFrom<IGradientBrush>(stage.OpacityMask);
        Assert.True(mask.GradientStops.Count >= 2);
        Assert.Equal(255, mask.GradientStops.OrderBy(s => s.Offset).First().Color.A);
        Assert.Equal(0, mask.GradientStops.OrderBy(s => s.Offset).Last().Color.A);

        // it sits behind the padded box in the same cell, takes no room and takes no clicks
        var layer = Assert.Single(Named<Panel>(window, "InspectorArtLayer"));
        Assert.Same(layer, stage.GetVisualParent());
        Assert.False(layer.IsHitTestVisible);
        var box = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "InspectorBox");
        var cell = Assert.IsType<Grid>(layer.Parent);
        Assert.Same(cell, box.Parent);
        Assert.True(cell.Children.IndexOf(layer) < cell.Children.IndexOf(box), "the layer is drawn first, under the box");
        Assert.Equal(new Size(0, 0), layer.DesiredSize);
        window.Close();
    }

    [AvaloniaFact]
    public void The_device_is_shown_whole_large_and_centred_never_cropped()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        Select(window, PicturedModules(window).First());
        var stage = Stage(window);
        var image = Assert.Single(Named<ArtworkImage>(window, "InspectorArt"));
        var layer = Assert.Single(Named<Panel>(window, "InspectorArtLayer"));

        var panel = RectIn(window, layer);
        var stageRect = RectIn(window, stage);
        var device = image.Placement.Translate((RectIn(window, image)).Position - default(Point));
        Assert.True(panel.Width > 400 && panel.Height > 100, $"panel {panel}");
        // contain: the stage (and so the device) is fully inside the panel and inside the layer bounds
        Assert.True(Inflate(panel, 0.5).Contains(stageRect), $"stage {stageRect} leaves the panel {panel}");
        Assert.True(Inflate(stageRect, 0.5).Contains(device), $"device {device} leaves its stage {stageRect}");
        // the whole content box is drawn, undistorted: the placement keeps the content box's aspect
        var crop = image.SourceRect;
        Assert.Equal(crop.Width / crop.Height, device.Width / device.Height, 2);
        // large: limited by one side of the panel only (contain), and centred in it
        double fillsHeight = device.Height / panel.Height, fillsWidth = device.Width / panel.Width;
        Assert.True(Math.Max(fillsHeight, fillsWidth) >= 0.7, $"device {device} is small in panel {panel}");
        Assert.True(device.Width <= panel.Width + 0.5 && device.Height <= panel.Height + 0.5);
        Assert.InRange(Math.Abs(panel.Center.X - device.Center.X), 0, 1); // layout rounding is half a pixel
        Assert.InRange(Math.Abs(panel.Center.Y - device.Center.Y), 0, 1);
        window.Close();
    }

    static Rect Inflate(Rect rect, double by) => new(rect.X - by, rect.Y - by, rect.Width + 2 * by, rect.Height + 2 * by);

    [AvaloniaFact]
    public void Without_a_picture_the_inspector_is_the_plain_panel()
    {
        using var scope = new ArtworkScope(Empty());
        var window = Open();
        Assert.Empty(Named<Control>(window, "InspectorArt", "InspectorArtLayer", "InspectorArtBackground"));
        var workspace = Workspace(window);
        Assert.Null(workspace.InspectorArtwork);
        var box = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "InspectorBox");
        Assert.IsNotType<Grid>(box.Parent); // no layer cell: the box is the inspector's own content
        window.Close();
    }

    [AvaloniaFact]
    public void Switching_blocks_swaps_the_background_and_a_block_without_a_picture_drops_it()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        var pictured = PicturedModules(window);
        Assert.True(pictured.Count >= 2, "the preset needs two blocks with pictures");

        Select(window, pictured[0]);
        var firstStage = Stage(window);
        var firstPicture = Assert.Single(Named<ArtworkImage>(window, "InspectorArt")).Picture;
        Select(window, pictured[1]);
        var secondStage = Stage(window);
        var secondPicture = Assert.Single(Named<ArtworkImage>(window, "InspectorArt")).Picture;
        Assert.NotSame(firstStage, secondStage);
        Assert.NotSame(firstPicture, secondPicture);
        Assert.Single(Named<Panel>(window, "InspectorArtLayer"));
        Select(window, pictured[0]);
        Assert.Same(firstPicture, Assert.Single(Named<ArtworkImage>(window, "InspectorArt")).Picture); // the cache returns the decoded picture

        var bare = Enumerable.Range(0, 11).Select(m => (byte)m).FirstOrDefault(m => !pictured.Contains(m) && window.CurrentDocument!.Chain.Contains(m), (byte)255);
        if (bare != 255)
        {
            Select(window, bare);
            Assert.Empty(Named<Control>(window, "InspectorArt", "InspectorArtLayer", "InspectorArtBackground"));
        }
        window.Close();
    }

    // ── geometry ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_stage_is_the_largest_centred_rectangle_of_the_devices_aspect_that_fits_the_panel()
    {
        var wide = ArtworkPanelLayer.StageIn(new Size(1100, 250), new Size(500, 250));
        Assert.Equal(new Rect(300, 0, 500, 250), wide); // limited by the height
        var tall = ArtworkPanelLayer.StageIn(new Size(300, 600), new Size(500, 250));
        Assert.Equal(new Rect(0, 225, 300, 150), tall); // limited by the width
        Assert.Equal(default, ArtworkPanelLayer.StageIn(new Size(0, 250), new Size(500, 250)));
        Assert.Equal(default, ArtworkPanelLayer.StageIn(new Size(300, 250), new Size(0, 0)));
    }

    [AvaloniaTheory]
    [InlineData(1200, 80)]
    [InlineData(200, 600)]
    [InlineData(500, 250)]
    public void Whatever_the_panel_shape_the_whole_device_stays_inside_it(double width, double height)
    {
        var root = Folder("root");
        var model = new AlgorithmInfo("AMP", 1, "Pictured", [], null);
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(model)!));
        var service = new EffectArtwork(root, new EffectArtworkPreferences(Folder("p.json")));
        var layer = ArtworkPanelLayer.Create(service, model, new Size(width, height))!;
        var window = new Window { Width = width, Height = height, Content = new Grid { Children = { layer } } };
        window.Show();
        window.UpdateLayout();

        var panel = RectIn(window, layer);
        var stage = RectIn(window, layer.Stage);
        var device = layer.Image.Placement.Translate(RectIn(window, layer.Image).Position - default(Point));
        Assert.True(Inflate(panel, 0.5).Contains(stage), $"stage {stage} leaves {panel}");
        Assert.True(Inflate(stage, 0.5).Contains(device), $"device {device} leaves {stage}");
        Assert.Equal(layer.Image.SourceRect.Width / layer.Image.SourceRect.Height, device.Width / device.Height, 2);
        // the fade margin is a tenth of the stage on every side
        Assert.Equal(stage.Width * ArtworkPanelLayer.Pad, device.X - stage.X, 0);
        Assert.Equal(stage.Height * ArtworkPanelLayer.Pad, device.Y - stage.Y, 0);
        window.Close();
    }

    [AvaloniaFact]
    public void The_fade_is_a_radial_mask_that_is_transparent_at_the_stage_edge()
    {
        var mask = Assert.IsType<RadialGradientBrush>(ArtworkPanelLayer.FadeMask());
        Assert.Equal(RelativePoint.Center, mask.Center);
        Assert.Equal(0.5, mask.RadiusX.Scalar);
        Assert.Equal(0.5, mask.RadiusY.Scalar);
        var stops = mask.GradientStops.OrderBy(s => s.Offset).ToList();
        Assert.Equal(0, stops[0].Offset);
        Assert.Equal(1, stops[^1].Offset);
        Assert.Equal(255, stops[0].Color.A);
        Assert.Equal(0, stops[^1].Color.A);
        Assert.True(stops.Zip(stops.Skip(1)).All(p => p.Second.Color.A <= p.First.Color.A), "the alpha only falls from the middle to the edge");
    }

    // ── nothing else moves ────────────────────────────────────────────────────────────────────────────────────────────

    [AvaloniaTheory]
    [InlineData(760)]
    [InlineData(1100)]
    [InlineData(1440)]
    public void The_knob_cards_and_the_rest_of_the_inspector_keep_their_original_grid_positions(double windowWidth)
    {
        double[] Rects(EditorWindow window)
        {
            var controls = new List<Control>
            {
                window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "InspectorBox"),
                Workspace(window).ModelSelector!,
                window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "SceneStrip"),
            };
            controls.AddRange(window.GetVisualDescendants().OfType<Control>().Where(c => c.Classes.Contains("param-card") || c.Name == "InspectorHint"));
            return controls.SelectMany(c => { var r = RectIn(window, c); return new[] { r.X, r.Y, r.Width, r.Height }; }).ToArray();
        }

        double[] plain, pictured;
        using (new ArtworkScope(Empty()))
        {
            var window = Open(windowWidth);
            plain = Rects(window);
            window.Close();
        }
        using (new ArtworkScope(Shipped()))
        {
            var window = Open(windowWidth);
            Assert.Single(Named<Control>(window, "InspectorArtBackground"));
            pictured = Rects(window);
            window.Close();
        }
        Assert.True(plain.Length > 16, "the inspector has a box, a selector, a strip and knob cards");
        Assert.Equal(plain, pictured);
    }

    [AvaloniaFact]
    public void The_knob_cards_keep_their_opaque_surface_over_the_background()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        Select(window, PicturedModules(window).First());
        var cards = window.GetVisualDescendants().OfType<Control>().Where(c => c.Classes.Contains("param-card")).ToList();
        Assert.NotEmpty(cards);
        Assert.All(cards, card =>
        {
            var background = (card is Border b ? b.Background : ((Button)card).Background) as ISolidColorBrush;
            Assert.NotNull(background);
            Assert.Equal(255, background!.Color.A);
        });
        window.Close();
    }

    // ── decode ────────────────────────────────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void A_small_window_resize_does_not_decode_the_picture_again()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        Select(window, PicturedModules(window).First());
        var image = Assert.Single(Named<ArtworkImage>(window, "InspectorArt"));
        int decodes = image.DecodeCount;
        var picture = image.Picture;

        window.Width = 1400;
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var after = Assert.Single(Named<ArtworkImage>(window, "InspectorArt"));
        if (ReferenceEquals(after, image))
        {
            Assert.Equal(decodes, image.DecodeCount);
            Assert.Same(picture, image.Picture);
        }
        else Assert.Same(picture, after.Picture); // rebuilt for the new size: the cache gives the same decoded picture back
        window.Close();
    }
}
