using Avalonia.Controls;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Redesign T3 (odd/tasks/ui-redesign.md S3): Dual Chain lanes, mix box and FX loop drawn from the routing.</summary>
[Collection("UiLanguage")]
public sealed class DualChainFlowTests
{
    static (Window Host, SignalFlowView Flow) Show(FlowRouting routing)
    {
        MacText.SetLanguage("es", persist: false);
        var tiles = Enumerable.Range(0, 11).Select(m => (new ChainBlock((byte)m, PresetDocument.Modules[m], false, m != 2), $"P {m}"));
        var flow = new SignalFlowView(tiles, routing);
        var host = new Window { Width = 1800, Height = 700, Content = flow };
        host.Show();
        host.UpdateLayout();
        return (host, flow);
    }

    static readonly byte[] All = Enumerable.Range(0, 11).Select(i => (byte)i).ToArray();
    static FlowRouting Dual(FxLoop? loop = null, byte[]? b = null) =>
        new(All[..7], [7], b ?? [8, 9], [10], Dual: true, Blend: 50, Align: 0, InvertB: false, Loop: loop);

    [AvaloniaFact]
    public void The_serial_preset_routing_is_one_chain_in_order()
    {
        var doc = new EditorWindow([], autoConnect: false).CurrentDocument!;
        var routing = FlowRouting.From(doc);
        Assert.False(routing.Dual);
        Assert.Equal(doc.Chain.ToArray(), routing.In);
        Assert.Empty(routing.A);
        Assert.Empty(routing.B);
        Assert.Empty(routing.Out);
        Assert.Null(routing.Loop);
    }

    [AvaloniaFact]
    public void Dual_chain_puts_lane_A_above_lane_B_below_and_merges_in_the_mix_box()
    {
        var (host, flow) = Show(Dual());
        double Y(byte m) => flow.TileTop(m);
        Assert.True(Y(7) < Y(3), "lane A above the common row");
        Assert.True(Y(8) > Y(3), "lane B below the common row");
        Assert.Equal(Y(3), Y(10), 1);
        Assert.Equal("Cadena doble · 11 bloques", flow.RoutingText);
        Assert.Contains("BLEND 50", flow.MixText);
        Assert.Contains("Las ramas suenan a la vez; BLEND las mezcla", flow.LegendItems);
        Assert.DoesNotContain(flow.LegendItems, item => item.Contains('⌥'));

        var mix = flow.MixPorts;
        // Fork from the last common block into both lanes, merge of each lane into its own port of the mix box (A above, B below), mix box into OUT.
        Assert.Contains(flow.Cables, c => c.From == flow.RightPort(6) && c.To == flow.LeftPort(7));
        Assert.Contains(flow.Cables, c => c.From == flow.RightPort(6) && c.To == flow.LeftPort(8));
        Assert.Single(flow.Cables, c => c.To == mix.A);
        Assert.Single(flow.Cables, c => c.To == mix.B);
        Assert.True(mix.A.Y < mix.B.Y);
        Assert.Contains(flow.Cables, c => c.From == mix.Out && c.To == flow.LeftPort(10));
        host.Close();
    }

