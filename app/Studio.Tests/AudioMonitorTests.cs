using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// roadmap-songs-live.md T14 / S10: "Escuchar en el Mac". Everything here is headless: the engine is a fake, the ffmpeg
/// engine is driven with harmless shell stand-ins, and no test opens audio devices or plays a sound.
/// </summary>
[Collection("UiLanguage")]
public sealed class AudioMonitorTests : IDisposable
{
    const string AbsentMessage = "Conecta la GP-200 y activa USB Audio → Normal en la pedalera";

    readonly string original = UiText.Language;
    readonly string temp = Directory.CreateTempSubdirectory("gp200-audio-monitor-").FullName;

    public AudioMonitorTests() => MacText.SetLanguage("es", persist: false); // the language is process-wide: start every test in Spanish

    public void Dispose()
    {
        UiText.Language = original;
        try { Directory.Delete(temp, true); } catch (IOException) { }
    }

    sealed class FakeEngine : IAudioMonitorEngine
    {
        public List<AudioMonitorSettings> Starts { get; } = [];
        public List<double> Volumes { get; } = [];
        public int Stops { get; private set; }
        public bool Disposed { get; private set; }
        public AudioMonitorStartResult Result { get; set; } = AudioMonitorStartResult.Started;
        public TaskCompletionSource? Gate { get; set; }
        public Action<string?>? Ended { get; private set; }

        public AudioMonitorStartResult Start(AudioMonitorSettings settings, Action<string?> onEnded)
        {
            Starts.Add(settings);
            Ended = onEnded;
            Gate?.Task.Wait();
            return Result;
        }

        public void SetVolume(double volume) => Volumes.Add(volume);
        public void Stop() => Stops++;
        public void Dispose() => Disposed = true;
    }

    sealed class Factory
    {
        public List<FakeEngine> Created { get; } = [];
        public Func<FakeEngine>? Make { get; set; }
        public FakeEngine Last => Created[^1];

        public IAudioMonitorEngine Create()
        {
            var engine = Make?.Invoke() ?? new FakeEngine();
            Created.Add(engine);
            return engine;
        }
    }

    AudioMonitor Monitor(Factory factory, string? prefs = null) => new(factory.Create, prefs, post: a => a());

    // ---------- the controller ----------

