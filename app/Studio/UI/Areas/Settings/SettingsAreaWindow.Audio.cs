// Our own (odd/tasks/roadmap-songs-live.md T14 / S10): Ajustes -> App -> Audio. "Escuchar en el Mac" routes the GP-200's USB audio to
// the Mac's output through the AudioMonitor the editor owns. Nothing here reads or writes the pedal: no host call, no confirmation.
using Avalonia.Controls;
using Avalonia.Layout;

namespace Gp200.Replica;

internal sealed partial class SettingsAreaWindow
{
    readonly AudioMonitor? audio;
    ToggleSwitch? audioSwitch;
    Slider? audioVolume;
    ComboBox? audioLatency;
    TextBlock? audioStatus;
    bool refreshingAudio;
    static readonly AudioMonitorLatency[] LatencyChoices = [AudioMonitorLatency.Low, AudioMonitorLatency.Normal, AudioMonitorLatency.Safe];

    /// <summary>Row (and page) of the audio monitor: the last of «App», after Agentes when the app offers agent mode.</summary>
    internal int AudioRow => agents is null ? AgentsRow : AgentsRow + 1;

    void AudioPage(StackPanel panel, Func<StackPanel, string, StackPanel> card)
    {
        var monitor = audio!;
        // No Content: a ToggleSwitch header would sit above the switch (same as the agent-mode switch).
        audioSwitch = new ToggleSwitch { Name = "AudioMonitorSwitch", IsChecked = monitor.IsOn, VerticalAlignment = VerticalAlignment.Center };
        audioSwitch.IsCheckedChanged += (_, _) =>
        {
            if (refreshingAudio) return;
            if (audioSwitch!.IsChecked == true) pending = monitor.StartAsync();
            else monitor.Stop();
        };
        audioVolume = new Slider { Name = "AudioMonitorVolume", Minimum = 0, Maximum = 100, Value = Math.Round(monitor.Volume * 100), Width = 200, VerticalAlignment = VerticalAlignment.Center,
            // The Fluent slider template reserves header space and sits low in a 32 px row: pin its size so the thumb stays centred.
            Height = 32, MinHeight = 0, Margin = new Avalonia.Thickness(0), Padding = new Avalonia.Thickness(0) };
        audioVolume.ValueChanged += (_, e) =>
        {
            if (!refreshingAudio) monitor.SetVolume(e.NewValue / 100);
        };
        audioLatency = AreaControls.Combo("AudioMonitorLatency", LatencyChoices.Select(LatencyLabel), Array.IndexOf(LatencyChoices, monitor.Latency), 200);
        audioLatency.SelectionChanged += (_, _) =>
        {
            if (refreshingAudio || audioLatency.SelectedIndex < 0) return;
            pending = monitor.SetLatencyAsync(LatencyChoices[audioLatency.SelectedIndex]);
        };
        audioStatus = new TextBlock
        {
            Name = "AudioMonitorStatus", FontSize = 12, Foreground = UiTheme.Text2, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Avalonia.Thickness(0, 6),
        };

        var rows = card(panel, MacText.T("Escuchar en el Mac"));
        rows.Children.Add(AreaControls.Row(MacText.T("Escuchar en el Mac"), audioSwitch));
        rows.Children.Add(AreaControls.Row(MacText.T("Volumen"), audioVolume));
        rows.Children.Add(AreaControls.Row(MacText.T("Latencia"), audioLatency));
        rows.Children.Add(audioStatus);
        panel.Children.Add(AreaKit.Hint(MacText.T("Reproduce la entrada USB de la GP-200 (canales 1-2) por la salida predeterminada del Mac. No cambia ningún ajuste de la pedalera y siempre empieza apagado.")));
        panel.Children.Add(AreaKit.Hint(MacText.T("Retraso estimado (no medido de punta a punta): Baja ≈ 60 ms, Normal ≈ 100 ms, Segura ≈ 180 ms. Para tocar sin retraso usa la salida de la pedalera.")));
        panel.Children.Add(AreaKit.Hint(MacText.T("Necesita USB Audio → Normal en la pedalera. Lo que lleva cada canal depende de «USB Rec Mode». Cambiar la latencia reinicia el audio un instante.")));
        RefreshAudio();
    }

    static string LatencyLabel(AudioMonitorLatency latency) => latency switch
    {
        AudioMonitorLatency.Low => MacText.T("Baja"),
        AudioMonitorLatency.Safe => MacText.T("Segura"),
        _ => "Normal", // the same word in both languages
    };

    /// <summary>Makes the page show the monitor's state (it can change from outside: a disconnect, the device vanishing).</summary>
    void RefreshAudio()
    {
        if (audio is null || audioSwitch is null) return;
        refreshingAudio = true;
        try
        {
            audioSwitch.IsChecked = audio.IsOn;
            audioVolume!.Value = Math.Round(audio.Volume * 100);
            audioLatency!.SelectedIndex = Array.IndexOf(LatencyChoices, audio.Latency);
            audioStatus!.Text = audio.StatusText;
            audioStatus.Foreground = audio.State is AudioMonitorState.Off or AudioMonitorState.Starting or AudioMonitorState.Running ? UiTheme.Text2 : UiTheme.Danger;
        }
        finally { refreshingAudio = false; }
    }

    void HookAudio()
    {
        if (audio is null) return;
        void Changed()
        {
            if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) RefreshAudio();
            else Avalonia.Threading.Dispatcher.UIThread.Post(RefreshAudio);
        }
        AttachedToVisualTree += (_, _) => { audio.Changed -= Changed; audio.Changed += Changed; RefreshAudio(); };
        DetachedFromVisualTree += (_, _) => audio.Changed -= Changed;
    }
}
