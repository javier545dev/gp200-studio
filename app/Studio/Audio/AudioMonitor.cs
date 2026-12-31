// Our own (odd/tasks/roadmap-songs-live.md T14 / S10): "Escuchar en el Mac". The controller behind the Settings -> App ->
// Audio page: it routes the GP-200's USB audio input to the Mac's default output through an engine (an interface, so tests
// never open audio) and keeps the user's volume / latency choice. It never touches the pedal: no MIDI, no settings write.
//
// The switch is never remembered: the monitor always starts off, so the app can never start playing by itself.
using System.Text.Json;
using Avalonia.Threading;

namespace Gp200.Replica;

/// <summary>Buffer choice of the page (Baja / Normal / Segura); the engine maps it to a buffer size.</summary>
public enum AudioMonitorLatency { Low, Normal, Safe }

/// <summary>What the engine is asked to run: a volume in 0..1 (the slider position) and the latency choice.</summary>
internal readonly record struct AudioMonitorSettings(double Volume, AudioMonitorLatency Latency)
{
    /// <summary>Frames per packet handed to the output: 256 / 512 / 1024 (5.8 / 11.6 / 23 ms at 44.1 kHz).</summary>
    internal int BufferFrames => Latency switch
    {
        AudioMonitorLatency.Low => 256,
        AudioMonitorLatency.Safe => 1024,
        _ => 512,
    };
}

public enum AudioMonitorFailure { None, DeviceAbsent, OutputIsPedal, FfmpegMissing, Failed }

internal readonly record struct AudioMonitorStartResult(AudioMonitorFailure Failure, string? Detail = null)
{
    internal static AudioMonitorStartResult Started => new(AudioMonitorFailure.None);
    internal bool Ok => Failure == AudioMonitorFailure.None;
}

/// <summary>The thing that actually moves audio. <see cref="Start"/> blocks (device lookup, process launch): never call it on the UI thread.</summary>
internal interface IAudioMonitorEngine : IDisposable
{
    /// <summary>Starts routing; <paramref name="onEnded"/> runs (on any thread, once) if the engine stops by itself, never after <see cref="Stop"/>.</summary>
    AudioMonitorStartResult Start(AudioMonitorSettings settings, Action<string?> onEnded);
    /// <summary>Changes the volume (0..1) of a running engine without restarting it.</summary>
    void SetVolume(double volume);
    void Stop();
}

public enum AudioMonitorState { Off, Starting, Running, Absent, OutputIsPedal, Unavailable, Failed, PedalDisconnected, DeviceLost }

internal sealed class AudioMonitor : IDisposable
{
    internal const double DefaultVolume = 0.7; // never start loud
    readonly Func<IAudioMonitorEngine> factory;
    readonly string? preferencesPath;
    readonly Action<Action> post;
    readonly object gate = new();
    IAudioMonitorEngine? engine;
    int generation; // bumped by every start/stop: a late engine result or end of a replaced engine is ignored
    bool pedalConnected;
    bool disposed;
    string? detail;

    /// <param name="factory">One engine per run.</param>
    /// <param name="preferencesPath">JSON file for volume and latency (null = not remembered).</param>
    /// <param name="post">Marshals the engine's own end notification to the UI thread (tests run it inline).</param>
    internal AudioMonitor(Func<IAudioMonitorEngine> factory, string? preferencesPath = null, Action<Action>? post = null)
    {
        this.factory = factory;
        this.preferencesPath = preferencesPath;
        this.post = post ?? (action => Dispatcher.UIThread.Post(action));
        if (preferencesPath is not null) (Volume, Latency) = AudioMonitorPreferences.Load(preferencesPath);
    }

    /// <summary>~/Library/Application Support/GP200 Replica/audio-monitor.json (the folder keeps its historical name).</summary>
    internal static string UserPreferencesPath => Path.Combine(AppPaths.Root, "audio-monitor.json");

    internal AudioMonitorState State { get; private set; }
    internal double Volume { get; private set; } = DefaultVolume;
    internal AudioMonitorLatency Latency { get; private set; } = AudioMonitorLatency.Normal;
    /// <summary>True while starting or running: what the switch shows.</summary>
    internal bool IsOn => State is AudioMonitorState.Starting or AudioMonitorState.Running;
    /// <summary>Raised after every state, volume or latency change (on the thread that made it).</summary>
    internal event Action? Changed;

    /// <summary>The message for the current state, in the UI language.</summary>
    internal string StatusText => Describe(State, detail);

    internal static string Describe(AudioMonitorState state, string? detail) => state switch
    {
        AudioMonitorState.Off => MacText.T("Apagado. Actívalo para oír la GP-200 por la salida del Mac."),
        AudioMonitorState.Starting => MacText.T("Iniciando…"),
        AudioMonitorState.Running => MacText.T("Escuchando la GP-200 en la salida del Mac."),
        AudioMonitorState.Absent => MacText.T("Conecta la GP-200 y activa USB Audio → Normal en la pedalera"),
        AudioMonitorState.OutputIsPedal => MacText.T("La salida del Mac es la GP-200: elige otra salida en Ajustes del Sistema → Sonido."),
        AudioMonitorState.Unavailable => MacText.T("Falta ffmpeg: instálalo (brew install ffmpeg) para escuchar la GP-200 en el Mac."),
        AudioMonitorState.Failed => MacText.T("No se pudo escuchar: ") + (string.IsNullOrWhiteSpace(detail) ? MacText.T("error desconocido") : detail),
        AudioMonitorState.PedalDisconnected => MacText.T("Detenido: la GP-200 se desconectó."),
        AudioMonitorState.DeviceLost => MacText.T("Detenido: la GP-200 dejó de enviar audio."),
        _ => "",
    };

