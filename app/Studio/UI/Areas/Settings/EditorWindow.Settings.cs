// Our own (odd/tasks/visual-close.md T5): opens the Settings area from the rail with the live device session.
using Avalonia.Controls;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    /// <summary>Tests read the Settings area from a fake instead of the pedal (never opens MIDI).</summary>
    internal Func<Task<DeviceSettings>>? SettingsReadForTest { get; set; }
    /// <summary>Tests keep the language choice out of the user's real preferences file.</summary>
    internal bool PersistLanguageChoice { get; set; } = true;

    partial void CreateSettingsArea(ref AreaView? view) =>
        view = new SettingsAreaWindow(new SettingsAreaHost(this), new AgentModeHost(this), CreateFirmwareArea, AudioMonitorOwner());

    // roadmap-songs-live.md T14 / S10: the audio monitor lives with the window, not with the Settings view (the view is rebuilt on a
    // language change and the audio must not stop or be orphaned). It stops when the window closes and when the pedal disconnects.
    AudioMonitor? audioMonitor;
    /// <summary>Tests replace the engine (never real audio) and keep the preference out of the user's Application Support folder.</summary>
    internal Func<IAudioMonitorEngine>? AudioEngineForTest { get; set; }
    internal string? AudioPreferencesForTest { get; set; }

    internal AudioMonitor AudioMonitorOwner()
    {
        if (audioMonitor is not null) return audioMonitor;
        var monitor = audioMonitor = new AudioMonitor(AudioEngineForTest ?? (() => new FfmpegAudioMonitorEngine()), AudioPreferencesForTest ?? AudioMonitor.UserPreferencesPath);
        // Cheap edge detector (once a second, UI thread): the monitor only reacts to connected -> disconnected.
        // Preferable wiring when EditorWindow.cs is free: call AudioMonitorOwner().PedalConnectionChanged(...) from UpdateUsbMeter.
        var watch = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        watch.Tick += (_, _) => monitor.PedalConnectionChanged(live is not null);
        watch.Start();
        Closed += (_, _) =>
        {
            watch.Stop();
            monitor.Dispose();
        };
        return monitor;
    }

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
