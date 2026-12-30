// Our own (odd/tasks/visual-close.md T5): opens the device profile area from the rail.
namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    partial void CreateProfileArea(ref AreaView? view) => view = new ProfileAreaWindow(new ProfileAreaHost(this));

    /// <summary>Production host: the upstream preferences file (atomic save) and the live session state.</summary>
    sealed class ProfileAreaHost(EditorWindow editor) : IProfileHost
    {
        public AppPreferences Load() => AppPreferences.Load();
        public void Save(AppPreferences preferences) => preferences.Save();
        public bool Connected => editor.live is not null;
        public string? Warning => AppPreferences.ProfileSelectionRequired && editor.Firmware.Mode != DeviceProfileMode.Auto ? AppPreferences.LoadWarning : null;
        public DeviceProfileMode LoadMode() => editor.Firmware.Store.Load();
        public void SaveMode(DeviceProfileMode mode) => editor.Firmware.Store.Save(mode);
        public DetectedFirmware? Detected => editor.live is null ? null : editor.Firmware.Detected;
        public bool SuggestStock => editor.live is not null && editor.Firmware.SuggestStock;
        public Task SwitchToStockAsync() => editor.SwitchToStockAsync();
    }
}
