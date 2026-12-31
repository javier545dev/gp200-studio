using System.Buffers.Binary;
using System.Text;
using Xunit;
using static Gp200.Replica.SyncSupport;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/roadmap-songs-live.md S9 / T12, review advisories on the production host: an IR only counts as sent when the catalog
/// confirmation says it landed, a failed inventory read marks only the items that depend on it, and the full backup the run makes
/// does not depend on the library panel. A fake device stands in for MIDI (nothing here opens it).
/// </summary>
[Collection("UiLanguage")]
public sealed class SyncHostTests : IDisposable
{
    readonly string original = UiText.Language;

    public SyncHostTests() => MacText.SetLanguage("es", persist: false);
    public void Dispose() => UiText.Language = original;

    // ---------- fakes ----------

    static byte[] Wav()
    {
        const int frames = 1024;
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            int data = frames * 2;
            writer.Write("RIFF"u8.ToArray()); writer.Write(36 + data); writer.Write("WAVE"u8.ToArray());
            writer.Write("fmt "u8.ToArray()); writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(44100);
            writer.Write(44100 * 2); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8.ToArray()); writer.Write(data);
            for (int i = 0; i < frames; i++) writer.Write((short)(i == 0 ? 20000 : 1000 - i % 2000));
        }
        return stream.ToArray();
    }

    static IReadOnlyList<WireRecord> EmptyIrCatalog() =>
    [
        .. Enumerable.Range(0, 20).Select(slot =>
        {
            var value = new byte[24];
            BinaryPrimitives.WriteUInt16LittleEndian(value, (ushort)slot);
            BinaryPrimitives.WriteUInt16LittleEndian(value.AsSpan(2), 1);   // state 1 = empty
            return new WireRecord(0x1009, value);
        }),
    ];

    sealed class FakeDevice
    {
        public bool NamSupported { get; set; } = true;
        public Exception? IrCatalogError { get; set; }
        public Exception? NamError { get; set; }
        public Exception? GlobalsError { get; set; }
        public Func<int, string, IrSlot> Confirm { get; set; } = (slot, name) => new IrSlot(slot, 0, 1, name);
        public List<string> Calls { get; } = [];

        public PedalSyncDevice Build() => new(
            NamSupported: () => NamSupported,
            ReadIrCatalog: () => IrCatalogError is { } error ? Task.FromException<IReadOnlyList<WireRecord>>(error) : Task.FromResult(EmptyIrCatalog()),
            SendIr: _ => { Calls.Add("send-ir"); return Task.CompletedTask; },
            ConfirmIr: (slot, name) => { Calls.Add("confirm-ir"); return Task.FromResult(Confirm(slot, name)); },
            ReadNam: () => NamError is { } error ? Task.FromException<IReadOnlyList<NamSlotName>>(error)
                : Task.FromResult<IReadOnlyList<NamSlotName>>([.. Enumerable.Range(1, 32).Select(i => new NamSlotName(i, false, ""))]),
            ReadGlobals: () => GlobalsError is { } error ? Task.FromException<IReadOnlyDictionary<int, int>>(error)
                : Task.FromResult<IReadOnlyDictionary<int, int>>(new Dictionary<int, int> { [3] = 0 }));
    }

    sealed class FakeLibraryHost(IPedalBank? pedal, string root, bool busy = false) : ILibraryHost
    {
        public List<string> Messages { get; } = [];
        public Exception? PartsError { get; set; }
        public IPedalBank? Pedal => pedal;
        public string BackupRoot => root;
        public string AutomaticBackupFolder => root;
        public bool Busy => busy;
        public bool SupportsBankMove => false;
        public Task AfterPedalWriteAsync() => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string message) => Task.FromResult(true);
        public Task<int?> AskSlotAsync(string title) => Task.FromResult<int?>(null);
        public void Announce(string message) => Messages.Add(message);
        public bool SuggestStock => false;
        public Task SwitchToStockAsync() => Task.CompletedTask;
        public Task<DeviceBackupParts> ReadDevicePartsAsync() => PartsError is { } error ? Task.FromException<DeviceBackupParts>(error) : Task.FromResult(new DeviceBackupParts(null, null, "sin lectura"));
        public Task<string?> ChooseBackupAsync(IReadOnlyList<BackupChoice> choices) => Task.FromResult<string?>(null);
    }

    static (SyncQueue Queue, PedalSyncHost Host, FakeBank Bank, List<string> Backups) Setup(FakeDevice device, FakeBank? bank = null)
    {
        bank ??= new FakeBank(Pedal([Slot(3, "Hay algo")]).Presets!);
        var backups = new List<string>();
        var host = new PedalSyncHost(
            new PedalSyncPorts(() => true, () => false, () => bank, _ => Task.FromResult(true), () => { backups.Add("backup"); return Task.FromResult<string?>("/tmp/b"); }, _ => { }, () => Task.CompletedTask),
            device.Build());
        return (new SyncQueue(TempRoot()), host, bank, backups);
    }

    static SyncDraft IrWav(int slot, string name) => new(SyncKind.Ir, SyncSource.App, slot, name, Payload: Wav());

    // ---------- R3: the IR confirmation is the result ----------

    [Fact]
    public async Task An_IR_the_catalog_does_not_show_as_loaded_fails_the_item_with_a_reason_and_it_stays_in_the_queue()
    {
        var device = new FakeDevice { Confirm = (slot, name) => new IrSlot(slot, 1, 0, "") };   // state 1 = the slot is still empty
        var (queue, host, _, _) = Setup(device);
        var item = queue.Add(IrWav(2, "Mi IR"));

        var result = await new SyncRunner(queue, host).RunAsync([new SyncChoice(item.Id)]);

        Assert.Equal(["send-ir", "confirm-ir"], device.Calls);
        var failure = Assert.Single(result.Failed);
        Assert.False(string.IsNullOrWhiteSpace(failure.Reason));
        Assert.Empty(result.Sent);
        Assert.Single(queue.Items());
    }

    [Fact]
    public async Task An_IR_confirmed_under_another_name_or_slot_is_not_a_success_either()
    {
        foreach (Func<int, string, IrSlot> confirm in new Func<int, string, IrSlot>[]
        {
            (slot, name) => new IrSlot(slot, 0, 1, "Otro nombre"),
            (slot, name) => new IrSlot(slot + 1, 0, 1, name),
        })
        {
            var (queue, host, _, _) = Setup(new FakeDevice { Confirm = confirm });
            var item = queue.Add(IrWav(2, "Mi IR"));

            await Assert.ThrowsAsync<IOException>(() => host.WriteAsync(new SyncWrite(item, queue.ReadPayload(item), null)));
        }
    }

    [Fact]
    public async Task An_IR_the_catalog_confirms_is_sent_and_leaves_the_queue()
    {
        var device = new FakeDevice();
        var (queue, host, _, _) = Setup(device);
        var item = queue.Add(IrWav(2, "Mi IR"));

        var result = await new SyncRunner(queue, host).RunAsync([new SyncChoice(item.Id)]);

        Assert.Equal(item.Id, Assert.Single(result.Sent).Id);
        Assert.Empty(result.Failed);
        Assert.Empty(queue.Items());
    }

    // ---------- R4: a failed read only marks what depends on it ----------

    [Fact]
    public async Task A_failed_IR_catalog_or_NAM_read_marks_only_those_items_and_presets_and_settings_still_send()
    {
        var device = new FakeDevice { IrCatalogError = new IOException("catálogo IR caído"), NamError = new IOException("NAM caído") };
        var (queue, host, bank, _) = Setup(device);
        var preset = queue.Add(PresetDraft(5, "Nuevo"));
        var ir = queue.Add(IrWav(2, "Mi IR"));
        var nam = queue.Add(NamDraft(3, "Mi NAM"));
        var setting = queue.Add(SettingDraft(3, 1));

        var snapshot = await host.ReadSnapshotAsync([SyncKind.Preset, SyncKind.Ir, SyncKind.Nam, SyncKind.Setting]);

        Assert.Equal(256, snapshot.Presets!.Count);
        Assert.NotNull(snapshot.Globals);
        Assert.Null(snapshot.Ir);
        Assert.Null(snapshot.Nam);
        var byId = SyncPlanner.Evaluate(queue.Items(), snapshot).ToDictionary(e => e.Item.Id);
        Assert.Equal(SyncStatus.Ready, byId[preset.Id].Status);
        Assert.Equal(SyncStatus.Ready, byId[setting.Id].Status);
        Assert.Equal(SyncStatus.Invalid, byId[ir.Id].Status);
        Assert.Contains("catálogo IR caído", byId[ir.Id].Reason);
        Assert.Equal(SyncStatus.Invalid, byId[nam.Id].Status);
        Assert.Contains("NAM caído", byId[nam.Id].Reason);

        // End to end through the runner: the preset goes out, the two others are skipped with their reason and stay queued.
        var result = await new SyncRunner(queue, host).RunAsync([new SyncChoice(preset.Id), new SyncChoice(ir.Id), new SyncChoice(nam.Id)]);

        Assert.Null(result.Refusal);
        Assert.Equal(preset.Id, Assert.Single(result.Sent).Id);
        Assert.Equal(2, result.Skipped.Count);
        Assert.Single(bank.Replaced);
        Assert.Equal([ir.Id, nam.Id, setting.Id], queue.Items().Select(i => i.Id).Where(id => id != preset.Id).ToList());
    }

    [Fact]
    public async Task A_failed_settings_read_marks_only_the_settings_and_a_failed_preset_list_only_the_presets()
    {
        var (queue, host, _, _) = Setup(new FakeDevice { GlobalsError = new IOException("ajustes caídos") });
        var preset = queue.Add(PresetDraft(5, "Nuevo"));
        var setting = queue.Add(SettingDraft(3, 1));

        var snapshot = await host.ReadSnapshotAsync([SyncKind.Preset, SyncKind.Setting]);
        var byId = SyncPlanner.Evaluate(queue.Items(), snapshot).ToDictionary(e => e.Item.Id);

        Assert.Equal(SyncStatus.Ready, byId[preset.Id].Status);
        Assert.Equal(SyncStatus.Invalid, byId[setting.Id].Status);
        Assert.Contains("ajustes caídos", byId[setting.Id].Reason);

        var noList = new PedalSyncHost(
            new PedalSyncPorts(() => true, () => false, () => null, _ => Task.FromResult(true), () => Task.FromResult<string?>("b"), _ => { }, () => Task.CompletedTask),
            new FakeDevice().Build());
        var ir = queue.Add(IrWav(2, "Mi IR"));
        var partial = await noList.ReadSnapshotAsync([SyncKind.Preset, SyncKind.Ir]);
        var evaluations = SyncPlanner.Evaluate(queue.Items(), partial).ToDictionary(e => e.Item.Id);
        Assert.Equal(SyncStatus.Invalid, evaluations[preset.Id].Status);
        Assert.Equal(SyncStatus.Ready, evaluations[ir.Id].Status);
    }

    // ---------- R3: the full backup does not need the library panel ----------

    [Fact]
    public async Task The_sync_backup_writes_the_full_backup_from_the_host_alone_even_while_the_sync_area_marks_the_window_busy()
    {
        string root = Path.Combine(Track(Directory.CreateTempSubdirectory("gp200-sync-backup-").FullName), "GP200 Respaldos");
        var library = new FakeLibraryHost(new FakeBank(Pedal([Slot(3, "Hay algo")]).Presets!), root, busy: true);

        string? folder = await SyncBackup.RunAsync(library);

        Assert.NotNull(folder);
        Assert.Equal(root, Path.GetDirectoryName(folder));
        Assert.True(DateTime.TryParseExact(Path.GetFileName(folder), "yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _));
        Assert.Equal(256, Directory.GetFiles(folder!, "*.prst").Length);
        Assert.True(File.Exists(Path.Combine(folder!, FullBackup.ManifestFile)));
        Assert.Contains(library.Messages, m => m.Contains(folder!));
    }

    [Fact]
    public async Task The_sync_backup_is_null_without_a_connected_pedal_and_a_run_then_sends_nothing()
    {
        string root = Path.Combine(Track(Directory.CreateTempSubdirectory("gp200-sync-backup-").FullName), "GP200 Respaldos");
        var library = new FakeLibraryHost(null, root);
        Assert.Null(await SyncBackup.RunAsync(library));
        Assert.False(Directory.Exists(root));

        var bank = new FakeBank(Pedal().Presets!);
        var host = new PedalSyncHost(
            new PedalSyncPorts(() => true, () => false, () => bank, _ => Task.FromResult(true), () => SyncBackup.RunAsync(library), _ => { }, () => Task.CompletedTask),
            new FakeDevice().Build());
        var queue = new SyncQueue(TempRoot());
        var item = queue.Add(PresetDraft(5, "Nuevo"));

        var result = await new SyncRunner(queue, host).RunAsync([new SyncChoice(item.Id)]);

        Assert.NotNull(result.Refusal);
        Assert.Empty(bank.Replaced);
        Assert.Single(queue.Items());
    }

    [Fact]
    public async Task A_run_through_the_production_backup_path_backs_up_then_sends()
    {
        string root = Path.Combine(Track(Directory.CreateTempSubdirectory("gp200-sync-backup-").FullName), "GP200 Respaldos");
        var bank = new FakeBank(Pedal([Slot(3, "Hay algo")]).Presets!);
        var library = new FakeLibraryHost(bank, root, busy: true);
        var host = new PedalSyncHost(
            new PedalSyncPorts(() => true, () => false, () => bank, _ => Task.FromResult(true), () => SyncBackup.RunAsync(library), _ => { }, () => Task.CompletedTask),
            new FakeDevice().Build());
        var queue = new SyncQueue(TempRoot());
        var item = queue.Add(PresetDraft(5, "Nuevo"));

        var result = await new SyncRunner(queue, host).RunAsync([new SyncChoice(item.Id)]);

        Assert.Null(result.Refusal);
        Assert.NotNull(result.BackupFolder);
        Assert.Equal(256, Directory.GetFiles(result.BackupFolder!, "*.prst").Length);
        Assert.Equal(item.Id, Assert.Single(result.Sent).Id);
        Assert.Single(bank.Replaced);
    }
}
