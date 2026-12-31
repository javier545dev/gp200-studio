// Our own (odd/tasks/visual-close.md T5): opens the Footswitch area from the rail with the live device session.
using Avalonia.Controls;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    partial void CreateFootswitchArea(ref AreaView? view) => view = new FootswitchAreaWindow(new FootswitchAreaHost(this));

    /// <summary>Production host: upstream DeviceSettings, SceneFootswitchProtocol and SceneMailbox over the live session.</summary>
    sealed class FootswitchAreaHost(EditorWindow editor) : IFootswitchHost
    {
        SceneFsTable? lastTable;
        public bool Connected => editor.live is not null;
        public bool Busy => editor.liveBusy || editor.liveEdits.Running || editor.liveEdits.Pending is not null;
        // firmware-detection S3: the Scene part follows the detection, not the manual profile.
        public bool IsMx42 => editor.Firmware.FootswitchScenes.Enabled;
        public Task<bool> ConfirmAsync(string message) => LibraryDialogs.ConfirmAsync(editor, message);
        public Task<DeviceSettings> ReadSettingsAsync() => DeviceSettings.ReadAsync();

        public async Task<SceneTable> ReadSceneTableAsync()
        {
            lastTable = null;
            var table = await SceneFootswitchProtocol.ReadAsync();
            lastTable = table;
            return Convert(table);
        }

        public async Task<int?> ReadSceneStatusAsync()
        {
            // Upstream treats an unreadable scene status as "no scene status" and falls back to the stock template.
            try
            {
                var active = await new BankService().ActiveAsync();
                return await SceneMailbox.Command(active.Index, active.GetEffect(10).Code, 0, null);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or TimeoutException) { return null; }
        }

        public async Task<int> SetSceneModeAsync(bool scenes)
        {
            var active = await new BankService().ActiveAsync();
            return await SceneMailbox.Command(active.Index, active.GetEffect(10).Code, scenes ? 2 : 1, null);
        }

        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change) => DeviceSettings.ApplyAsync(change);
        public Task<DeviceSettings> ResetTemplateAsync(int template) => DeviceSettings.ResetFootswitchAsync(template);

        public async Task<SceneTable> SetSceneAsync(int slot, int action)
        {
            var before = lastTable ?? throw new InvalidOperationException(MacText.T("Lee la GP-200 antes de editar las asignaciones de escenas."));
            var after = await SceneFootswitchProtocol.SetAsync(before, slot, action);
            lastTable = after;
            return Convert(after);
        }

        readonly IFootswitchColorsDevice colorsDevice = new UsbFootswitchColorsDevice();
        public Task<PedalFootswitchColors?> ReadColorsAsync() => colorsDevice.ReadAsync();
        public Task<PedalFootswitchColors> ApplyColorsAsync(PedalFootswitchColors before, byte[] pairs) => colorsDevice.ApplyAsync(before, pairs);

        static SceneTable Convert(SceneFsTable table) => new(table.Actions.Select(b => (int)b).ToArray(), table.Status);
    }
}
