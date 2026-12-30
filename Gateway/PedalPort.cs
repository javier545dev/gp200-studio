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

        public ValueTask DisposeAsync()
        {
            PedalDevice.Release();
            ConnectionLog.Write("gateway disconnected", null);
            return ValueTask.CompletedTask;
        }
    }
}
