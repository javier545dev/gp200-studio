using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    /// <summary>Rail area "FX Lab": opens the FX Lab installer as a dialog over the editor, like upstream.</summary>
    partial void OpenFxLabArea(ref bool opened)
    {
        var window = new FxLabAreaWindow(new FxLabHost(this));
        // Modal, as upstream: the editor cannot send live edits while an effect is being installed.
        _ = window.ShowDialog(this);
        opened = true;
    }

    /// <summary>Goaltoday's FxLabService behind <see cref="IFxLabHost"/>, guarded by the editor's live session.</summary>
    sealed class FxLabHost(EditorWindow window) : IFxLabHost
    {
        public bool Connected => window.live is not null;
        public bool Busy => window.liveBusy || window.liveEdits.Running || window.liveEdits.Pending is not null;

        public async Task<IReadOnlyList<FxLabSlot>> ReadAsync() =>
            (await FxLabService.Read()).Select(FxLabSlot.From).ToList();

        public Task InstallAsync(FxLabPackage package, FxLabSlot slot, Action<int> progress) =>
            slot.Destination is { } destination
                ? FxLabService.Install(package.Source, destination, progress)
                : throw new InvalidOperationException("Destination unavailable or changed. Refresh FX Lab and choose again.");

        public async Task<string?> PickPackageAsync(Window owner)
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = MacText.T("Elige un archivo .fxlab"),
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("FX Lab") { Patterns = ["*.fxlab"] }],
            });
            return files.Count == 0 ? null : files[0].TryGetLocalPath();
        }

        public Task<bool> ConfirmAsync(Window owner, string message) => LibraryDialogs.ConfirmAsync(owner, message);

        public async Task AfterPedalWriteAsync()
        {
            // The installed effect can be used by the active preset: reread it so the editor never shows stale values.
            if (window.live is not null) await window.RefreshDeviceAsync();
        }
    }
}