    [AvaloniaFact]
    public void An_empty_lane_is_a_straight_bypass_into_the_mix_box()
    {
        var (host, flow) = Show(Dual(b: []));
        // The empty lane keeps its place: a dashed placeholder the signal crosses straight, then the merge into port B.
        var lane = flow.CableRuns[2];
        Assert.Equal(flow.RightPort(6), lane[0].From);
        Assert.Contains(lane, c => c.Through && c.Dashed);
        Assert.Equal(flow.MixPorts.B, lane[^1].To);
        Assert.Contains("Rama vacía · arrastra un bloque aquí", host.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        SignalFlowTests.AssertRunsAreContinuous(flow, "dual with an empty lane");
        host.Close();
    }

    [AvaloniaFact]
    public void The_fx_loop_shows_send_and_return_between_the_right_blocks()
    {
        // SEND after the 5th common block (NR), RETURN before CAB: group 0 positions 5 and 5, series.
        var (host, flow) = Show(Dual(new FxLoop(Parallel: false, SendGroup: 0, SendPos: 5, ReturnGroup: 0, ReturnPos: 5)));
        var send = flow.LoopBadge("SEND");
        var ret = flow.LoopBadge("RETURN");
        Assert.NotNull(send);
        Assert.NotNull(ret);
        Assert.True(send!.Value.X > flow.RightPort(4).X && send.Value.X < flow.LeftPort(5).X, $"SEND at {send}");
        Assert.True(ret!.Value.X >= send.Value.X);
        Assert.Contains("serie", flow.LoopText);
        host.Close();
    }

    [AvaloniaFact]
    public void Dual_cable_segments_meet_end_to_start_fork_and_merge_at_every_zoom()
    {
        var loop = new FxLoop(Parallel: false, SendGroup: 0, SendPos: 5, ReturnGroup: 3, ReturnPos: 0);
        foreach (var routing in new[] { Dual(), Dual(loop), Dual(b: []), new FlowRouting(All[..5], [5, 6, 7], [8], All[9..], true, 30, 2, true, null) })
        {
            var (host, flow) = Show(routing);
            for (int i = 0; i < 20; i++) flow.ZoomOut();
            for (int zoom = 60; zoom <= 150; zoom += 10)
            {
                host.UpdateLayout();
                // Four runs: common start, lane A, lane B, common end.
                Assert.Equal(4, flow.CableRuns.Count);
                SignalFlowTests.AssertRunsAreContinuous(flow, $"dual {zoom} %");
                var (start, a, b, end) = (flow.CableRuns[0], flow.CableRuns[1], flow.CableRuns[2], flow.CableRuns[3]);
                Assert.Equal(start[^1].To, a[0].From);
                Assert.Equal(start[^1].To, b[0].From);
                Assert.Equal(flow.MixPorts.A, a[^1].To);
                Assert.Equal(flow.MixPorts.B, b[^1].To);
                Assert.Equal(flow.MixPorts.Out, end[0].From);
                // The mix box really is where the cables end and start again.
                var box = flow.MixBox;
                Assert.Equal(box.Left, flow.MixPorts.A.X, 0.5);
                Assert.Equal(box.Right, flow.MixPorts.Out.X, 0.5);
                Assert.Equal(box.Top + Math.Round(box.Height * 0.28), flow.MixPorts.A.Y, 0.5);
                Assert.Equal(box.Top + Math.Round(box.Height * 0.72), flow.MixPorts.B.Y, 0.5);
                flow.ZoomIn();
            }
            host.Close();
        }
    }

    [AvaloniaFact]
    public void Dual_chain_uses_the_tighter_lane_measures()
    {
        var (host, flow) = Show(Dual(new FxLoop(Parallel: false, SendGroup: 0, SendPos: 5, ReturnGroup: 0, ReturnPos: 5)));
        host.UpdateLayout();
        var m = flow.Metrics;
        Assert.Equal((104d, 72d, 44d, 13d), (m.TileHeight, m.Thru, m.SummaryHeight, m.Tile.NameSize));
        Assert.Equal(100, m.TileWidth);
        Assert.Equal(new Avalonia.Size(122, 124), flow.MixBox.Size);
        // Lane = label 18 + tile 104 + summary 44 + 4, 12 px apart; the common row sits half way.
        Assert.Equal(18 + 104 + 44 + 4 + 12, flow.TileTop(8) - flow.TileTop(7), 0.5);
        Assert.Equal((flow.TileTop(7) + flow.TileTop(8)) / 2, flow.TileTop(3), 0.5);
        // 36 px before the lanes, 30 px after them (plus the gap of the row).
        var lanes = flow.LaneBox(1);
        Assert.Equal(flow.LaneBox(2).Left, lanes.Left);
        Assert.Equal(36 + m.Gap, lanes.Left - flow.RightPort(6).X, 0.5);
        Assert.Equal(30 + m.Gap, flow.MixBox.Left - lanes.Right, 0.5);
        // SEND and RETURN are pills in the row, on the port line: 40 and 54 wide, 20 tall, cable-coloured border.
        var send = host.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LoopSEND");
        var ret = host.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LoopRETURN");
        Assert.Equal(new Avalonia.Size(40, 20), send.Bounds.Size);
        Assert.Equal(new Avalonia.Size(54, 20), ret.Bounds.Size);
        Assert.Same(UiTheme.Cable, send.BorderBrush);
        Assert.Equal(flow.LeftPort(5).Y, flow.LoopBadge("SEND")!.Value.Y, 0.5);
        // Meters rise 40 px above the jack in dual.
        Assert.Equal(72 - 15 + 40 - 11 - 9 - 4, flow.Meter.Bounds.Height, 0.5);
        var labels = host.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("RAMA A", labels);
        Assert.Contains("RAMA B", labels);
        host.Close();
    }
    [AvaloniaFact]
    public void A_series_loop_leaves_the_row_through_the_external_pedals_box()
    {
        // Artboard 04: SEND and RETURN side by side, the box of the external pedals centred above them, a cable up from SEND
        // and one down to RETURN; in series nothing joins SEND to RETURN on the row.
        var loop = new FxLoop(Parallel: false, SendGroup: 0, SendPos: 5, ReturnGroup: 0, ReturnPos: 5);
        var (host, flow) = Show(Dual(loop));
        var box = host.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "LoopBox");
        var texts = box.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Pedales externos", texts);
        Assert.Contains("loop de efectos · en serie", texts);
        var send = host.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LoopSEND");
        var ret = host.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LoopRETURN");
        var rect = flow.LoopBoxRect!.Value;
        Assert.Equal(rect, new Avalonia.Rect(Canvas.GetLeft(box), Canvas.GetTop(box), box.Bounds.Width, box.Bounds.Height));
        // 26 px over the top of the blocks of the SEND row (it never covers a block), centred on the pills.
        Assert.Equal(flow.TileTop(4) - 26, rect.Bottom, 0.5);
        Assert.All(flow.Tiles, t => Assert.False(rect.Intersects(new Avalonia.Rect(flow.LeftPort(t.Module).X, flow.TileTop(t.Module), t.Bounds.Width, t.Bounds.Height)), $"box over {t.Caption}"));
        double centre = (Canvas.GetLeft(send) + send.Bounds.Width / 2 + Canvas.GetLeft(ret) + ret.Bounds.Width / 2) / 2;
        Assert.True(Math.Abs(centre - rect.Center.X) <= 1, $"box centre {rect.Center.X} vs pills {centre}");
        // Two wires: from the top of SEND into the box, from the box down to the top of RETURN, meeting both exactly.
        Assert.Equal(2, flow.LoopWires.Count);
        var (upFrom, upTo) = flow.LoopWires[0];
        var (downFrom, downTo) = flow.LoopWires[1];
        Assert.Equal(new Avalonia.Point(Canvas.GetLeft(send) + send.Bounds.Width / 2, Canvas.GetTop(send)), upFrom);
        Assert.Equal(new Avalonia.Point(Canvas.GetLeft(ret) + ret.Bounds.Width / 2, Canvas.GetTop(ret)), downTo);
        Assert.Equal(rect.Bottom, upTo.Y, 0.5);
        Assert.Equal(rect.Bottom, downFrom.Y, 0.5);
        // The row link SEND -> RETURN stays in the run (it is still one line in the model) but is not drawn.
        var hidden = Assert.Single(flow.CableRuns[0], c => c.Hidden);
        Assert.Equal(flow.LoopBadge("SEND")!.Value.X + 20, hidden.From.X, 0.5);
        Assert.DoesNotContain(flow.Cables, c => c.Hidden);
        SignalFlowTests.AssertRunsAreContinuous(flow, "series loop");
        host.Close();

        // A serial chain with a loop makes room over its row for the box.
        var (serialHost, serial) = Show(new FlowRouting(All, [], [], [], false, 50, 0, false, loop));
        var serialBox = serial.LoopBoxRect!.Value;
        Assert.True(serialBox.Top >= 0);
        Assert.Equal(serial.TileTop(4) - 26, serialBox.Bottom, 0.5);
        SignalFlowTests.AssertRunsAreContinuous(serial, "serial loop");
        serialHost.Close();
    }

