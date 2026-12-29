using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    partial void OpenNamArea(ref bool opened)
    {
        // Modal like upstream's device panels: one window, and no live edits from the editor while it writes.
        _ = new NamWindow(new NamHost(this)).ShowDialog(this);
        opened = true;
    }

    /// <summary>
    /// Production NAM host: upstream <c>Mx42NamService</c> on the live session. Every device call runs inside the
    /// session scope (<see cref="DeviceSession.Enter"/>) so the firmware capabilities read on connect apply.
    /// </summary>
    sealed class NamHost(EditorWindow editor) : INamHost
    {
        DeviceSession? Session => editor.live?.Session;

        public bool Connected => editor.live is not null;
        public bool LiveEditing => editor.liveBusy || editor.liveEdits.Running || editor.liveEdits.Pending is not null;
        public bool HasLoader => Supports(Mx42Capability.NamUpload);
        public bool HasRecovery => Supports(Mx42Capability.NamRecovery);
        public IReadOnlyList<string> StoredNames => CatalogRuntime.Current.Mx42NamLabels;

        bool Supports(Mx42Capability capability)
        {
            if (Session is not { } session) return false;
            using var scope = session.Enter();
            return Mx42Integration.Supports(capability);
        }

        DeviceSession Required => Session ?? throw new InvalidOperationException(MacText.T("Sin conexión con la GP-200: no se escribió nada."));

        public async Task<IReadOnlyList<NamSlotInfo>> ReadSlotsAsync()
        {
            using var scope = Required.Enter();
            return [.. (await Mx42NamService.Slots()).Select(s => new NamSlotInfo(s.Index, s.Name, s.Flags, s.Verified))];
        }

        public async Task RefreshNamesAsync()
        {
            using var scope = Required.Enter();
            await Mx42Integration.ReadNamNames(CatalogRuntime.Current);
        }

        public void CheckModel(string path) => A2LiteModel.ReadWeights(path);

        public async Task<string> UploadAsync(string path, int slot, string name, IProgress<string> progress)
        {
            using var scope = Required.Enter();
            return await Mx42NamService.Upload(path, slot, name, progress);
        }

        public async Task<string> RenameAsync(int slot, string name, IProgress<string> progress)
        {
            using var scope = Required.Enter();
            return await Mx42NamService.Rename(slot, name, progress);
        }

        public Task AfterWriteAsync()
        {
            // Installed names changed in the catalog: redraw so the inspector shows them.
            editor.RenderDocument();
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(Window owner, string message) => LibraryDialogs.ConfirmAsync(owner, message);

        public async Task<string?> PickFileAsync(Window owner)
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = MacText.T("Elegir modelo NAM"), AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(MacText.T("Modelo NAM")) { Patterns = ["*.nam"] }],
            });
            return files.Count == 0 ? null : files[0].TryGetLocalPath();
        }
    }
}
