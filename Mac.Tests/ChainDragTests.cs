using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Redesign T4 (odd/tasks/ui-redesign.md S6): drag and drop and keyboard moves change the chain.</summary>
[Collection("UiLanguage")]
public sealed class ChainDragTests
{
    sealed class Recorder : IFlowActions
    {
        public List<string> Calls { get; } = [];
        public string? LastMessage { get; private set; }
        public void Move(byte module, int destination) => Calls.Add($"move {module}->{destination}");
        public void MoveToGroup(byte module, int group, int rank) => Calls.Add($"group {module}->{group}:{rank}");
        public void MoveEndpoint(bool send, int group, int position) => Calls.Add($"{(send ? "send" : "return")} {group}:{position}");
        public void Announce(string message) => LastMessage = message;
        public string? DualUnavailable { get; set; }
        string? IFlowActions.DualUnavailableReason => DualUnavailable;
        public int DualToggles { get; private set; }
        public void SetDual(bool on) { DualToggles++; Calls.Add($"dual {on}"); }
    }

    static readonly byte[] All = Enumerable.Range(0, 11).Select(i => (byte)i).ToArray();

    static (Window Host, SignalFlowView Flow, Recorder Actions) Show(FlowRouting routing)
    {
        MacText.SetLanguage("es", persist: false);
        var actions = new Recorder();
        var tiles = Enumerable.Range(0, 11).Select(m => (new ChainBlock((byte)m, PresetDocument.Modules[m], false, true), ""));
        var flow = new SignalFlowView(tiles, routing, actions);
        var host = new Window { Width = 1800, Height = 700, Content = flow };
        host.Show();
        host.UpdateLayout();
        return (host, flow, actions);
    }

    static ChainBlock Tile(SignalFlowView flow, byte module) => flow.Tiles.Single(t => t.Module == module);

    [AvaloniaFact]
    public void Dropping_a_block_on_another_in_the_editor_reorders_the_document_chain()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        var flow = window.GetVisualDescendants().OfType<SignalFlowView>().Single();
        var before = window.CurrentDocument!.Chain.ToArray();
        byte dragged = before[8], target = before[2];

        Assert.True(Tile(flow, target).Drop(dragged.ToString()));

