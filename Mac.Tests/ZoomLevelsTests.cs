using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/main-fidelity.md L8: the flow stays readable at every zoom from 60 % to 150 %, serial and dual.</summary>
[Collection("UiLanguage")]
public sealed class ZoomLevelsTests
{
    static readonly byte[] All = Enumerable.Range(0, 11).Select(i => (byte)i).ToArray();
    static readonly int[] Zooms = [60, 80, 100, 150];
    const string LongName = "Guitar EQ 1 with a very long model name";

    static FlowRouting Serial => new(All, [], [], [], false, 50, 0, false, null);
    static FlowRouting DualWithBlocks => new(All[..7], [7], [8, 9], [10], true, 50, 0, false, null);
    static FlowRouting DualEmptyLanes => new(All[..4], [], [], All[4..], true, 50, 0, false, null);

    static (Window Host, SignalFlowView Flow) Show(FlowRouting routing, bool compact = false)
    {
        MacText.SetLanguage("es", persist: false);
        var tiles = Enumerable.Range(0, 11).Select(m => (new ChainBlock((byte)m, m == 8 ? LongName : PresetDocument.Modules[m], false, m != 2), $"Gain {m}\nLevel {m}"));
        var flow = new SignalFlowView(tiles, routing);
        var host = new Window { Width = 1800, Height = 900, Content = flow };
        host.Show();
        flow.Compact = compact;
        host.UpdateLayout();
        return (host, flow);
    }

    static void ZoomTo(Window host, SignalFlowView flow, int zoom)
    {
        for (int i = 0; i < 20; i++) flow.ZoomOut();
        while (flow.ZoomPercent < zoom) flow.ZoomIn();
        Assert.Equal(zoom, flow.ZoomPercent);
        host.UpdateLayout();
    }

    static IEnumerable<(string What, FlowRouting Routing, bool Compact)> Layouts()
    {
        foreach (bool compact in new[] { false, true })
        {
            yield return ($"serial{(compact ? " compact" : "")}", Serial, compact);
            yield return ($"dual{(compact ? " compact" : "")}", DualWithBlocks, compact);
            yield return ($"dual empty lanes{(compact ? " compact" : "")}", DualEmptyLanes, compact);
        }
    }

    static Rect InStage(SignalFlowView flow, Visual visual) => new(flow.StagePoint(visual, default), visual.Bounds.Size);

    [AvaloniaFact]
    public void Block_numbers_are_shown_at_every_zoom()
    {
        foreach (var (what, routing, compact) in Layouts())
        {
            var (host, flow) = Show(routing, compact);
            foreach (int zoom in Zooms)
            {
                ZoomTo(host, flow, zoom);
                foreach (var tile in flow.Tiles)
                    Assert.True($"{tile.Module + 1:00} {PresetDocument.Modules[tile.Module]}" == tile.SlotText, $"{what} {zoom} %: {tile.SlotText}");
            }
            host.Close();
        }
    }

    [AvaloniaFact]
    public void Value_summaries_are_shown_at_every_zoom_with_a_scaled_font_of_at_least_9_px()
    {
        foreach (var (what, routing, compact) in Layouts())
        {
            var (host, flow) = Show(routing, compact);
            double previous = 0;
            foreach (int zoom in Zooms)
            {
                ZoomTo(host, flow, zoom);
                Assert.True(flow.Metrics.SummaryHeight > 0, $"{what} {zoom} %: no room for the summary");
                foreach (var tile in flow.Tiles.Where(t => flow.LeftPortOrDefault(t.Module) is not null))
                {
                    var summary = flow.SummaryBlockFor(tile.Module);
                    Assert.True(summary.IsEffectivelyVisible, $"{what} {zoom} %: summary of {tile.Caption} hidden");
                    Assert.True(summary.Bounds.Height > 0, $"{what} {zoom} %: summary of {tile.Caption} has no height");
                    Assert.True(summary.FontSize >= 9, $"{what} {zoom} %: summary font {summary.FontSize}");
                    // Two summary lines plus the 5 px pad fit in the room given to them.
                    Assert.True(5 + 2 * summary.LineHeight <= flow.Metrics.SummaryHeight, $"{what} {zoom} %: summary lines cut");
                }
                double font = flow.SummaryBlockFor(0).FontSize;
                Assert.True(font >= previous, $"{what}: summary font shrinks from {previous} to {font} at {zoom} %");
                previous = font;
            }
            Assert.True(flow.SummaryBlockFor(0).FontSize > 9, $"{what}: the summary font does not scale with the zoom");
            host.Close();
        }
    }

    [AvaloniaFact]
    public void Tile_names_stay_on_one_line_with_an_ellipsis_and_the_full_name_in_the_tooltip()
    {
        foreach (var (what, routing, compact) in Layouts())
        {
            var (host, flow) = Show(routing, compact);
            foreach (int zoom in Zooms)
            {
                ZoomTo(host, flow, zoom);
                foreach (var tile in flow.Tiles.Where(t => flow.LeftPortOrDefault(t.Module) is not null))
                {
                    var name = tile.NameBlock;
                    Assert.Equal(Avalonia.Media.TextWrapping.NoWrap, name.TextWrapping);
                    Assert.Equal(Avalonia.Media.TextTrimming.CharacterEllipsis, name.TextTrimming);
                    Assert.True(name.Bounds.Height <= name.LineHeight + 0.5, $"{what} {zoom} %: {tile.Caption} name is {name.Bounds.Height} px tall");
                    Assert.True(name.Bounds.Width <= tile.Bounds.Width, $"{what} {zoom} %: {tile.Caption} name overflows");
                }
                var longTile = flow.Tiles.Single(t => t.Module == 8);
                Assert.Equal(LongName, ToolTip.GetTip(longTile));
            }
            host.Close();
        }
    }

