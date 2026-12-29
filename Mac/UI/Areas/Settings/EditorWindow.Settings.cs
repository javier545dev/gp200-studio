// Our own (odd/tasks/visual-close.md T5): opens the Settings area from the rail with the live device session.
using Avalonia.Controls;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    SettingsAreaWindow? settingsArea;

    partial void OpenSettingsArea(ref bool opened)
    {
        opened = true;
        if (settingsArea is { } open) { open.Activate(); return; }
        var host = new SettingsAreaHost(this);
        var window = new SettingsAreaWindow(host);
        host.Owner = window;
        window.Closed += (_, _) => settingsArea = null;
        settingsArea = window;
        _ = window.ShowDialog(this); // modal like upstream's device panels
    }

    /// <summary>Production host: the upstream settings service over the session this window holds.</summary>
    sealed class SettingsAreaHost(EditorWindow editor) : ISettingsHost
    {
        public Window? Owner { get; set; }
        public bool Connected => editor.live is not null;
        public bool Busy => editor.liveBusy || editor.liveEdits.Running || editor.liveEdits.Pending is not null;
        public Task<DeviceSettings> ReadAsync() => DeviceSettings.ReadAsync();
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change) => DeviceSettings.ApplyAsync(change);
        public Task<bool> ConfirmAsync(string message) => LibraryDialogs.ConfirmAsync(Owner ?? editor, message);

        public void SetLanguage(string language)
        {
            // Same path as the ES/EN header button: saves the choice and rebuilds the main shell live.
            if (UiText.Language != language) editor.SwitchLanguage(persist: true);
        }
    }
}
