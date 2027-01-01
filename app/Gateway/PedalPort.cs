// Our own (odd/tasks/agent-gateway.md S1): what the gateway needs from the pedal. The real link is the editor's own
// connect/detect/bank code (Studio/Device/PedalDevice, BankPedal over upstream BankService); tests replace it with fakes.
namespace Gp200.Replica.Gateway;

internal interface IPedalLink
{
    /// <summary>A GP-200 is enumerated on USB (nothing is opened).</summary>
    bool DeviceAvailable();
    /// <summary>Connects like the editor does (identity, state, active preset, HELLO detection).</summary>
    Task<IPedalSession> OpenAsync();
}

/// <summary>One connected session; disposing it releases the live session state.</summary>
internal interface IPedalSession : IAsyncDisposable
{
    DetectedFirmware Detected { get; }
    /// <summary>The catalog this process uses (the editor preferences' profile: Stock or MX42).</summary>
    Catalog Catalog { get; }
    int ActiveSlot { get; }
    string ActiveName { get; }
    /// <summary>The editor's bank operations (BankService makes its own backup before each write).</summary>
    IPedalBank Bank { get; }
    Task<DeviceBackupParts> ReadPartsAsync();
    /// <summary>The Scene bank service (S10), or null when the firmware has no complete Scene snapshot/restore.</summary>
    IPedalScenes? Scenes { get; }
    /// <summary>The active preset as the pedal plays it now, and live (unsaved) edits on it (S11).</summary>
    IPedalLive Live { get; }
    /// <summary>The drum grid's services (S12): Custom Drum Live (RAM pattern) and Drum Bank (stored patterns).</summary>
    IPedalDrums Drums { get; }
    /// <summary>IR and SnapTone slots (S14): catalogs and the app's upload paths.</summary>
    IPedalResources Resources { get; }
    /// <summary>Global settings, EQ, footswitch and drum state records (S15, S12) through upstream DeviceSettings.</summary>
    IPedalSettings Settings { get; }
}

/// <summary>The drum grid's host operations (Mac DrumPedal over upstream DrumLive). Patterns travel encoded.</summary>
internal interface IPedalDrums
{
    /// <summary>Probes Drum Live and reads the active pattern in RAM; NotSupportedException without the firmware.</summary>
    Task<DrumLiveState> ConnectAsync();
    /// <summary>Known after ConnectAsync: the firmware stores patterns (Drum Bank).</summary>
    bool SupportsBank { get; }
    /// <summary>Throws NotSupportedException when a retimed pattern needs the Drum Length firmware and it is missing.</summary>
    void RequireLengthSupport(bool retimed);
    Task<byte[][]> ReadBankAsync(int[] lengths);
    /// <summary>Selects the active pattern (0-99) and returns it and the drum tempo.</summary>
    Task<(DrumLiveState Pattern, int Bpm)> SelectAsync(int slot);
    /// <summary>Replaces the active pattern in RAM (not stored) and returns the readback.</summary>
    Task<DrumLiveState> WriteAsync(DrumLiveState before, byte[] pattern);
    Task<bool> PlayAsync(DrumLiveState before, bool on);
    /// <summary>Stores the bank; confirm gets the number of changed patterns, false sends nothing.</summary>
    Task<bool> WriteBankAsync(byte[][] patterns, int[] lengths, Func<int, bool> confirm);
}

