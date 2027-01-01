using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/roadmap-songs-live.md T10 (S8c): the step editor in the Bateria area. Cells edit a local draft;
/// Escuchar auditions it live (no save), Guardar is the only way to the bank, Revertir drops the draft. Fakes only, never MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class DrumGridTests
{
    const int Slot = 3;
    const int Step = 30;

    sealed class Host : IDrumHost
    {
        public bool Connected => true;
        public bool Busy => false;
        public bool ConfirmAnswer { get; set; } = true;
        public List<string> Confirmations { get; } = [];
        public List<string> Calls { get; } = [];
        public List<byte[]> Written { get; } = [];
        public byte[][]? Saved { get; private set; }
        public bool SupportsBank => true;
        public bool HasBank { get; private set; }
        uint revision = 1;
        int slot = Slot;

        DrumLiveState Snapshot(int s) => new(s, revision, false, DrumAreaWindow.FactoryPattern(s));
        public Task<bool> ConfirmAsync(Window owner, string message)
        {
            Confirmations.Add(message);
            return Task.FromResult(message.StartsWith("¿Guardar el banco", StringComparison.Ordinal) || ConfirmAnswer);
        }
        public Task<DrumLiveState> ConnectAsync() { Calls.Add("connect"); return Task.FromResult(Snapshot(slot)); }
        public Task<byte[][]> ReadBankAsync(int[] lengths, Action<string> progress)
        {
            Calls.Add("readbank");
            HasBank = true;
            return Task.FromResult(Enumerable.Range(0, 100).Select(DrumAreaWindow.FactoryPattern).ToArray());
        }
        public Task<(DrumLiveState Pattern, int Bpm)> SelectAsync(int target) { Calls.Add($"select {target}"); slot = target; return Task.FromResult((Snapshot(target), 120)); }
        public Task<int> ReadTempoAsync() { Calls.Add("readtempo"); return Task.FromResult(120); }
        public Task<int> SetTempoAsync(int bpm) { Calls.Add($"tempo {bpm}"); return Task.FromResult(bpm); }
        public Task<DrumLiveState> WriteAsync(DrumLiveState before, byte[] pattern)
        {
            Calls.Add($"write {before.Slot}");
            Written.Add(pattern);
            return Task.FromResult(before with { Revision = ++revision, Bytes = pattern });
        }
        public Task<bool> PlayAsync(DrumLiveState before, bool on) { Calls.Add($"play {on}"); return Task.FromResult(on); }
        public async Task<bool> WriteBankAsync(byte[][] patterns, int[] lengths, Func<int, Task<bool>> confirm, Action<string> progress)
        {
            Calls.Add("bank?");
            if (!await confirm(1)) return false;
            Calls.Add("commit");
            Saved = patterns;
            return true;
        }
        public bool Differs(int s, byte[] pattern) => !pattern.SequenceEqual(DrumAreaWindow.FactoryPattern(s));
        public void RequireLengthSupport(bool changed) { }
    }

    static T Find<T>(DrumAreaWindow window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().First(c => c.Name == name);

    static Button? Cell(DrumAreaWindow window, int row, int col) =>
        window.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.Name == $"DrumCell_{row}_{col}");

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static async Task<(DrumAreaWindow Window, Host Host)> Open()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host();
        var window = new DrumAreaWindow(host);
        await window.Idle();
        return (window, host);
    }

    static IReadOnlyList<(int Tick, int Voice, int Value)> Hits(DrumAreaWindow window) => DrumAreaWindow.Hits(window.ActiveBytes!);

    static int Columns(DrumAreaWindow window) =>
        window.GetLogicalDescendants().OfType<Button>().Count(b => b.Name?.StartsWith("DrumCell_0_", StringComparison.Ordinal) == true);

    static int Rows(DrumAreaWindow window) =>
        window.GetLogicalDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("DrumCell_", StringComparison.Ordinal) == true)
            .Select(b => b.Name!.Split('_')[1]).Distinct().Count();

    /// <summary>First column of voice row <paramref name="row"/> without a hit in the draft.</summary>
    static int EmptyColumn(DrumAreaWindow window, int row = 0)
    {
        var hits = Hits(window);
        for (int col = 0; ; col++)
            if (!hits.Any(h => h.Voice == DrumAreaWindow.Voices[row] && h.Tick / Step == col)) return col;
    }

    static readonly string[] Sends = ["write", "select", "tempo ", "play", "bank?", "commit"];
    static bool Sent(Host host) => host.Calls.Any(c => Sends.Any(c.StartsWith));

    static (Window Top, Func<IInputElement?> Focused) Shown(DrumAreaWindow window)
    {
        var host = window.Show();
        return (host, () => TopLevel.GetTopLevel(window)!.FocusManager!.GetFocusedElement());
    }

    static void Press(Window host, Key key, PhysicalKey physical, string? text = null) =>
        host.KeyPress(key, RawInputModifiers.None, physical, text);

    // ---------- grid dimensions ----------

    [AvaloniaFact]
    public async Task Grid_has_one_row_per_voice_and_one_column_per_sixteenth_of_the_pattern()
    {
        var (window, _) = await Open();
        Assert.Equal(DrumAreaWindow.Voices.Count, Rows(window));
        Assert.Equal(9, Rows(window));
        Assert.Equal((window.ActiveDuration + Step - 1) / Step, Columns(window));
        Assert.Equal(64, Columns(window)); // 4/4, four bars: 1920 ticks
        Assert.Null(Cell(window, 0, 64));
        Assert.Null(Cell(window, 9, 0));
    }

    [AvaloniaFact]
    public async Task Grid_columns_follow_the_loaded_pattern_and_meter()
    {
        var (window, _) = await Open();
        Find<ComboBox>(window, "DrumPatterns").SelectedIndex = 97; // 6/8, one bar: 360 ticks
        await window.Idle();
        Assert.Equal(360, window.ActiveDuration);
        Assert.Equal(12, Columns(window));
        Assert.Null(Cell(window, 0, 12));
    }

    [AvaloniaFact]
    public async Task Changing_meter_and_bars_resizes_the_grid_without_touching_the_pedal()
    {
        var (window, host) = await Open();
        var before = host.Calls.ToList();
        var meter = Find<ComboBox>(window, "DrumMeter");
        meter.SelectedItem = meter.Items.Cast<object>().First(m => m.ToString() == "3/4");
        Find<ComboBox>(window, "DrumBars").SelectedItem = 2;
        Click(Find<Button>(window, "DrumSetLength"));
        await window.Idle();
        Assert.Equal(720, window.ActiveDuration);
        Assert.Equal(24, Columns(window));
        Assert.NotNull(Cell(window, 8, 23));
        Assert.Equal(before, host.Calls); // the draft only
        Assert.True(Find<TextBlock>(window, "DrumDirty").IsVisible);
    }

    // ---------- toggling ----------

    [AvaloniaFact]
    public async Task Clicking_a_cell_toggles_a_hit_in_the_pattern_and_sends_nothing()
    {
        var (window, host) = await Open();
        var before = Hits(window);
        int col = EmptyColumn(window);
        var calls = host.Calls.Count;

        Click(Cell(window, 0, col)!);
        Assert.Equal(before.Append((col * Step, DrumAreaWindow.Voices[0], DrumAreaWindow.NormalValue)).OrderBy(h => h).ToList(), Hits(window).OrderBy(h => h).ToList());
        Assert.Equal("●", Cell(window, 0, col)!.Content);

        Click(Cell(window, 0, col)!);
        Assert.Equal(before.OrderBy(h => h).ToList(), Hits(window).OrderBy(h => h).ToList());
        Assert.Equal(calls, host.Calls.Count);
        Assert.Empty(host.Confirmations);
    }

    [AvaloniaFact]
    public async Task Unsaved_indicator_and_revert_follow_the_draft()
    {
        var (window, _) = await Open();
        var dirty = Find<TextBlock>(window, "DrumDirty");
        var revert = Find<Button>(window, "DrumRevert");
        Assert.False(dirty.IsVisible);
        Assert.False(revert.IsEnabled);
        Assert.DoesNotContain(" *", window.Title);

        int col = EmptyColumn(window);
        Click(Cell(window, 0, col)!);
        Assert.True(dirty.IsVisible);
        Assert.Equal("● Cambios sin guardar", dirty.Text);
        Assert.Equal(UiTheme.Accent, dirty.Foreground);
        Assert.True(revert.IsEnabled);
        Assert.EndsWith(" *", window.Title);

        Click(Cell(window, 0, col)!); // toggled back: same as saved again
        Assert.False(dirty.IsVisible);
        Assert.False(revert.IsEnabled);
    }

    // ---------- keyboard ----------

    [AvaloniaFact]
    public async Task Arrows_move_between_cells_and_stop_at_the_edges()
    {
        var (window, _) = await Open();
        var (top, focused) = Shown(window);
        Cell(window, 0, 0)!.Focus();
        Assert.Equal("DrumCell_0_0", ((Control)focused()!).Name);

        Press(top, Key.Right, PhysicalKey.ArrowRight);
        Press(top, Key.Right, PhysicalKey.ArrowRight);
        Press(top, Key.Down, PhysicalKey.ArrowDown);
        Assert.Equal("DrumCell_1_2", ((Control)focused()!).Name);
        Press(top, Key.Left, PhysicalKey.ArrowLeft);
        Press(top, Key.Up, PhysicalKey.ArrowUp);
        Press(top, Key.Up, PhysicalKey.ArrowUp);
        Press(top, Key.Left, PhysicalKey.ArrowLeft);
        Press(top, Key.Left, PhysicalKey.ArrowLeft);
        Assert.Equal("DrumCell_0_0", ((Control)focused()!).Name);

        Press(top, Key.End, PhysicalKey.End);
        Assert.Equal($"DrumCell_0_{Columns(window) - 1}", ((Control)focused()!).Name);
        Press(top, Key.Right, PhysicalKey.ArrowRight);
        Assert.Equal($"DrumCell_0_{Columns(window) - 1}", ((Control)focused()!).Name);
        Press(top, Key.Home, PhysicalKey.Home);
        Assert.Equal("DrumCell_0_0", ((Control)focused()!).Name);
        for (int i = 0; i < 12; i++) Press(top, Key.Down, PhysicalKey.ArrowDown);
        Assert.Equal("DrumCell_8_0", ((Control)focused()!).Name);
        top.Close();
    }

    [AvaloniaFact]
    public async Task Space_and_enter_toggle_the_focused_step_and_keep_the_focus()
    {
        var (window, host) = await Open();
        var (top, focused) = Shown(window);
        var before = Hits(window);
        int col = EmptyColumn(window, 1);
        Cell(window, 1, col)!.Focus();

        Press(top, Key.Space, PhysicalKey.Space, " "); // a button clicks on Space when the key is released
        Assert.DoesNotContain((col * Step, DrumAreaWindow.Voices[1], DrumAreaWindow.NormalValue), Hits(window));
        top.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Assert.Contains((col * Step, DrumAreaWindow.Voices[1], DrumAreaWindow.NormalValue), Hits(window));
        Assert.Equal($"DrumCell_1_{col}", ((Control)focused()!).Name); // the grid was redrawn, the focus stayed

        Press(top, Key.Enter, PhysicalKey.Enter);
        Assert.Equal(before.OrderBy(h => h).ToList(), Hits(window).OrderBy(h => h).ToList());
        Assert.Equal($"DrumCell_1_{col}", ((Control)focused()!).Name);
        Assert.False(Sent(host));
        top.Close();
    }

    [AvaloniaFact]
    public async Task A_toggles_the_accent_velocity_of_a_step()
    {
        var (window, _) = await Open();
        var (top, focused) = Shown(window);
        int col = EmptyColumn(window);
        Cell(window, 0, col)!.Focus();
        Press(top, Key.A, PhysicalKey.A, "a"); // nothing to accent on an empty step
        Assert.DoesNotContain(Hits(window), h => h.Tick == col * Step && h.Voice == DrumAreaWindow.Voices[0]);
        Press(top, Key.Enter, PhysicalKey.Enter);
        Press(top, Key.A, PhysicalKey.A, "a");
        Assert.Contains((col * Step, DrumAreaWindow.Voices[0], DrumAreaWindow.AccentValue), Hits(window));
        Assert.Equal("◆", Cell(window, 0, col)!.Content);
        Assert.Equal($"DrumCell_0_{col}", ((Control)focused()!).Name);
        Press(top, Key.A, PhysicalKey.A, "a");
        Assert.Contains((col * Step, DrumAreaWindow.Voices[0], DrumAreaWindow.NormalValue), Hits(window));
        Assert.Equal("●", Cell(window, 0, col)!.Content);
        top.Close();
    }

    // ---------- audition, save, revert ----------

    [AvaloniaFact]
    public async Task Escuchar_auditions_the_edited_pattern_live_and_saves_nothing()
    {
        var (window, host) = await Open();
        int col = EmptyColumn(window);
        Click(Cell(window, 0, col)!);
        var edited = window.ActiveBytes!;
        Assert.False(Sent(host));

        Click(Find<Button>(window, "DrumListen"));
        await window.Idle();
        Assert.Equal([$"write {Slot}", "play True"], host.Calls.SkipWhile(c => c != $"write {Slot}").ToList());
        Assert.Equal(edited, Assert.Single(host.Written));
        Assert.Contains((col * Step, DrumAreaWindow.Voices[0], DrumAreaWindow.NormalValue), DrumAreaWindow.Hits(host.Written[0]));
        Assert.DoesNotContain("bank?", host.Calls);
        Assert.DoesNotContain("commit", host.Calls);
        Assert.Null(host.Saved);
        Assert.Single(host.Confirmations, c => c.StartsWith("Las ediciones del editor de ritmos", StringComparison.Ordinal));

        // A second audition reuses the consent and sends the newer draft.
        Click(Cell(window, 0, col)!);
        Click(Find<Button>(window, "DrumListen"));
        await window.Idle();
        Assert.Equal(2, host.Written.Count);
        Assert.Single(host.Confirmations);
    }

    [AvaloniaFact]
    public async Task Declining_the_live_consent_keeps_the_draft_and_sends_nothing()
    {
        var (window, host) = await Open();
        host.ConfirmAnswer = false;
        Click(Cell(window, 0, EmptyColumn(window))!);
        var edited = window.ActiveBytes;
        Click(Find<Button>(window, "DrumListen"));
        await window.Idle();
        Assert.False(Sent(host));
        Assert.Equal(edited, window.ActiveBytes);
        Assert.True(Find<TextBlock>(window, "DrumDirty").IsVisible);
    }

    [AvaloniaFact]
    public async Task Guardar_is_the_only_way_to_the_bank()
    {
        var (window, host) = await Open();
        Click(Cell(window, 0, EmptyColumn(window))!);
        Click(Cell(window, 2, EmptyColumn(window, 2))!);
        Click(Find<Button>(window, "DrumListen"));
        await window.Idle();
        Assert.DoesNotContain("bank?", host.Calls);
        Assert.Null(host.Saved);
        // Playing the audition blocks the save (as before); stop it, then save.
        Assert.False(Find<Button>(window, "DrumSave").IsEnabled);
        Click(Find<Button>(window, "DrumStop"));
        await window.Idle();
        Assert.DoesNotContain("commit", host.Calls);

        var edited = window.ActiveBytes!;
        Click(Find<Button>(window, "DrumSave"));
        await window.Idle();
        Assert.Equal(1, host.Calls.Count(c => c == "commit"));
        Assert.Equal(edited, host.Saved![Slot]);
        Assert.False(Find<TextBlock>(window, "DrumDirty").IsVisible);
    }

    [AvaloniaFact]
    public async Task Revertir_restores_the_saved_pattern_in_the_grid_without_a_pedal_write_when_not_auditioned()
    {
        var (window, host) = await Open();
        var original = DrumAreaWindow.FactoryPattern(Slot);
        Click(Cell(window, 0, EmptyColumn(window))!);
        Assert.NotEqual(original, window.ActiveBytes);

        Click(Find<Button>(window, "DrumRevert"));
        await window.Idle();
        Assert.Equal(original, window.ActiveBytes);
        Assert.False(Sent(host));
        Assert.False(Find<TextBlock>(window, "DrumDirty").IsVisible);
        Assert.False(Find<Button>(window, "DrumRevert").IsEnabled);
        Assert.DoesNotContain(" *", window.Title);
    }

    [AvaloniaFact]
    public async Task Revertir_after_an_audition_puts_the_saved_pattern_back_in_the_pedal_ram()
    {
        var (window, host) = await Open();
        var original = DrumAreaWindow.FactoryPattern(Slot);
        Click(Cell(window, 0, EmptyColumn(window))!);
        Click(Find<Button>(window, "DrumListen"));
        await window.Idle();
        Assert.NotEqual(original, host.Written[^1]);

        Click(Find<Button>(window, "DrumRevert"));
        await window.Idle();
        Assert.Equal(original, window.ActiveBytes);
        Assert.Equal(original, host.Written[^1]);
        Assert.Null(host.Saved);
        Assert.DoesNotContain("commit", host.Calls);
        Assert.False(Find<Button>(window, "DrumRevert").IsEnabled);
    }

    [AvaloniaFact]
    public async Task Revert_only_touches_the_active_pattern_and_the_draft_survives_switching_patterns()
    {
        var (window, host) = await Open();
        int col = EmptyColumn(window);
        Click(Cell(window, 0, col)!);
        var draft = window.ActiveBytes!;

        var patterns = Find<ComboBox>(window, "DrumPatterns");
        patterns.SelectedIndex = 8;
        await window.Idle();
        Assert.Equal(DrumAreaWindow.FactoryPattern(8), window.ActiveBytes);
        Assert.True(Find<TextBlock>(window, "DrumDirty").IsVisible); // slot 4 is still edited
        Assert.False(Find<Button>(window, "DrumRevert").IsEnabled);  // but not the active one

        patterns.SelectedIndex = Slot;
        await window.Idle();
        Assert.Equal(draft, window.ActiveBytes);
        Assert.True(Find<Button>(window, "DrumRevert").IsEnabled);
        Assert.DoesNotContain("commit", host.Calls);
    }

    // ---------- odd/tasks/studio-custom-dropdowns.md S2/S4: the cell chooser is a HeaderMenu ----------

    /// <summary>Row 0, <paramref name="col"/> gets two hits (5 ticks apart): its click then has to ask which one.</summary>
    static async Task<int> TwoHitsInOneCell(DrumAreaWindow window)
    {
        int col = EmptyColumn(window);
        while (Hits(window).Any(h => h.Voice == DrumAreaWindow.Voices[0] && h.Tick / Step == col + 1)) col++;
        Click(Cell(window, 0, col)!);
        Click(Cell(window, 0, col + 1)!);
        Find<TextBox>(window, "DrumTick").Text = (col * Step + 5).ToString();
        Click(Find<Button>(window, "DrumApply"));
        await window.Idle();
        Assert.Equal("2", Cell(window, 0, col)!.Content);
        return col;
    }

    static string LabelOf(Button row) => string.Join(" ", row.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));

    [AvaloniaFact]
    public async Task A_cell_with_several_hits_asks_with_a_HeaderMenu_and_the_chosen_hit_goes()
    {
        var (window, host) = await Open();
        var top = Shown(window).Top;
        int col = await TwoHitsInOneCell(window);
        var hits = Hits(window).Where(h => h.Voice == DrumAreaWindow.Voices[0] && h.Tick / Step == col).OrderBy(h => h.Tick).ToList();
        Assert.Equal(2, hits.Count);
        Assert.Null(window.CellMenu);

        var cell = Cell(window, 0, col)!;
        Click(cell);

        var menu = Assert.IsType<HeaderMenu>(window.CellMenu);
        Assert.True(menu.IsOpen);
        Assert.Same(cell, menu.Anchor);
        Assert.Equal(hits.Select(h => $"Quitar · Tick {h.Tick} · {h.Value}"), menu.Rows.Select(LabelOf));
        Assert.All(menu.Rows, r => Assert.True(r.IsEnabled));
        int before = Hits(window).Count;
        Click(menu.Rows[1]);
        await window.Idle();
        Assert.False(menu.IsOpen);
        Assert.Equal(before - 1, Hits(window).Count);
        Assert.DoesNotContain(hits[1], Hits(window));
        Assert.Contains(hits[0], Hits(window));
        Assert.False(Sent(host));
        GC.KeepAlive(top);
    }

    [AvaloniaFact]
    public async Task Right_clicking_a_cell_with_several_hits_lists_Editar_and_picking_one_selects_it()
    {
        var (window, _) = await Open();
        Shown(window);
        int col = await TwoHitsInOneCell(window);
        var hits = Hits(window).Where(h => h.Voice == DrumAreaWindow.Voices[0] && h.Tick / Step == col).OrderBy(h => h.Tick).ToList();

        Cell(window, 0, col)!.RaiseEvent(new ContextRequestedEventArgs());

        var menu = Assert.IsType<HeaderMenu>(window.CellMenu);
        Assert.Equal(hits.Select(h => $"Editar · Tick {h.Tick} · {h.Value}"), menu.Rows.Select(LabelOf));
        Click(menu.Rows[0]);
        await window.Idle();
        Assert.Equal(hits[0].Tick.ToString(), Find<TextBox>(window, "DrumTick").Text);
        Assert.False(menu.IsOpen);
    }

    [AvaloniaFact]
    public async Task A_cell_with_one_hit_removes_it_without_a_menu()
    {
        var (window, _) = await Open();
        Shown(window);
        int col = EmptyColumn(window);
        Click(Cell(window, 0, col)!);
        Click(Cell(window, 0, col)!);
        Assert.Null(window.CellMenu);
        Assert.Equal("", Cell(window, 0, col)!.Content);
    }
}
