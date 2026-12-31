using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/studio-lists-keyboard-drag.md S3, S4: every drag source shows the shared grab cursor on hover.</summary>
[Collection("UiLanguage")]
public sealed class DragCursorTests
{
    sealed class Recorder : IFlowActions
    {
        public void Move(byte module, int destination) { }
        public void MoveToGroup(byte module, int group, int rank) { }
        public void MoveEndpoint(bool send, int group, int position) { }
        public void Announce(string message) { }
    }

    static readonly byte[] All = Enumerable.Range(0, 11).Select(i => (byte)i).ToArray();

    [AvaloniaFact]
    public void The_helper_picks_the_open_hand_on_macOS_and_shares_one_cursor()
    {
        Assert.Equal(OperatingSystem.IsMacOS() ? StandardCursorType.DragMove : StandardCursorType.Hand, DragCursor.Kind);
        Assert.Same(DragCursor.Shared, DragCursor.Shared);
        var border = new Border();
        Assert.False(DragCursor.IsApplied(border));
        DragCursor.Apply(border);
        Assert.True(DragCursor.IsApplied(border));
        Assert.Same(DragCursor.Shared, border.Cursor);
    }

    [AvaloniaFact]
    public void Signal_chain_tiles_and_loop_pills_show_the_grab_cursor()
    {
        MacText.SetLanguage("es", persist: false);
        var loop = new FxLoop(Parallel: false, SendGroup: 0, SendPos: 5, ReturnGroup: 0, ReturnPos: 5);
        var tiles = All.Select(m => (new ChainBlock(m, PresetDocument.Modules[m], false, true), ""));
        var flow = new SignalFlowView(tiles, new FlowRouting(All, [], [], [], false, 50, 0, false, loop), new Recorder());
        var host = new Window { Width = 1800, Height = 700, Content = flow };
        host.Show();
        host.UpdateLayout();

        Assert.NotEmpty(flow.Tiles);
        Assert.All(flow.Tiles, tile => Assert.True(DragCursor.IsApplied(tile), $"tile {tile.Caption}"));
        var pills = host.GetVisualDescendants().OfType<Border>().Where(b => b.Name is "LoopSEND" or "LoopRETURN").ToList();
        Assert.Equal(2, pills.Count);
        Assert.All(pills, pill => Assert.True(DragCursor.IsApplied(pill), pill.Name));
        host.Close();
    }

    [AvaloniaFact]
    public void The_bypass_area_of_a_tile_keeps_its_click_cursor()
    {
        var tile = new ChainBlock(3, "AMP", false, true);
        var host = new Window { Width = 300, Height = 200, Content = tile };
        host.Show();
        host.UpdateLayout();
        var state = tile.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "TileState");
        Assert.True(DragCursor.IsApplied(tile));
        Assert.False(DragCursor.IsApplied(state));
        Assert.NotNull(state.Cursor);
        host.Close();
    }

    [AvaloniaFact]
    public async Task Pedal_preset_rows_show_the_grab_cursor_only_while_they_can_be_dragged()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new RowHost(new RowPedal());
        var panel = new LibraryPanel(host);
        var window = new Window { Width = 288, Height = 900, Content = panel };
        window.Show();
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        var rows = window.GetLogicalDescendants().OfType<Border>().Where(b => b.Name?.StartsWith("Slot", StringComparison.Ordinal) == true).ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.True(DragCursor.IsApplied(row), row.Name));
        window.Close();

        host.Pedal = null; // offline the rows cannot be dragged: no grab hand
        var offline = new LibraryPanel(host);
        var offlineWindow = new Window { Width = 288, Height = 900, Content = offline };
        offlineWindow.Show();
        offline.ShowSource(pedal: true);
        offlineWindow.UpdateLayout();
        var offlineRows = offlineWindow.GetLogicalDescendants().OfType<Border>().Where(b => b.Name?.StartsWith("Slot", StringComparison.Ordinal) == true).ToList();
        Assert.NotEmpty(offlineRows);
        Assert.All(offlineRows, row => Assert.False(DragCursor.IsApplied(row), row.Name));
        offlineWindow.Close();
    }

    sealed class RowPedal : IPedalBank
    {
        public Task<IReadOnlyList<PedalSlot>> ReadAllAsync() =>
            Task.FromResult<IReadOnlyList<PedalSlot>>(Enumerable.Range(0, 256).Select(i => new PedalSlot(i, i < 4 ? $"P{i}" : "", i >= 4)).ToList());
        public Task<byte[]> ReadAsync(int slot) => throw new InvalidOperationException();
        public Task<bool> IsEmptyAsync(int slot) => Task.FromResult(slot >= 4);
        public Task RenameAsync(int slot, string name) => Task.CompletedTask;
        public Task CopyAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task SwapAsync(int first, int second) => Task.CompletedTask;
        public Task ClearAsync(int slot) => Task.CompletedTask;
        public Task CopyBankAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets) => Task.CompletedTask;
        public Task<PedalSlot> ReadSlotAsync(int slot) => Task.FromResult(new PedalSlot(slot, "", true));
    }

    sealed class RowHost(IPedalBank? pedal) : ILibraryHost
    {
        public IPedalBank? Pedal { get; set; } = pedal;
        public string BackupRoot => Path.GetTempPath();
        public string AutomaticBackupFolder => Path.GetTempPath();
        public bool Busy => false;
        public bool SupportsBankMove => true;
        public Task AfterPedalWriteAsync() => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string message) => Task.FromResult(true);
        public Task<int?> AskSlotAsync(string title) => Task.FromResult<int?>(null);
        public void Announce(string message) { }
        public bool SuggestStock => false;
        public Task SwitchToStockAsync() => Task.CompletedTask;
        public Task<DeviceBackupParts> ReadDevicePartsAsync() => Task.FromResult(new DeviceBackupParts(null, null, "fake"));
        public Task<string?> ChooseBackupAsync(IReadOnlyList<BackupChoice> choices) => Task.FromResult<string?>(null);
    }
}
