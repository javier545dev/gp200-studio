using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    // The IR bank this connection already read (areas are created fresh on each visit, so the window keeps it); a new
    // connection (another `live`) or an IR write drops it (studio-ir-snaptone-lists.md S1).
    readonly SessionSlots<IrSlot> irSlots = new();

    partial void CreateIrArea(ref AreaView? view)
    {
        var area = new IrAreaWindow(new IrAreaHost(this));
        area.Left += RenderDocument; // the slot names it changed show in the editor
        view = area;
    }

    /// <summary>Production IR host: Goaltoday's DeviceMidi IR transport, sharing the app's MIDI gate.</summary>
    sealed class IrAreaHost(EditorWindow editor) : IIrHost
    {
        public bool Connected => editor.live is not null;
        public IReadOnlyList<IrSlot>? RememberedSlots => editor.irSlots.Fresh(editor.live);
        public void ForgetSlots() => editor.irSlots.Forget();
        public bool LiveEditRunning => editor.liveBusy || editor.liveEdits.Running || editor.liveEdits.Pending is not null;
        public Task<IReadOnlyList<WireRecord>> ReadCatalogAsync() => DeviceMidi.ReadCatalogAsync(0x1009);

        public async Task SendAsync(WireRecord record)
        {
            await DeviceMidi.OperationGate.WaitAsync();
            try
            {
                var response = await DeviceMidi.SendIrAsync(record);
                if (response.CleanupErrors.Count != 0) throw new IOException(MacText.T("El driver MIDI no se liberó correctamente."));
            }
            finally { DeviceMidi.OperationGate.Release(); }
        }

        public Task<IrSlot> ConfirmImportAsync(int slot, string name) => IrService.ConfirmImportAsync(ReadCatalogAsync, slot, name);
        public Task<bool> ConfirmAsync(Window owner, string message) => LibraryDialogs.ConfirmAsync(owner, message);

        public async Task<string?> PickWavAsync(Window owner)
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = MacText.T("Importar WAV al slot…"),
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(MacText.T("Impulso WAV")) { Patterns = ["*.wav"] }],
            });
            return files.Count == 0 ? null : files[0].TryGetLocalPath();
        }

        public void CatalogRead(IReadOnlyList<IrSlot> slots)
        {
            CatalogRuntime.Current.UpdateUserIrNames(slots);
            editor.irSlots.Store(editor.live, slots, 20);
        }
    }
}