/// <summary>The IR and SnapTone catalogs and uploads, as the app's IR and SnapTone areas do them.</summary>
internal interface IPedalResources
{
    Task<IReadOnlyList<IrSlot>> ReadIrAsync();
    /// <summary>One IR record (import or delete) through the app's IR transport.</summary>
    Task SendIrAsync(WireRecord record);
    Task<IReadOnlyList<SnapToneSlot>> ReadSnapToneAsync();
    /// <summary>The 32 installed NAM slots (occupied, name); NotSupportedException when the firmware does not report NAM names (S2 of gateway-presets-resources).</summary>
    Task<IReadOnlyList<NamSlotName>> ReadNamAsync();
    /// <summary>Uploads a CLO (upstream SnapToneImportService confirms the catalog itself); its job folder goes under work.</summary>
    Task LoadSnapToneAsync(string clo, string work, int slot, string name);
    /// <summary>
    /// Uploads a NAM model file to NAM <paramref name="slot"/> (0-31) through the app's loader (upstream Mx42NamService.Upload: its own
    /// preflight, recovery folder and full physical readback) and returns that recovery folder (S5 of gateway-presets-resources).
    /// </summary>
    Task<string> UploadNamAsync(string nam, int slot, string name);
}

/// <summary>Upstream DeviceSettings: the state records and one verified change.</summary>
internal interface IPedalSettings
{
    Task<IReadOnlyList<WireRecord>> ReadAsync();
    /// <summary>Sends the change (unless already set) and returns the records read after it; throws if they do not confirm it.</summary>
    Task<IReadOnlyList<WireRecord>> ApplyAsync(DeviceSettingChange change);
    /// <summary>
    /// The footswitch ON/OFF colors (Custom 0.8.5, firmware-0.8.5 T3); null when the firmware has none (Custom 0.8.4, Stock). Asked exactly as
    /// upstream does: only on a universal Custom pedal whose Scene FS table is ready with 22 assignments.
    /// </summary>
    Task<PedalFootswitchColors?> ReadColorsAsync();
    /// <summary>Upstream's color write (re-read, backup, a single send, acknowledgement, fresh readback); throws if the readback does not confirm it.</summary>
    Task<PedalFootswitchColors> ApplyColorsAsync(PedalFootswitchColors before, byte[] pairs);
}

/// <summary>A Scene bank as the gateway handles it: the .gpscene file, the stored (BASE) preset it carries, and its view.</summary>
internal sealed record SceneBank(byte[] File, byte[] Stored, SceneBankView View);

/// <summary>The first bank of a preset without Scenes (S2): the bank, the scene-memory bytes it needs and the pedal's limit (S4).</summary>
internal sealed record FirstScenes(SceneBank Bank, int Bytes, int Limit);

/// <summary>The editor's Scene bank transactions (upstream Mx42PresetTransactions export/import) and bundle helpers.</summary>
internal interface IPedalScenes
{
    /// <summary>The Scene bank of a stored preset (upstream export; the active preset is restored afterwards).</summary>
    Task<SceneBank> ReadAsync(int slot);
    SceneBank Parse(byte[] file);
    /// <summary>The bank rebuilt around the preset the pedal stored (same blocks): Scenes kept, BASE = stored.</summary>
    SceneBank Rebase(SceneBank bank, byte[] stored);
    /// <summary>
    /// The bank the app builds on its first capture for a preset without Scenes (upstream Seed + Capture, LIVE = stored):
    /// <paramref name="count"/> Scenes, each a copy of BASE (= <paramref name="stored"/>). Nothing is sent to the pedal.
    /// </summary>
    FirstScenes CreateFirst(SceneBank bank, byte[] stored, int count);
    /// <summary>
    /// <see cref="CreateFirst"/> for a preset that REPLACES the slot's: <paramref name="bank"/> may already hold Scenes (they are dropped, the
    /// journal keeps them), and the new bank is built around <paramref name="stored"/> (load_song).
    /// </summary>
    FirstScenes CreateFresh(SceneBank bank, byte[] stored, int count);
    /// <summary>The scene memory a bank needs (the app's SC10 estimate) and the pedal's limit.</summary>
    (int Bytes, int Limit) Size(SceneBank bank);
    /// <summary>One Scene (0 = A) with new owned values and block switches.</summary>
    SceneBank WithScene(SceneBank bank, int scene, IReadOnlyList<(int Module, int Slot, float Value)> values, IReadOnlyList<(int Module, bool Enabled)> switches);
    /// <summary>
    /// One Scene's name (Custom 0.8.5): <paramref name="id"/> is the firmware's word (0 = the letter alone, 1-31 the predefined names, see
    /// <see cref="SceneNameCatalog"/>). The bundle upstream imports as .gpscene v2; the Scenes, BASE and the other names stay as they are.
    /// </summary>
    SceneBank WithName(SceneBank bank, int scene, byte id);
    /// <summary>Same persisted Scenes, BASE and Scene names.</summary>
    bool Same(SceneBank a, SceneBank b);
    /// <summary>Writes the preset and its Scene bank (upstream import: STORE, persisted bank verified after reload).</summary>
    Task WriteAsync(int slot, SceneBank bank);
    /// <summary>
    /// The step after <see cref="WriteAsync"/> that makes the bank's Scene names permanent (Custom 0.8.5: the import sets them in RAM, 7/9 is
    /// volatile, and the next transactional read loses them unless the preset is stored with them). Only for a bank that carries names, or
    /// that replaces one which did.
    /// </summary>
    Task PersistNamesAsync(int slot, SceneBank bank);
    /// <summary>Refuses (nothing sent) when <see cref="PersistNamesAsync"/> for <paramref name="slot"/> would be refused: checked before the import.</summary>
    Task RequireNamesPersistableAsync(int slot);
}

