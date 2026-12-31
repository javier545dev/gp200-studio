using System.Buffers.Binary;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/studio-scene-badges.md S1-S3: the pedal list marks the presets that have a Scene bank, from what the app has
/// read (one snapshot of the active preset), never by loading the 256 slots. Fakes only: no MIDI is opened here.
/// </summary>
[Collection("UiLanguage")]
public sealed class SceneBadgeTests
{
    sealed class FakePedal : IPedalBank
    {
        public Task<IReadOnlyList<PedalSlot>> ReadAllAsync() =>
            Task.FromResult<IReadOnlyList<PedalSlot>>(Enumerable.Range(0, 256).Select(i => new PedalSlot(i, i < 8 && i != 5 ? $"Preset {i}" : "", i >= 8 || i == 5)).ToList());
        public Task<bool> IsEmptyAsync(int slot) => Task.FromResult(slot >= 8 || slot == 5);
        public Task<byte[]> ReadAsync(int slot) => Task.FromResult(new byte[1224]);
        public Task RenameAsync(int slot, string name) => Task.CompletedTask;
        public Task CopyAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task SwapAsync(int first, int second) => Task.CompletedTask;
        public Task ClearAsync(int slot) => Task.CompletedTask;
        public Task CopyBankAsync(int source, int destination, bool move) => Task.CompletedTask;
        public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets) => Task.CompletedTask;
        public Task<PedalSlot> ReadSlotAsync(int slot) => Task.FromResult(new PedalSlot(slot, $"Preset {slot}", slot >= 8 || slot == 5));
    }

    sealed class Host(IPedalBank? pedal) : ILibraryHost
    {
        public Dictionary<int, int> Counts { get; } = [];
        public int ListReads { get; private set; }
        public bool? LastChangedOnPedal { get; private set; }
        public IPedalBank? Pedal { get; set; } = pedal;
        public string BackupRoot => "/tmp/gp200-scene-badges-unused";
        public string AutomaticBackupFolder => "/tmp/auto-backups";
        public bool Busy => false;
        public bool SupportsBankMove => true;
        public bool SuggestStock => false;
        public IReadOnlyDictionary<int, int> SceneCounts => Counts;
        public void PedalListRead(bool changedOnPedal) { ListReads++; LastChangedOnPedal = changedOnPedal; }
        public Task AfterPedalWriteAsync() => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string message) => Task.FromResult(true);
        public Task<int?> AskSlotAsync(string title) => Task.FromResult<int?>(null);
        public void Announce(string message) { }
        public Task SwitchToStockAsync() => Task.CompletedTask;
        public Task<DeviceBackupParts> ReadDevicePartsAsync() => Task.FromResult(new DeviceBackupParts(null, null, "fake"));
        public Task<string?> ChooseBackupAsync(IReadOnlyList<BackupChoice> choices) => Task.FromResult<string?>(null);
    }

    static (LibraryPanel Panel, Window Window) Shown(Host host)
    {
        var panel = new LibraryPanel(host);
        var window = new Window { Width = 288, Height = 900, Content = panel };
        window.Show();
        return (panel, window);
    }

    static Border Row(Window window, int slot) =>
        window.GetLogicalDescendants().OfType<Border>().Single(b => b.Name == $"Slot{slot}");

    static Control? Badge(Control row) => row.GetLogicalDescendants().OfType<Control>().SingleOrDefault(c => c.Name == "SceneBadge");

    static string? BadgeCount(Control row) => Badge(row)?.GetLogicalDescendants().OfType<TextBlock>().SingleOrDefault()?.Text;

    // ---------- the badge on the pedal rows (S1) ----------

    [AvaloniaFact]
    public async Task Only_rows_with_a_scene_bank_show_the_badge_with_the_count_and_empty_slots_never()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(new FakePedal());
        host.Counts[0] = 8;
        host.Counts[2] = 4;
        host.Counts[20] = 8; // not in an open bank: no row to paint
        var (panel, window) = Shown(host);
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();

        Assert.Equal("8", BadgeCount(Row(window, 0)));
        Assert.Equal("4", BadgeCount(Row(window, 2)));
        Assert.Null(Badge(Row(window, 1)));
        Assert.Null(Badge(Row(window, 3)));
        Assert.NotNull(Badge(Row(window, 0))!.GetLogicalDescendants().OfType<Avalonia.Controls.Shapes.Path>().SingleOrDefault());
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_empty_slot_keeps_no_badge_even_if_the_source_still_remembers_scenes_for_it()
    {
        var host = new Host(new FakePedal());
        host.Counts[5] = 8; // 02-B is empty on the pedal
        host.Counts[4] = 4;
        var (panel, window) = Shown(host);
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();

        Assert.Null(Badge(Row(window, 5)));
        Assert.Equal("4", BadgeCount(Row(window, 4)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_tooltip_reads_N_escenas_in_Spanish_and_N_scenes_in_English()
    {
        try
        {
            foreach (var (language, expected) in new[] { ("es", "8 escenas"), ("en", "8 scenes") })
            {
                MacText.SetLanguage(language, persist: false);
                var host = new Host(new FakePedal());
                host.Counts[0] = 8;
                var (panel, window) = Shown(host);
                panel.ShowSource(pedal: true);
                await panel.RefreshPedalAsync();
                window.UpdateLayout();
                Assert.Equal(expected, ToolTip.GetTip(Badge(Row(window, 0))!));
                window.Close();
            }
        }
        finally { MacText.SetLanguage("es", persist: false); }
    }

    [AvaloniaFact]
    public async Task The_badge_follows_the_source_when_the_panel_is_told_it_changed()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(new FakePedal());
        var (panel, window) = Shown(host);
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        Assert.Null(Badge(Row(window, 1)));

        // A scene bank was created on 01-B: the window tells the panel, only that row gains the badge.
        host.Counts[1] = 8;
        panel.RefreshSceneBadges();
        window.UpdateLayout();
        Assert.Equal("8", BadgeCount(Row(window, 1)));
        Assert.Null(Badge(Row(window, 0)));

        // The bank was removed again.
        host.Counts.Remove(1);
        panel.RefreshSceneBadges();
        window.UpdateLayout();
        Assert.Null(Badge(Row(window, 1)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_list_refresh_tells_the_host_and_repaints_the_badges_it_reports()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(new FakePedal());
        var (panel, window) = Shown(host);
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        int before = host.ListReads;
        Assert.True(before >= 1);

        host.Counts[3] = 4;
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        Assert.Equal(before + 1, host.ListReads);
        Assert.False(host.LastChangedOnPedal);
        Assert.Equal("4", BadgeCount(Row(window, 3)));

        // The pedal changed its presets on its own: the host is told the counts it holds may be stale.
        panel.MarkPedalStale();
        await panel.RefreshPedalAsync();
        Assert.True(host.LastChangedOnPedal);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Offline_the_remembered_list_shows_no_badges_and_no_error()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(new FakePedal());
        host.Counts[0] = 8;
        var (panel, window) = Shown(host);
        panel.ShowSource(pedal: true);
        await panel.RefreshPedalAsync();
        window.UpdateLayout();
        Assert.NotNull(Badge(Row(window, 0)));

        host.Pedal = null; // disconnected: the list stays greyed, the scene data is not trusted
        panel.RefreshSceneBadges();
        window.UpdateLayout();
        Assert.Null(Badge(Row(window, 0)));
        await panel.RefreshPedalAsync(); // an offline refresh keeps the old list and must not throw
        Assert.Null(Badge(Row(window, 0)));
        window.Close();
    }

    [AvaloniaFact]
    public void A_host_without_scene_support_reports_nothing_so_stock_firmware_shows_no_badges()
    {
        // ILibraryHost.SceneCounts has an empty default: a host that never reports scenes paints no badge.
        var window = new EditorWindow([], autoConnect: false);
        var host = (ILibraryHost)window;
        window.SceneBadgesForTest.Observe(0, 8);
        Assert.Empty(host.SceneCounts); // not connected (and a stock pedal has Firmware.Scenes disabled)
    }

    // ---------- the list on this Mac ----------

    [AvaloniaFact]
    public void Rows_on_this_Mac_show_the_badge_when_the_file_carries_scenes()
    {
        MacText.SetLanguage("es", persist: false);
        var panel = new LibraryPanel(new Host(null));
        var window = new Window { Width = 288, Height = 900, Content = panel };
        window.Show();
        panel.ShowSource(pedal: false);
        panel.SetLocal(
        [
            new LocalPreset("a", ".prst", "Con escenas", false, DateTime.Now, false, Scenes: 8),
            new LocalPreset("b", ".prst", "Sin escenas", false, DateTime.Now, false),
        ], current: null);
        window.UpdateLayout();

        var rows = window.GetVisualDescendants().OfType<ListBoxItem>().ToList();
        Assert.Equal("8", BadgeCount(rows[0]));
        Assert.Null(Badge(rows[1]));
        Assert.Equal("8 escenas", ToolTip.GetTip(Badge(rows[0])!));
        window.Close();
    }

    // ---------- the store: what the app has read (S2) ----------

    [Fact]
    public async Task Probing_the_active_preset_records_its_count_and_a_later_read_replaces_it()
    {
        var store = new SceneBadgeStore();
        int changes = 0;
        store.Changed += () => changes++;

        Assert.True(await store.ProbeAsync(() => Task.FromResult<SceneHead?>(new SceneHead(0, 8))));
        Assert.Equal(8, store.Counts[0]);
        Assert.Equal(1, changes);

        Assert.False(await store.ProbeAsync(() => Task.FromResult<SceneHead?>(new SceneHead(0, 8)))); // same answer: nothing to repaint
        Assert.Equal(1, changes);

        Assert.True(await store.ProbeAsync(() => Task.FromResult<SceneHead?>(new SceneHead(0, 0)))); // the bank is gone
        Assert.False(store.Counts.ContainsKey(0));
        Assert.Equal(2, changes);

        // Other slots read earlier stay known until something invalidates them.
        await store.ProbeAsync(() => Task.FromResult<SceneHead?>(new SceneHead(5, 4)));
        await store.ProbeAsync(() => Task.FromResult<SceneHead?>(new SceneHead(6, 8)));
        Assert.Equal([5, 6], store.Counts.Keys.Order());
    }

    [Fact]
    public async Task A_probe_is_due_when_the_active_slot_changed_or_the_data_was_marked_stale()
    {
        var store = new SceneBadgeStore();
        Assert.True(store.NeedsProbe(0));
        await store.ProbeAsync(() => Task.FromResult<SceneHead?>(new SceneHead(0, 8)));
        Assert.False(store.NeedsProbe(0));
        Assert.True(store.NeedsProbe(1)); // another preset became active
        Assert.False(store.NeedsProbe(null)); // nothing active: nothing to read

        store.MarkDirty(); // a scene command or a write the app knows about
        Assert.True(store.NeedsProbe(0));
        await store.ProbeAsync(() => Task.FromResult<SceneHead?>(new SceneHead(0, 8)));
        Assert.False(store.NeedsProbe(0));
    }

    [Fact]
    public async Task Forget_drops_everything_and_a_failed_or_missing_read_changes_nothing()
    {
        var store = new SceneBadgeStore();
        await store.ProbeAsync(() => Task.FromResult<SceneHead?>(new SceneHead(2, 8)));
        Assert.False(await store.ProbeAsync(() => Task.FromResult<SceneHead?>(null))); // firmware without the service
        Assert.Equal(8, store.Counts[2]);
        await Assert.ThrowsAsync<IOException>(() => store.ProbeAsync(() => throw new IOException("busy")));
        Assert.Equal(8, store.Counts[2]);

        int changes = 0;
        store.Changed += () => changes++;
        store.Forget();
        Assert.Empty(store.Counts);
        Assert.Equal(1, changes);
        store.Forget();
        Assert.Equal(1, changes);
        Assert.True(store.NeedsProbe(2));
    }

    // ---------- reading the count from a real snapshot layout ----------

    static uint Crc(byte[] p)
    {
        uint c = uint.MaxValue;
        for (int i = 0; i < p.Length; i++)
        {
            c ^= i is >= 36 and < 40 ? (byte)0 : p[i];
            for (int b = 0; b < 8; b++) c = (c >> 1) ^ ((0u - (c & 1)) & 0xedb88320);
        }
        return ~c;
    }

    static void Put(byte[] p, int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(at), value);

    /// <summary>The header the firmware sends (Mx42SceneSnapshot): legacy 4144 B (A-D) or wide 6800 B (A-H).</summary>
    static byte[] Snapshot(int slot, bool wide, bool hasScenes)
    {
        var p = new byte[wide ? 6800 : 4144];
        Put(p, 0, wide ? 0x3253424du : 0x3153424du);
        Put(p, 4, wide ? 2u : 1u);
        Put(p, 8, (uint)p.Length);
        Put(p, 16, (uint)slot);
        Put(p, 20, 3);
        Put(p, 24, wide ? 255u : hasScenes ? 15u : 0u);
        Put(p, 28, 255);
        Put(p, 32, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(64), (ushort)slot);
        Put(p, 36, Crc(p));
        return p;
    }

    [Fact]
    public void The_count_comes_from_the_snapshot_header_four_for_A_to_D_eight_for_A_to_H_none_without_a_bank()
    {
        Assert.Equal(4, SceneBadgeStore.CountOf(new Mx42SceneSnapshot(Snapshot(3, wide: false, hasScenes: true))));
        Assert.Equal(8, SceneBadgeStore.CountOf(new Mx42SceneSnapshot(Snapshot(0, wide: true, hasScenes: true))));
        Assert.Equal(0, SceneBadgeStore.CountOf(new Mx42SceneSnapshot(Snapshot(7, wide: false, hasScenes: false))));
    }

    [Fact]
    public void A_scene_file_on_this_Mac_reports_its_count_and_anything_else_reports_none()
    {
        string folder = Directory.CreateTempSubdirectory("gp200-scene-badges-").FullName;
        try
        {
            string File(string name, byte[] snapshot, bool envelope)
            {
                var bundle = new Mx42PresetBundle("gp200-mx42-scene-preset/v1", new byte[1224], new byte[1224], snapshot, "");
                string path = Path.Combine(folder, name);
                System.IO.File.WriteAllText(path, envelope
                    ? JsonSerializer.Serialize(new ScenePresetBundle("gp200-mx42-scene-envelope/v1", "MX42", new byte[1224], [], "") { Mx42 = bundle })
                    : JsonSerializer.Serialize(bundle));
                return path;
            }

            Assert.Equal(8, SceneBadgeStore.CountInFile(File("wide.gpscene", Snapshot(0, wide: true, hasScenes: true), envelope: false)));
            Assert.Equal(4, SceneBadgeStore.CountInFile(File("legacy.gpscene", Snapshot(1, wide: false, hasScenes: true), envelope: true)));
            Assert.Equal(0, SceneBadgeStore.CountInFile(File("none.gpscene", Snapshot(2, wide: false, hasScenes: false), envelope: false)));

            string junk = Path.Combine(folder, "junk.gpscene");
            System.IO.File.WriteAllText(junk, "not json");
            Assert.Equal(0, SceneBadgeStore.CountInFile(junk));
            Assert.Equal(0, SceneBadgeStore.CountInFile(Path.Combine(folder, "missing.gpscene")));
            Assert.Equal(0, SceneBadgeStore.CountInFile(Path.Combine(folder, "preset.prst")));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
