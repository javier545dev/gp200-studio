using Avalonia;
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
        EditorWorkspace.ResetRememberedFlowHeights();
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

    // ---------- artboard 04, review sections 7 and 8 ----------

    static EditorWorkspace Workspace(Window window) => window.GetVisualDescendants().OfType<EditorWorkspace>().Single();
    static T Named<T>(Visual root, string name) where T : Control => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    static Rect In(Visual control, Visual ancestor) => new(control.TranslatePoint(default, ancestor)!.Value, control.Bounds.Size);
    static List<Control> Cards(Visual root) => root.GetVisualDescendants().OfType<Control>().Where(c => c.Classes.Contains("param-card")).ToList();

    static async Task<(EditorWindow Window, EditorWorkspace Workspace)> OpenDelay(double width = 1440, double height = 900)
    {
        MacText.SetLanguage("es", persist: false);
        EditorWorkspace.ResetRememberedFlowHeights();
        var window = new EditorWindow([Chocolate()], autoConnect: false) { Width = width, Height = height };
        window.Show();
        await window.SceneLookupIdle();
        window.SelectModuleForTest(8); // DLY
        window.UpdateLayout();
        return (window, Workspace(window));
    }

    [AvaloniaFact]
    public async Task The_cards_fill_one_row_with_96_px_knobs_and_the_hint_when_the_inspector_is_tall()
    {
        var (window, workspace) = await OpenDelay();
        var box = Named<Border>(workspace, "InspectorBox");
        var cards = Cards(box);
        Assert.True(cards.Count >= 3, $"{cards.Count} cards");
        var rects = cards.Select(c => In(c, box)).ToList();
        Assert.All(rects, r => Assert.Equal(rects[0].Y, r.Y, 1));           // one row
        Assert.All(rects, r => Assert.Equal(162, r.Height, 1));              // 8 + 96 + 4 + 45 + 7 + border
        Assert.All(rects, r => Assert.Equal(rects[0].Width, r.Width, 1));    // the cards share the width
        Assert.InRange(rects[0].Width, 116, 200);
        for (int i = 1; i < rects.Count; i++) Assert.Equal(8, rects[i].X - rects[i - 1].Right, 1);
        // Compact main area: 12 px inset on both sides, and the row uses all of it until the cards reach 200 px.
        Assert.Equal(12, rects[0].X, 1);
        if (rects[0].Width < 199) Assert.InRange(rects[^1].Right, box.Bounds.Width - 14, box.Bounds.Width - 12);
        Assert.All(box.GetVisualDescendants().OfType<RotaryKnob>(), k => Assert.Equal(new Size(96, 96), k.Bounds.Size));
        Assert.True(Named<TextBlock>(box, "InspectorHint").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_inspector_fits_its_height_with_smaller_knobs_and_then_knob_beside_text_cells()
    {
        var (window, workspace) = await OpenDelay();
        var box = Named<Border>(workspace, "InspectorBox");
        // Middle layout (content height 208-329): column cards, knob = height - 156 clamped to 52..88, no hint.
        workspace.DragSplitter(box.Bounds.Height - 250);
        window.UpdateLayout();
        Assert.Equal(250, box.Bounds.Height, 1);
        Assert.All(box.GetVisualDescendants().OfType<RotaryKnob>(), k => Assert.Equal(new Size(74, 74), k.Bounds.Size));
        Assert.False(Named<TextBlock>(box, "InspectorHint").IsEffectivelyVisible);
        // Shortest (the splitter's 176 px minimum): 62 px cells with a 52 px knob at the left of the text.
        workspace.DragSplitter(5000);
        window.UpdateLayout();
        Assert.Equal(176, box.Bounds.Height, 1);
        var cards = Cards(box);
        Assert.All(cards, c => Assert.Equal(62, c.Bounds.Height, 1));
        Assert.All(cards, c => Assert.True(c.Bounds.Width <= 196.5, $"{c.Bounds.Width}"));
        var knob = box.GetVisualDescendants().OfType<RotaryKnob>().First();
        Assert.Equal(new Size(52, 52), knob.Bounds.Size);
        var name = knob.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("param-card")).GetVisualDescendants().OfType<TextBlock>().First();
        Assert.True(In(name, box).X >= In(knob, box).Right, "the text goes to the right of the knob");
        // Nothing is cut: the scene strip still ends 10 px above the bottom.
        var strip = Named<StackPanel>(box, "SceneStrip");
        Assert.Equal(box.Bounds.Height - 10, In(strip, box).Bottom, 1);
        EditorWorkspace.ResetRememberedFlowHeights();
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_scene_strip_is_one_row_of_pills_pinned_10_px_above_the_bottom()
    {
        var (window, workspace) = await OpenDelay();
        var box = Named<Border>(workspace, "InspectorBox");
        var strip = Named<StackPanel>(box, "SceneStrip");
        Assert.Equal(box.Bounds.Height - 10, In(strip, box).Bottom, 1);
        Assert.Equal(12, In(strip, box).X, 1);
        var pills = box.GetVisualDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("ScenePill-") == true).Select(p => In(p, box)).ToList();
        Assert.All(pills, p => Assert.Equal(32, p.Height, 1));
        Assert.All(pills, p => Assert.Equal(pills[0].Y, p.Y, 1));
        for (int i = 1; i < pills.Count; i++) Assert.Equal(5, pills[i].X - pills[i - 1].Right, 1);
        // The header starts 10 px under the splitter, at the same inset.
        var bar = Named<Border>(box, "CategoryBar");
        Assert.Equal(new Point(12, 10), In(bar, box).Position);
        Assert.DoesNotContain(box.GetVisualDescendants().OfType<ScrollViewer>(), s => s.Extent.Height > s.Viewport.Height + .5);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_wide_main_area_uses_the_roomy_set()
    {
        var (window, workspace) = await OpenDelay(1760, 1000);
        Assert.True(workspace.Bounds.Width >= 1168, $"{workspace.Bounds.Width}");
        var box = Named<Border>(workspace, "InspectorBox");
        Assert.Equal(392, Named<Border>(workspace, "SideBox").Bounds.Width, 1);
        Assert.Equal(16, In(Named<Border>(box, "CategoryBar"), box).X, 1);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_model_select_has_the_artboard_chevron()
    {
        var (window, workspace) = await OpenDelay();
        var chevron = Named<Viewbox>(workspace.ModelSelector!, "ModelChevron");
        Assert.Equal(new Size(10, 6), chevron.Bounds.Size);
        Assert.Equal(workspace.ModelSelector!.Bounds.Width - 10, In(chevron, workspace.ModelSelector!).Right, 1.5);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_knob_changed_by_the_shown_scene_marks_the_scene_value_with_a_tick()
    {
        var (window, workspace) = await OpenDelay();
        Assert.All(workspace.GetVisualDescendants().OfType<RotaryKnob>(), k => Assert.Null(k.MarkValue));
        workspace.PreviewScene("A"); // A sets DLY Mix to 8 (BASE 15)
        window.UpdateLayout();
        var marked = workspace.GetVisualDescendants().OfType<RotaryKnob>().Where(k => k.MarkValue is not null).ToList();
        var mix = Assert.Single(marked);
        Assert.Equal(8, mix.MarkValue);
        Assert.Equal(UiTheme.Accent, mix.ArcBrush);
        Assert.Contains("viendo escena A", Texts(workspace));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_side_panel_is_336_wide_with_the_selected_tab_underlined_edge_to_edge()
    {
        var (window, workspace) = await OpenDelay();
        Assert.Equal(336, Named<Border>(workspace, "SideBox").Bounds.Width, 1);
        var tabs = Named<TabControl>(workspace, "SidePanel");
        var items = tabs.GetVisualDescendants().OfType<TabItem>().ToList();
        Assert.Equal(2, items.Count);
        Assert.Equal(items[0].Bounds.Width, items[1].Bounds.Width, 1);
        Assert.All(items, t => Assert.Equal(32, t.Bounds.Height, 1));
        var line = Named<Border>(items[0], "TabUnderline");
        Assert.True(line.IsEffectivelyVisible);
        Assert.Equal(2, line.Bounds.Height);
        Assert.Equal(items[0].Bounds.Width, line.Bounds.Width, 2.5);
        Assert.Equal(32, In(line, items[0]).Bottom, 1.5);
        Assert.False(Named<Border>(items[1], "TabUnderline").IsEffectivelyVisible);
        Assert.All(items, t => Assert.False(Named<Border>(t, "PART_SelectedPipe").IsVisible));
        tabs.SelectedIndex = 1;
        window.UpdateLayout();
        Assert.True(Named<Border>(items[1], "TabUnderline").IsEffectivelyVisible);
        Assert.False(Named<Border>(items[0], "TabUnderline").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_scene_table_rows_follow_the_panel_height()
    {
        var (window, workspace) = await OpenDelay();
        var side = Named<Border>(workspace, "SideBox");
        Button Head() => Named<Button>(side, "SceneHead-A");
        Button Row() => Named<Button>(side, "SceneRow-DLY · Mix");
        Assert.Contains("Bloque", Texts(side));
        Assert.DoesNotContain("Bloque · parámetro", Texts(side));
        // Room to spare: 33 px rows, 27 px chips, 34 px scene columns (compact), and the footnote.
        Assert.Equal(27, Head().Bounds.Height, .5);
        Assert.Equal(32, Row().Bounds.Height, .5);
        Assert.Equal(34, In(Named<Button>(side, "SceneHead-B"), side).X - In(Head(), side).X, .5);
        Assert.True(Named<TextBlock>(side, "SceneFootnote").IsEffectivelyVisible);
        // Shortest panel (176 px): (176 - 18 - 58) / 8 rows = 12.5, never under 24; no footnote under 372 px.
        workspace.DragSplitter(5000);
        window.UpdateLayout();
        Assert.Equal(176, side.Bounds.Height, 1);
        Assert.Equal(18, Head().Bounds.Height, .5);
        Assert.Equal(23, Row().Bounds.Height, .5);
        Assert.False(Named<TextBlock>(side, "SceneFootnote").IsEffectivelyVisible);
        EditorWorkspace.ResetRememberedFlowHeights();
        window.Close();
    }
}