    [AvaloniaFact]
    public void An_empty_lane_is_a_readable_box_the_dashed_cable_stops_at()
    {
        MacText.SetLanguage("en", persist: false);
        Assert.Equal("Empty branch · drag a block here", MacText.T("Rama vacía · arrastra un bloque aquí"));
        foreach (bool compact in new[] { false, true })
        {
            var (host, flow) = Show(DualEmptyLanes, compact);
            foreach (int zoom in Zooms)
            {
                ZoomTo(host, flow, zoom);
                var zones = host.GetVisualDescendants().OfType<Control>().Where(c => c.Name == "EmptyLane").ToList();
                Assert.Equal(2, zones.Count);
                foreach (var zone in zones)
                {
                    string what = $"{(compact ? "compact " : "")}{zoom} %";
                    var box = InStage(flow, zone);
                    Assert.True(box.Height >= flow.Metrics.TileHeight, $"{what}: empty lane {box.Height} tall");
                    var text = zone.GetVisualDescendants().OfType<TextBlock>().Single();
                    Assert.Equal("Rama vacía · arrastra un bloque aquí", text.Text);
                    Assert.Equal(Avalonia.Media.TextWrapping.Wrap, text.TextWrapping);
                    var textBox = InStage(flow, text);
                    Assert.True(box.Contains(textBox), $"{what}: text {textBox} leaves the box {box}");
                    Assert.True(text.DesiredSize.Height <= text.Bounds.Height + 0.5, $"{what}: text cut");
                    // No line inside the box: the cable ends at its left edge and starts again at its right edge.
                    Assert.Empty(zone.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Line>());
                    double port = box.Y + flow.Metrics.Thru;
                    Assert.Contains(flow.Cables, c => Math.Abs(c.To.X - box.Left) <= 0.5 && Math.Abs(c.To.Y - port) <= 0.5);
                    Assert.Contains(flow.Cables, c => Math.Abs(c.From.X - box.Right) <= 0.5 && Math.Abs(c.From.Y - port) <= 0.5);
                    foreach (var cable in flow.Cables)
                    {
                        double lo = Math.Min(cable.From.X, cable.To.X), hi = Math.Max(cable.From.X, cable.To.X);
                        bool inRows = Math.Max(cable.From.Y, cable.To.Y) >= box.Top && Math.Min(cable.From.Y, cable.To.Y) <= box.Bottom;
                        Assert.False(inRows && hi > box.Left + 0.5 && lo < box.Right - 0.5, $"{what}: cable {cable.From}→{cable.To} crosses the empty lane {box}");
                        Assert.False(cable.Through, "an element's own line is not drawn as a cable");
                    }
                }
            }
            host.Close();
        }
    }

    [AvaloniaFact]
    public void The_mix_box_keeps_its_caption_at_every_zoom()
    {
        foreach (var routing in new[] { DualWithBlocks, DualEmptyLanes })
            foreach (bool compact in new[] { false, true })
            {
                var (host, flow) = Show(routing, compact);
                foreach (int zoom in Zooms)
                {
                    ZoomTo(host, flow, zoom);
                    var mix = host.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "MixBox");
                    var caption = mix.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault(t => t.Text == "MEZCLA A/B");
                    Assert.True(caption is { IsEffectivelyVisible: true }, $"{(compact ? "compact " : "")}{zoom} %: no MEZCLA A/B");
                    var box = InStage(flow, mix);
                    var text = InStage(flow, caption!);
                    Assert.True(caption!.Bounds.Height > 0 && text.Top >= box.Top && text.Bottom <= box.Bottom, $"{zoom} %: caption {text} outside the mix box {box}");
                    // The simplified and compact boxes are sized from the measured caption; the roomy one keeps the artboard's 122
                    // (the real system font fits there, the headless test font is wider).
                    if (zoom < FlowMetrics.LowZoom || compact)
                        Assert.True(box.Contains(text), $"{(compact ? "compact " : "")}{zoom} %: caption {text} ({caption!.DesiredSize}) leaves the mix box {box}");
                }
                host.Close();
            }
    }

    [AvaloniaFact]
    public void Cables_stay_continuous_at_60_80_100_and_150_percent()
    {
        foreach (var (what, routing, compact) in Layouts())
        {
            var (host, flow) = Show(routing, compact);
            foreach (int zoom in Zooms)
            {
                ZoomTo(host, flow, zoom);
                Assert.Equal(routing.Dual ? 4 : 1, flow.CableRuns.Count);
                SignalFlowTests.AssertRunsAreContinuous(flow, $"{what} {zoom} %");
            }
            host.Close();
        }
    }
}
