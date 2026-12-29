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

    static List<string?> Texts(Control root) => root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

    static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public void Each_knob_sits_in_a_card_with_name_value_and_range()
    {
        var window = Open();
        var workspace = window.GetVisualDescendants().OfType<EditorWorkspace>().Single();
        var effect = window.CurrentDocument!.GetEffect(workspace.SelectedModule);
        var algorithm = CatalogRuntime.Current.Find(workspace.SelectedModule, effect.Code)!;
        var knobs = window.GetVisualDescendants().OfType<RotaryKnob>().ToList();
        Assert.NotEmpty(knobs);
        foreach (var knob in knobs)
        {
            Assert.True(knob.Bounds.Width <= 96 && knob.Bounds.Height <= 96, $"{knob.Bounds}");
            var parameter = algorithm.Parameters.Single(p => $"parameter-{p.Slot}" == (string?)knob.Tag);
            var card = knob.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("param-card"));
            var texts = Texts(card);
            Assert.Equal(3, texts.Count); // name, value, range
            Assert.Equal(parameter.Name, texts[0]);
            Assert.False(string.IsNullOrEmpty(texts[1]));
            Assert.Matches(@"^\S+ a \S+$", texts[2]);
            Assert.Equal(UiTheme.Category[workspace.SelectedModule], knob.ArcBrush);
        }
        Assert.Contains("Perillas: arrastra arriba o abajo, o usa las flechas · doble clic: valor inicial · interruptores: clic", Texts(window));
        window.Close();
    }

    [AvaloniaFact]
    public void A_switch_parameter_is_a_toggle_card_with_on_off_text()
    {
        var window = new EditorWindow([], autoConnect: false);
        var catalog = CatalogRuntime.Current;
        var found = Enumerable.Range(0, 11)
            .SelectMany(module => catalog.ForModule(module)
                .SelectMany(algorithm => algorithm.Parameters.Where(parameter => parameter.Kind == "Switch").Select(parameter => (module, algorithm, parameter))))
            .First();
        var document = new PresetDocument(window.CurrentDocument!.ToBytes());
        document.SetAlgorithm(found.module, found.algorithm);
        var calls = new List<float>();
        var workspace = new EditorWorkspace(document, catalog, (byte)found.module, _ => { }, (_, slot, value) => { if (slot == found.parameter.Slot) calls.Add(value); }, (_, _) => { }, (_, _) => { }, (_, _) => { });
        var host = new Window { Content = workspace, Width = 1200, Height = 700 };
        host.Show();

        var card = Assert.IsType<Button>(workspace.ParameterControlForTest(found.parameter.Slot));
        Assert.Contains("param-card", card.Classes);
        bool on = document.GetEffect(found.module).Parameters[found.parameter.Slot] > 0;
        var texts = Texts(card);
        Assert.Contains(found.parameter.Name, texts);
        Assert.Contains(on ? "ON" : "OFF", texts);
        Assert.Contains("interruptor", texts);
        Assert.Empty(card.GetVisualDescendants().OfType<CheckBox>());

        Click(card);
        Assert.Equal([on ? 0f : 1f], calls);
        host.Close();
    }

    [AvaloniaFact]
    public void The_block_header_has_the_category_bar_family_routing_chip_and_power_switch()
    {
        var window = Open();
        var workspace = window.GetVisualDescendants().OfType<EditorWorkspace>().Single();
        byte module = workspace.SelectedModule;
        var bar = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "CategoryBar");
        Assert.Equal(UiTheme.Category[module], bar.Background);
        var texts = Texts(window);
        Assert.Contains($"Bloque {module + 1:00} · {PresetDocument.Modules[module]}", texts);
        int count = CatalogRuntime.Current.ForModule(module).Length;
        Assert.Contains(texts, t => t is not null && t.EndsWith($" · {count} modelos"));
        Assert.Contains("cadena en serie", texts);

        var power = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PowerSwitch");
        Assert.Contains("Encendido", Texts(power));
        bool enabled = window.CurrentDocument!.GetEffect(module).Enabled;
        Click(power);
        Assert.Equal(!enabled, window.CurrentDocument!.GetEffect(module).Enabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Scene_pills_show_on_off_and_what_each_scene_changes_for_the_block()
    {
        var window = Open(Chocolate());
        await window.SceneLookupIdle();
        window.SelectModuleForTest(8); // DLY
        window.UpdateLayout();
        var pills = window.GetVisualDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("ScenePill-") == true).ToList();
        Assert.Equal(["ScenePill-BASE", "ScenePill-A", "ScenePill-B", "ScenePill-C", "ScenePill-D"], pills.Select(p => p.Name));
        var a = Texts(pills[1]);
        Assert.Equal("A", a[0]);
        Assert.Equal("ON", a[1]);
        Assert.Equal("Mix 8", a[2]);
        Assert.Contains("dif", pills[1].Classes);
        Assert.DoesNotContain("dif", pills[3].Classes);
        Assert.Contains("E a H vacías", Texts(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_scene_table_has_scene_chips_and_rows_that_select_their_block()
    {
        var window = Open(Chocolate());
        await window.SceneLookupIdle();
        window.UpdateLayout();
        var heads = window.GetVisualDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("SceneHead-") == true).ToList();
        Assert.Equal(["SceneHead-BASE", "SceneHead-A", "SceneHead-B", "SceneHead-C", "SceneHead-D"], heads.Select(p => p.Name));
        Assert.Contains("on", heads[0].Classes);

        Click(heads[2]);
        window.UpdateLayout(); // the side panel is rebuilt with the new scene lit
        var workspace = window.GetVisualDescendants().OfType<EditorWorkspace>().Single();
        Assert.Contains(workspace.Flow!.Tiles, t => t.SceneChanged);
        Assert.Contains("on", window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SceneHead-B").Classes);

        var row = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SceneRow-DLY · Feedback");
        Click(row);
        Assert.Equal(8, window.GetVisualDescendants().OfType<EditorWorkspace>().Single().SelectedModule);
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
        Assert.Equal(["Cambios por escena", "Enrutamiento · serie"], tabs.Items.Cast<TabItem>().Select(t => t.Header as string));
        window.Close();
    }

    [AvaloniaFact]
    public void The_dual_chain_switch_turns_the_preset_routing_on_and_off()
    {
        var window = Open(Chocolate());
        SignalFlowView Flow() => window.GetVisualDescendants().OfType<SignalFlowView>().Single();
        Assert.False(Flow().DualSwitchOn);
        ((IFlowActions)window).SetDual(true);
        window.UpdateLayout();
        Assert.True(Flow().DualSwitchOn);
        ((IFlowActions)window).SetDual(false);
        window.UpdateLayout();
        Assert.False(Flow().DualSwitchOn);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_BASE_head_of_the_scene_table_is_not_cut()
    {
        var window = Open(Chocolate());
        await window.SceneLookupIdle();
        window.UpdateLayout();
        var head = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SceneHead-BASE");
        Assert.True(head.Bounds.Width >= head.DesiredSize.Width - 0.5, $"BASE head is {head.Bounds.Width} wide but needs {head.DesiredSize.Width}");
        Assert.True(head.Bounds.Width >= 40);
        window.Close();
    }
}
