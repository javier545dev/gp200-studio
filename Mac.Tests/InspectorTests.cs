using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Redesign T5 (odd/tasks/ui-redesign.md S7, S4): compact inspector, scenes from the song spec, side tabs.</summary>
[Collection("UiLanguage")]
public sealed class InspectorTests
{
    static string Chocolate()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "presets", "the-1975", "01-Chocolate.prst");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("presets/the-1975/01-Chocolate.prst");
    }

    static EditorWindow Open(params string[] paths)
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow(paths, autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    [AvaloniaFact]
    public void The_model_selector_lists_the_block_models_and_changes_the_effect()
    {
        var window = Open();
        var workspace = window.GetVisualDescendants().OfType<EditorWorkspace>().Single();
        var models = workspace.ModelSelector!;
        int module = workspace.SelectedModule;
        var choices = models.ItemsSource!.Cast<AlgorithmInfo>().ToList();
        Assert.Equal(CatalogRuntime.Current.ForModule(module).Select(a => a.Code), choices.Select(a => a.Code));
        var other = choices.First(a => a.Code != window.CurrentDocument!.GetEffect(module).Code);

        models.SelectedItem = other;

        Assert.Equal(other.Code, window.CurrentDocument!.GetEffect(module).Code);
        window.Close();
    }

    [AvaloniaFact]
    public void Knobs_are_compact()
    {
        var window = Open();
        var knob = window.GetVisualDescendants().OfType<RotaryKnob>().First();
        Assert.True(knob.Bounds.Width <= 60 && knob.Bounds.Height <= 60, $"{knob.Bounds}");
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_preset_from_our_songs_shows_its_scenes_and_what_each_changes()
    {
        var window = Open(Chocolate());
        await window.SceneLookupIdle(); // the song JSON is looked up off the UI thread
        window.UpdateLayout();
        var workspace = window.GetVisualDescendants().OfType<EditorWorkspace>().Single();
        var scenes = workspace.Scenes!;
        Assert.Equal(["A", "B", "C", "D"], scenes.Scenes.Select(s => s.Id));
        Assert.StartsWith("Dry rhythm", scenes.Scenes[0].Label);
        var row = workspace.SceneTable.Single(r => r.Label == "DLY · Mix");
        Assert.Equal("15", row.Base);
        Assert.Equal("8", row.Values["A"]);
        Assert.Equal("25", row.Values["B"]);

        workspace.PreviewScene("A");
        var marked = workspace.Flow!.Tiles.Where(t => t.SceneChanged).Select(t => t.Module).OrderBy(m => m).ToArray();
        Assert.Equal(new byte[] { 7, 8 }, marked);
        workspace.PreviewScene(null);
        Assert.DoesNotContain(workspace.Flow!.Tiles, t => t.SceneChanged);
        window.Close();
    }

    [AvaloniaFact]
    public void A_preset_without_scene_data_explains_it()
    {
        var window = Open();
        var workspace = window.GetVisualDescendants().OfType<EditorWorkspace>().Single();
        Assert.Null(workspace.Scenes);
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Este preset no tiene escenas guardadas en el editor.", texts);
        window.Close();
    }

    [AvaloniaFact]
    public void The_side_panel_has_scene_and_routing_tabs()
    {
        var window = Open();
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(t => t.Name == "SidePanel");
        Assert.Equal(["Cambios por escena", "Enrutamiento"], tabs.Items.Cast<TabItem>().Select(t => t.Header as string));
        window.Close();
    }
}
