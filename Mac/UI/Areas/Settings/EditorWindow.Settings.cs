// Our own (odd/tasks/visual-close.md T5): opens the Settings area from the rail with the live device session.
using Avalonia.Controls;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    partial void CreateSettingsArea(ref AreaView? view) => view = new SettingsAreaWindow(new SettingsAreaHost(this), new AgentModeHost(this));

    /// <summary>Production host: the upstream settings service over the session this window holds.</summary>
    sealed class SettingsAreaHost(EditorWindow editor) : ISettingsHost
    {
        public bool Connected => editor.live is not null;
        public bool Busy => editor.liveBusy || editor.liveEdits.Running || editor.liveEdits.Pending is not null;
        public Task<DeviceSettings> ReadAsync() => DeviceSettings.ReadAsync();
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change) => DeviceSettings.ApplyAsync(change);
        public Task<bool> ConfirmAsync(string message) => LibraryDialogs.ConfirmAsync(editor, message);

        public void SetLanguage(string language)
        {
            // Same path as the ES/EN header button: saves the choice and rebuilds the main shell live.
            if (UiText.Language != language) editor.SwitchLanguage(persist: true);
        }
    }
}
