using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    Task snapToneArea = Task.CompletedTask;

    partial void OpenSnapToneArea(ref bool opened)
    {
        if (!snapToneArea.IsCompleted) { opened = true; return; }
        snapToneArea = ShowSnapToneAreaAsync(new SnapToneAreaWindow(new SnapToneAreaHost(this)));
        opened = true;
    }

    async Task ShowSnapToneAreaAsync(SnapToneAreaWindow window)
    {
        try
        {
            await window.ShowDialog(this);
            RenderDocument();
        }
        catch (Exception error) { ReportError(error, MacText.T("Cargar SnapTone")); }
    }

    /// <summary>Production SnapTone host: Goaltoday's library, native converter and import service.</summary>
    sealed class SnapToneAreaHost(EditorWindow editor) : ISnapToneHost
    {
        static string Worker => Path.Combine(AppContext.BaseDirectory, "Converter", OperatingSystem.IsWindows() ? "GP200ConversionWorker.exe" : "GP200ConversionWorker");

        public bool Connected => editor.live is not null;
        public bool LiveEditRunning => editor.liveBusy || editor.liveEdits.Running || editor.liveEdits.Pending is not null;
        public bool ConverterAvailable => File.Exists(Worker);
        public string LibraryRoot => SnapToneLibrary.DefaultRoot;
        public void SaveLibraryRoot(string path) => (AppPreferences.Load() with { SnapToneLibraryPath = path }).Save();
        public async Task<IReadOnlyList<SnapToneSlot>> ReadSlotsAsync() => SnapToneSlots.Catalog(await DeviceMidi.ReadCatalogAsync(0x1012));
        public Task ConvertAsync(SnapToneJob job, IProgress<string> progress, CancellationToken token) => SnapToneLibrary.ConvertAsync(job, progress, token);
        public Task LoadAsync(SnapToneJob job, int slot, string name, IProgress<string> progress) => SnapToneImportService.LoadAsync(job, slot, name, progress);
        public Task<bool> ConfirmAsync(Window owner, string message) => LibraryDialogs.ConfirmAsync(owner, message);

        public async Task<string?> PickFileAsync(Window owner, string title, string typeName, IReadOnlyList<string> patterns)
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(typeName) { Patterns = patterns }],
            });
            return files.Count == 0 ? null : files[0].TryGetLocalPath();
        }

        public async Task<string?> PickFolderAsync(Window owner, string? start)
        {
            var options = new FolderPickerOpenOptions { Title = MacText.T("Carpeta de la biblioteca"), AllowMultiple = false };
            if (start is not null) options.SuggestedStartLocation = await owner.StorageProvider.TryGetFolderFromPathAsync(start);
            var folders = await owner.StorageProvider.OpenFolderPickerAsync(options);
            return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
        }

        public void OpenFolder(string path) => Launch(path);
        public void CatalogRead(IReadOnlyList<SnapToneSlot> slots) => CatalogRuntime.Current.UpdateSnapToneNames(slots);
    }
}
