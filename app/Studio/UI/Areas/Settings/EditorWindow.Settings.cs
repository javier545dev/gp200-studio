// Our own (odd/tasks/visual-close.md T5): opens the Settings area from the rail with the live device session.
using Avalonia.Controls;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    /// <summary>Tests read the Settings area from a fake instead of the pedal (never opens MIDI).</summary>
    internal Func<Task<DeviceSettings>>? SettingsReadForTest { get; set; }
    /// <summary>Tests keep the language choice out of the user's real preferences file.</summary>
    internal bool PersistLanguageChoice { get; set; } = true;

    partial void CreateSettingsArea(ref AreaView? view) => view = new SettingsAreaWindow(new SettingsAreaHost(this), new AgentModeHost(this), CreateFirmwareArea);

    /// <summary>Production host: the upstream settings service over the session this window holds.</summary>
    sealed class SettingsAreaHost(EditorWindow editor) : ISettingsHost
    {
        public bool Connected => editor.live is not null;
        public bool Busy => editor.liveBusy || editor.liveEdits.Running || editor.liveEdits.Pending is not null;
        public Task<DeviceSettings> ReadAsync() => editor.SettingsReadForTest?.Invoke() ?? DeviceSettings.ReadAsync();
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change) => DeviceSettings.ApplyAsync(change);
        public Task<bool> ConfirmAsync(string message) => LibraryDialogs.ConfirmAsync(editor, message);

        public void SetLanguage(string language)
        {
            // The only language switch (the header ES/EN segment left, studio-header-polish S3): saves the choice and
            // rebuilds the main shell live.
            if (UiText.Language != language) editor.SwitchLanguage(persist: editor.PersistLanguageChoice);
        }
    }
}