    [AvaloniaFact]
    public void Blocks_inside_a_loop_are_joined_by_the_dotted_direct_path()
    {
        // SEND before block 3, RETURN before block 5: 3 and 4 sit between them, the links among them are the dotted direct path.
        var loop = new FxLoop(Parallel: true, SendGroup: 0, SendPos: 3, ReturnGroup: 0, ReturnPos: 5);
        var (host, flow) = Show(Dual(loop));
        var run = flow.CableRuns[0].Where(c => !c.Through).ToList();
        var sendX = flow.LoopBadge("SEND")!.Value.X + 20;
        var retX = flow.LoopBadge("RETURN")!.Value.X - 27;
        Assert.All(run, c => Assert.Equal(c.From.X >= sendX - 0.5 && c.To.X <= retX + 0.5, c.Dashed));
        Assert.DoesNotContain(run, c => c.Hidden);
        Assert.Contains("loop de efectos · en paralelo", host.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        host.Close();
    }

    [AvaloniaFact]
    public void Lane_labels_show_the_branch_pan_when_it_is_known()
    {
        var (host, flow) = Show(Dual());
        var labels = host.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Inlines is { Count: > 0 } i ? string.Concat(i.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) : t.Text).ToList();
        Assert.Contains("RAMA A", labels);
        Assert.DoesNotContain(labels, l => l?.Contains("pan") == true);
        flow.SetBranchPan(-30, 30);
        host.UpdateLayout();
        labels = host.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Inlines is { Count: > 0 } i ? string.Concat(i.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) : t.Text).ToList();
        Assert.Contains("RAMA A · pan −30", labels);
        Assert.Contains("RAMA B · pan +30", labels);
        var (h2, f2) = Show(Dual() with { Pan = (0, -100) });
        Assert.Contains(h2.GetVisualDescendants().OfType<TextBlock>(), t => t.Inlines is { Count: > 0 } i && string.Concat(i.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) == "RAMA B · pan −100");
        h2.Close();
        host.Close();
    }

    [AvaloniaFact]
    public void Dual_tiles_show_the_block_number_in_the_caption_like_the_serial_chain()
    {
        foreach (double width in new[] { 1100d, 1800d })
        {
            var (host, flow) = Show(Dual());
            host.Width = width;
            host.UpdateLayout();
            foreach (var tile in flow.Tiles)
                Assert.Equal($"{tile.Module + 1:00} {PresetDocument.Modules[tile.Module]}", tile.SlotText);
            host.Close();
        }
    }

    [AvaloniaFact]
    public void The_patch_pan_of_the_preset_is_not_taken_for_the_branch_pan()
    {
        // The branch pan A/B lives on the pedal (MX42 request 1/2), not in the .prst; the only pan in the
        // preset is the patch pan, which must not be shown as the pan of a branch.
        string? path = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null && path is null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "presets/the-1975/13-Dual-Chain-Demo.prst");
            if (File.Exists(candidate)) path = candidate;
        }
        if (path is null) return;
        var doc = new PresetDocument(File.ReadAllBytes(path));
        doc.SetPatchOptions(pan: -30);
        Assert.Equal(-30, doc.Pan);
        var routing = FlowRouting.From(doc);
        Assert.True(routing.Dual);
        Assert.Null(routing.Pan);
        var (host, _) = Show(routing);
        var labels = host.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Inlines is { Count: > 0 } i ? string.Concat(i.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) : t.Text).ToList();
        Assert.Contains("RAMA A", labels);
        Assert.Contains("RAMA B", labels);
        Assert.DoesNotContain(labels, l => l?.Contains("pan") == true);
        host.Close();
    }

    [AvaloniaFact]
    public void At_auto_height_the_flow_reserves_lane_B_and_its_summaries_inside_the_canvas()
    {
        MacText.SetLanguage("es", persist: false);
        foreach (bool compact in new[] { true, false })
        {
            var tiles = Enumerable.Range(0, 11).Select(m => (new ChainBlock((byte)m, PresetDocument.Modules[m], false, m != 2), $"Depth 45\nRate 0.8\nVolume {m}"));
            var flow = new SignalFlowView(tiles, Dual());
            // Auto height: the flow gets all the height it asks for, as the editor's Auto row does.
            var host = new Window { Width = compact ? 1150 : 1800, Height = 900, Content = new StackPanel { Children = { flow } } };
            host.Show();
            host.UpdateLayout();
            while (flow.ZoomPercent > SignalFlowView.MinZoom) { flow.ZoomOut(); host.UpdateLayout(); }
            for (; ; flow.ZoomIn(), host.UpdateLayout())
            {
                // the canvas ends the flow (the legend row under it is a popover now): everything must fit above its bottom edge
                var canvas = flow.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "FlowViewport");
                double legendTop = canvas.TranslatePoint(new Avalonia.Point(0, canvas.Bounds.Height), flow)!.Value.Y;
                var laneB = flow.GetVisualDescendants().OfType<Grid>().Where(g => g.Name == "Lane").OrderBy(g => g.TranslatePoint(default, flow)!.Value.Y).Last();
                double laneBottom = laneB.TranslatePoint(new Avalonia.Point(0, laneB.Bounds.Height), flow)!.Value.Y;
                Assert.True(laneBottom <= legendTop, $"lane B ends at {laneBottom}, the canvas ends at {legendTop} (compact {compact})");
                foreach (byte module in new byte[] { 8, 9 })
                {
                    var summary = flow.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Inlines is { Count: > 0 } i && string.Concat(i.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)).Contains($"Volume\u2002{module}"));
                    // The block has a fixed height (its layout drops what does not fit): the three lines need the padding plus three line heights.
                    int lines = summary.Inlines!.OfType<Avalonia.Controls.Documents.LineBreak>().Count() + 1;
                    double needs = summary.Padding.Top + lines * summary.LineHeight + summary.Padding.Bottom;
                    double textBottom = summary.TranslatePoint(new Avalonia.Point(0, needs), flow)!.Value.Y;
                    Assert.True(needs <= summary.Bounds.Height + 0.5, $"summary of {module} is cut at {flow.ZoomPercent} %: needs {needs}, has {summary.Bounds.Height}");
                    Assert.True(textBottom <= laneBottom, $"summary of {module} ends at {textBottom}, lane B at {laneBottom}");
                    Assert.True(textBottom <= legendTop, $"summary of {module} ends at {textBottom}, the canvas at {legendTop}");
                }
                var viewport = flow.GetVisualDescendants().OfType<ScrollViewer>().First();
                Assert.True(viewport.Extent.Height <= viewport.Viewport.Height + 0.5, $"the stage scrolls at auto height: {viewport.Extent.Height} > {viewport.Viewport.Height}");
                if (flow.ZoomPercent >= 150) break;
            }
            host.Close();
        }
    }

    [AvaloniaFact]
    public void The_mix_box_lines_up_with_the_blocks_tops()
    {
        foreach (var routing in new[] { Dual(), Dual(b: []), new FlowRouting(All[..4], [], [], All[4..], true, 50, 0, false, null) })
        {
            var (host, flow) = Show(routing);
            var mix = host.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "MixBox");
            var tile = flow.Tiles.First(t => t.Module == 0);
            double mixTop = mix.TranslatePoint(new Avalonia.Point(0, 0), flow)!.Value.Y;
            double tileTop = tile.TranslatePoint(new Avalonia.Point(0, 0), flow)!.Value.Y;
            Assert.Equal(tileTop, mixTop, 1);
            host.Close();
        }
    }
}
