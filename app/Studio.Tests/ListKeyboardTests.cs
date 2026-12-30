using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/studio-lists-keyboard-drag.md S1, S2, S4: a click on a pedal preset row selects it (a drag starts only after a
/// small movement), the list answers to Up/Down/Home/End/Enter/Space, empty slots never load. Fakes only, never MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class ListKeyboardTests
{
    sealed class FakePedal : IPedalBank
    {
        public string[] Names { get; } = Enumerable.Range(0, 256).Select(i => i < 6 ? $"Preset {i}" : i == 9 ? "Far" : "").ToArray();
        public Task<IReadOnlyList<PedalSlot>> ReadAllAsync() => Task.FromResult<IReadOnlyList<PedalSlot>>(Names.Select((n, i) => new PedalSlot(i, n, n.Length == 0)).ToList());
        public Task<byte[]> ReadAsync(int slot) => throw new InvalidOperationException("never read in these tests");
        public Task<bool> IsEmptyAsync(int slot) => Task.FromResult(Names[slot].Length == 0);
        public Task RenameAsync(int slot, string name) => Task.CompletedTask;
        public Task CopyAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task SwapAsync(int first, int second) => Task.CompletedTask;
        public Task ClearAsync(int slot) => Task.CompletedTask;
        public Task CopyBankAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets) => Task.CompletedTask;
        public Task<PedalSlot> ReadSlotAsync(int slot) => Task.FromResult(new PedalSlot(slot, Names[slot], Names[slot].Length == 0));
    }

    sealed class Host(IPedalBank? pedal) : ILibraryHost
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

    sealed record Setup(LibraryPanel Panel, Window Window, List<int> Selected, List<int> Drags);

    static async Task<Setup> Open(Host host, LibraryPanel? reuse = null)
    {
        MacText.SetLanguage("es", persist: false);
        var panel = reuse ?? new LibraryPanel(host);
        var selected = new List<int>();
        var drags = new List<int>();
        panel.PedalSlotSelected += selected.Add;
        panel.BeginDrag = (_, slot) => { drags.Add(slot); return Task.CompletedTask; };
        var window = new Window { Width = 288, Height = 900, Content = panel };
        window.Show();
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        return new Setup(panel, window, selected, drags);
    }

    static T Named<T>(Window window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    static Point OnRow(Window window, int slot, double x = 90) =>
        Named<Border>(window, $"Slot{slot}").TranslatePoint(new Point(x, 13), window)!.Value;

    static void Press(Control target, Key key) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = target });

    // ---------- S1: click selects, drag only after a threshold ----------

    [AvaloniaFact]
    public async Task A_click_on_a_pedal_row_raises_the_slot_and_never_starts_a_drag()
    {
        var s = await Open(new Host(new FakePedal()));
        var at = OnRow(s.Window, 2);
        s.Window.MouseDown(at, MouseButton.Left);
        s.Window.MouseUp(at, MouseButton.Left);

        Assert.Equal([2], s.Selected);
        Assert.Empty(s.Drags);
        Assert.Equal(2, s.Panel.PickedSlot);
        Assert.Contains("cur", Named<Border>(s.Window, "Slot2").Classes);
        s.Window.Close();
    }

    [AvaloniaFact]
    public async Task A_press_that_moves_less_than_the_threshold_is_still_a_click()
    {
        var s = await Open(new Host(new FakePedal()));
        var at = OnRow(s.Window, 3);
        s.Window.MouseDown(at, MouseButton.Left);
        s.Window.MouseMove(at + new Point(2, 0), RawInputModifiers.LeftMouseButton);
        s.Window.MouseUp(at + new Point(2, 0), MouseButton.Left);

        Assert.Equal([3], s.Selected);
        Assert.Empty(s.Drags);
        s.Window.Close();
    }

    [AvaloniaFact]
    public async Task Moving_past_the_threshold_starts_the_drag_and_the_release_does_not_select()
    {
        var s = await Open(new Host(new FakePedal()));
        var at = OnRow(s.Window, 2);
        s.Window.MouseDown(at, MouseButton.Left);
        s.Window.MouseMove(at + new Point(1, 0), RawInputModifiers.LeftMouseButton);
        Assert.Empty(s.Drags);
        s.Window.MouseMove(at + new Point(9, 0), RawInputModifiers.LeftMouseButton);
        Assert.Equal([2], s.Drags);
        s.Window.MouseUp(at + new Point(9, 0), MouseButton.Left);

        Assert.Empty(s.Selected);
        Assert.Null(s.Panel.PickedSlot);
        s.Window.Close();
    }

    [AvaloniaFact]
    public async Task Clicking_an_empty_slot_never_loads_anything()
    {
        var s = await Open(new Host(new FakePedal()));
        var at = OnRow(s.Window, 7);
        s.Window.MouseDown(at, MouseButton.Left);
        s.Window.MouseUp(at, MouseButton.Left);

        Assert.Empty(s.Selected);
        Assert.Null(s.Panel.PickedSlot);
        s.Window.Close();
    }

    [AvaloniaFact]
    public async Task Offline_a_click_only_marks_the_row_selected()
    {
        var host = new Host(new FakePedal());
        var first = await Open(host);
        first.Window.Close();
        host.Pedal = null; // the next panel of this window shows the last list read, greyed
        var s = await Open(host);
        Assert.Equal(256, s.Panel.PedalSlots.Count);

        var at = OnRow(s.Window, 1);
        s.Window.MouseDown(at, MouseButton.Left);
        s.Window.MouseUp(at, MouseButton.Left);

        Assert.Empty(s.Selected);
        Assert.Equal(1, s.Panel.PickedSlot);
        Assert.Contains("cur", Named<Border>(s.Window, "Slot1").Classes);
        s.Window.Close();
    }

    [AvaloniaFact]
    public async Task A_double_click_on_the_name_renames_and_selects_only_once()
    {
        var s = await Open(new Host(new FakePedal()));
        var at = OnRow(s.Window, 2, x: 70);
        s.Window.MouseDown(at, MouseButton.Left);
        s.Window.MouseUp(at, MouseButton.Left);
        s.Window.MouseDown(at, MouseButton.Left);
        s.Window.UpdateLayout();

        Assert.Equal([2], s.Selected);
        Assert.Contains(s.Window.GetLogicalDescendants().OfType<TextBox>(), t => t.Name == "RenameBox");
        s.Window.MouseUp(at, MouseButton.Left);
        Assert.Empty(s.Drags);
        s.Window.Close();
    }

    // ---------- S2: keyboard ----------

    [AvaloniaFact]
    public async Task Down_and_Up_move_the_selection_over_loadable_rows_skipping_empty_slots_and_bank_headers()
    {
        var s = await Open(new Host(new FakePedal()));
        var list = Named<ScrollViewer>(s.Window, "PedalList");
        Assert.True(list.Focusable);

        Press(list, Key.Down);   // nothing picked yet: the first preset
        Press(list, Key.Down);
        Press(list, Key.Down);
        Press(list, Key.Down);   // 3 -> 4 crosses the header of bank 02
        Press(list, Key.Down);
        Assert.Equal([0, 1, 2, 3, 4], s.Selected);
        Press(list, Key.Down);   // 5 (last of bank 02; 6, 7 and 8 are empty)
        Press(list, Key.Down);   // 9 is the next preset: the empty ones in between are skipped
        Press(list, Key.Down);   // nothing after 9: stays
        Assert.Equal([0, 1, 2, 3, 4, 5, 9], s.Selected);
        Press(list, Key.Up);
        Assert.Equal(5, s.Selected[^1]);
        Assert.Equal(5, s.Panel.PickedSlot);
        s.Window.Close();
    }

    [AvaloniaFact]
    public async Task Home_and_End_jump_to_the_first_and_last_loadable_row_and_Enter_or_Space_select_the_current_one()
    {
        var s = await Open(new Host(new FakePedal()));
        var list = Named<ScrollViewer>(s.Window, "PedalList");

        Press(list, Key.End);
        Press(list, Key.Home);
        Assert.Equal([9, 0], s.Selected);
        Press(list, Key.Enter);
        Press(list, Key.Space);
        Assert.Equal([9, 0, 0, 0], s.Selected);
        s.Window.Close();
    }

    [AvaloniaFact]
    public async Task The_selection_starts_from_the_current_preset()
    {
        var up = await Open(new Host(new FakePedal()));
        up.Panel.CurrentSlot = 5;
        Press(Named<ScrollViewer>(up.Window, "PedalList"), Key.Up);
        Assert.Equal([4], up.Selected);
        up.Window.Close();

        var down = await Open(new Host(new FakePedal()));
        down.Panel.CurrentSlot = 5;
        Press(Named<ScrollViewer>(down.Window, "PedalList"), Key.Down);
        // 6, 7 and 8 are empty slots: they are never loaded, the next preset is 9.
        Assert.Equal([9], down.Selected);
        down.Window.Close();
    }

    [AvaloniaFact]
    public async Task Offline_the_arrows_move_the_marked_row_without_loading()
    {
        var host = new Host(new FakePedal());
        (await Open(host)).Window.Close();
        host.Pedal = null;
        var s = await Open(host);
        var list = Named<ScrollViewer>(s.Window, "PedalList");

        Press(list, Key.Down);
        Press(list, Key.Down);
        Assert.Empty(s.Selected);
        Assert.Equal(1, s.Panel.PickedSlot);
        Assert.Contains("cur", Named<Border>(s.Window, "Slot1").Classes);
        Assert.DoesNotContain("cur", Named<Border>(s.Window, "Slot0").Classes);
        s.Window.Close();
    }

    [AvaloniaFact]
    public async Task Clicking_a_row_gives_the_list_the_keyboard_focus()
    {
        var s = await Open(new Host(new FakePedal()));
        var at = OnRow(s.Window, 1);
        s.Window.MouseDown(at, MouseButton.Left);
        s.Window.MouseUp(at, MouseButton.Left);
        s.Window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);

        Assert.Equal([1, 2], s.Selected);
        s.Window.Close();
    }

    [AvaloniaFact]
    public async Task Typing_in_the_search_box_does_not_move_the_selection()
    {
        var s = await Open(new Host(new FakePedal()));
        var search = Named<TextBox>(s.Window, "LibrarySearch");
        search.Focus();
        s.Window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Assert.Empty(s.Selected);
        s.Window.Close();
    }

    // ---------- S1 wiring: the window reacts through its own path (never MIDI in tests) ----------

    [AvaloniaFact]
    public async Task The_window_without_a_pedal_explains_that_selecting_needs_the_connection()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        await window.SelectPedalSlotForTestAsync(3);
        Assert.Equal("Conecta la GP-200 para seleccionar este preset.", window.StatusText);
        window.Close();
    }
}