    [Fact]
    public void Is_off_by_default_and_creates_no_engine_until_asked()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        Assert.False(monitor.IsOn);
        Assert.Equal(AudioMonitorState.Off, monitor.State);
        Assert.Empty(factory.Created);
    }

    [Fact]
    public async Task Start_passes_the_chosen_volume_and_latency_to_the_engine()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        monitor.SetVolume(0.5);
        await monitor.SetLatencyAsync(AudioMonitorLatency.Safe);
        await monitor.StartAsync();
        Assert.Equal(AudioMonitorState.Running, monitor.State);
        Assert.True(monitor.IsOn);
        Assert.Equal([new AudioMonitorSettings(0.5, AudioMonitorLatency.Safe)], factory.Last.Starts);
    }

    [Fact]
    public async Task Stop_stops_and_releases_the_engine_and_is_idempotent()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        await monitor.StartAsync();
        monitor.Stop();
        monitor.Stop();
        Assert.Equal(AudioMonitorState.Off, monitor.State);
        Assert.False(monitor.IsOn);
        Assert.True(factory.Last.Stops >= 1);
        Assert.True(factory.Last.Disposed);
    }

    [Fact]
    public async Task Volume_changes_reach_the_running_engine_and_are_clamped()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        monitor.SetVolume(0.9); // before start: nothing to send to
        await monitor.StartAsync();
        monitor.SetVolume(0.25);
        monitor.SetVolume(7);
        monitor.SetVolume(-1);
        Assert.Equal([0.25, 1, 0], factory.Last.Volumes);
        Assert.Equal(0, monitor.Volume);
    }

    [Fact]
    public async Task A_latency_change_while_running_restarts_the_engine_with_the_new_buffer()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        await monitor.StartAsync();
        var first = factory.Last;
        await monitor.SetLatencyAsync(AudioMonitorLatency.Low);
        Assert.Equal(2, factory.Created.Count);
        Assert.True(first.Disposed);
        Assert.Equal(AudioMonitorLatency.Low, factory.Last.Starts.Single().Latency);
        Assert.Equal(AudioMonitorState.Running, monitor.State);
    }

    [Fact]
    public async Task A_latency_change_while_off_only_remembers_it()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        await monitor.SetLatencyAsync(AudioMonitorLatency.Low);
        Assert.Equal(AudioMonitorLatency.Low, monitor.Latency);
        Assert.Empty(factory.Created);
    }

    [Theory]
    [InlineData(AudioMonitorLatency.Low, 256)]
    [InlineData(AudioMonitorLatency.Normal, 512)]
    [InlineData(AudioMonitorLatency.Safe, 1024)]
    public void Latency_choices_map_to_buffer_sizes(AudioMonitorLatency latency, int frames)
    {
        Assert.Equal(frames, new AudioMonitorSettings(1, latency).BufferFrames);
    }

    [Fact]
    public async Task An_absent_device_leaves_the_monitor_off_with_the_connect_message()
    {
        var factory = new Factory { Make = () => new FakeEngine { Result = new(AudioMonitorFailure.DeviceAbsent) } };
        using var monitor = Monitor(factory);
        await monitor.StartAsync();
        Assert.Equal(AudioMonitorState.Absent, monitor.State);
        Assert.False(monitor.IsOn);
        Assert.Equal(AbsentMessage, monitor.StatusText);
        Assert.True(factory.Last.Disposed);
    }

    [Theory]
    [InlineData(AudioMonitorFailure.OutputIsPedal, AudioMonitorState.OutputIsPedal, "La salida del Mac es la GP-200")]
    [InlineData(AudioMonitorFailure.FfmpegMissing, AudioMonitorState.Unavailable, "Falta ffmpeg")]
    [InlineData(AudioMonitorFailure.Failed, AudioMonitorState.Failed, "No se pudo escuchar: micrófono denegado")]
    public async Task Other_refusals_say_why(AudioMonitorFailure failure, AudioMonitorState state, string text)
    {
        var factory = new Factory { Make = () => new FakeEngine { Result = new(failure, "micrófono denegado") } };
        using var monitor = Monitor(factory);
        await monitor.StartAsync();
        Assert.Equal(state, monitor.State);
        Assert.False(monitor.IsOn);
        Assert.StartsWith(text, monitor.StatusText);
    }

    [Fact]
    public async Task Losing_the_pedal_connection_stops_a_running_monitor()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        monitor.PedalConnectionChanged(true);
        await monitor.StartAsync();
        monitor.PedalConnectionChanged(false);
        Assert.Equal(AudioMonitorState.PedalDisconnected, monitor.State);
        Assert.False(monitor.IsOn);
        Assert.True(factory.Last.Disposed);
        Assert.Contains("se desconectó", monitor.StatusText);
    }

    [Fact]
    public async Task A_pedal_that_was_never_connected_does_not_stop_the_monitor()
    {
        // USB audio does not need the editor's MIDI session: only the connected -> disconnected edge stops it.
        var factory = new Factory();
        using var monitor = Monitor(factory);
        monitor.PedalConnectionChanged(false);
        await monitor.StartAsync();
        monitor.PedalConnectionChanged(false);
        Assert.Equal(AudioMonitorState.Running, monitor.State);
    }

    [Fact]
    public void A_disconnect_while_off_changes_nothing()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        monitor.PedalConnectionChanged(true);
        monitor.PedalConnectionChanged(false);
        Assert.Equal(AudioMonitorState.Off, monitor.State);
    }

    [Fact]
    public async Task An_engine_that_ends_by_itself_reports_the_lost_device()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        await monitor.StartAsync();
        factory.Last.Ended!(null);
        Assert.Equal(AudioMonitorState.DeviceLost, monitor.State);
        Assert.False(monitor.IsOn);
        Assert.True(factory.Last.Disposed);
    }

    [Fact]
    public async Task A_late_end_of_a_replaced_engine_is_ignored()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        await monitor.StartAsync();
        var first = factory.Last;
        await monitor.SetLatencyAsync(AudioMonitorLatency.Low);
        first.Ended!("late");
        Assert.Equal(AudioMonitorState.Running, monitor.State);
    }

    [Fact]
    public async Task Stopping_while_the_engine_is_still_starting_never_leaves_it_running()
    {
        var gate = new TaskCompletionSource();
        var factory = new Factory { Make = () => new FakeEngine { Gate = gate } };
        using var monitor = Monitor(factory);
        var starting = monitor.StartAsync();
        Assert.Equal(AudioMonitorState.Starting, monitor.State);
        monitor.Stop();
        gate.SetResult();
        await starting;
        Assert.Equal(AudioMonitorState.Off, monitor.State);
        Assert.True(factory.Last.Stops >= 1);
        Assert.True(factory.Last.Disposed);
    }

    [Fact]
    public async Task Disposing_the_monitor_stops_the_engine()
    {
        var factory = new Factory();
        var monitor = Monitor(factory);
        await monitor.StartAsync();
        monitor.Dispose();
        Assert.True(factory.Last.Disposed);
        Assert.True(factory.Last.Stops >= 1);
    }

    [Fact]
    public async Task Starting_twice_does_not_open_a_second_engine()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        await monitor.StartAsync();
        await monitor.StartAsync();
        Assert.Single(factory.Created);
    }

    [Fact]
    public async Task Changed_is_raised_for_each_state_step()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        var seen = new List<AudioMonitorState>();
        monitor.Changed += () => seen.Add(monitor.State);
        await monitor.StartAsync();
        monitor.Stop();
        Assert.Equal([AudioMonitorState.Starting, AudioMonitorState.Running, AudioMonitorState.Off], seen);
    }

    // ---------- the persisted preference ----------

    [Fact]
    public async Task Volume_and_latency_are_remembered_but_the_switch_never_is()
    {
        string path = Path.Combine(temp, "nested", "audio-monitor.json");
        var factory = new Factory();
        using (var monitor = Monitor(factory, path))
        {
            monitor.SetVolume(0.35);
            await monitor.SetLatencyAsync(AudioMonitorLatency.Low);
            await monitor.StartAsync();
        }
        Assert.True(File.Exists(path));
        using var again = Monitor(factory, path);
        Assert.Equal(0.35, again.Volume, 3);
        Assert.Equal(AudioMonitorLatency.Low, again.Latency);
        Assert.Equal(AudioMonitorState.Off, again.State);
        Assert.False(again.IsOn);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("")]
    public void An_unreadable_preference_file_reads_as_the_defaults(string content)
    {
        string path = Path.Combine(temp, "audio-monitor.json");
        File.WriteAllText(path, content);
        using var monitor = Monitor(new Factory(), path);
        Assert.Equal(AudioMonitor.DefaultVolume, monitor.Volume);
        Assert.Equal(AudioMonitorLatency.Normal, monitor.Latency);
    }

    [Fact]
    public void Odd_preference_values_are_clamped_or_defaulted()
    {
        string path = Path.Combine(temp, "audio-monitor.json");
        File.WriteAllText(path, "{\"volume\": 9, \"latency\": \"Turbo\"}");
        using var monitor = Monitor(new Factory(), path);
        Assert.Equal(1, monitor.Volume);
        Assert.Equal(AudioMonitorLatency.Normal, monitor.Latency);
    }

    [Fact]
    public void An_unwritable_preference_path_is_not_an_error()
    {
        string blocker = Path.Combine(temp, "file");
        File.WriteAllText(blocker, "x");
        using var monitor = Monitor(new Factory(), Path.Combine(blocker, "sub", "audio-monitor.json"));
        monitor.SetVolume(0.2); // the parent is a file: saving fails quietly
        Assert.Equal(0.2, monitor.Volume);
    }

    [Fact]
    public void Without_a_path_nothing_is_written()
    {
        using var monitor = Monitor(new Factory());
        monitor.SetVolume(0.2);
        Assert.Empty(Directory.GetFileSystemEntries(temp));
    }

    // ---------- texts ----------

    [Fact]
    public async Task Messages_follow_the_ui_language()
    {
        MacText.SetLanguage("en", persist: false);
        var factory = new Factory { Make = () => new FakeEngine { Result = new(AudioMonitorFailure.DeviceAbsent) } };
        using var monitor = Monitor(factory);
        await monitor.StartAsync();
        Assert.Equal("Connect the GP-200 and set USB Audio → Normal on the pedal", monitor.StatusText);
        MacText.SetLanguage("es", persist: false);
        Assert.Equal(AbsentMessage, monitor.StatusText);
    }

    // ---------- the ffmpeg engine (no audio: a stand-in process replaces ffmpeg) ----------

    const string Listing = """
        [AVFoundation indev @ 0x1] AVFoundation video devices:
        [AVFoundation indev @ 0x1] [0] Cámara  [uid:C]
        [AVFoundation indev @ 0x1] AVFoundation audio devices:
        [AVFoundation indev @ 0x1] [0] Micrófono del MacBook Pro  [uid:BuiltInMicrophoneDevice]
        [AVFoundation indev @ 0x1] [1] GP-200 Audio  [uid:AppleUSBAudioEngine:Valeton:GP-200:20220118:1,2] [serial:20220118]
        """;

    const string NoPedal = """
        [AVFoundation indev @ 0x1] AVFoundation audio devices:
        [AVFoundation indev @ 0x1] [0] Micrófono del MacBook Pro  [uid:BuiltInMicrophoneDevice]
        """;

    const string SpeakersDefault = """
        {"SPAudioDataType":[{"_items":[
          {"_name":"GP-200 Audio","coreaudio_input_source":"spaudio_default"},
          {"_name":"Altavoces del MacBook Pro","coreaudio_default_audio_output_device":"spaudio_yes"}]}]}
        """;

    const string PedalDefault = """
        {"SPAudioDataType":[{"_items":[
          {"_name":"GP-200 Audio","coreaudio_default_audio_output_device":"spaudio_yes"},
          {"_name":"Altavoces del MacBook Pro"}]}]}
        """;

    static readonly AudioMonitorSettings Normal = new(0.8, AudioMonitorLatency.Normal);

    [Fact]
    public void Ffmpeg_arguments_capture_the_pedal_channels_1_and_2_and_play_on_the_default_output()
    {
        var args = FfmpegAudioMonitorEngine.BuildArguments(1, new AudioMonitorSettings(0.5, AudioMonitorLatency.Low));
        Assert.Equal("avfoundation", args[args.IndexOf("-f") + 1]);
        Assert.Equal(":1", args[args.IndexOf("-i") + 1]);
        Assert.Equal("audiotoolbox", args[args.LastIndexOf("-f") + 1]);
        Assert.DoesNotContain("-audio_device_index", args); // the system default output
        Assert.DoesNotContain("-nostdin", args); // the volume command and "q" arrive on stdin
        string filter = args[args.IndexOf("-af") + 1];
        Assert.Contains("pan=stereo|c0=c0|c1=c1", filter);
        Assert.Contains("volume@mon=0.25", filter); // 0.5 on a squared curve
        Assert.EndsWith("asetnsamples=n=256:p=0", filter);
    }

    [Theory]
    [InlineData(AudioMonitorLatency.Normal, "asetnsamples=n=512:p=0")]
    [InlineData(AudioMonitorLatency.Safe, "asetnsamples=n=1024:p=0")]
    public void Ffmpeg_buffer_follows_the_latency_choice(AudioMonitorLatency latency, string expected)
    {
        var args = FfmpegAudioMonitorEngine.BuildArguments(0, new AudioMonitorSettings(1, latency));
        Assert.EndsWith(expected, args[args.IndexOf("-af") + 1]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(0.5, 0.25)]
    [InlineData(2, 1)]
    [InlineData(-3, 0)]
    public void The_volume_slider_is_a_squared_curve_that_never_boosts(double volume, double gain)
    {
        Assert.Equal(gain, FfmpegAudioMonitorEngine.Gain(volume), 4);
    }

    [Fact]
    public void The_default_output_is_read_from_the_system_audio_report()
    {
        Assert.False(FfmpegAudioMonitorEngine.DefaultOutputIsPedal(SpeakersDefault));
        Assert.True(FfmpegAudioMonitorEngine.DefaultOutputIsPedal(PedalDefault));
        Assert.False(FfmpegAudioMonitorEngine.DefaultOutputIsPedal("garbage"));
        Assert.False(FfmpegAudioMonitorEngine.DefaultOutputIsPedal(null));
    }

    FfmpegAudioMonitorEngine EngineWith(string? listing, string? output, Func<System.Diagnostics.ProcessStartInfo, System.Diagnostics.Process?> launch, int startupMs = 150) =>
        new(() => listing, () => output, launch, startup: TimeSpan.FromMilliseconds(startupMs), grace: TimeSpan.FromMilliseconds(100));

    [Fact]
    public void The_engine_reports_an_absent_pedal_without_launching_anything()
    {
        int launches = 0;
        using var engine = EngineWith(NoPedal, SpeakersDefault, _ => { launches++; return null; });
        Assert.Equal(AudioMonitorFailure.DeviceAbsent, engine.Start(Normal, _ => { }).Failure);
        Assert.Equal(0, launches);
    }

    [Fact]
    public void The_engine_reports_a_missing_ffmpeg_when_the_device_list_cannot_run()
    {
        using var engine = EngineWith(null, SpeakersDefault, _ => throw new InvalidOperationException("never"));
        Assert.Equal(AudioMonitorFailure.FfmpegMissing, engine.Start(Normal, _ => { }).Failure);
    }

    [Fact]
    public void The_engine_refuses_when_the_mac_output_is_the_pedal_itself()
    {
        int launches = 0;
        using var engine = EngineWith(Listing, PedalDefault, _ => { launches++; return null; });
        Assert.Equal(AudioMonitorFailure.OutputIsPedal, engine.Start(Normal, _ => { }).Failure);
        Assert.Equal(0, launches);
    }

    [Fact]
    public void An_unreadable_output_report_does_not_block_the_monitor()
    {
        System.Diagnostics.ProcessStartInfo? seen = null;
        using var engine = EngineWith(Listing, null, info => { seen = info; return StandIn("exec cat > /dev/null"); });
        Assert.True(engine.Start(Normal, _ => { }).Ok);
        Assert.NotNull(seen);
        Assert.Equal(1, seen!.ArgumentList.Count(a => a == ":1"));
        Assert.True(seen.RedirectStandardInput);
    }

    static System.Diagnostics.Process? StandIn(string script)
    {
        var info = new System.Diagnostics.ProcessStartInfo("/bin/sh") { RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add(script);
        return System.Diagnostics.Process.Start(info);
    }

    [Fact]
    public void The_engine_sends_volume_changes_and_q_to_the_child_and_stops_it()
    {
        string log = Path.Combine(temp, "stdin.log");
        var launched = new List<System.Diagnostics.ProcessStartInfo>();
        using var engine = EngineWith(Listing, SpeakersDefault, info => { launched.Add(info); return StandIn($"exec cat > '{log}'"); });
        var ended = new List<string?>();
        Assert.True(engine.Start(Normal, ended.Add).Ok);
        engine.SetVolume(0.5);
        engine.SetVolume(1);
        engine.Stop();
        engine.Stop(); // idempotent
        string text = File.ReadAllText(log);
        Assert.Equal("cvolume@mon -1 volume 0.25\ncvolume@mon -1 volume 1\nq", text);
        Assert.Empty(ended); // a requested stop is not an unexpected end
        Assert.Single(launched);
    }

    [Fact]
    public void A_child_that_dies_at_start_gives_its_last_stderr_line_as_the_reason()
    {
        using var engine = EngineWith(Listing, SpeakersDefault, _ => StandIn("echo 'Enter command: <target>' >&2; echo 'Could not open the audio device' >&2; exit 1"), startupMs: 3000);
        var result = engine.Start(Normal, _ => { });
        Assert.Equal(AudioMonitorFailure.Failed, result.Failure);
        Assert.Equal("Could not open the audio device", result.Detail);
    }

    [Fact]
    public void A_child_that_dies_later_reports_the_end_once()
    {
        using var ended = new ManualResetEventSlim();
        var reasons = new List<string?>();
        using var engine = EngineWith(Listing, SpeakersDefault, _ => StandIn("sleep 0.5; echo gone >&2; exit 2"), startupMs: 100);
        Assert.True(engine.Start(Normal, reason => { reasons.Add(reason); ended.Set(); }).Ok);
        Assert.True(ended.Wait(5000));
        Assert.Equal(["gone"], reasons);
    }

    [Fact]
    public void A_launch_that_fails_is_a_failure_not_a_crash()
    {
        using var engine = EngineWith(Listing, SpeakersDefault, _ => null);
        Assert.Equal(AudioMonitorFailure.Failed, engine.Start(Normal, _ => { }).Failure);
    }

    [Fact]
    public void A_stopped_engine_cannot_be_started_again()
    {
        int launches = 0;
        var engine = EngineWith(Listing, SpeakersDefault, _ => { launches++; return StandIn("exec cat > /dev/null"); });
        engine.Dispose();
        Assert.Equal(AudioMonitorFailure.Failed, engine.Start(Normal, _ => { }).Failure);
        Assert.Equal(0, launches);
    }

    // ---------- the Settings page ----------

    sealed class SettingsHost : ISettingsHost
    {
        public bool Connected => true;
        public bool Busy => false;
        public int Writes { get; private set; }
        public int Confirmations { get; private set; }
        public Task<DeviceSettings> ReadAsync() => Task.FromResult(SettingsAreaTests.Settings());
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change) { Writes++; return Task.FromResult(SettingsAreaTests.Settings()); }
        public Task<bool> ConfirmAsync(string message) { Confirmations++; return Task.FromResult(true); }
        public void SetLanguage(string language) => MacText.SetLanguage(language, persist: false);
    }

    static async Task<(SettingsAreaWindow Window, SettingsHost Host)> OpenPage(AudioMonitor monitor, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var host = new SettingsHost();
        var window = new SettingsAreaWindow(host, null, null, monitor);
        window.Show();
        await window.Idle();
        Named<ListBox>(window, "SettingsNav").SelectedIndex = window.AudioRow;
        return (window, host);
    }

    static T Named<T>(Control window, string name) where T : Control => SettingsAreaTests.Named<T>(window, name);

    [AvaloniaFact]
    public async Task The_audio_page_sits_before_the_images_page_in_the_app_section_with_the_switch_off()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        var (window, _) = await OpenPage(monitor);
        var labels = Named<ListBox>(window, "SettingsNav").Items.OfType<ListBoxItem>()
            .Select(i => ((i.Content as Panel)?.Children.OfType<TextBlock>().FirstOrDefault() ?? i.Content as TextBlock)?.Text).ToArray();
        Assert.Equal(["Idioma", "Audio", "Imágenes"], labels[^3..]); // Audio comes just before Imágenes, which closes «App»
        Assert.Equal(labels.Length - 2, window.AudioRow);
        Assert.False(Named<ToggleSwitch>(window, "AudioMonitorSwitch").IsChecked);
        Assert.Equal(AudioMonitor.DefaultVolume * 100, Named<Slider>(window, "AudioMonitorVolume").Value, 3);
        var latency = Named<ComboBox>(window, "AudioMonitorLatency");
        Assert.Equal(["Baja", "Normal", "Segura"], latency.Items.OfType<string>());
        Assert.Equal(1, latency.SelectedIndex);
        Assert.Equal("Apagado.", Named<TextBlock>(window, "AudioMonitorStatus").Text!.Split(' ')[0]);
        Assert.Empty(factory.Created);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Turning_the_switch_on_starts_the_engine_with_the_page_values_and_off_stops_it()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        var (window, host) = await OpenPage(monitor);
        Named<Slider>(window, "AudioMonitorVolume").Value = 40;
        Named<ComboBox>(window, "AudioMonitorLatency").SelectedIndex = 2;
        var toggle = Named<ToggleSwitch>(window, "AudioMonitorSwitch");
        toggle.IsChecked = true;
        await window.Idle();
        Assert.Equal([new AudioMonitorSettings(0.4, AudioMonitorLatency.Safe)], factory.Last.Starts);
        Assert.Equal("Escuchando la GP-200 en la salida del Mac.", Named<TextBlock>(window, "AudioMonitorStatus").Text);
        Assert.True(toggle.IsChecked);

        Named<Slider>(window, "AudioMonitorVolume").Value = 75;
        Assert.Equal(0.75, factory.Last.Volumes[^1], 3);

        toggle.IsChecked = false;
        Assert.Equal(AudioMonitorState.Off, monitor.State);
        Assert.True(factory.Last.Disposed);
        Assert.Equal(0, host.Writes);
        Assert.Equal(0, host.Confirmations); // the monitor never writes (nor asks to write) pedal settings
        window.Close();
    }

    [AvaloniaFact]
    public async Task Choosing_a_latency_while_listening_restarts_with_that_buffer()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        var (window, _) = await OpenPage(monitor);
        Named<ToggleSwitch>(window, "AudioMonitorSwitch").IsChecked = true;
        await window.Idle();
        Named<ComboBox>(window, "AudioMonitorLatency").SelectedIndex = 0;
        await window.Idle();
        Assert.Equal(2, factory.Created.Count);
        Assert.Equal(AudioMonitorLatency.Low, factory.Last.Starts.Single().Latency);
        Assert.True(Named<ToggleSwitch>(window, "AudioMonitorSwitch").IsChecked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_absent_pedal_puts_the_switch_back_off_and_shows_the_message()
    {
        var factory = new Factory { Make = () => new FakeEngine { Result = new(AudioMonitorFailure.DeviceAbsent) } };
        using var monitor = Monitor(factory);
        var (window, _) = await OpenPage(monitor);
        var toggle = Named<ToggleSwitch>(window, "AudioMonitorSwitch");
        toggle.IsChecked = true;
        await window.Idle();
        Assert.False(toggle.IsChecked);
        Assert.Equal(AbsentMessage, Named<TextBlock>(window, "AudioMonitorStatus").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_page_follows_a_stop_that_comes_from_outside()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        var (window, _) = await OpenPage(monitor);
        monitor.PedalConnectionChanged(true);
        var toggle = Named<ToggleSwitch>(window, "AudioMonitorSwitch");
        toggle.IsChecked = true;
        await window.Idle();
        monitor.PedalConnectionChanged(false);
        Assert.False(toggle.IsChecked);
        Assert.Contains("se desconectó", Named<TextBlock>(window, "AudioMonitorStatus").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_page_is_in_english_and_the_monitor_is_not_stopped_by_a_language_change()
    {
        var factory = new Factory();
        using var monitor = Monitor(factory);
        var (window, _) = await OpenPage(monitor);
        Named<ToggleSwitch>(window, "AudioMonitorSwitch").IsChecked = true;
        await window.Idle();
        Named<ListBox>(window, "SettingsNav").SelectedIndex = SettingsAreaWindow.AgentsRow - 1; // Idioma
        Named<ComboBox>(window, "SettingsLanguage").SelectedIndex = 0; // English
        await window.Idle();
        Named<ListBox>(window, "SettingsNav").SelectedIndex = window.AudioRow;
        Assert.Equal("Listening to the GP-200 on the Mac's output.", Named<TextBlock>(window, "AudioMonitorStatus").Text);
        Assert.Equal(["Low", "Normal", "Safe"], Named<ComboBox>(window, "AudioMonitorLatency").Items.OfType<string>());
        Assert.Equal(AudioMonitorState.Running, monitor.State);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Without_a_monitor_the_settings_have_no_audio_page()
    {
        var host = new SettingsHost();
        var window = new SettingsAreaWindow(host);
        window.Show();
        await window.Idle();
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<ToggleSwitch>(), t => t.Name == "AudioMonitorSwitch");
        window.Close();
    }

    // ---------- wiring in the editor window ----------

    async Task<(EditorWindow Window, SettingsAreaWindow Settings, Factory Factory)> OpenInEditor()
    {
        MacText.SetLanguage("es", persist: false);
        var factory = new Factory();
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.PersistLanguageChoice = false;
        window.SettingsReadForTest = () => Task.FromResult(SettingsAreaTests.Settings()); // never open MIDI
        window.AudioEngineForTest = factory.Create; // never real audio
        window.AudioPreferencesForTest = Path.Combine(temp, "editor-audio.json"); // never the user's preferences
        window.Show();
        Assert.True(await window.NavigateAsync("SettingsWindow"));
        var settings = Assert.IsType<SettingsAreaWindow>(window.ActiveArea);
        await settings.Idle();
        return (window, settings, factory);
    }

    [AvaloniaFact]
    public async Task The_editor_hosts_the_audio_page_and_the_monitor_survives_a_language_change()
    {
        var (window, settings, factory) = await OpenInEditor();
        var audioItem = Named<ListBox>(settings, "SettingsNav").Items.OfType<ListBoxItem>().ToList()[^2]; // Imágenes closes «App»
        Assert.Equal("Audio", ((Panel)audioItem.Content!).Children.OfType<TextBlock>().Single().Text);
        Named<ListBox>(settings, "SettingsNav").SelectedIndex = settings.AudioRow;
        Named<ToggleSwitch>(settings, "AudioMonitorSwitch").IsChecked = true;
        await settings.Idle();
        Assert.Equal(AudioMonitorState.Running, window.AudioMonitorOwner().State);

        Named<ListBox>(settings, "SettingsNav").SelectedIndex = SettingsAreaWindow.AgentsRow - 1;
        Named<ComboBox>(settings, "SettingsLanguage").SelectedIndex = 0; // English rebuilds the shell
        await settings.Idle();
        Assert.Single(factory.Created); // the same engine: nothing restarted, nothing orphaned
        Assert.Equal(AudioMonitorState.Running, window.AudioMonitorOwner().State);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Closing_the_editor_stops_the_monitor()
    {
        var (window, settings, factory) = await OpenInEditor();
        Named<ListBox>(settings, "SettingsNav").SelectedIndex = settings.AudioRow;
        Named<ToggleSwitch>(settings, "AudioMonitorSwitch").IsChecked = true;
        await settings.Idle();
        Assert.Equal(AudioMonitorState.Running, window.AudioMonitorOwner().State);
        window.Close();
        Assert.True(factory.Last.Disposed);
        Assert.Equal(AudioMonitorState.Off, window.AudioMonitorOwner().State);
    }
}