/// <summary>Live edits on the active preset (upstream LiveEditing): nothing is stored.</summary>
internal interface IPedalLive
{
    /// <summary>The active preset as read at connect time (with any unsaved edits).</summary>
    byte[] Current { get; }
    /// <summary>Sends the difference to the pedal and returns the readback.</summary>
    Task<byte[]> ApplyAsync(byte[] candidate);
    /// <summary>
    /// The live Dual Chain pan of the active preset (upstream LiveEditing.ReadBranchPanAsync: Mx42Integration 1/2); null without the BranchPan
    /// capability or when the pedal answers that the active preset has no branch pan (status 4). Never stored in the preset.
    /// </summary>
    Task<BranchPanState?> ReadBranchPanAsync();
    /// <summary>Sets one path's pan (branch 0 = A, 1 = B, -100..100) and returns the pedal's own reread; throws unless that read confirms the value.</summary>
    Task<BranchPanState> SetBranchPanAsync(int slot, int branch, int value);
}

/// <summary>The live pan of the two Dual Chain paths (-100..100) of the active preset <see cref="Slot"/>.</summary>
internal sealed record BranchPanState(int Slot, int A, int B);

internal sealed class UsbPedalLink : IPedalLink
{
    public bool DeviceAvailable() => ReadOnlyMidi.IsDeviceAvailable();

    public async Task<IPedalSession> OpenAsync()
    {
        var live = await PedalDevice.ConnectAsync();
        try
        {
            var detected = await PedalDevice.DetectAsync(live, () => new FirmwareDetector(new UsbFirmwareProbe()));
            ConnectionLog.Write($"gateway connected: {(detected.IsCustom ? "Custom" : "Custom not detected")} · active {BankService.Position(live.Baseline.Index)}", null);
            return new UsbPedalSession(live, detected);
        }
        catch
        {
            PedalDevice.Release();
            throw;
        }
    }

    sealed class UsbPedalSession(LiveEditing live, DetectedFirmware detected) : IPedalSession
    {
        public DetectedFirmware Detected => detected;
        public Catalog Catalog => CatalogRuntime.Current;
        public int ActiveSlot => live.Baseline.Index;
        public string ActiveName => live.Baseline.Name;
        public IPedalBank Bank { get; } = new BankPedal();
        public Task<DeviceBackupParts> ReadPartsAsync() => PedalDevice.ReadPartsAsync(detected.Identity is { Length: > 0 } id ? id : null);
        public IPedalScenes? Scenes { get; } =
            CatalogRuntime.Current.IsMx42 && detected.Has(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission) ? new UsbScenes() : null;
        public IPedalLive Live { get; } = new UsbLive(live);
        public IPedalDrums Drums { get; } = new UsbDrums();
        public IPedalResources Resources { get; } = new UsbResources();
        public IPedalSettings Settings { get; } = new UsbSettings();

