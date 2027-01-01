using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/studio-effect-artwork.md S6: the picture has an area of its own (chain card between the labels and the ON/OFF row, a thumbnail at the left of picker / Efectos rows); it never sits under text and nothing dims it.
/// </summary>
[Collection("UiLanguage")]
public sealed class EffectArtworkLayoutTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string temp = Path.Combine(Path.GetTempPath(), $"gp200-artwork-layout-{Guid.NewGuid():N}");

    readonly string language = SetSpanish();

    static string SetSpanish()
    {
        MacText.SetLanguage("es", persist: false);
        return "es";
    }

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

    static EditorWindow Open()
    {
        EditorWorkspace.ResetRememberedFlowHeights();
        var window = new EditorWindow([Chocolate()], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static EditorWorkspace Workspace(Window window) => window.GetVisualDescendants().OfType<EditorWorkspace>().Single();

    static Rect RectIn(Visual root, Control control) => new(control.TranslatePoint(default, root) ?? default, control.Bounds.Size);

    static AlgorithmInfo Model(string module, string name) => new(module, 1, name, [], null);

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

    // ── chain block cards ─────────────────────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void The_picture_of_a_block_card_has_its_own_area_between_the_labels_and_the_on_off_row()
    {
        var root = Folder("root");
        var model = Model("AMP", "Pictured");
        TestPng.Write(Path.Combine(root, EffectArtwork.RelativePath(model)!));
        using var scope = new ArtworkScope(new EffectArtwork(root, new EffectArtworkPreferences(Folder("p.json"))));
        var block = new ChainBlock(3, "Pictured", false, true, model);
        var window = new Window { Width = 300, Height = 300, Content = block };
        window.Show();
        window.UpdateLayout();

        var art = Assert.IsAssignableFrom<Control>(block.Artwork);
        var area = RectIn(window, art);
        var card = RectIn(window, block);
        var labels = RectIn(window, block.NameBlock);
        var state = RectIn(window, block.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "TileState"));
        Assert.True(area.Width >= 40 && area.Height >= 30, $"image area {area}");
        Assert.True(card.Contains(area), $"{area} is not inside the card {card}");
        Assert.True(area.Top >= labels.Bottom - 0.5, $"image area {area} overlaps the model name {labels}");
        Assert.True(area.Bottom <= state.Top + 0.5, $"image area {area} overlaps the ON/OFF row {state}");
        // no caption, name or state text is drawn over the picture: every text of the card is outside the image area
        foreach (var text in block.GetVisualDescendants().OfType<TextBlock>())
            Assert.False(area.Intersects(RectIn(window, text)), $"text '{text.Text}' {RectIn(window, text)} is over the picture {area}");
        window.Close();
    }

    // ── picker / Efectos rows ─────────────────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void A_picker_row_shows_a_thumbnail_at_its_left_that_does_not_touch_the_name()
    {
        using var scope = new ArtworkScope(Shipped());
        var models = CatalogRuntime.Current.ForModule(3).Where(m => EffectArtwork.Shared.ResolvePath(m) is not null).ToList();
        var anchor = new Border { Width = 40, Height = 20 };
        var picker = new EffectPicker(anchor, 3, models, models[0].Code, _ => { });
        var host = new Window { Width = 800, Height = 700, Content = new Grid { Children = { anchor, picker.Popup } } };
        host.Show();
        picker.Open();
        host.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        (picker.Popup.Child as Control)!.UpdateLayout();

        var model = models[1];
        var thumb = Assert.IsAssignableFrom<Control>(picker.ArtworkOf(model));
        var row = picker.Popup.Child!.GetLogicalDescendants().OfType<Border>().First(b => ReferenceEquals(b.Tag, model));
        var name = row.GetLogicalDescendants().OfType<TextBlock>().First(t => t.Text == model.Name);
        var rowRect = RectIn(host, row);
        var thumbRect = RectIn(host, thumb);
        var nameRect = RectIn(host, name);
        Assert.True(thumbRect.Width >= 24 && thumbRect.Height >= 16, $"thumbnail {thumbRect}");
        Assert.True(rowRect.Contains(thumbRect), $"{thumbRect} is not inside the row {rowRect}");
        Assert.True(thumbRect.Right <= nameRect.Left + 0.5, $"thumbnail {thumbRect} is not left of the name {nameRect}");
        Assert.Equal(new Thickness(8, 0, 10, 0), row.Padding); // the row itself is unchanged: the picture is not its background any more
        picker.Close();
        host.Close();
    }
}
