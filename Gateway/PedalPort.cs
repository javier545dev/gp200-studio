// Our own (odd/tasks/agent-gateway.md S1): what the gateway needs from the pedal. The real link is the editor's own
// connect/detect/bank code (Mac/Device/PedalDevice, BankPedal over upstream BankService); tests replace it with fakes.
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
}

/// <summary>A Scene bank as the gateway handles it: the .gpscene file, the stored (BASE) preset it carries, and its view.</summary>
internal sealed record SceneBank(byte[] File, byte[] Stored, SceneBankView View);

/// <summary>The editor's Scene bank transactions (upstream Mx42PresetTransactions export/import) and bundle helpers.</summary>
internal interface IPedalScenes
{
    /// <summary>The Scene bank of a stored preset (upstream export; the active preset is restored afterwards).</summary>
    Task<SceneBank> ReadAsync(int slot);
    SceneBank Parse(byte[] file);
    /// <summary>The bank rebuilt around the preset the pedal stored (same blocks): Scenes kept, BASE = stored.</summary>
    SceneBank Rebase(SceneBank bank, byte[] stored);
    /// <summary>One Scene (0 = A) with new owned values and block switches.</summary>
    SceneBank WithScene(SceneBank bank, int scene, IReadOnlyList<(int Module, int Slot, float Value)> values, IReadOnlyList<(int Module, bool Enabled)> switches);
    /// <summary>Same persisted Scenes and BASE.</summary>
    bool Same(SceneBank a, SceneBank b);
    /// <summary>Writes the preset and its Scene bank (upstream import: STORE, persisted bank verified after reload).</summary>
    Task WriteAsync(int slot, SceneBank bank);
}

/// <summary>Live edits on the active preset (upstream LiveEditing): nothing is stored.</summary>
internal interface IPedalLive
{
    /// <summary>The active preset as read at connect time (with any unsaved edits).</summary>
    byte[] Current { get; }
    /// <summary>Sends the difference to the pedal and returns the readback.</summary>
    Task<byte[]> ApplyAsync(byte[] candidate);
}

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
    }

    /// <summary>Upstream Scene transactions; each keeps its own backup folder and restores the active preset.</summary>
    sealed class UsbScenes : IPedalScenes
    {
        static SceneBank Wrap(Mx42PresetBundle bundle) => new(SceneBanks.File(bundle), bundle.BasePreset, SceneBanks.View(bundle));
        public async Task<SceneBank> ReadAsync(int slot) => Wrap(await new Mx42PresetTransactions("gateway-scenes-read").ExportAsync(slot));
        public SceneBank Parse(byte[] file) => Wrap(SceneBanks.Parse(file));
        public SceneBank Rebase(SceneBank bank, byte[] stored) => Wrap(SceneBanks.Rebase(SceneBanks.Parse(bank.File), new PresetDocument(stored)));
        public SceneBank WithScene(SceneBank bank, int scene, IReadOnlyList<(int Module, int Slot, float Value)> values, IReadOnlyList<(int Module, bool Enabled)> switches) =>
            Wrap(SceneBanks.WithScene(SceneBanks.Parse(bank.File), scene, values, switches));
        public bool Same(SceneBank a, SceneBank b) => SceneBanks.SameBank(SceneBanks.Parse(a.File), SceneBanks.Parse(b.File));
        public Task WriteAsync(int slot, SceneBank bank) => new Mx42PresetTransactions("gateway-scenes-write").ImportAsync(slot, SceneBanks.Parse(bank.File));
    }
}