        public ValueTask DisposeAsync()
        {
            PedalDevice.Release();
            ConnectionLog.Write("gateway disconnected", null);
            return ValueTask.CompletedTask;
        }
    }

    sealed class UsbLive(LiveEditing live) : IPedalLive
    {
        public byte[] Current => live.Baseline.ToBytes();
        public async Task<byte[]> ApplyAsync(byte[] candidate) => (await live.ApplyAsync(new PresetDocument(candidate))).ToBytes();
        public Task<BranchPanState?> ReadBranchPanAsync() => LivePan.ReadAsync(live);
        public async Task<BranchPanState> SetBranchPanAsync(int slot, int branch, int value) =>
            await LivePan.SetAsync(live, slot, branch, value) ?? throw new IOException("Pan A/B: the pedal returned no state.");
    }

    sealed class UsbDrums : IPedalDrums
    {
        readonly DrumPedal device = new();
        public Task<DrumLiveState> ConnectAsync() => device.ConnectAsync();
        public bool SupportsBank => device.SupportsBank;
        public void RequireLengthSupport(bool retimed) => device.RequireLengthSupport(retimed);
        public Task<byte[][]> ReadBankAsync(int[] lengths) => device.ReadBankAsync(lengths);
        public Task<(DrumLiveState Pattern, int Bpm)> SelectAsync(int slot) => device.SelectAsync(slot);
        public Task<DrumLiveState> WriteAsync(DrumLiveState before, byte[] pattern) => device.WriteAsync(before, pattern);
        public Task<bool> PlayAsync(DrumLiveState before, bool on) => device.PlayAsync(before, on);
        public Task<bool> WriteBankAsync(byte[][] patterns, int[] lengths, Func<int, bool> confirm) => device.WriteBankAsync(patterns, lengths, confirm);
    }

    /// <summary>The IR area's transport (DeviceMidi under the app's operation gate) and the SnapTone import service.</summary>
    sealed class UsbResources : IPedalResources
    {
        public async Task<IReadOnlyList<IrSlot>> ReadIrAsync() => IrService.Catalog(await DeviceMidi.ReadCatalogAsync(0x1009));
        public async Task SendIrAsync(WireRecord record)
        {
            await DeviceMidi.OperationGate.WaitAsync();
            try
            {
                var response = await DeviceMidi.SendIrAsync(record);
                if (response.CleanupErrors.Count != 0) throw new IOException("El driver MIDI no se liberó correctamente.");
            }
            finally { DeviceMidi.OperationGate.Release(); }
        }
        public async Task<IReadOnlyList<SnapToneSlot>> ReadSnapToneAsync() => SnapToneSlots.Catalog(await DeviceMidi.ReadCatalogAsync(0x1012));
        public Task<IReadOnlyList<NamSlotName>> ReadNamAsync() => NamInventory.ReadAsync();
        public Task LoadSnapToneAsync(string clo, string work, int slot, string name) =>
            SnapToneImportService.LoadAsync(SnapToneLibrary.Archive(work, clo), slot, name);
        public Task<string> UploadNamAsync(string nam, int slot, string name) => NamLoader.UploadAsync(nam, slot, name);
    }

    sealed class UsbSettings : IPedalSettings
    {
        public async Task<IReadOnlyList<WireRecord>> ReadAsync() => (await DeviceSettings.ReadAsync()).Records;
        public async Task<IReadOnlyList<WireRecord>> ApplyAsync(DeviceSettingChange change) => (await DeviceSettings.ApplyAsync(change)).Records;

        readonly UsbFootswitchColorsDevice colors = new();

        public Task<PedalFootswitchColors?> ReadColorsAsync() => colors.ReadWhenSupportedAsync();