    /// <summary>Starts listening. Safe to call twice and while a start is running; a refusal leaves the monitor off with its reason in <see cref="State"/>.</summary>
    internal async Task StartAsync()
    {
        IAudioMonitorEngine created;
        int mine;
        AudioMonitorSettings settings;
        lock (gate)
        {
            if (disposed || IsOn) return;
            mine = ++generation;
            created = engine = factory();
            settings = new AudioMonitorSettings(Volume, Latency);
            detail = null;
            State = AudioMonitorState.Starting;
        }
        Changed?.Invoke();
        AudioMonitorStartResult result;
        try { result = await Task.Run(() => created.Start(settings, reason => post(() => EngineEnded(created, mine, reason)))); }
        catch (Exception error)
        {
            result = new AudioMonitorStartResult(AudioMonitorFailure.Failed, error.Message);
        }
        lock (gate)
        {
            if (mine != generation) { Release(created); return; } // stopped (or restarted) while it was starting
            if (result.Ok) { State = AudioMonitorState.Running; }
            else
            {
                engine = null;
                detail = result.Detail;
                State = result.Failure switch
                {
                    AudioMonitorFailure.DeviceAbsent => AudioMonitorState.Absent,
                    AudioMonitorFailure.OutputIsPedal => AudioMonitorState.OutputIsPedal,
                    AudioMonitorFailure.FfmpegMissing => AudioMonitorState.Unavailable,
                    _ => AudioMonitorState.Failed,
                };
                Release(created);
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Stops listening (idempotent).</summary>
    internal void Stop() => StopWith(AudioMonitorState.Off);

    void StopWith(AudioMonitorState final)
    {
        IAudioMonitorEngine? old;
        lock (gate)
        {
            generation++;
            old = engine;
            engine = null;
            if (State == final && old is null) return;
            State = final;
        }
        if (old is not null) Release(old);
        Changed?.Invoke();
    }

    static void Release(IAudioMonitorEngine engine)
    {
        try { engine.Stop(); }
        finally { engine.Dispose(); }
    }

    void EngineEnded(IAudioMonitorEngine ended, int run, string? reason)
    {
        lock (gate)
        {
            if (run != generation || engine != ended) return; // a replaced or already stopped engine
            generation++;
            engine = null;
            detail = reason;
            State = AudioMonitorState.DeviceLost;
        }
        Release(ended);
        Changed?.Invoke();
    }

    /// <summary>Volume 0..1 (clamped). A running engine follows at once; the choice is remembered.</summary>
    internal void SetVolume(double volume)
    {
        volume = double.IsNaN(volume) ? DefaultVolume : Math.Clamp(volume, 0, 1);
        IAudioMonitorEngine? running;
        lock (gate)
        {
            Volume = volume;
            running = State == AudioMonitorState.Running ? engine : null;
        }
        try { running?.SetVolume(volume); }
        catch (Exception error) when (error is IOException or InvalidOperationException or ObjectDisposedException) { /* the engine ended meanwhile */ }
        Save();
        Changed?.Invoke();
    }

    /// <summary>Picks the buffer size; while listening the engine is restarted with it (a short gap).</summary>
    internal async Task SetLatencyAsync(AudioMonitorLatency latency)
    {
        bool restart;
        lock (gate)
        {
            if (Latency == latency) return;
            Latency = latency;
            restart = IsOn;
        }
        Save();
        if (!restart) { Changed?.Invoke(); return; }
        StopWith(AudioMonitorState.Off);
        await StartAsync();
    }

    /// <summary>
    /// The editor's pedal connection changed. Only the connected -> disconnected edge stops a running monitor: USB audio does
    /// not need the editor's MIDI session, so a monitor started before connecting keeps playing.
    /// </summary>
    internal void PedalConnectionChanged(bool connected)
    {
        bool lost = pedalConnected && !connected;
        pedalConnected = connected;
        if (lost && IsOn) StopWith(AudioMonitorState.PedalDisconnected);
    }

    void Save()
    {
        if (preferencesPath is not null) AudioMonitorPreferences.Save(preferencesPath, Volume, Latency);
    }

    public void Dispose()
    {
        lock (gate) disposed = true;
        StopWith(AudioMonitorState.Off);
    }
}

/// <summary>Volume and latency on this Mac: one small JSON file. Anything unreadable reads as the defaults; a failed save is silent.</summary>
internal static class AudioMonitorPreferences
{
    const long MaxBytes = 4096;

    internal static (double Volume, AudioMonitorLatency Latency) Load(string path)
    {
        double volume = AudioMonitor.DefaultVolume;
        var latency = AudioMonitorLatency.Normal;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is 0 or > MaxBytes) return (volume, latency);
            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (volume, latency);
            if (root.TryGetProperty("volume", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double parsed) && double.IsFinite(parsed))
                volume = Math.Clamp(parsed, 0, 1);
            if (root.TryGetProperty("latency", out var l) && l.ValueKind == JsonValueKind.String
                && Enum.TryParse(l.GetString(), ignoreCase: false, out AudioMonitorLatency choice) && Enum.IsDefined(choice))
                latency = choice;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return (AudioMonitor.DefaultVolume, AudioMonitorLatency.Normal);
        }
        return (volume, latency);
    }

    internal static void Save(string path, double volume, AudioMonitorLatency latency)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new { volume = Math.Round(volume, 3), latency = latency.ToString() }));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A preference that cannot be saved is not worth an error: it is only the slider position.
        }
    }
}
