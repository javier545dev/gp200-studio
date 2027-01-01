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

/// <summary>odd/tasks/studio-effect-artwork.md S1/S2/S6: block cards, inspector, effect picker, Efectos list and Ajustes use the picture (drawn whole, in an area of its own) when there is one, the module colour when not.</summary>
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
    public void A_block_card_with_a_picture_has_the_image_in_its_own_row_between_the_labels_and_the_state()
    {
        var root = Folder("root");
        var model = Model("AMP", "Pictured");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(model)!));
        using var scope = new ArtworkScope(new EffectArtwork(root, new EffectArtworkPreferences(Folder("p.json"))));

        var block = new ChainBlock(3, "Pictured", false, true, model);

        var image = Assert.IsType<ArtworkImage>(block.Artwork);
        Assert.Equal("TileArt", image.Name);
        Assert.False(image.IsHitTestVisible);
        Assert.NotNull(image.Picture);
        // the card body is three rows: caption + name, the picture, ON/OFF; the strip stays over the top edge
        var body = Assert.IsType<Grid>(image.Parent);
        Assert.Equal(3, body.RowDefinitions.Count);
        Assert.Equal(1, Grid.GetRow(image));
        Assert.Equal(0, Grid.GetRow((Control)block.NameBlock.Parent!)); // caption and name
        Assert.Equal(2, Grid.GetRow(body.Children.OfType<Border>().Single(b => b.Name == "TileState")));
        // no shade or overlay: the only layer in the picture's row is the picture itself
        Assert.Equal(1, body.Children.Count(c => Grid.GetRow(c) == 1));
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
        // S6: the picture has a tile of its own, there is no header band and no panel layer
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
    public void The_inspector_picture_is_one_image_inside_a_named_tile_with_no_shade()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        Select(window, PicturedModules(window).First());
        var workspace = Workspace(window); // after Select: a redraw may have replaced the workspace

        var tile = Assert.IsType<ArtworkPanelLayer>(workspace.InspectorArtTile);
        Assert.Equal("InspectorArtTile", tile.Name);
        var image = Assert.IsType<ArtworkImage>(workspace.InspectorArtwork);
        Assert.Equal("InspectorArt", image.Name);
        Assert.Same(tile, image.Parent);
        Assert.Same(image, tile.Child);
        Assert.False(tile.IsHitTestVisible);
        Assert.NotNull(image.Picture);
        // the image is drawn whole inside the tile's inner area
        var placed = image.Placement;
        Assert.True(placed.Width > 60 && placed.Height > 30, $"placement {placed}");
        Assert.True(new Rect(image.Bounds.Size).Contains(placed) || placed.Right <= image.Bounds.Width + 1e-6 && placed.Bottom <= image.Bounds.Height + 1e-6);
        // the header keeps its selector, power switch and category bar, none of them under a picture
        Assert.DoesNotContain(workspace.ModelSelector!.GetVisualAncestors(), a => a is ArtworkPanelLayer);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), c => c.Name is "InspectorHeader" or "InspectorArtShade");
        Assert.Single(window.GetVisualDescendants().OfType<ArtworkImage>(), a => a.Name == "InspectorArt");
        window.Close();
    }

    [AvaloniaFact]
    public void A_block_without_a_picture_keeps_the_plain_inspector_with_opaque_cards()
    {
        using var scope = new ArtworkScope(Empty());
        var window = Open();
        var workspace = Workspace(window);
        Assert.Null(workspace.InspectorArtwork);
        Assert.Null(workspace.InspectorArtTile);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), c => c.Name is "InspectorArt" or "InspectorArtTile" or "InspectorArtShade");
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
    public void With_a_picture_the_knob_cards_keep_their_opaque_surface()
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
            Assert.Equal(255, background!.Color.A); // nothing is behind the cards to see through
        });
        window.Close();
    }

    [AvaloniaFact]
    public void The_picture_tile_only_pushes_the_knob_cards_right_and_leaves_the_header_and_the_scene_row_where_they_were()
    {
        double[] Fixed(EditorWindow window) => new Control[]
        {
            window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "InspectorBox"),
            Workspace(window).ModelSelector!,
            window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "SceneStrip"),
        }.Select(c => RectIn(window, c)).SelectMany(r => new[] { r.X, r.Y, r.Width, r.Height }).ToArray();
        Rect FirstCard(EditorWindow window) => RectIn(window, window.GetVisualDescendants().OfType<Control>().First(c => c.Classes.Contains("param-card")));

        double[] plain, pictured;
        Rect plainCard, picturedCard;
        double shift;
        using (new ArtworkScope(Empty()))
        {
            var window = Open();
            plain = Fixed(window);
            plainCard = FirstCard(window);
            window.Close();
        }
        using (new ArtworkScope(Shipped()))
        {
            var window = Open();
            var tile = Assert.IsType<ArtworkPanelLayer>(Workspace(window).InspectorArtTile);
            pictured = Fixed(window);
            picturedCard = FirstCard(window);
            shift = tile.Width + ArtworkPanelLayer.Gap;
            window.Close();
        }
        Assert.Equal(plain, pictured);
        Assert.Equal(plainCard.X + shift, picturedCard.X, 1);
        Assert.Equal(plainCard.Y, picturedCard.Y, 1);
        Assert.True(picturedCard.Width <= plainCard.Width + 0.5, "the cards share what the tile leaves");
    }

    [AvaloniaFact]
    public void Switching_blocks_swaps_the_inspector_picture_and_a_block_without_one_drops_it()
    {
        using var scope = new ArtworkScope(Shipped());
        var window = Open();
        var pictured = PicturedModules(window);
        Assert.True(pictured.Count >= 2, "the preset needs two blocks with pictures");
        Select(window, pictured[0]);
        var first = Workspace(window).InspectorArtwork?.Picture;
        Assert.NotNull(first);
        Select(window, pictured[1]);
        var second = Workspace(window).InspectorArtwork?.Picture;
        Assert.NotNull(second);
        Assert.NotSame(first, second);
        Assert.Single(window.GetVisualDescendants().OfType<ArtworkImage>(), a => a.Name == "InspectorArt");
        Select(window, pictured[0]);
        Assert.Same(first, Workspace(window).InspectorArtwork?.Picture); // the cache gives the same decoded picture back

        var bare = Enumerable.Range(0, 11).Select(m => (byte)m).FirstOrDefault(m => !pictured.Contains(m) && window.CurrentDocument!.Chain.Contains(m), (byte)255);
        if (bare != 255)
        {
            Select(window, bare);
            Assert.Null(Workspace(window).InspectorArtwork);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), c => c.Name is "InspectorArt" or "InspectorArtTile");
        }
        window.Close();
    }

    [AvaloniaFact]
    public void The_image_decodes_at_the_size_of_its_area_and_only_again_on_a_large_resize_from_the_cache()
    {
        var root = Folder("root");
        var model = Model("AMP", "Pictured");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(model)!));
        var service = new EffectArtwork(root, new EffectArtworkPreferences(Folder("p.json")));

        var image = ArtworkImage.Create(service, model, new Size(76, 58), 1)!;
        int small = image.DecodedWidth;
        Assert.Contains(small, ArtworkImage.Steps);
        Assert.True(small < 576, $"a 76x58 area does not need {small} px");
        Assert.Equal(small, image.Picture.PixelSize.Width); // the area's size, not the file's
        var held = image.Picture;
        Assert.Equal(1, image.DecodeCount);

        image.Fit(new Size(80, 60), 1); // a small resize: same step, nothing decoded
        image.Fit(new Size(70, 50), 1);
        Assert.Equal(1, image.DecodeCount);
        Assert.Same(held, image.Picture);

        image.Fit(new Size(900, 500), 2); // grown a lot: sharper picture
        Assert.Equal(2, image.DecodeCount);
        Assert.True(image.DecodedWidth > small);
        Assert.NotSame(held, image.Picture);
        int large = image.DecodedWidth;
        image.Fit(new Size(880, 490), 2);
        Assert.Equal(2, image.DecodeCount);
        Assert.Equal(large, image.DecodedWidth);

        image.Fit(new Size(76, 58), 1); // back to small: decoded again, but the cache returns the first bitmap
        Assert.Equal(3, image.DecodeCount);
        Assert.Same(held, image.Picture);
    }

    [AvaloniaFact]
    public void The_image_keeps_its_picture_when_a_later_decode_fails()
    {
        var root = Folder("root");
        var model = Model("AMP", "Pictured");
        var path = Path.Combine(root, EffectArtwork.RelativePath(model)!);
        TestPng.Write(path);
        var service = new EffectArtwork(root, new EffectArtworkPreferences(Folder("p.json")));
        var image = ArtworkImage.Create(service, model, new Size(76, 58))!;
        var before = image.Picture;
        int decoded = image.DecodedWidth;
        File.Delete(path);
        image.Fit(new Size(900, 500), 2);
        Assert.Same(before, image.Picture);
        Assert.Equal(decoded, image.DecodedWidth);
        Assert.Null(ArtworkImage.Create(service, Model("AMP", "Missing"), new Size(76, 58)));
        Assert.Null(ArtworkImage.Create(service, null, new Size(76, 58)));
    }

    [AvaloniaFact]
    public void Choosing_an_own_folder_redraws_the_blocks_with_fresh_pictures()
    {
        var service = Shipped();
        using var scope = new ArtworkScope(service);
        var window = Open();
        var before = Workspace(window).Flow!.Tiles.Where(t => t.Artwork is not null).Select(t => t.Artwork!.Picture).ToList();
        Assert.NotEmpty(before);

        var own = Folder("own");
        Directory.CreateDirectory(own);
        service.SetOwnFolder(own); // an empty own folder still drops the cache and raises Changed
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        var after = Workspace(window).Flow!.Tiles.Where(t => t.Artwork is not null).Select(t => t.Artwork!.Picture).ToList();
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
        var thumb = Assert.IsType<ArtworkImage>(picker.ArtworkOf(first));
        Assert.Equal("PickerArt", thumb.Name);
        Assert.NotNull(thumb.Picture);
        // rows keep their identity (Tag = the model, named by state) and their text
        var row = PickerRows(picker).Single(r => ReferenceEquals(r.Tag, first));
        Assert.Contains(row.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == first.Name);
        Assert.Equal(new Thickness(8, 0, 10, 0), row.Padding); // the row is not changed: the picture is a thumbnail in a column of its own
        Assert.Equal(1, Grid.GetColumn(thumb)); // after the current-model check, before the name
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
        var grid = Assert.IsType<Grid>(row.Child);
        Assert.Empty(row.GetLogicalDescendants().OfType<ArtworkImage>());
        Assert.Equal(4, grid.ColumnDefinitions.Count); // the thumbnail column is still reserved, so names line up
        Assert.Equal(30, row.Height);
    }

    [AvaloniaFact]
    public void The_highlighted_picker_row_keeps_its_thumbnail_undimmed_and_moves_with_the_arrows()
    {
        using var scope = new ArtworkScope(Shipped());
        var models = CatalogRuntime.Current.ForModule(3).Where(m => EffectArtwork.Shared.ResolvePath(m) is not null).ToList();
        var picker = PickerOn(new Border(), 3, models);
        var a = picker.ArtworkOf(models[0])!;
        var b = picker.ArtworkOf(models[1])!;
        Assert.Equal(UiTheme.Surface3, PickerRows(picker).First().Background);
        Assert.Equal(1, a.Opacity);
        Assert.Equal(1, b.Opacity);
        Key(picker.Popup.Child!, Avalonia.Input.Key.Down);
        Assert.Equal(1, a.Opacity);
        Assert.Equal(1, b.Opacity);
        Assert.Equal(models[1], picker.Highlighted);
    }

    [AvaloniaFact]
    public void The_source_mark_of_a_pictured_picker_row_keeps_its_own_colour_because_nothing_is_under_it()
    {
        using var scope = new ArtworkScope(Shipped());
        var models = CatalogRuntime.Current.ForModule(3).Where(m => EffectArtwork.Shared.ResolvePath(m) is not null).ToList();
        var picker = new EffectPicker(new Border(), 3, models, models[0].Code, _ => { }, _ => PickerMark.Catalog);
        var marks = picker.Popup.Child!.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Name == "PickerMark").ToList();
        Assert.NotEmpty(marks);
        Assert.All(marks, t => Assert.Same(UiTheme.Text3, t.Foreground));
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
        var layer = Assert.IsType<ArtworkImage>(view.ArtworkOf(model));
        Assert.Equal("EffectsArt", layer.Name);
        Assert.NotNull(layer.Picture);
        var row = view.GetLogicalDescendants().OfType<Border>().First(b => ReferenceEquals(b.Tag, model));
        var name = row.GetLogicalDescendants().OfType<TextBlock>().First(t => t.Text == model.Name);
        Assert.Equal(UiTheme.Text, name.Foreground);
        view.Select(module, model);
        Assert.Equal(UiTheme.Surface3, row.Background);
        Assert.Equal(UiTheme.Accent, name.Foreground);
        Assert.Equal(1, layer.Opacity); // the thumbnail is never dimmed: it sits beside the name, not under it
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