        var after = window.CurrentDocument!.Chain.ToArray();
        Assert.Equal(2, Array.IndexOf(after, dragged));
        Assert.Equal(before.Where(m => m != dragged).ToArray(), after.Where(m => m != dragged).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public void In_a_serial_chain_a_drop_moves_the_source_to_the_target_position()
    {
        var (host, flow, actions) = Show(new FlowRouting(All, [], [], [], false, 50, 0, false, null));
        Assert.True(Tile(flow, 3).Drop("9"));   // 9 before 3 -> index 3
        Assert.True(Tile(flow, 6).Drop("1"));   // 1 later than its spot: lands where 6 was after removing 1 -> index 5
        Assert.Equal(["move 9->3", "move 1->5"], actions.Calls);
        host.Close();
    }

    [AvaloniaFact]
    public void In_a_dual_chain_a_drop_on_another_lane_moves_the_block_to_that_lane()
    {
        var (host, flow, actions) = Show(new FlowRouting(All[..7], [7], [8, 9], [10], true, 50, 0, false, null));
        Assert.True(Tile(flow, 7).Drop("9"));          // lane B block onto lane A's first block
        Assert.False(flow.DropOnEmptyLane(2, "7"));    // lane B is not empty: rejected
        Assert.Equal(["group 9->1:0"], actions.Calls);
        host.Close();

        (host, flow, actions) = Show(new FlowRouting(All[..7], [7, 8, 9], [], [10], true, 50, 0, false, null));
        Assert.True(flow.DropOnEmptyLane(2, "8"));
        Assert.Equal(["group 8->2:0"], actions.Calls);
        host.Close();
    }

    [AvaloniaFact]
    public void Send_and_return_can_be_dropped_on_a_block_and_invalid_orders_are_explained()
    {
        var loop = new FxLoop(false, 0, 5, 0, 5);
        var (host, flow, actions) = Show(new FlowRouting(All[..7], [7], [8, 9], [10], true, 50, 0, false, loop));
        Assert.True(Tile(flow, 3).Drop("loop:SEND"));     // SEND before block 3 (position 3), RETURN stays at 5
        Assert.False(Tile(flow, 1).Drop("loop:RETURN"));  // RETURN before SEND in the same group
        Assert.Equal(["send 0:3"], actions.Calls);
        Assert.Equal("RETURN no puede ir antes que SEND en el mismo grupo.", actions.LastMessage);
        host.Close();
    }

    [AvaloniaFact]
    public void Alt_arrows_move_the_focused_block_and_announce_it()
    {
        var (host, flow, actions) = Show(new FlowRouting(All, [], [], [], false, 50, 0, false, null));
        flow.HandleKey(Tile(flow, 4), Key.Right, KeyModifiers.Alt);
        flow.HandleKey(Tile(flow, 4), Key.Left, KeyModifiers.Alt);
        flow.HandleKey(Tile(flow, 4), Key.Up, KeyModifiers.Alt);
        Assert.Equal(["move 4->5", "move 4->3"], actions.Calls);
        Assert.Equal("Activa la cadena doble para mover bloques entre ramas.", actions.LastMessage);
        host.Close();
    }

    [AvaloniaFact]
    public void In_a_dual_chain_alt_arrows_cross_between_groups_and_are_announced()
    {
        var (host, flow, actions) = Show(new FlowRouting(All[..7], [7, 8], [9], [10], true, 50, 0, false, null));
        flow.HandleKey(Tile(flow, 6), Key.Right, KeyModifiers.Alt);  // last of the start -> first of lane A
        flow.HandleKey(Tile(flow, 8), Key.Right, KeyModifiers.Alt);  // last of lane A -> first of the end
        flow.HandleKey(Tile(flow, 9), Key.Right, KeyModifiers.Alt);  // last of lane B -> first of the end
        flow.HandleKey(Tile(flow, 7), Key.Left, KeyModifiers.Alt);   // first of lane A -> last of the start
        flow.HandleKey(Tile(flow, 10), Key.Left, KeyModifiers.Alt);  // first of the end -> last of lane A
        Assert.Equal($"{PresetDocument.Modules[10]} → rama A", actions.LastMessage);
        flow.HandleKey(Tile(flow, 0), Key.Left, KeyModifiers.Alt);   // already first: nothing
        Assert.Equal(["group 6->1:0", "group 8->3:0", "group 9->3:0", "group 7->0:7", "group 10->1:2"], actions.Calls);
        flow.HandleKey(Tile(flow, 3), Key.Right, KeyModifiers.Alt);  // inside a group: announced too
        Assert.Equal($"{PresetDocument.Modules[3]} · posición 5", actions.LastMessage);
        host.Close();
    }

    [AvaloniaFact]
    public void In_a_dual_chain_a_block_can_be_dropped_at_the_end_of_a_group()
    {
        var (host, flow, actions) = Show(new FlowRouting(All[..7], [7, 8], [9], [10], true, 50, 0, false, null));
        Assert.Equal(4, host.GetVisualDescendants().OfType<Border>().Count(b => b.Name == "GroupEnd"));
        Assert.True(flow.DropAtGroupEnd(1, "9"));    // lane B block to the end of lane A
        Assert.True(flow.DropAtGroupEnd(1, "7"));    // inside lane A: to its end
        Assert.True(flow.DropAtGroupEnd(0, "10"));   // end block to the end of the start
        Assert.False(flow.DropAtGroupEnd(1, "loop:SEND"));
        Assert.Equal(["group 9->1:2", "group 7->1:1", "group 10->0:7"], actions.Calls);
        host.Close();
    }

    [AvaloniaFact]
    public void The_dual_chain_switch_asks_the_editor_to_change_the_routing()
    {
        var (host, flow, actions) = Show(new FlowRouting(All, [], [], [], false, 50, 0, false, null));
        Assert.False(flow.DualSwitchOn);
        flow.ToggleDual();
        Assert.Equal(["dual True"], actions.Calls);
        host.Close();

        var (dualHost, dual, dualActions) = Show(new FlowRouting(All[..7], [7, 8], [9], [10], true, 50, 0, false, null));
        Assert.True(dual.DualSwitchOn);
        dual.ToggleDual();
        Assert.Equal(["dual False"], dualActions.Calls);
        dualHost.Close();
    }

    [AvaloniaFact]
    public void The_dual_chain_switch_is_disabled_with_its_reason_when_the_pedal_cannot_route_it_live()
    {
        MacText.SetLanguage("es", persist: false);
        var actions = new Recorder { DualUnavailable = "Esta pedalera no permite cambiar la cadena doble en vivo." };
        var tiles = Enumerable.Range(0, 11).Select(m => (new ChainBlock((byte)m, PresetDocument.Modules[m], false, true), ""));
        var flow = new SignalFlowView(tiles, new FlowRouting(All, [], [], [], false, 50, 0, false, null), actions);
        var host = new Window { Width = 1800, Height = 700, Content = flow };
        host.Show();
        var sw = host.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "DualSwitch");
        Assert.False(sw.IsEnabled);
        Assert.Equal("Esta pedalera no permite cambiar la cadena doble en vivo.", ToolTip.GetTip(sw));
        flow.ToggleDual();
        Assert.Equal(0, actions.DualToggles);
        Assert.Equal("Esta pedalera no permite cambiar la cadena doble en vivo.", actions.LastMessage);
        host.Close();
    }
}
