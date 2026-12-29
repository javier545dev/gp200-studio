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
            // The run alternates gap cable, through-line of tile i: the through-line is dashed when that block is bypassed,
            // and it spans the whole tile; the gap cables stay solid (artboard #wires .w and .tile.off .thru).
            var through = flow.CableRuns[0][2 * i + 1];
            Assert.True(through.Through);
            Assert.Equal(!on, through.Dashed);
            Assert.Equal(flow.Tiles[i].Width, through.To.X - through.From.X, 3);
            Assert.False(flow.CableRuns[0][2 * i].Dashed);
            Assert.Equal(!on, flow.Tiles[i].ThruMark.IsVisible);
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
        int start = flow.ZoomPercent;
        Assert.Equal(100, start); // 100 % is "the chain fits the width": nothing to fit on open
        flow.ZoomIn();
        Assert.Equal(Math.Min(start + 10, 150), flow.ZoomPercent);
        for (int i = 0; i < 20; i++) flow.ZoomIn();
        Assert.Equal(150, flow.ZoomPercent);
        for (int i = 0; i < 20; i++) flow.ZoomOut();
        Assert.Equal(60, flow.ZoomPercent);

        flow.ZoomToFit();
        window.UpdateLayout();
        Assert.Equal(100, flow.ZoomPercent);
        Assert.True(flow.ContentWidth <= flow.ViewportWidth + 1, $"{flow.ContentWidth} vs {flow.ViewportWidth}");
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
    public void The_chain_fits_the_view_at_100_percent_and_cables_are_straight()
    {
        var (window, flow) = Open();
        Assert.Equal(100, flow.ZoomPercent);
        Assert.True(flow.ContentWidth <= flow.ViewportWidth + 1, $"{flow.ContentWidth} vs {flow.ViewportWidth}");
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
        Assert.Contains("Ajustar", flow.GetVisualDescendants().OfType<Button>().SelectMany(b => b.GetVisualDescendants().OfType<TextBlock>()).Select(t => t.Text));
        Assert.Contains("Cadena doble", texts);
        Assert.Single(flow.GetVisualDescendants().OfType<Control>(), c => c.Name == "DualSwitch");
        Assert.False(flow.DualSwitchOn);
        flow.SetUsbAudio(true);
        Assert.Contains("Niveles E/S: audio USB de la GP-200", Texts(flow));
        window.Close();
    }

    [AvaloniaFact]
    public void Cables_meet_the_tiles_and_jacks_on_the_port_line_and_the_output_jack_has_the_lr_meter()
    {
        var (window, flow) = Open();
        foreach (var tile in flow.Tiles)
            Assert.Equal(tile.ThruLine, flow.LeftPort(tile.Module).Y - flow.TileTop(tile.Module), 0.5);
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

    // ---------- artboard 04 measures (odd/tasks/fable-review-main.md section 5) ----------

    static void AssertMeets(Avalonia.Point a, Avalonia.Point b, string what)
    {
        Assert.True(Math.Abs(a.X - b.X) <= 0.5 && Math.Abs(a.Y - b.Y) <= 0.5, $"{what}: {a} does not meet {b}");
    }

    /// <summary>Every run is one unbroken line; tiles, port stubs, bypass lines and jacks sit exactly on it.</summary>
    internal static void AssertRunsAreContinuous(SignalFlowView flow, string what)
    {
        foreach (var run in flow.CableRuns)
            for (int i = 1; i < run.Count; i++)
                AssertMeets(run[i - 1].To, run[i].From, $"{what}, segment {i}");
        foreach (var tile in flow.Tiles)
        {
            // A test routing can leave blocks out of every group: those are not drawn.
            if (!flow.CableRuns.SelectMany(r => r).Any(c => c.Through && c.From == flow.LeftPortOrDefault(tile.Module))) continue;
            var left = flow.StagePoint(tile, new Avalonia.Point(0, tile.ThruLine));
            var right = flow.StagePoint(tile, new Avalonia.Point(tile.Bounds.Width, tile.ThruLine));
            AssertMeets(left, flow.LeftPort(tile.Module), $"{what}, left edge of {tile.Caption}");
            AssertMeets(right, flow.RightPort(tile.Module), $"{what}, right edge of {tile.Caption}");
            Assert.Contains(flow.CableRuns.SelectMany(r => r), c => !c.Through && Math.Abs(c.To.X - left.X) <= 0.5 && Math.Abs(c.To.Y - left.Y) <= 0.5);
            Assert.Contains(flow.CableRuns.SelectMany(r => r), c => !c.Through && Math.Abs(c.From.X - right.X) <= 0.5 && Math.Abs(c.From.Y - right.Y) <= 0.5);
            // Port stubs: 5 x 8, flush with the edges, centred on the cable.
            var stubs = tile.PortStubs;
            Assert.Equal(tile.BypassChecked, stubs[0].IsVisible);
            Assert.Equal(tile.BypassChecked, stubs[1].IsVisible);
            if (tile.BypassChecked)
            {
                AssertMeets(flow.StagePoint(stubs[0], new Avalonia.Point(0, stubs[0].Bounds.Height / 2)), left, $"{what}, left port of {tile.Caption}");
                AssertMeets(flow.StagePoint(stubs[1], new Avalonia.Point(stubs[1].Bounds.Width, stubs[1].Bounds.Height / 2)), right, $"{what}, right port of {tile.Caption}");
                Assert.Equal(new Avalonia.Size(5, 8), stubs[0].Bounds.Size);
            }
            else
            {
                // The bypass line runs from edge to edge of the tile, on the cable.
                AssertMeets(flow.StagePoint(tile.ThruMark, tile.ThruMark.StartPoint), left, $"{what}, bypass line start of {tile.Caption}");
                AssertMeets(flow.StagePoint(tile.ThruMark, tile.ThruMark.EndPoint), right, $"{what}, bypass line end of {tile.Caption}");
            }
        }
        // The first cable leaves the input plug and the last one enters the output plug, on their centre line.
        var plugIn = flow.JackPlug(output: false);
        var plugOut = flow.JackPlug(output: true);
        AssertMeets(flow.CableRuns[0][0].From, new Avalonia.Point(plugIn.Right, plugIn.Center.Y), $"{what}, input plug");
        AssertMeets(flow.CableRuns[^1][^1].To, new Avalonia.Point(plugOut.Left, plugOut.Center.Y), $"{what}, output plug");
    }

    [AvaloniaFact]
    public void Serial_cable_segments_meet_end_to_start_and_sit_on_the_ports_at_every_zoom()
    {
        var (window, flow) = Open();
        for (int i = 0; i < 20; i++) flow.ZoomOut();
        for (int zoom = 60; zoom <= 150; zoom += 10)
        {
            Assert.Equal(zoom, flow.ZoomPercent);
            window.UpdateLayout();
            // jack -> (gap, tile) x 11 -> gap -> jack: 23 segments in one run.
            Assert.Single(flow.CableRuns);
            Assert.Equal(2 * flow.Tiles.Count + 1, flow.CableRuns[0].Count);
            AssertRunsAreContinuous(flow, $"serial {zoom} %");
            flow.ZoomIn();
        }
        window.Close();
    }

    [AvaloniaFact]
    public void Zoom_recomputes_the_measures_instead_of_scaling_the_stage()
    {
        var (window, flow) = Open();
        Assert.Empty(flow.GetVisualDescendants().OfType<LayoutTransformControl>());
        Assert.All(flow.GetVisualDescendants(), v => Assert.False(v.RenderTransform is Avalonia.Media.ScaleTransform));
        // 100 %: tiles are as wide as the stage allows, up to 112, and 128 tall with the port line at 87.
        var m = flow.Metrics;
        Assert.InRange(m.TileWidth, 60, 112);
        Assert.Equal(128, m.TileHeight);
        Assert.Equal(87, m.Thru);
        Assert.All(flow.Tiles, t => Assert.Equal(new Avalonia.Size(m.TileWidth, 128), t.Bounds.Size));
        double fit = m.TileWidth;
        Assert.True(flow.ContentWidth > flow.ViewportWidth - (flow.Tiles.Count + 1) - 1 || fit == 112, "the chain uses the width");

        for (int i = 0; i < 5; i++) flow.ZoomIn(); // 150 %
        window.UpdateLayout();
        Assert.InRange(flow.Metrics.TileWidth, Math.Floor(fit * 1.5) - 1, Math.Ceiling((fit + 1) * 1.5));
        Assert.Equal(160, flow.Metrics.TileHeight);          // 128 x (1 + .5 x .5)
        Assert.Equal(109, flow.Metrics.Thru);                // round(160 x 87 / 128)
        Assert.True(flow.ContentWidth > flow.ViewportWidth);  // above 100 % the stage scrolls sideways

        for (int i = 0; i < 9; i++) flow.ZoomOut(); // 60 %
        window.UpdateLayout();
        Assert.Equal(Math.Max(60, Math.Floor(fit * 0.6)), flow.Metrics.TileWidth);
        Assert.Equal(87, flow.Metrics.TileHeight);           // round(128 x (1 - .4 x .8))
        Assert.True(flow.Metrics.SummaryHeight >= 5 + 3 * flow.Metrics.SummaryLine); // the summary stays at every zoom (main-fidelity L8)
        Assert.Equal(9, flow.Metrics.SummaryFont);          // max(9, 10.5 x .6)
        window.Close();
    }

    [AvaloniaFact]
    public void Compact_uses_the_small_size_set()
    {
        var (window, flow) = Open();
        flow.Compact = false;
        Assert.Equal((10d, 40d, 15d, 8d), (flow.Metrics.Gap, flow.Metrics.JackWidth, flow.Metrics.Tile.NameSize, flow.Metrics.Tile.SidePad));
        flow.Compact = true;
        Assert.Equal((8d, 32d, 13d, 6d), (flow.Metrics.Gap, flow.Metrics.JackWidth, flow.Metrics.Tile.NameSize, flow.Metrics.Tile.SidePad));
        window.UpdateLayout();
        AssertRunsAreContinuous(flow, "serial compact");
        window.Close();
    }

    [AvaloniaFact]
    public void Both_jacks_carry_a_meter_centred_on_the_plug_and_their_labels_hug_the_outer_edges()
    {
        var (window, flow) = Open();
        var meters = flow.GetVisualDescendants().OfType<LevelMeter>().ToList();
        Assert.Equal(2, meters.Count);
        foreach (bool output in new[] { false, true })
        {
            var plug = flow.JackPlug(output);
            var meter = output ? flow.Meter : flow.InputMeter;
            Assert.Equal(new Avalonia.Size(20, 20), plug.Size);
            Assert.Equal(plug.Center.X, flow.StagePoint(meter, new Avalonia.Point(meter.Bounds.Width / 2, 0)).X, 0.5);
            Assert.Equal(48, meter.Bounds.Height, 0.5); // 72 - reading 11 - "L R" 9 - two gaps of 2
        }
        Assert.Equal(2, Texts(flow).Count(t => t == "LR"));
        Assert.Equal(2, Texts(flow).Count(t => t == "—"));
        window.Close();
    }

    [AvaloniaFact]
    public void The_selected_tile_has_a_ring_and_a_scene_change_shows_the_scene_in_a_badge()
    {
        var (window, flow) = Open();
        var selected = Assert.Single(flow.Tiles, t => t.Selected);
        Assert.All(flow.Tiles, t => Assert.Equal(t.Selected, t.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "TileRing").IsVisible));
        var ring = selected.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "TileRing");
        Assert.Equal(new Avalonia.Size(selected.Bounds.Width + 4, selected.Bounds.Height + 4), ring.Bounds.Size);

        flow.MarkSceneChanges(new HashSet<byte> { 8 }, "A");
        Assert.Equal("A", flow.Tiles.Single(t => t.Module == 8).BadgeText);
        Assert.Equal("", flow.Tiles.Single(t => t.Module == 3).BadgeText);
        flow.MarkSceneChanges(new HashSet<byte>());
        Assert.All(flow.Tiles, t => Assert.Equal("", t.BadgeText));
        window.Close();
    }

    [AvaloniaFact]
    public void Zoom_buttons_are_drawn_fit_is_pressed_at_100_and_the_legend_row_reports_the_zoom()
    {
        var (window, flow) = Open();
        Assert.DoesNotContain("+", Texts(flow));
        Assert.DoesNotContain("−", Texts(flow));
        Assert.True(flow.FitPressed);
        flow.ZoomOut();
        Assert.False(flow.FitPressed);
        Assert.Equal("Zoom de la ruta: 90 %.", flow.Message);
        flow.ZoomOut();
        flow.ZoomOut();
        Assert.Equal("Zoom de la ruta: 70 %.", flow.Message); // blocks keep every detail at every zoom (L8)
        flow.ZoomToFit();
        Assert.Equal("Zoom de la ruta: 100 %, ajustada al ancho.", flow.Message);
        Assert.True(flow.FitPressed);
        window.Close();
    }
    [AvaloniaFact]
    public void The_live_tag_shows_while_connected_and_the_cables_carry_the_live_dots()
    {
        var (window, flow) = Open();
        var tag = flow.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "LiveTag");
        Assert.False(tag.IsVisible);
        Assert.False(flow.LiveDots);
        Assert.Contains("EN VIVO", tag.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        flow.SetLive(true);
        Assert.True(tag.IsVisible);
        Assert.True(flow.LiveDots);
        flow.SetLive(false);
        Assert.False(tag.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_input_meter_says_why_it_stays_empty()
    {
        var (window, flow) = Open();
        Assert.Equal("La GP-200 envía un solo par estéreo por USB: se mide en Salida.", ToolTip.GetTip(flow.InputMeter) as string);
        window.Close();
    }
}
