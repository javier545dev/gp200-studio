// Our own (odd/tasks/visual-close.md T5): opens the Footswitch area from the rail with the live device session.
using Avalonia.Controls;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    FootswitchAreaWindow? footswitchArea;

    partial void OpenFootswitchArea(ref bool opened)
    {
        opened = true;
        if (footswitchArea is { } open) { open.Activate(); return; }
        var host = new FootswitchAreaHost(this);
        var window = new FootswitchAreaWindow(host);
        host.Owner = window;
        window.Closed += (_, _) => footswitchArea = null;
        footswitchArea = window;
        _ = window.ShowDialog(this); // modal like upstream's device panels
    }

    /// <summary>Production host: upstream DeviceSettings, SceneFootswitchProtocol and SceneMailbox over the live session.</summary>
    sealed class FootswitchAreaHost(EditorWindow editor) : IFootswitchHost
    {
        SceneFsTable? lastTable;
        public Window? Owner { get; set; }
        public bool Connected => editor.live is not null;
        public bool Busy => editor.liveBusy || editor.liveEdits.Running || editor.liveEdits.Pending is not null;
        public bool IsMx42 => CatalogRuntime.Current.IsMx42;
        public Task<bool> ConfirmAsync(string message) => LibraryDialogs.ConfirmAsync(Owner ?? editor, message);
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

        static SceneTable Convert(SceneFsTable table) => new(table.Actions.Select(b => (int)b).ToArray(), table.Status);
    }
}