        public Task<PedalFootswitchColors> ApplyColorsAsync(PedalFootswitchColors before, byte[] pairs) => colors.ApplyAsync(before, pairs);
    }

    /// <summary>Upstream Scene transactions; each keeps its own backup folder and restores the active preset.</summary>
    sealed class UsbScenes : IPedalScenes
    {
        static SceneBank Wrap(Mx42PresetBundle bundle) => new(SceneBanks.File(bundle), bundle.BasePreset, SceneBanks.View(bundle));
        public async Task<SceneBank> ReadAsync(int slot) => Wrap(await new Mx42PresetTransactions("gateway-scenes-read").ExportAsync(slot));
        public SceneBank Parse(byte[] file) => Wrap(SceneBanks.Parse(file));
        public SceneBank Rebase(SceneBank bank, byte[] stored) => Wrap(SceneBanks.Rebase(SceneBanks.Parse(bank.File), new PresetDocument(stored)));
        public FirstScenes CreateFirst(SceneBank bank, byte[] stored, int count)
        {
            if (count != 8)
                throw new GatewayRefusal($"Crear escenas necesita el firmware Custom con ocho escenas (Scenes Universal); este ofrece {count}. No se escribió nada.");
            var (bundle, bytes, limit) = SceneBanks.FirstBank(SceneBanks.Parse(bank.File), new PresetDocument(stored));
            return new(Wrap(bundle), bytes, limit);
        }
        public FirstScenes CreateFresh(SceneBank bank, byte[] stored, int count)
        {
            if (count != 8)
                throw new GatewayRefusal($"Crear escenas necesita el firmware Custom con ocho escenas (Scenes Universal); este ofrece {count}. No se escribió nada.");
            var (bundle, bytes, limit) = SceneBanks.FirstBank(SceneBanks.WithoutScenes(SceneBanks.Parse(bank.File)), new PresetDocument(stored));
            return new(Wrap(bundle), bytes, limit);
        }
        public (int Bytes, int Limit) Size(SceneBank bank) => SceneBanks.Size(SceneBanks.Parse(bank.File));
        public SceneBank WithScene(SceneBank bank, int scene, IReadOnlyList<(int Module, int Slot, float Value)> values, IReadOnlyList<(int Module, bool Enabled)> switches) =>
            Wrap(SceneBanks.WithScene(SceneBanks.Parse(bank.File), scene, values, switches));
        public SceneBank WithName(SceneBank bank, int scene, byte id) => Wrap(SceneBanks.WithName(SceneBanks.Parse(bank.File), scene, id));
        public bool Same(SceneBank a, SceneBank b) => SceneBanks.SameBank(SceneBanks.Parse(a.File), SceneBanks.Parse(b.File));
        public Task WriteAsync(int slot, SceneBank bank) => new Mx42PresetTransactions("gateway-scenes-write").ImportAsync(slot, SceneBanks.Parse(bank.File));
        public Task PersistNamesAsync(int slot, SceneBank bank) =>
            SceneNamePersistence.PersistAsync(slot, SceneBanks.Parse(bank.File).NameIds ?? new byte[8], selectSlot: true);
        public Task RequireNamesPersistableAsync(int slot) => SceneNamePersistence.RequirePersistableAsync(slot);
    }
}

/// <summary>
/// The branch pan of the active Dual Chain preset: upstream LiveEditing.ReadBranchPanAsync / SetBranchPanAsync (Core grants this gateway
/// InternalsVisibleTo), mapped to the gateway's own state. Null stays null (the pedal has no pan for the preset).
/// </summary>
internal static class LivePan
{
    internal static async Task<BranchPanState?> ReadAsync(LiveEditing live) => Map(await live.ReadBranchPanAsync());

    internal static async Task<BranchPanState?> SetAsync(LiveEditing live, int slot, int branch, int value) =>
        Map(await live.SetBranchPanAsync(slot, branch, value));

    static BranchPanState? Map(BranchPan? pan) => pan is null ? null : new(pan.Slot, pan.A, pan.B);
}
