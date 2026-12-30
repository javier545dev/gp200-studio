// Our own (odd/tasks/agent-gateway.md S1): the UI-free steps the editor window runs on the live pedal, shared with the
// agent gateway so both talk to the pedal the same way (connect, detect, read backup parts, release).
namespace Gp200.Replica;

internal static class PedalDevice
{
    /// <summary>Upstream LiveEditing.ConnectAsync: identity, state, active preset (and the MX42 discovery on that catalog).</summary>
    internal static Task<LiveEditing> ConnectAsync() => LiveEditing.ConnectAsync();

    /// <summary>
    /// HELLO detection inside the connected session (firmware-detection S1). An unexpected failure never claims Custom.
    /// </summary>
    internal static async Task<DetectedFirmware> DetectAsync(LiveEditing connected, Func<FirmwareDetector> detector)
    {
        try
        {
            using (connected.Session.Enter())
                return await detector().DetectAsync();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return DetectedFirmware.NotDetected(FirmwareDetector.InvalidAnswer, []);
        }
    }

    /// <summary>Forgets the live session state (the editor's disconnect).</summary>
    internal static void Release() => DeviceSession.Current.Reset();

    /// <summary>Identity and the state, IR and SnapTone records for a full backup (usb-fixes S5), or why each failed.</summary>
    internal static async Task<DeviceBackupParts> ReadPartsAsync(byte[]? identity)
    {
        IReadOnlyList<WireRecord>? settings = null, ir = null, snapTone = null;
        string? settingsError = null, irError = null, snapToneError = null;
        try { settings = (await DeviceSettings.ReadAsync()).Records; }
        catch (Exception error) when (error is not OutOfMemoryException) { settingsError = error.Message; }
        try { ir = await DeviceMidi.ReadCatalogAsync(0x1009); }
        catch (Exception error) when (error is not OutOfMemoryException) { irError = error.Message; }
        try { snapTone = await DeviceMidi.ReadCatalogAsync(0x1012); }
        catch (Exception error) when (error is not OutOfMemoryException) { snapToneError = error.Message; }
        return new(identity, settings, settingsError, ir, irError, snapTone, snapToneError);
    }
}
