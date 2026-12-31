using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/studio-scene-badges.md S4 (on-demand scan of every non-empty slot) and S5 (counts remembered between sessions,
/// keyed by slot with a fingerprint of the slot's preset bytes). Fakes and temp folders only: no MIDI is opened and the
/// user's app data folder is never touched.
/// </summary>
[Collection("UiLanguage")]
public sealed class SceneScanTests
{
    /// <summary>Every test in this assembly gets a throwaway counts file: a window built here can never write the real one.</summary>
    [ModuleInitializer]
    internal static void RedirectSceneCountsFile() =>
        SceneBadgeFile.DefaultPath = Path.Combine(Directory.CreateTempSubdirectory("gp200-scene-counts-default-").FullName, "scene-counts.json");

    static string TempFile() => Path.Combine(Directory.CreateTempSubdirectory("gp200-scene-counts-").FullName, "scene-counts.json");

    static PedalSlot Slot(int i, bool empty = false, string? fingerprint = "") =>
        new(i, empty ? "" : $"Preset {i}", empty, fingerprint == "" ? $"fp{i}" : fingerprint);

    // ---------- S4: the scan itself ----------

    /// <summary>A pedal that is on <paramref name="active"/>; its snapshot says what <paramref name="counts"/> holds for that slot.</summary>
    sealed class FakeScanPedal(int active, Dictionary<int, int>? counts = null)
    {
        public int Active { get; private set; } = active;
        public List<string> Calls { get; } = [];
        public Func<int, Exception?>? SelectFault { get; set; }
        public Func<int, Exception?>? ReadFault { get; set; }
        public Action<int>? AfterRead { get; set; }
        readonly Dictionary<int, int> counts = counts ?? [];

        public Task Select(int slot)
        {
            Calls.Add($"select {slot}");
            if (SelectFault?.Invoke(slot) is { } fault) throw fault;
            Active = slot;
            return Task.CompletedTask;
        }

        public Task<SceneHead?> Read()
        {
            Calls.Add($"read {Active}");
            if (ReadFault?.Invoke(Active) is { } fault) throw fault;
            var head = new SceneHead(Active, counts.GetValueOrDefault(Active));
            AfterRead?.Invoke(Active);
            return Task.FromResult<SceneHead?>(head);
        }
    }

    [Fact]
    public async Task The_scan_selects_every_non_empty_slot_in_order_reads_each_and_returns_to_the_original_slot()
    {
        var pedal = new FakeScanPedal(active: 3, new() { [0] = 8, [2] = 4, [6] = 8 });
        var store = new SceneBadgeStore();
        var reports = new List<(int, int)>();

        var result = await SceneScan.RunAsync([0, 1, 2, 4, 6], 3, pedal.Select, pedal.Read, store, (d, t) => reports.Add((d, t)), () => true, default);

        Assert.Equal(SceneScanOutcome.Completed, result.Outcome);
        Assert.Equal(["select 0", "read 0", "select 1", "read 1", "select 2", "read 2", "select 4", "read 4", "select 6", "read 6", "select 3"], pedal.Calls);
        Assert.Equal(3, pedal.Active);
        Assert.True(result.Restored);
        Assert.Equal(5, result.Done);
        Assert.Equal(5, result.Total);
        Assert.Equal(3, result.WithScenes);
        Assert.Equal(new Dictionary<int, int> { [0] = 8, [2] = 4, [6] = 8 }, store.Counts.ToDictionary(p => p.Key, p => p.Value));
        Assert.Equal([(1, 5), (2, 5), (3, 5), (4, 5), (5, 5)], reports);
    }

    [Fact]
    public async Task When_the_last_slot_scanned_is_the_original_one_no_extra_selection_is_sent()
    {
        var pedal = new FakeScanPedal(active: 4);
        var result = await SceneScan.RunAsync([0, 4], 4, pedal.Select, pedal.Read, new SceneBadgeStore(), null, () => true, default);

        Assert.Equal(["select 0", "read 0", "select 4", "read 4"], pedal.Calls);
        Assert.False(result.Restored); // it never left
        Assert.Equal(SceneScanOutcome.Completed, result.Outcome);
    }

    [Fact]
    public async Task Cancel_stops_after_the_slot_in_flight_keeps_what_was_read_and_returns_to_the_original_slot()
    {
        var pedal = new FakeScanPedal(active: 7, new() { [0] = 8, [1] = 4, [2] = 8 });
        var store = new SceneBadgeStore();
        using var cancel = new CancellationTokenSource();
        pedal.AfterRead = slot => { if (slot == 1) cancel.Cancel(); };

        var result = await SceneScan.RunAsync([0, 1, 2, 3], 7, pedal.Select, pedal.Read, store, null, () => true, cancel.Token);

        Assert.Equal(SceneScanOutcome.Cancelled, result.Outcome);
        Assert.Equal(["select 0", "read 0", "select 1", "read 1", "select 7"], pedal.Calls);
        Assert.Equal(7, pedal.Active);
        Assert.True(result.Restored);
        Assert.Equal(2, result.Done);
        Assert.Equal([0, 1], store.Counts.Keys.Order()); // the slot read before the cancel counts
    }

    [Fact]
    public async Task A_token_cancelled_before_the_first_slot_sends_nothing_at_all()
    {
        var pedal = new FakeScanPedal(active: 1);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        var result = await SceneScan.RunAsync([0, 2], 1, pedal.Select, pedal.Read, new SceneBadgeStore(), null, () => true, cancel.Token);

        Assert.Equal(SceneScanOutcome.Cancelled, result.Outcome);
        Assert.Empty(pedal.Calls);
        Assert.False(result.Restored);
    }

    [Fact]
    public async Task A_failed_read_stops_the_scan_reports_the_error_and_still_returns_to_the_original_slot()
    {
        var pedal = new FakeScanPedal(active: 5, new() { [0] = 8 });
        pedal.ReadFault = slot => slot == 2 ? new IOException("snapshot CRC") : null;
        var store = new SceneBadgeStore();

        var result = await SceneScan.RunAsync([0, 1, 2, 3], 5, pedal.Select, pedal.Read, store, null, () => true, default);

        Assert.Equal(SceneScanOutcome.Failed, result.Outcome);
        Assert.Equal("snapshot CRC", result.Error!.Message);
        Assert.Equal(["select 0", "read 0", "select 1", "read 1", "select 2", "read 2", "select 5"], pedal.Calls);
        Assert.Equal(5, pedal.Active);
        Assert.True(result.Restored);
        Assert.Equal(2, result.Done);
        Assert.Equal(8, store.Counts[0]); // slots read before the failure keep their answer
    }

    [Fact]
    public async Task A_failed_selection_also_tries_to_return_and_a_failed_return_is_reported_apart()
    {
        var pedal = new FakeScanPedal(active: 5);
        pedal.SelectFault = slot => slot == 1 ? new IOException("no confirmation") : null;
        var result = await SceneScan.RunAsync([0, 1, 2], 5, pedal.Select, pedal.Read, new SceneBadgeStore(), null, () => true, default);
        Assert.Equal(SceneScanOutcome.Failed, result.Outcome);
        Assert.Equal(["select 0", "read 0", "select 1", "select 5"], pedal.Calls);
        Assert.True(result.Restored);

        var stuck = new FakeScanPedal(active: 5);
        stuck.SelectFault = slot => slot is 1 or 5 ? new IOException("pedal gone") : null;
        var second = await SceneScan.RunAsync([0, 1], 5, stuck.Select, stuck.Read, new SceneBadgeStore(), null, () => true, default);
        Assert.Equal(SceneScanOutcome.Failed, second.Outcome);
        Assert.False(second.Restored);
        Assert.Equal("pedal gone", second.RestoreError!.Message);
    }

    [Fact]
    public async Task A_snapshot_of_another_slot_than_the_selected_one_is_an_error_not_a_badge()
    {
        var store = new SceneBadgeStore();
        var calls = new List<int>();
        var result = await SceneScan.RunAsync([0, 1], 0, slot => { calls.Add(slot); return Task.CompletedTask; },
            () => Task.FromResult<SceneHead?>(new SceneHead(9, 8)), store, null, () => true, default);

        Assert.Equal(SceneScanOutcome.Failed, result.Outcome);
        Assert.Empty(store.Counts);
    }

    [Fact]
    public async Task A_missing_snapshot_service_stops_the_scan_instead_of_painting_nothing_silently()
    {
        var result = await SceneScan.RunAsync([0, 1], 0, _ => Task.CompletedTask, () => Task.FromResult<SceneHead?>(null), new SceneBadgeStore(), null, () => true, default);
        Assert.Equal(SceneScanOutcome.Failed, result.Outcome);
        Assert.IsType<NotSupportedException>(result.Error);
    }

    [Fact]
    public async Task Disconnecting_stops_the_scan_cleanly_without_trying_to_talk_to_the_pedal_again()
    {
        var pedal = new FakeScanPedal(active: 2, new() { [0] = 8 });
        bool connected = true;
        pedal.AfterRead = slot => { if (slot == 0) connected = false; };

        var result = await SceneScan.RunAsync([0, 1, 2], 2, pedal.Select, pedal.Read, new SceneBadgeStore(), null, () => connected, default);

        Assert.Equal(SceneScanOutcome.Disconnected, result.Outcome);
        Assert.Equal(["select 0", "read 0"], pedal.Calls); // no more selections, no return
        Assert.False(result.Restored);
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task A_failure_after_the_pedal_went_away_is_a_disconnection_not_an_error()
    {
        var pedal = new FakeScanPedal(active: 2);
        bool connected = true;
        pedal.ReadFault = _ => { connected = false; return new IOException("port closed"); };

        var result = await SceneScan.RunAsync([0, 1], 2, pedal.Select, pedal.Read, new SceneBadgeStore(), null, () => connected, default);

        Assert.Equal(SceneScanOutcome.Disconnected, result.Outcome);
        Assert.Equal(["select 0", "read 0"], pedal.Calls);
    }

    [Fact]
    public void The_scan_refuses_when_not_connected_without_scenes_while_the_open_preset_is_dirty_or_a_device_operation_runs()
    {
        Assert.Null(SceneScan.Refusal(connected: true, scenes: true, dirty: false, busy: false));
        Assert.Equal(SceneScan.NeedsPedalText, SceneScan.Refusal(connected: false, scenes: true, dirty: false, busy: false));
        Assert.Equal(SceneScan.NeedsPedalText, SceneScan.Refusal(connected: true, scenes: false, dirty: false, busy: false));
        Assert.Equal(SceneScan.DirtyText, SceneScan.Refusal(connected: true, scenes: true, dirty: true, busy: false));
        Assert.Equal(SceneScan.BusyText, SceneScan.Refusal(connected: true, scenes: true, dirty: false, busy: true));
        Assert.Equal(SceneScan.DirtyText, SceneScan.Refusal(connected: true, scenes: true, dirty: true, busy: true)); // the unsaved work comes first
    }

    // ---------- S4: the window ----------

    sealed class ScanWindow
    {
        public EditorWindow Window { get; }
        public FakeScanPedal Pedal { get; }
        public SceneScanState State { get; set; }
        public ScanWindow(int active, Dictionary<int, int> counts, params int[] nonEmpty)
        {
            Pedal = new FakeScanPedal(active, counts);
            Window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
            Window.Show();
            State = new SceneScanState(Connected: true, Scenes: true, Active: active, Dirty: false);
            Window.SceneScanStateForTest = () => State;
            Window.SceneScanSelect = async slot => { await Pedal.Select(slot); return null; };
            Window.SceneBadgeRead = Pedal.Read;
            Window.LibraryPanelForTest!.PedalSlots.AddRange(Enumerable.Range(0, 12).Select(i => Slot(i, empty: !nonEmpty.Contains(i))));
        }
        public Task<SceneScanResult?> Scan(Action<int, int>? progress = null, CancellationToken cancel = default) =>
            ((ILibraryHost)Window).ScanScenesAsync(progress ?? ((_, _) => { }), cancel);
    }

    [AvaloniaFact]
    public async Task The_window_scans_the_non_empty_slots_of_the_list_updates_the_badges_and_goes_back_to_where_it_was()
    {
        MacText.SetLanguage("es", persist: false);
        var scan = new ScanWindow(active: 1, new() { [0] = 8, [3] = 4 }, 0, 1, 3, 7);
        var progress = new List<(int, int)>();

        var result = await scan.Scan((d, t) => progress.Add((d, t)));

        Assert.Equal(SceneScanOutcome.Completed, result!.Outcome);
        Assert.Equal(["select 0", "read 0", "select 1", "read 1", "select 3", "read 3", "select 7", "read 7", "select 1"], scan.Pedal.Calls);
        Assert.Equal(1, scan.Pedal.Active);
        Assert.Equal(new Dictionary<int, int> { [0] = 8, [3] = 4 }, scan.Window.SceneBadgesForTest.Counts.ToDictionary(p => p.Key, p => p.Value));
        Assert.Equal([(1, 4), (2, 4), (3, 4), (4, 4)], progress);
        Assert.False(((ILibraryHost)scan.Window).Busy); // the busy flag is released
        Assert.Contains("2", scan.Window.StatusText); // how many presets have scenes
        Assert.Contains("escenas", scan.Window.StatusText);
        scan.Window.Close();
    }

    [AvaloniaFact]
    public async Task The_window_refuses_with_a_clear_message_and_touches_nothing_when_the_open_preset_has_unsaved_changes()
    {
        MacText.SetLanguage("es", persist: false);
        var scan = new ScanWindow(active: 1, [], 0, 1);
        scan.State = scan.State with { Dirty = true };

        var result = await scan.Scan();

        Assert.Equal(SceneScanOutcome.Refused, result!.Outcome);
        Assert.Empty(scan.Pedal.Calls);
        Assert.Equal(MacText.T(SceneScan.DirtyText), scan.Window.StatusText);
        Assert.Empty(scan.Window.SceneBadgesForTest.Counts);
        scan.Window.Close();
    }

    [AvaloniaFact]
    public async Task The_window_refuses_while_another_device_operation_runs_and_when_not_connected_or_without_scenes()
    {
        MacText.SetLanguage("es", persist: false);
        var scan = new ScanWindow(active: 1, [], 0, 1);

        scan.Window.SetBusyForTest(liveBusy: true);
        Assert.Equal(SceneScanOutcome.Refused, (await scan.Scan())!.Outcome);
        Assert.Equal(MacText.T(SceneScan.BusyText), scan.Window.StatusText);
        scan.Window.SetBusyForTest(sceneStatusPolling: true);
        Assert.Equal(SceneScanOutcome.Refused, (await scan.Scan())!.Outcome);
        scan.Window.SetBusyForTest(pendingEdit: new PresetDocument(scan.Window.CurrentDocument!.ToBytes()));
        Assert.Equal(SceneScanOutcome.Refused, (await scan.Scan())!.Outcome);
        scan.Window.SetBusyForTest();

        scan.State = scan.State with { Connected = false };
        Assert.Equal(SceneScanOutcome.Refused, (await scan.Scan())!.Outcome);
        Assert.Equal(MacText.T(SceneScan.NeedsPedalText), scan.Window.StatusText);
        scan.State = scan.State with { Connected = true, Scenes = false };
        Assert.Equal(SceneScanOutcome.Refused, (await scan.Scan())!.Outcome);

        Assert.Empty(scan.Pedal.Calls);
        scan.Window.Close();
    }

    [AvaloniaFact]
    public async Task While_the_scan_runs_the_window_reports_busy_and_a_second_scan_is_refused()
    {
        var scan = new ScanWindow(active: 0, [], 0, 1, 2);
        Task<SceneScanResult?>? second = null;
        bool busyDuring = false;
        scan.Pedal.AfterRead = slot =>
        {
            if (slot != 1) return;
            busyDuring = ((ILibraryHost)scan.Window).Busy;
            second = scan.Scan();
        };

        var first = await scan.Scan();

        Assert.True(busyDuring);
        Assert.Equal(SceneScanOutcome.Completed, first!.Outcome);
        Assert.Equal(SceneScanOutcome.Refused, (await second!)!.Outcome);
        scan.Window.Close();
    }

    [AvaloniaFact]
    public async Task Cancelling_in_the_window_returns_to_the_original_slot_and_says_so()
    {
        MacText.SetLanguage("es", persist: false);
        var scan = new ScanWindow(active: 2, new() { [0] = 8 }, 0, 1, 2, 3);
        using var cancel = new CancellationTokenSource();
        scan.Pedal.AfterRead = slot => { if (slot == 0) cancel.Cancel(); };

        var result = await scan.Scan(cancel: cancel.Token);

        Assert.Equal(SceneScanOutcome.Cancelled, result!.Outcome);
        Assert.Equal(["select 0", "read 0", "select 2"], scan.Pedal.Calls);
        Assert.Equal(8, scan.Window.SceneBadgesForTest.Counts[0]);
        Assert.Contains("cancelada", scan.Window.StatusText);
        Assert.False(((ILibraryHost)scan.Window).Busy);
        scan.Window.Close();
    }

    [AvaloniaFact]
    public async Task A_read_failure_in_the_window_returns_to_the_original_slot_and_shows_the_error()
    {
        MacText.SetLanguage("es", persist: false);
        var scan = new ScanWindow(active: 2, [], 0, 1);
        scan.Pedal.ReadFault = slot => slot == 1 ? new IOException("CRC malo") : null;

        var result = await scan.Scan();

        Assert.Equal(SceneScanOutcome.Failed, result!.Outcome);
        Assert.Equal(2, scan.Pedal.Active);
        Assert.Contains("CRC malo", scan.Window.StatusText);
        Assert.False(((ILibraryHost)scan.Window).Busy);
        scan.Window.Close();
    }

    [AvaloniaFact]
    public void The_window_offers_the_scan_only_when_connected_on_Custom_with_scenes()
    {
        var window = new EditorWindow([], autoConnect: false);
        var host = (ILibraryHost)window;
        Assert.False(host.SceneScanAvailable); // offline, stock
        window.SceneScanStateForTest = () => new SceneScanState(Connected: true, Scenes: true, Active: 0, Dirty: false);
        Assert.True(host.SceneScanAvailable);
        window.SceneScanStateForTest = () => new SceneScanState(Connected: true, Scenes: false, Active: 0, Dirty: false);
        Assert.False(host.SceneScanAvailable);
    }

    // ---------- S4: the list's button, progress text and Cancel ----------

    sealed class PanelHost : ILibraryHost
    {
        public Dictionary<int, int> Counts { get; } = [];
        public bool Available { get; set; } = true;
        public int Scans { get; private set; }
        public Func<Action<int, int>, CancellationToken, Task<SceneScanResult?>>? OnScan { get; set; }
        public IPedalBank? Pedal { get; set; } = new ListPedal();
        public string BackupRoot => "/tmp/gp200-scene-scan-unused";
        public string AutomaticBackupFolder => "/tmp/auto-backups";
        public bool Busy => false;
        public bool SupportsBankMove => true;
        public bool SuggestStock => false;
        public IReadOnlyDictionary<int, int> SceneCounts => Counts;
        public bool SceneScanAvailable => Available;
        public Task<SceneScanResult?> ScanScenesAsync(Action<int, int> progress, CancellationToken cancel)
        {
            Scans++;
            return OnScan?.Invoke(progress, cancel) ?? Task.FromResult<SceneScanResult?>(null);
        }
        public List<int[]> Writes { get; } = [];
        public void PedalSlotsWritten(IReadOnlyCollection<int> slots) => Writes.Add([.. slots.Order()]);
        public Task AfterPedalWriteAsync() => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string message) => Task.FromResult(true);
        public Task<int?> AskSlotAsync(string title) => Task.FromResult<int?>(null);
        public void Announce(string message) { }
        public Task SwitchToStockAsync() => Task.CompletedTask;
        public Task<DeviceBackupParts> ReadDevicePartsAsync() => Task.FromResult(new DeviceBackupParts(null, null, "fake"));
        public Task<string?> ChooseBackupAsync(IReadOnlyList<BackupChoice> choices) => Task.FromResult<string?>(null);
    }

    sealed class ListPedal : IPedalBank
    {
        public Task<IReadOnlyList<PedalSlot>> ReadAllAsync() =>
            Task.FromResult<IReadOnlyList<PedalSlot>>(Enumerable.Range(0, 256).Select(i => Slot(i, empty: i >= 8)).ToList());
        public Task<bool> IsEmptyAsync(int slot) => Task.FromResult(slot >= 8);
        public Task<byte[]> ReadAsync(int slot) => Task.FromResult(new byte[1224]);
        public Task RenameAsync(int slot, string name) => Task.CompletedTask;
        public Task CopyAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task SwapAsync(int first, int second) => Task.CompletedTask;
        public Task ClearAsync(int slot) => Task.CompletedTask;
        public Task CopyBankAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets) => Task.CompletedTask;
        public Task<PedalSlot> ReadSlotAsync(int slot) => Task.FromResult(Slot(slot, empty: slot >= 8));
    }

    static async Task<(LibraryPanel Panel, Window Window)> ShownPanel(PanelHost host)
    {
        var panel = new LibraryPanel(host);
        var window = new Window { Width = 288, Height = 900, Content = panel };
        window.Show();
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        return (panel, window);
    }

    static T Named<T>(Window window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    public async Task The_scan_button_has_a_tooltip_and_shows_only_on_the_pedal_list_when_the_host_offers_the_scan()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new PanelHost();
        var (panel, window) = await ShownPanel(host);

        var button = Named<Button>(window, "LibraryScanScenes");
        Assert.True(button.IsVisible);
        Assert.Equal("Buscar escenas", ToolTip.GetTip(button));

        host.Available = false;
        panel.RefreshSceneBadges();
        Assert.False(button.IsVisible);

        host.Available = true;
        panel.RefreshSceneBadges();
        Assert.True(button.IsVisible);
        panel.ShowSource(pedal: false);
        Assert.False(button.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_tooltip_reads_Search_scenes_in_English()
    {
        MacText.SetLanguage("en", persist: false);
        try
        {
            var (_, window) = await ShownPanel(new PanelHost());
            Assert.Equal("Search scenes", ToolTip.GetTip(Named<Button>(window, "LibraryScanScenes")));
            window.Close();
        }
        finally { MacText.SetLanguage("es", persist: false); }
    }

    [AvaloniaFact]
    public async Task Clicking_the_button_scans_with_live_progress_text_and_Cancel_and_the_bar_goes_away_at_the_end()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new PanelHost();
        var release = new TaskCompletionSource();
        host.OnScan = async (progress, cancel) =>
        {
            progress(1, 4);
            host.Counts[0] = 8;
            await release.Task;
            return new SceneScanResult(SceneScanOutcome.Completed, 4, 4, 1, null, false, null);
        };
        var (panel, window) = await ShownPanel(host);
        var bar = Named<Border>(window, "SceneScanBar");
        Assert.False(bar.IsVisible);

        Named<Button>(window, "LibraryScanScenes").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();

        Assert.True(panel.Scanning);
        Assert.True(bar.IsVisible);
        Assert.Equal("Escenas: 1/4", Named<TextBlock>(window, "SceneScanProgress").Text);
        Assert.False(Named<Button>(window, "LibraryScanScenes").IsEnabled); // one scan at a time
        Assert.NotNull(Named<Button>(window, "SceneScanCancel"));

        release.SetResult();
        await panel.ScanFinished();
        window.UpdateLayout();

        Assert.False(panel.Scanning);
        Assert.False(bar.IsVisible);
        Assert.True(Named<Button>(window, "LibraryScanScenes").IsEnabled);
        Assert.Equal(1, host.Scans);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_progress_text_updates_per_slot_and_the_rows_repaint_with_the_new_counts()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new PanelHost();
        var step = new TaskCompletionSource();
        host.OnScan = async (progress, cancel) =>
        {
            host.Counts[1] = 8;
            progress(2, 8);
            await step.Task;
            return new SceneScanResult(SceneScanOutcome.Completed, 8, 8, 1, null, false, null);
        };
        var (panel, window) = await ShownPanel(host);
        panel.StartSceneScan();
        window.UpdateLayout();

        Assert.Equal("Escenas: 2/8", Named<TextBlock>(window, "SceneScanProgress").Text);
        panel.RefreshSceneBadges(); // what the store's Changed event does
        window.UpdateLayout();
        var row = window.GetLogicalDescendants().OfType<Border>().Single(b => b.Name == "Slot1");
        Assert.NotNull(row.GetLogicalDescendants().OfType<Control>().SingleOrDefault(c => c.Name == "SceneBadge"));

        step.SetResult();
        await panel.ScanFinished();
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_Cancel_button_cancels_the_token_the_host_received()
    {
        var host = new PanelHost();
        bool sawCancel = false;
        var started = new TaskCompletionSource();
        host.OnScan = async (progress, cancel) =>
        {
            started.SetResult();
            try { await Task.Delay(Timeout.Infinite, cancel); } catch (OperationCanceledException) { sawCancel = true; }
            return new SceneScanResult(SceneScanOutcome.Cancelled, 0, 4, 0, null, false, null);
        };
        var (panel, window) = await ShownPanel(host);
        panel.StartSceneScan();
        await started.Task;

        Named<Button>(window, "SceneScanCancel").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await panel.ScanFinished();

        Assert.True(sawCancel);
        Assert.False(panel.Scanning);
        Assert.False(Named<Border>(window, "SceneScanBar").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_host_that_throws_is_reported_and_the_bar_still_goes_away()
    {
        var host = new PanelHost { OnScan = (_, _) => throw new IOException("boom") };
        var (panel, window) = await ShownPanel(host);
        panel.StartSceneScan();
        await panel.ScanFinished();

        Assert.False(panel.Scanning);
        Assert.False(Named<Border>(window, "SceneScanBar").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Every_write_the_list_makes_tells_the_host_which_slots_it_touches_so_their_counts_are_dropped()
    {
        var host = new PanelHost();
        var (panel, window) = await ShownPanel(host);

        await panel.RenamePedalAsync(2, "Nuevo");
        await panel.SwapPedalAsync(1, 4);
        await panel.ClearPedalAsync(3);

        Assert.Equal([[2], [1, 4], [3]], host.Writes);
        window.Close();
    }

    // ---------- S5: the counts file ----------

    [Fact]
    public void A_missing_or_corrupt_file_reads_as_empty_without_an_error_and_can_be_written_over()
    {
        string path = TempFile();
        var file = new SceneBadgeFile(path);
        Assert.Empty(file.Load()); // missing

        foreach (string junk in new[] { "", "not json", "[1,2,3]", "{\"version\":1,\"slots\":[1]}", "{\"version\":1,\"slots\":{\"x\":{\"fingerprint\":\"a\",\"count\":8}}}", "\0\0\0" })
        {
            File.WriteAllText(path, junk);
            Assert.Empty(file.Load());
        }
        File.WriteAllBytes(path, new byte[2 * 1024 * 1024]); // far too large to be ours
        Assert.Empty(file.Load());

        file.Save(new Dictionary<int, SceneBadgeFile.Entry> { [3] = new("abc", 8) });
        Assert.Equal(new SceneBadgeFile.Entry("abc", 8), file.Load()[3]);
    }

    [Fact]
    public void Entries_that_make_no_sense_are_skipped_and_the_valid_ones_survive()
    {
        string path = TempFile();
        File.WriteAllText(path, """
            {"version":1,"slots":{
              "3":{"fingerprint":"aa","count":8},
              "300":{"fingerprint":"bb","count":8},
              "-1":{"fingerprint":"bb","count":8},
              "4":{"fingerprint":"","count":8},
              "5":{"fingerprint":"cc","count":0},
              "6":{"fingerprint":"dd","count":99},
              "7":{"fingerprint":"ee"},
              "8":"nope",
              "9":{"fingerprint":"ff","count":4}}}
            """);
        var loaded = new SceneBadgeFile(path).Load();
        Assert.Equal([3, 9], loaded.Keys.Order());
    }

    [Fact]
    public void Saving_creates_the_folder_and_leaves_no_temporary_file_behind()
    {
        string root = Path.Combine(Directory.CreateTempSubdirectory("gp200-scene-counts-").FullName, "GP200 Replica", "nested");
        string path = Path.Combine(root, "scene-counts.json");
        new SceneBadgeFile(path).Save(new Dictionary<int, SceneBadgeFile.Entry> { [0] = new("a", 4) });

        Assert.Equal(["scene-counts.json"], Directory.GetFiles(root).Select(Path.GetFileName));
    }

    [Fact]
    public void An_unwritable_location_is_swallowed_the_app_keeps_working()
    {
        string folder = Directory.CreateTempSubdirectory("gp200-scene-counts-").FullName;
        string blocker = Path.Combine(folder, "file");
        File.WriteAllText(blocker, "x"); // a file where a folder is needed
        var file = new SceneBadgeFile(Path.Combine(blocker, "scene-counts.json"));
        file.Save(new Dictionary<int, SceneBadgeFile.Entry> { [0] = new("a", 4) }); // must not throw
        Assert.Empty(file.Load());
    }

    [Fact]
    public void The_default_location_is_the_app_data_folder_with_its_historical_name_and_tests_never_use_it()
    {
        string real = SceneBadgeFile.UserPath;
        Assert.Equal("scene-counts.json", Path.GetFileName(real));
        Assert.Equal("GP200 Replica", Path.GetFileName(Path.GetDirectoryName(real)));
        Assert.NotEqual(real, SceneBadgeFile.DefaultPath); // the module initializer above redirects it for this assembly
    }

    // ---------- S5: the store and the file ----------

    static IReadOnlyList<PedalSlot> List(params (int Slot, string? Fingerprint, bool Empty)[] slots) =>
        slots.Select(s => new PedalSlot(s.Slot, s.Empty ? "" : $"Preset {s.Slot}", s.Empty, s.Fingerprint)).ToList();

    [Fact]
    public async Task Counts_are_remembered_with_the_slots_fingerprint_and_come_back_for_unchanged_slots_after_the_list_is_read()
    {
        string path = TempFile();
        var first = new SceneBadgeStore(new SceneBadgeFile(path));
        first.ListRead(List((0, "a0", false), (1, "a1", false), (2, "a2", false)));
        await first.ProbeAsync(() => Task.FromResult<SceneHead?>(new SceneHead(0, 8)));
        first.Observe(2, 4);

        var second = new SceneBadgeStore(new SceneBadgeFile(path));
        second.Restore();
        Assert.Empty(second.Counts); // nothing is shown until the list says the slots are unchanged
        second.ListRead(List((0, "a0", false), (1, "a1", false), (2, "a2", false)));

        Assert.Equal(new Dictionary<int, int> { [0] = 8, [2] = 4 }, second.Counts.ToDictionary(p => p.Key, p => p.Value));
    }

    [Fact]
    public void A_slot_whose_preset_changed_is_dropped_when_the_list_is_read_and_stays_dropped_in_the_file()
    {
        string path = TempFile();
        var first = new SceneBadgeStore(new SceneBadgeFile(path));
        first.ListRead(List((0, "a0", false), (1, "a1", false)));
        first.Observe(0, 8);
        first.Observe(1, 4);

        var second = new SceneBadgeStore(new SceneBadgeFile(path));
        second.Restore();
        int changes = 0;
        second.Changed += () => changes++;
        second.ListRead(List((0, "CHANGED", false), (1, "a1", false)));

        Assert.Equal([1], second.Counts.Keys);
        Assert.True(changes > 0);

        var third = new SceneBadgeStore(new SceneBadgeFile(path));
        third.Restore();
        third.ListRead(List((0, "a0", false), (1, "a1", false))); // even if the old bytes come back, slot 0 was forgotten
        Assert.Equal([1], third.Counts.Keys);
    }

    [Fact]
    public void A_slot_that_is_now_empty_or_missing_from_the_list_is_dropped()
    {
        string path = TempFile();
        var first = new SceneBadgeStore(new SceneBadgeFile(path));
        first.ListRead(List((0, "a0", false), (1, "a1", false), (2, "a2", false)));
        first.Observe(0, 8);
        first.Observe(1, 8);
        first.Observe(2, 8);

        var second = new SceneBadgeStore(new SceneBadgeFile(path));
        second.Restore();
        second.ListRead(List((0, "a0", true), (1, "a1", false))); // 0 was cleared, 2 is not in the list
        Assert.Equal([1], second.Counts.Keys);
    }

    [Fact]
    public void A_count_learned_without_a_fingerprint_is_shown_but_never_remembered()
    {
        string path = TempFile();
        var store = new SceneBadgeStore(new SceneBadgeFile(path));
        store.Observe(4, 8); // no list read yet: nothing to tie the count to
        Assert.Equal(8, store.Counts[4]);

        var other = new SceneBadgeStore(new SceneBadgeFile(path));
        other.Restore();
        other.ListRead(List((4, "x", false)));
        Assert.Empty(other.Counts);
    }

    [Fact]
    public void A_count_of_zero_forgets_the_slot_in_the_file()
    {
        string path = TempFile();
        var store = new SceneBadgeStore(new SceneBadgeFile(path));
        store.ListRead(List((0, "a0", false)));
        store.Observe(0, 8);
        store.Observe(0, 0); // the bank was removed

        var other = new SceneBadgeStore(new SceneBadgeFile(path));
        other.Restore();
        other.ListRead(List((0, "a0", false)));
        Assert.Empty(other.Counts);
    }

    [Fact]
    public void After_a_write_to_a_slot_its_count_is_dropped_even_when_the_preset_bytes_are_identical()
    {
        string path = TempFile();
        var store = new SceneBadgeStore(new SceneBadgeFile(path));
        store.ListRead(List((0, "a0", false), (1, "a1", false)));
        store.Observe(0, 8);
        store.Observe(1, 8);

        store.Wrote([1]); // a plain write clears the bank whatever the bytes are
        Assert.Equal([0], store.Counts.Keys);

        var other = new SceneBadgeStore(new SceneBadgeFile(path));
        other.Restore();
        other.ListRead(List((0, "a0", false), (1, "a1", false)));
        Assert.Equal([0], other.Counts.Keys);
    }

    [Fact]
    public void Forgetting_in_memory_on_connect_or_after_a_write_keeps_the_file_for_the_next_list_read()
    {
        string path = TempFile();
        var store = new SceneBadgeStore(new SceneBadgeFile(path));
        store.ListRead(List((0, "a0", false)));
        store.Observe(0, 8);

        store.Forget();
        Assert.Empty(store.Counts);
        store.ListRead(List((0, "a0", false)));
        Assert.Equal(8, store.Counts[0]); // unchanged slot: the remembered count is verified again
    }

    [Fact]
    public void A_corrupt_file_on_restore_starts_empty_and_the_store_keeps_working()
    {
        string path = TempFile();
        File.WriteAllText(path, "{{{ definitely not json");
        var store = new SceneBadgeStore(new SceneBadgeFile(path));
        store.Restore();
        store.ListRead(List((0, "a0", false)));
        Assert.Empty(store.Counts);

        store.Observe(0, 8); // and it can be saved over
        var other = new SceneBadgeStore(new SceneBadgeFile(path));
        other.Restore();
        other.ListRead(List((0, "a0", false)));
        Assert.Equal(8, other.Counts[0]);
    }

    [Fact]
    public async Task A_scan_remembers_every_slot_it_read_so_a_new_session_shows_them_without_scanning()
    {
        string path = TempFile();
        var store = new SceneBadgeStore(new SceneBadgeFile(path));
        store.ListRead(List((0, "a0", false), (1, "a1", false), (2, "a2", false)));
        var pedal = new FakeScanPedal(active: 0, new() { [1] = 8, [2] = 4 });
        await SceneScan.RunAsync([0, 1, 2], 0, pedal.Select, pedal.Read, store, null, () => true, default);

        var next = new SceneBadgeStore(new SceneBadgeFile(path));
        next.Restore();
        next.ListRead(List((0, "a0", false), (1, "a1", false), (2, "a2", false)));
        Assert.Equal(new Dictionary<int, int> { [1] = 8, [2] = 4 }, next.Counts.ToDictionary(p => p.Key, p => p.Value));
    }

    // ---------- S5: the fingerprint and the window ----------

    [Fact]
    public void The_fingerprint_is_stable_for_the_same_bytes_and_differs_when_one_byte_changes()
    {
        var bytes = new byte[1224];
        string first = SceneBadgeStore.Fingerprint(bytes);
        Assert.Equal(first, SceneBadgeStore.Fingerprint((byte[])bytes.Clone()));
        bytes[100] = 1;
        Assert.NotEqual(first, SceneBadgeStore.Fingerprint(bytes));
        Assert.Matches("^[0-9a-f]{64}$", first);
    }

    [AvaloniaFact]
    public void The_window_verifies_the_remembered_counts_against_the_list_it_just_read_and_ignores_writes_it_did_not_make()
    {
        string path = TempFile();
        new SceneBadgeFile(path).Save(new Dictionary<int, SceneBadgeFile.Entry> { [0] = new("fp0", 8), [1] = new("old", 4) });
        var window = new EditorWindow([], autoConnect: false);
        window.SceneBadgesForTest.UseFile(new SceneBadgeFile(path));
        window.SceneBadgesForTest.Restore();
        window.LibraryPanelForTest!.PedalSlots.AddRange([Slot(0), Slot(1)]);

        ((ILibraryHost)window).PedalListRead(changedOnPedal: false);

        Assert.Equal(new Dictionary<int, int> { [0] = 8 }, window.SceneBadgesForTest.Counts.ToDictionary(p => p.Key, p => p.Value));
        window.Close();
    }

    [AvaloniaFact]
    public void BankPedal_style_list_rows_carry_the_fingerprint_of_their_preset_bytes()
    {
        var window = new EditorWindow([], autoConnect: false);
        var doc = new PresetDocument(window.CurrentDocument!.ToBytes());
        window.Close();
        Assert.Equal(SceneBadgeStore.Fingerprint(doc.ToBytes()), SceneBadgeStore.Fingerprint(doc.ToBytes()));
        Assert.Equal(64, BankPedal.FingerprintOf(doc).Length);
        Assert.Equal(SceneBadgeStore.Fingerprint(doc.ToBytes()), BankPedal.FingerprintOf(doc));
    }
}
