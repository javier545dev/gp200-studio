using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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

        var mix = flow.MixPort;
        // Fork from the last common block into both lanes, merge of both lanes into the mix box, mix box into OUT.
        Assert.Contains(flow.Cables, c => c.From == flow.RightPort(6) && c.To == flow.LeftPort(7));
        Assert.Contains(flow.Cables, c => c.From == flow.RightPort(6) && c.To == flow.LeftPort(8));
        Assert.Equal(2, flow.Cables.Count(c => c.To == mix.In));
        Assert.Contains(flow.Cables, c => c.From == mix.Out && c.To == flow.LeftPort(10));
        host.Close();
    }

    [AvaloniaFact]
    public void An_empty_lane_is_a_straight_bypass_into_the_mix_box()
    {
        var (host, flow) = Show(Dual(b: []));
        Assert.Contains(flow.Cables, c => c.From == flow.RightPort(6) && c.To == flow.MixPort.In);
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
}
