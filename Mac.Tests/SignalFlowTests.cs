using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Redesign T2 (odd/tasks/ui-redesign.md S2, S4, S5): the signal flow from ENTRADA to SALIDA.</summary>
[Collection("UiLanguage")]
public sealed class SignalFlowTests
{
    static (EditorWindow Window, SignalFlowView Flow) Open()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return (window, window.GetVisualDescendants().OfType<SignalFlowView>().Single());
    }

    [AvaloniaFact]
    public void The_flow_runs_from_input_through_every_block_to_output_in_chain_order()
    {
        var (window, flow) = Open();
        var doc = window.CurrentDocument!;
        Assert.Equal(doc.Chain.ToArray(), flow.Tiles.Select(t => t.Module).ToArray());
        Assert.Equal(["Entrada", "Salida"], flow.JackLabels);
        // ENTRADA -> 11 blocks -> SALIDA = 12 cables, each from one element's right edge to the next one's left edge.
        Assert.Equal(12, flow.Cables.Count);
        Assert.All(flow.Cables, c => Assert.True(c.To.X > c.From.X, $"{c.From} -> {c.To}"));
        window.Close();
    }

    [AvaloniaFact]
    public void A_bypassed_block_is_drawn_as_off_and_the_cable_through_it_is_dashed()
    {
        var (window, flow) = Open();
        var doc = window.CurrentDocument!;
        for (int i = 0; i < flow.Tiles.Count; i++)
        {
            bool on = doc.GetEffect(flow.Tiles[i].Module).Enabled;
            Assert.Equal(on, flow.Tiles[i].BypassChecked);
            // Cable i enters tile i; it is dashed when that block is bypassed.
            Assert.Equal(!on, flow.Cables[i].Dashed);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void Each_block_shows_a_short_parameter_summary_under_it()
    {
        var (window, flow) = Open();
        var doc = window.CurrentDocument!;
        var amp = flow.Tiles.Single(t => t.Module == 3);
        var catalog = CatalogRuntime.Current;
        var first = catalog.Find(3, doc.GetEffect(3).Code)!.Parameters.First();
        Assert.Contains(first.Name, flow.SummaryFor(3));
        window.Close();
    }

    [AvaloniaFact]
    public void Zoom_steps_between_60_and_150_percent_and_fit_puts_the_whole_chain_in_view()
    {
        var (window, flow) = Open();
        int start = flow.ZoomPercent; // fitted on open when the chain is wider than the view
        flow.ZoomIn();
        Assert.Equal(Math.Min(start + 10, 150), flow.ZoomPercent);
        for (int i = 0; i < 20; i++) flow.ZoomIn();
        Assert.Equal(150, flow.ZoomPercent);
        for (int i = 0; i < 20; i++) flow.ZoomOut();
        Assert.Equal(60, flow.ZoomPercent);

        flow.ZoomToFit();
        window.UpdateLayout();
        Assert.InRange(flow.ZoomPercent, 60, 150);
        Assert.True(flow.ContentWidth * flow.ZoomPercent / 100 <= flow.ViewportWidth + 1, $"{flow.ContentWidth} x {flow.ZoomPercent}% vs {flow.ViewportWidth}");
        window.Close();
    }

    [AvaloniaFact]
    public void Blocks_changed_by_the_selected_scene_are_marked()
    {
        var (window, flow) = Open();
        flow.MarkSceneChanges(new HashSet<byte> { 2, 8 });
        Assert.Equal(new byte[] { 2, 8 }, flow.Tiles.Where(t => t.SceneChanged).Select(t => t.Module).OrderBy(m => m).ToArray());
        flow.MarkSceneChanges(new HashSet<byte>());
        Assert.DoesNotContain(flow.Tiles, t => t.SceneChanged);
        window.Close();
    }

    [AvaloniaFact]
    public void A_chain_wider_than_the_view_is_fitted_on_open_and_cables_are_straight()
    {
        var (window, flow) = Open();
        Assert.True(flow.ContentWidth * flow.ZoomPercent / 100 <= flow.ViewportWidth + 1, $"{flow.ContentWidth} x {flow.ZoomPercent}% vs {flow.ViewportWidth}");
        Assert.All(flow.Cables, c => Assert.Equal(c.From.Y, c.To.Y, 1));
        window.Close();
    }

    [AvaloniaFact]
    public void Cmd_plus_minus_and_zero_zoom_the_flow()
    {
        var (window, flow) = Open();
        int start = flow.ZoomPercent;
        Assert.True(flow.HandleZoomKey(Avalonia.Input.Key.OemPlus, Avalonia.Input.KeyModifiers.Meta));
        Assert.Equal(Math.Min(start + 10, 150), flow.ZoomPercent);
        Assert.True(flow.HandleZoomKey(Avalonia.Input.Key.OemMinus, Avalonia.Input.KeyModifiers.Meta));
        Assert.True(flow.HandleZoomKey(Avalonia.Input.Key.D0, Avalonia.Input.KeyModifiers.Meta));
        Assert.Equal(100, flow.ZoomPercent);
        Assert.False(flow.HandleZoomKey(Avalonia.Input.Key.OemPlus, Avalonia.Input.KeyModifiers.None));
        window.Close();
    }

    [AvaloniaFact]
    public void A_scene_recalled_from_the_scene_bar_is_shown_on_the_flow()
    {
        Assert.Equal("A", EditorWindow.SceneIdForStatus(EditorWindow.SceneStatus(0)));
        Assert.Equal("E", EditorWindow.SceneIdForStatus(EditorWindow.SceneStatus(4)));
        Assert.Null(EditorWindow.SceneIdForStatus(EditorWindow.SceneStatus(255))); // BASE
        Assert.Null(EditorWindow.SceneIdForStatus(4));                            // scenes off
    }

    static List<string?> Texts(Avalonia.Visual root) => root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

    [AvaloniaFact]
    public void Tiles_show_a_coloured_led_and_on_off_text_instead_of_a_check_box()
    {
        var (window, flow) = Open();
        var doc = window.CurrentDocument!;
        foreach (var tile in flow.Tiles)
        {
            bool on = doc.GetEffect(tile.Module).Enabled;
            Assert.Empty(tile.GetVisualDescendants().OfType<CheckBox>());
            Assert.Single(tile.GetVisualDescendants().OfType<Border>(), b => b.Name == "TileLed");
            Assert.Equal(on ? "ON" : "OFF", tile.StateText);
            Assert.Contains($"{tile.Module + 1:00} {PresetDocument.Modules[tile.Module]}", tile.Caption);
        }
        var first = flow.Tiles[0];
        bool before = first.BypassChecked;
        bool? raised = null;
        first.BypassChanged += enabled => raised = enabled;
        first.ToggleBypass();
        Assert.Equal(!before, first.BypassChecked);
        Assert.Equal(!before, raised);
        Assert.Equal(!before ? "ON" : "OFF", first.StateText);
        window.Close();
    }

    [AvaloniaFact]
    public void The_flow_header_shows_the_mode_the_io_levels_the_zoom_and_the_dual_chain_switch()
    {
        var (window, flow) = Open();
        var texts = Texts(flow);
        Assert.Contains("RUTA DE LA SEÑAL", texts);
        Assert.Contains("Cadena en serie · 11 bloques", texts);
        Assert.Contains("Niveles E/S: sin audio USB", texts);
        Assert.Contains($"{flow.ZoomPercent} %", texts);
        Assert.Contains("Ajustar", flow.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string));
        Assert.Contains("Cadena doble", texts);
        Assert.Single(flow.GetVisualDescendants().OfType<Control>(), c => c.Name == "DualSwitch");
        Assert.False(flow.DualSwitchOn);
        flow.SetUsbAudio(true);
        Assert.Contains("Niveles E/S: audio USB", Texts(flow));
        window.Close();
    }

    [AvaloniaFact]
    public void Cables_meet_the_tiles_and_jacks_on_the_port_line_and_the_output_jack_has_the_lr_meter()
    {
        var (window, flow) = Open();
        foreach (var tile in flow.Tiles)
            Assert.Equal(ChainBlock.ThruY, flow.LeftPort(tile.Module).Y - flow.TileTop(tile.Module), 1);
        var texts = Texts(flow);
        Assert.Contains("LR", texts);
        Assert.Contains("—", texts);
        window.Close();
    }

    [AvaloniaFact]
    public void The_legend_under_the_flow_explains_how_to_read_it()
    {
        var (window, flow) = Open();
        Assert.Equal(
            ["De izquierda a derecha: el orden en que suena", "Punteado: apagado, la señal pasa igual", "Ámbar: lo cambia la escena (antes→ahora)", "Arrastra para reordenar · con teclado, ⌥ y flechas"],
            flow.LegendItems);
        Assert.All(flow.LegendItems, item => Assert.Contains(item, Texts(flow)));
        window.Close();
    }
}

