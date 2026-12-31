using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/studio-effect-artwork.md S1/S2: block cards, inspector header, effect picker, Efectos list and Ajustes use the picture when there is one, the module colour when not.</summary>
[Collection("UiLanguage")]
public sealed class EffectArtworkUiTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string temp = Path.Combine(Path.GetTempPath(), $"gp200-artwork-ui-{Guid.NewGuid():N}");

    public EffectArtworkUiTests() => MacText.SetLanguage("es", persist: false);

    public void Dispose()
    {
        UiText.Language = original;
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
    }

    string Folder(string name) => Path.Combine(temp, name);

    /// <summary>The shipped pictures (the build output's Data/OfficialImages), with the preference file kept in the temp folder.</summary>
    EffectArtwork Shipped() => new(EffectArtwork.DefaultRoot, new EffectArtworkPreferences(Folder("prefs.json")));

    /// <summary>A service whose root holds nothing: every model falls back to its module colour.</summary>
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

    static EditorWindow Open()
    {
        EditorWorkspace.ResetRememberedFlowHeights();
        var window = new EditorWindow([Chocolate()], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static EditorWorkspace Workspace(Window window) => window.GetVisualDescendants().OfType<EditorWorkspace>().Single();

    static AlgorithmInfo? ModelOf(EditorWindow window, byte module) =>
        CatalogRuntime.Current.Find(module, window.CurrentDocument!.GetEffect(module).Code);

    static AlgorithmInfo Model(string module, string name) => new(module, 1, name, [], null);

    static void Key(Control target, Key key) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = target });

    // ── signal-chain block cards ──────────────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void A_block_card_with_a_picture_has_a_picture_layer_under_a_dark_shade_below_the_strip_and_labels()
    {
        var root = Folder("root");
        var model = Model("AMP", "Pictured");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(model)!));
        using var scope = new ArtworkScope(new EffectArtwork(root, new EffectArtworkPreferences(Folder("p.json"))));

        var block = new ChainBlock(3, "Pictured", false, true, model);

        var layer = Assert.IsType<Border>(block.Artwork);
        Assert.Equal("TileArt", layer.Name);
        Assert.False(layer.IsHitTestVisible);
        var brush = Assert.IsType<ImageBrush>(layer.Background);
        Assert.Equal(Stretch.UniformToFill, brush.Stretch);
        Assert.NotNull(ArtworkBackdrop.PictureOf(layer));
        var shade = Assert.IsType<Border>(layer.Child);
        var gradient = Assert.IsType<LinearGradientBrush>(shade.Background);
        Assert.True(gradient.GradientStops.All(s => s.Color.A >= 0.25 * 255), "no part of the card is left unshaded");
        // it is the first child of the card body: the colour strip, the name and the ON/OFF state are drawn over it
        var body = Assert.IsType<Grid>(layer.Parent);
        Assert.Same(layer, body.Children[0]);
        Assert.Contains(body.Children.OfType<Border>(), b => b.Name == "TileState");
        Assert.Equal(UiTheme.Category[3], body.Children.OfType<Border>().First(b => b.Height == 3 && b.VerticalAlignment == Avalonia.Layout.VerticalAlignment.Top).Background);
    }

    [AvaloniaFact]
    public void A_block_card_without_a_picture_keeps_the_module_colour_look()
    {
        using var scope = new ArtworkScope(Empty());
        var plain = new ChainBlock(3, "Nothing", false, true, Model("AMP", "Nothing"));
        Assert.Null(plain.Artwork);
        Assert.Null(new ChainBlock(3, "NoModel", false, true).Artwork);
        // the strip in the module colour and the dark card are still there
        Assert.Contains(plain.GetLogicalDescendants().OfType<Border>(), b => b.Height == 3 && Equals(b.Background, UiTheme.Category[3]));
    }

    [AvaloniaFact]
    public void The_picture_dims_when_the_block_is_off_and_selection_bypass_and_move_still_work()
    {
        var root = Folder("root");
        var model = Model("DLY", "Echo");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(model)!));
        using var scope = new ArtworkScope(new EffectArtwork(root, new EffectArtworkPreferences(Folder("p.json"))));
        var block = new ChainBlock(8, "Echo", true, true, model);
        var changes = new List<bool>();
        var moves = new List<(byte, int)>();
        block.BypassChanged += changes.Add;
        block.MoveRequested += (m, t) => moves.Add((m, t));

        Assert.Equal(1, block.Artwork!.Opacity);
        block.ToggleBypass();
        Assert.Equal([false], changes);
        Assert.True(block.Artwork.Opacity < 1);
        block.ToggleBypass();
        Assert.Equal(1, block.Artwork.Opacity);
        block.RequestMove(2);
        Assert.Equal([((byte)8, 2)], moves);
        Assert.True(block.Selected);
        Assert.True(block.GetLogicalDescendants().OfType<Border>().Single(b => b.Name == "TileRing").IsVisible);
    }

    [AvaloniaFact]
    public void Tiles_and_the_inspector_header_of_a_real_preset_show_the_shipped_picture_of_their_model()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        var workspace = Workspace(window);
        int pictured = 0;
        foreach (var tile in workspace.Flow!.Tiles)
        {
            var expected = EffectArtwork.Shared.ResolvePath(ModelOf(window, tile.Module)) is not null;
            Assert.Equal(expected, tile.Artwork is not null);
            if (tile.Artwork is not null) pictured++;
        }
        Assert.True(pictured >= 5, $"only {pictured} tiles have a picture");
        // the inspector of the selected block
        var selected = ModelOf(window, workspace.SelectedModule);
        Assert.Equal(EffectArtwork.Shared.ResolvePath(selected) is not null, workspace.InspectorArtwork is not null);
        // S5: the picture is the background of the whole panel, there is no separate header band any more
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Grid>(), g => g.Name == "InspectorHeader");
        Assert.NotNull(workspace.ModelSelector); // the selector, power switch and category bar are all still in the header
        Assert.Contains(window.GetVisualDescendants().OfType<Border>(), b => b.Name == "CategoryBar");
        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "PowerSwitch");
        window.Close();
    }

    [AvaloniaFact]
    public void With_no_pictures_at_all_the_editor_looks_as_before()
    {
        using var scope = new ArtworkScope(Empty());
        var window = Open();
        var workspace = Workspace(window);
        Assert.All(workspace.Flow!.Tiles, t => Assert.Null(t.Artwork));
        Assert.Null(workspace.InspectorArtwork);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Grid>(), g => g.Name == "InspectorHeader");
        Assert.NotNull(workspace.ModelSelector);
        window.Close();
    }

    // ── S5: the picture behind the whole inspector panel ──────────────────────────────────────────────────────────────

    static Rect RectIn(Visual root, Control control) => new(control.TranslatePoint(default, root) ?? default, control.Bounds.Size);

    static void Select(EditorWindow window, byte module)
    {
        Workspace(window).Refresh(module);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>The blocks of the opened preset whose model has a shipped picture, in module order.</summary>
    static List<byte> PicturedModules(EditorWindow window) =>
        Enumerable.Range(0, 11).Select(m => (byte)m).Where(m => EffectArtwork.Shared.ResolvePath(ModelOf(window, m)) is not null).ToList();

    [AvaloniaFact]
    public void The_inspector_panel_is_one_picture_behind_the_header_the_knobs_and_the_scene_row()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        var module = PicturedModules(window).First();
        Select(window, module);
        var workspace = Workspace(window); // after Select: a redraw may have replaced the workspace

        var layer = Assert.IsAssignableFrom<Border>(workspace.InspectorArtwork);
        Assert.Equal("InspectorArt", layer.Name);
        Assert.False(layer.IsHitTestVisible);
        Assert.NotNull(ArtworkBackdrop.PictureOf(layer));
        var brush = Assert.IsType<ImageBrush>(layer.Background);
        Assert.Equal(Stretch.UniformToFill, brush.Stretch);
        Assert.Equal(AlignmentX.Left, brush.AlignmentX); // the device is drawn on the left of the upstream pictures
        Assert.IsType<Border>(layer.Child); // the dark shade

        // the layer is the panel: the same rectangle as the inspector box, and the header, a knob card and the scene row are inside it
        var box = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "InspectorBox");
        var panel = RectIn(window, layer);
        Assert.True(panel.Width > 300 && panel.Height > 150, $"panel {panel}");
        Assert.Equal(RectIn(window, box), panel);
        foreach (var inside in new Control[] { workspace.ModelSelector!, window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PowerSwitch"),
                     window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "SceneStrip"),
                     window.GetVisualDescendants().OfType<Control>().First(c => c.Classes.Contains("param-card")) })
            Assert.True(panel.Contains(RectIn(window, inside)), $"{inside.GetType().Name} {RectIn(window, inside)} is not inside {panel}");
        // no band of its own: the header controls are not under a picture layer, the one picture is a sibling behind all of it
        Assert.DoesNotContain(workspace.ModelSelector!.GetVisualAncestors(), a => a is Border { Name: "InspectorArt" });
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), c => c.Name == "InspectorHeader");
        Assert.Single(window.GetVisualDescendants().OfType<Border>(), b => b.Name == "InspectorArt");
        window.Close();
    }

    [AvaloniaFact]
    public void A_block_without_a_picture_keeps_the_plain_inspector_with_opaque_cards()
    {
        using var scope = new ArtworkScope(Empty());
        var window = Open();
        var workspace = Workspace(window);
        Assert.Null(workspace.InspectorArtwork);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Border>(), b => b.Name is "InspectorArt" or "InspectorArtShade");
        var cards = window.GetVisualDescendants().OfType<Control>().Where(c => c.Classes.Contains("param-card")).ToList();
        Assert.NotEmpty(cards);
        Assert.All(cards, card =>
        {
            var background = card is Border b ? b.Background : ((Button)card).Background;
            Assert.IsAssignableFrom<ISolidColorBrush>(background);
            Assert.Equal(1, ((ISolidColorBrush)background!).Opacity);
            Assert.Equal(255, ((ISolidColorBrush)background).Color.A);
        });
        window.Close();
    }

    [AvaloniaFact]
    public void With_a_picture_the_knob_cards_are_slightly_translucent_so_the_art_reads_through()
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
            Assert.InRange(background!.Color.A, 150, 240); // see-through, but still a card
        });
        window.Close();
    }

    [AvaloniaFact]
    public void The_picture_does_not_move_anything_in_the_inspector()
    {
        double[] Positions(EditorWindow window) => new Control[]
        {
            window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "InspectorBox"),
            Workspace(window).ModelSelector!,
            window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "SceneStrip"),
            window.GetVisualDescendants().OfType<Control>().First(c => c.Classes.Contains("param-card")),
        }.SelectMany(c => new[] { RectIn(window, c) }).SelectMany(r => new[] { r.X, r.Y, r.Width, r.Height }).ToArray();

        double[] plain, pictured;
        using (new ArtworkScope(Empty()))
        {
            var window = Open();
            plain = Positions(window);
            window.Close();
        }
        using (new ArtworkScope(Shipped()))
        {
            var window = Open();
            Assert.NotNull(Workspace(window).InspectorArtwork);
            pictured = Positions(window);
            window.Close();
        }
        Assert.Equal(plain, pictured);
    }

    [AvaloniaFact]
    public void Switching_blocks_swaps_the_inspector_picture_and_a_block_without_one_drops_it()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        var pictured = PicturedModules(window);
        Assert.True(pictured.Count >= 2, "the preset needs two blocks with pictures");
        Select(window, pictured[0]);
        var first = ArtworkBackdrop.PictureOf(Workspace(window).InspectorArtwork);
        Assert.NotNull(first);
        Select(window, pictured[1]);
        var second = ArtworkBackdrop.PictureOf(Workspace(window).InspectorArtwork);
        Assert.NotNull(second);
        Assert.NotSame(first, second);
        Assert.Single(window.GetVisualDescendants().OfType<Border>(), b => b.Name == "InspectorArt");
        Select(window, pictured[0]);
        Assert.Same(first, ArtworkBackdrop.PictureOf(Workspace(window).InspectorArtwork)); // the cache gives the same decoded picture back

        var bare = Enumerable.Range(0, 11).Select(m => (byte)m).FirstOrDefault(m => !pictured.Contains(m) && window.CurrentDocument!.Chain.Contains(m), (byte)255);
        if (bare != 255)
        {
            Select(window, bare);
            Assert.Null(Workspace(window).InspectorArtwork);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Border>(), b => b.Name == "InspectorArt");
        }
        window.Close();
    }

    [AvaloniaFact]
    public void The_panel_layer_decodes_at_the_panel_size_and_only_again_on_a_large_resize_from_the_cache()
    {
        var root = Folder("root");
        var model = Model("AMP", "Pictured");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(model)!));
        var service = new EffectArtwork(root, new EffectArtworkPreferences(Folder("p.json")));

        var layer = ArtworkPanelLayer.Create(service, model, new Size(300, 180))!;
        Assert.Equal(384, layer.DecodedWidth);
        Assert.Equal(384, ((Avalonia.Media.Imaging.Bitmap)ArtworkBackdrop.PictureOf(layer)!).PixelSize.Width); // the panel's size, not the file's
        var small = ArtworkBackdrop.PictureOf(layer);
        Assert.Equal(1, layer.DecodeCount);

        layer.Fit(new Size(340, 180), 1); // a small resize: same step, nothing decoded
        layer.Fit(new Size(280, 150), 1);
        Assert.Equal(1, layer.DecodeCount);
        Assert.Same(small, ArtworkBackdrop.PictureOf(layer));

        layer.Fit(new Size(1100, 300), 1); // grown: sharper picture
        Assert.Equal(2, layer.DecodeCount);
        Assert.Equal(1148, layer.DecodedWidth);
        Assert.Equal(1148, ((Avalonia.Media.Imaging.Bitmap)ArtworkBackdrop.PictureOf(layer)!).PixelSize.Width);
        layer.Fit(new Size(800, 300), 1); // 864 needed of 1148: a neighbouring step, keep it
        Assert.Equal(2, layer.DecodeCount);

        layer.Fit(new Size(300, 150), 1); // back to small: decoded again, but the cache returns the first bitmap
        Assert.Equal(3, layer.DecodeCount);
        Assert.Same(small, ArtworkBackdrop.PictureOf(layer));
        Assert.Equal(2, service.CachedCount);
    }

    [AvaloniaFact]
    public void The_panel_layer_keeps_its_picture_when_a_later_decode_fails()
    {
        var root = Folder("root");
        var model = Model("AMP", "Pictured");
        var path = Path.Combine(root, EffectArtwork.RelativePath(model)!);
        TestPng.Write(path);
        var service = new EffectArtwork(root, new EffectArtworkPreferences(Folder("p.json")));
        var layer = ArtworkPanelLayer.Create(service, model, new Size(300, 180))!;
        var before = ArtworkBackdrop.PictureOf(layer);
        File.Delete(path);
        layer.Fit(new Size(1100, 300), 1);
        Assert.Same(before, ArtworkBackdrop.PictureOf(layer));
        Assert.Equal(384, layer.DecodedWidth);
        Assert.Null(ArtworkPanelLayer.Create(service, Model("AMP", "Missing"), new Size(300, 180)));
        Assert.Null(ArtworkPanelLayer.Create(service, null, new Size(300, 180)));
    }

    [AvaloniaFact]
    public void Choosing_an_own_folder_redraws_the_blocks_with_fresh_pictures()
    {
        var service = Shipped();
        using var scope = new ArtworkScope(service);
        var window = Open();
        var before = Workspace(window).Flow!.Tiles.Where(t => t.Artwork is not null).Select(t => ArtworkBackdrop.PictureOf(t.Artwork)).ToList();
        Assert.NotEmpty(before);

        var own = Folder("own");
        Directory.CreateDirectory(own);
        service.SetOwnFolder(own); // an empty own folder still drops the cache and raises Changed
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        var after = Workspace(window).Flow!.Tiles.Where(t => t.Artwork is not null).Select(t => ArtworkBackdrop.PictureOf(t.Artwork)).ToList();
        Assert.Equal(before.Count, after.Count);
        Assert.All(after, picture => Assert.DoesNotContain(picture, before));
        window.Close();
    }

    // ── effect picker ─────────────────────────────────────────────────────────────────────────────────────────────────

    static EffectPicker PickerOn(Control anchor, byte module, IReadOnlyList<AlgorithmInfo> models) =>
        new(anchor, module, models, models[0].Code, _ => { });

    static IEnumerable<Border> PickerRows(EffectPicker picker) =>
        picker.Popup.Child!.GetLogicalDescendants().OfType<Border>().Where(b => b.Tag is AlgorithmInfo);

    [AvaloniaFact]
    public void Picker_rows_near_the_top_get_their_picture_and_the_far_ones_wait()
    {
        using var scope = new ArtworkScope(Shipped());
        var models = CatalogRuntime.Current.ForModule(3); // AMP: 73 models
        var picker = PickerOn(new Border(), 3, models);
        var first = models.First(m => EffectArtwork.Shared.ResolvePath(m) is not null);
        var layer = Assert.IsType<Border>(picker.ArtworkOf(first));
        Assert.Equal("PickerArt", layer.Name);
        Assert.NotNull(ArtworkBackdrop.PictureOf(layer));
        // rows keep their identity (Tag = the model, named by state) and their text
        var row = PickerRows(picker).Single(r => ReferenceEquals(r.Tag, first));
        Assert.Contains(row.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == first.Name);
        Assert.Equal(new Thickness(0), row.Padding); // the padding moved to the content so the picture fills the row
        // far down the list nothing is decoded yet
        var far = models[^2];
        Assert.NotNull(EffectArtwork.Shared.ResolvePath(far));
        Assert.Null(picker.ArtworkOf(far));
        Assert.True(PickerRows(picker).Count(r => picker.ArtworkOf((AlgorithmInfo)r.Tag!) is not null) < models.Length / 2);

        picker.Close();
    }

    [AvaloniaFact]
    public void Scrolling_the_open_picker_brings_the_far_rows_their_picture()
    {
        using var scope = new ArtworkScope(Shipped());
        var models = CatalogRuntime.Current.ForModule(3);
        var anchor = new Border { Width = 40, Height = 20 };
        var picker = PickerOn(anchor, 3, models);
        var host = new Window { Width = 800, Height = 700, Content = new Grid { Children = { anchor, picker.Popup } } };
        host.Show();
        picker.Open();
        host.UpdateLayout();
        var far = models[^2];
        Assert.NotNull(EffectArtwork.Shared.ResolvePath(far));
        Assert.Null(picker.ArtworkOf(far));
        var scroller = picker.Popup.Child!.GetLogicalDescendants().OfType<ScrollViewer>().Single();
        Dispatcher.UIThread.RunJobs();
        (picker.Popup.Child as Control)!.UpdateLayout();
        scroller.Offset = new Vector(0, 100000);
        Dispatcher.UIThread.RunJobs();
        Assert.True(scroller.Offset.Y > 0, $"extent {scroller.Extent} viewport {scroller.Viewport} bounds {scroller.Bounds}: the list did not scroll in this headless layout");
        Assert.NotNull(picker.ArtworkOf(far));
        picker.Close();
        host.Close();
    }

    [AvaloniaFact]
    public void A_picker_row_without_a_picture_is_exactly_the_old_row()
    {
        using var scope = new ArtworkScope(Empty());
        var models = CatalogRuntime.Current.ForModule(3);
        var picker = PickerOn(new Border(), 3, models);
        Assert.All(models, m => Assert.Null(picker.ArtworkOf(m)));
        var row = PickerRows(picker).First();
        Assert.Equal(new Thickness(8, 0, 10, 0), row.Padding);
        Assert.IsType<Grid>(row.Child);
        Assert.Equal(30, row.Height);
    }

    [AvaloniaFact]
    public void The_highlighted_picker_row_dims_its_picture_so_the_highlight_reads_and_moves_with_the_arrows()
    {
        using var scope = new ArtworkScope(Shipped());
        var models = CatalogRuntime.Current.ForModule(3).Where(m => EffectArtwork.Shared.ResolvePath(m) is not null).ToList();
        var picker = PickerOn(new Border(), 3, models);
        var a = picker.ArtworkOf(models[0])!;
        var b = picker.ArtworkOf(models[1])!;
        Assert.Equal(UiTheme.Surface3, PickerRows(picker).First().Background);
        Assert.True(a.Opacity < 1);
        Assert.Equal(1, b.Opacity);
        Key(picker.Popup.Child!, Avalonia.Input.Key.Down);
        Assert.Equal(1, a.Opacity);
        Assert.True(b.Opacity < 1);
        Assert.Equal(models[1], picker.Highlighted);
    }

    [AvaloniaFact]
    public void The_source_mark_of_a_pictured_picker_row_is_lifted_one_step_for_contrast()
    {
        using var scope = new ArtworkScope(Shipped());
        var models = CatalogRuntime.Current.ForModule(3).Where(m => EffectArtwork.Shared.ResolvePath(m) is not null).ToList();
        var picker = new EffectPicker(new Border(), 3, models, models[0].Code, _ => { }, _ => PickerMark.Catalog);
        var marks = picker.Popup.Child!.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Name == "PickerMark").ToList();
        Assert.Contains(marks, t => ReferenceEquals(t.Foreground, UiTheme.Text2));
    }

    [AvaloniaFact]
    public void Opening_the_picker_from_a_block_of_the_real_editor_shows_pictures_on_its_rows()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        var workspace = Workspace(window);
        var tile = workspace.Flow!.Tiles.First(t => t.Module != workspace.SelectedModule && CatalogRuntime.Current.ForModule(t.Module).Length > 3);
        var point = tile.TranslatePoint(new Point(tile.Bounds.Width / 2, 40), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
        var picker = Assert.IsType<EffectPicker>(Workspace(window).Picker); // the click rebuilt the workspace: ask the new one
        Assert.Contains(picker.Visible, m => picker.ArtworkOf(m) is not null);
        picker.Close();
        window.Close();
    }

    // ── "Efectos" area list ────────────────────────────────────────────────────────────────────────────────────────────

    sealed class FakeEffectsHost : IEffectsHost
    {
        public IReadOnlyList<AlgorithmInfo> Models(byte module) => CatalogRuntime.Current.ForModule(module);
        public PickerMark Mark(AlgorithmInfo model) => PickerMark.Catalog;
        public string? Note => null;
        public uint? CurrentCode(byte module) => 0xFFFFFFFF;
        public Task ApplyAsync(byte module, AlgorithmInfo model) => Task.CompletedTask;
    }

    [AvaloniaFact]
    public void Efectos_rows_show_the_picture_of_their_model_and_the_selected_row_still_reads()
    {
        using var scope = new ArtworkScope(Shipped());
        var view = new EffectsAreaWindow(new FakeEffectsHost());
        var window = view.Show();
        var model = view.Visible.Select(v => v.Model).First(m => EffectArtwork.Shared.ResolvePath(m) is not null);
        var module = view.Visible.First(v => ReferenceEquals(v.Model, model)).Module;
        var layer = Assert.IsType<Border>(view.ArtworkOf(model));
        Assert.Equal("EffectsArt", layer.Name);
        Assert.NotNull(ArtworkBackdrop.PictureOf(layer));
        var row = view.GetLogicalDescendants().OfType<Border>().First(b => ReferenceEquals(b.Tag, model));
        var name = row.GetLogicalDescendants().OfType<TextBlock>().First(t => t.Text == model.Name);
        Assert.Equal(UiTheme.Text, name.Foreground);
        view.Select(module, model);
        Assert.Equal(UiTheme.Surface3, row.Background);
        Assert.Equal(UiTheme.Accent, name.Foreground);
        Assert.True(layer.Opacity < 1);
        var other = view.Visible.First(v => !ReferenceEquals(v.Model, model));
        view.Select(other.Module, other.Model);
        Assert.Equal(1, layer.Opacity);
        Assert.Equal(UiTheme.Text, name.Foreground);
        window.Close();
    }

    [AvaloniaFact]
    public void Efectos_rows_without_pictures_stay_plain()
    {
        using var scope = new ArtworkScope(Empty());
        var view = new EffectsAreaWindow(new FakeEffectsHost());
        var window = view.Show();
        Assert.All(CatalogRuntime.Current.ForModule(0), m => Assert.Null(view.ArtworkOf(m)));
        var row = view.GetLogicalDescendants().OfType<Border>().First(b => b.Tag is AlgorithmInfo);
        Assert.Equal(new Thickness(10, 0), row.Padding);
        window.Close();
    }

    // ── Ajustes → App → Imágenes ──────────────────────────────────────────────────────────────────────────────────────

    sealed class SettingsHost : ISettingsHost
    {
        public bool Connected => true;
        public bool Busy => false;
        public Task<DeviceSettings> ReadAsync() => Task.FromResult(SettingsAreaTests.Settings());
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change) => Task.FromResult(SettingsAreaTests.Settings());
        public Task<bool> ConfirmAsync(string message) => Task.FromResult(true);
        public void SetLanguage(string language) => MacText.SetLanguage(language, persist: false);
    }

    static T Named<T>(Control window, string name) where T : Control => SettingsAreaTests.Named<T>(window, name);

    async Task<(SettingsAreaWindow Window, EffectArtwork Service, Queue<string?> Picks)> OpenSettings()
    {
        var service = new EffectArtwork(Folder("root"), new EffectArtworkPreferences(Folder("settings-prefs.json")));
        var picks = new Queue<string?>();
        var window = new SettingsAreaWindow(new SettingsHost(), null, null, null, service, (_, _) => Task.FromResult(picks.Count > 0 ? picks.Dequeue() : null));
        window.Show();
        await window.Idle();
        Named<ListBox>(window, "SettingsNav").SelectedIndex = window.ImagesRow;
        return (window, service, picks);
    }

    [AvaloniaFact]
    public async Task The_Imagenes_page_closes_the_app_section_and_starts_without_a_folder()
    {
        var (window, _, _) = await OpenSettings();
        var labels = Named<ListBox>(window, "SettingsNav").Items.OfType<ListBoxItem>()
            .Select(i => ((i.Content as Panel)?.Children.OfType<TextBlock>().FirstOrDefault() ?? i.Content as TextBlock)?.Text).ToArray();
        Assert.Equal(["Idioma", "Imágenes"], labels[^2..]);
        Assert.Equal(labels.Length - 1, window.ImagesRow);
        Assert.Equal("Sin carpeta propia: se usan las imágenes de la app.", Named<TextBlock>(window, "ArtworkFolderPath").Text);
        Assert.False(Named<Button>(window, "ArtworkFolderClear").IsEnabled);
        Assert.Equal("Elegir…", Named<Button>(window, "ArtworkFolderChoose").Content);
    }

    [AvaloniaFact]
    public async Task Choosing_a_folder_shows_its_path_enables_Quitar_and_persists_it()
    {
        var (window, service, picks) = await OpenSettings();
        var mine = Folder("mine");
        Directory.CreateDirectory(mine);
        picks.Enqueue(mine);
        SettingsAreaTests.Click(window, "ArtworkFolderChoose");
        await window.Idle();

        Assert.Equal(mine, service.OwnFolder);
        Assert.Equal(mine, Named<TextBlock>(window, "ArtworkFolderPath").Text);
        Assert.True(Named<Button>(window, "ArtworkFolderClear").IsEnabled);
        Assert.Equal("Carpeta elegida: sus imágenes se usan antes que las de la app.", Named<TextBlock>(window, "ArtworkFolderStatus").Text);
        // survives a restart: a new service over the same preference file
        Assert.Equal(mine, new EffectArtwork(Folder("root"), new EffectArtworkPreferences(Folder("settings-prefs.json"))).OwnFolder);
    }

    [AvaloniaFact]
    public async Task Cancelling_the_picker_changes_nothing_and_Quitar_clears_and_persists()
    {
        var (window, service, picks) = await OpenSettings();
        picks.Enqueue(null);
        SettingsAreaTests.Click(window, "ArtworkFolderChoose");
        await window.Idle();
        Assert.Null(service.OwnFolder);

        var mine = Folder("mine");
        Directory.CreateDirectory(mine);
        picks.Enqueue(mine);
        SettingsAreaTests.Click(window, "ArtworkFolderChoose");
        await window.Idle();
        Assert.Equal(mine, service.OwnFolder);

        SettingsAreaTests.Click(window, "ArtworkFolderClear");
        Assert.Null(service.OwnFolder);
        Assert.Equal("Sin carpeta propia: se usan las imágenes de la app.", Named<TextBlock>(window, "ArtworkFolderPath").Text);
        Assert.False(Named<Button>(window, "ArtworkFolderClear").IsEnabled);
        Assert.Null(new EffectArtwork(Folder("root"), new EffectArtworkPreferences(Folder("settings-prefs.json"))).OwnFolder);
    }

    [AvaloniaFact]
    public async Task A_chosen_folder_that_is_gone_says_so_and_the_app_images_keep_working()
    {
        var (window, service, picks) = await OpenSettings();
        picks.Enqueue(Folder("not-there"));
        SettingsAreaTests.Click(window, "ArtworkFolderChoose");
        await window.Idle();
        Assert.False(service.OwnFolderExists);
        Assert.Equal("Carpeta elegida: sus imágenes se usan antes que las de la app.", Named<TextBlock>(window, "ArtworkFolderStatus").Text);
        // a rebuilt page (language change) reports the missing folder
        MacText.SetLanguage("en", persist: false);
        var (english, _, _) = await OpenSettingsWith(service);
        Assert.Equal("The folder cannot be found: the app's images are used.", Named<TextBlock>(english, "ArtworkFolderStatus").Text);
        Assert.Equal("Own images folder", MacText.T("Carpeta de imágenes propia"));
        Assert.Equal("Images", Named<ListBox>(english, "SettingsNav").Items.OfType<ListBoxItem>().Select(i => ((Panel)i.Content!).Children.OfType<TextBlock>().First().Text).Last());
    }

    async Task<(SettingsAreaWindow Window, EffectArtwork Service, Queue<string?> Picks)> OpenSettingsWith(EffectArtwork service)
    {
        var picks = new Queue<string?>();
        var window = new SettingsAreaWindow(new SettingsHost(), null, null, null, service, (_, _) => Task.FromResult(picks.Count > 0 ? picks.Dequeue() : null));
        window.Show();
        await window.Idle();
        Named<ListBox>(window, "SettingsNav").SelectedIndex = window.ImagesRow;
        return (window, service, picks);
    }
}
