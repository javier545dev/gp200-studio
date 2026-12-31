// odd/tasks/roadmap-songs-live.md S9 / T12: the device reads and writes PedalSyncHost needs that go straight to MIDI. They are
// behind these delegates so the host's own logic (what a failed read marks, what counts as "the IR landed") is testable with a
// fake device; production uses <see cref="Real"/>, which is the same calls the IR, NAM and Ajustes areas make.
namespace Gp200.Replica;

internal sealed record PedalSyncDevice(
    Func<bool> NamSupported,
    Func<Task<IReadOnlyList<WireRecord>>> ReadIrCatalog,
    Func<WireRecord, Task> SendIr,
    Func<int, string, Task<IrSlot>> ConfirmIr,
    Func<Task<IReadOnlyList<NamSlotName>>> ReadNam,
    Func<Task<IReadOnlyDictionary<int, int>>> ReadGlobals)
{
    const ushort IrCatalogRecord = 0x1009;

    /// <summary>The connected pedal through <see cref="DeviceMidi"/> (every call takes the shared MIDI gate itself or here).</summary>
    internal static PedalSyncDevice Real { get; } = new(
        NamSupported: () => Mx42Integration.Supports(Mx42Capability.NamUpload) && Mx42Integration.Supports(Mx42Capability.NamRecovery) && Mx42Integration.Supports(Mx42Capability.NamNames),
        ReadIrCatalog: () => DeviceMidi.ReadCatalogAsync(IrCatalogRecord),
        SendIr: async record =>
        {
            await DeviceMidi.OperationGate.WaitAsync();
            try
            {
                var response = await DeviceMidi.SendIrAsync(record);
                if (response.CleanupErrors.Count != 0) throw new IOException(MacText.T("El driver MIDI no se liberó correctamente."));
            }
            finally { DeviceMidi.OperationGate.Release(); }
        },
        ConfirmIr: (slot, name) => IrService.ConfirmImportAsync(() => DeviceMidi.ReadCatalogAsync(IrCatalogRecord), slot, name),
        ReadNam: () => NamInventory.ReadAsync(),
        ReadGlobals: async () =>
        {
            var settings = await DeviceSettings.ReadAsync();
            return DeviceSettings.Globals.ToDictionary(g => g.Selector, g => settings.Global(g.Selector));
        });
}
