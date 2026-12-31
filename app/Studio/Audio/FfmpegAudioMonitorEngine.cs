// Our own (odd/tasks/roadmap-songs-live.md T14 / S10): the monitor engine, ONE ffmpeg child process:
//
//   ffmpeg -f avfoundation -i ":<GP-200 index>"  ->  pan (channels 1-2)  ->  volume@mon  ->  asetnsamples  ->  -f audiotoolbox -
//
// WHY ffmpeg and not native CoreAudio (AUHAL / AudioQueue through P/Invoke), decided 2026-12-30:
//   * ffmpeg is already a dependency (the USB level meter, UsbAudioMeter, and the AI audio analysis use it), so no new heavy
//     dependency; a native AUHAL input + output pair needs a lock-free ring buffer, sample-rate conversion between the pedal
//     (44.1 kHz) and the output device and a channel map, all of which fail as silence or noise, and none of which can be
//     verified without playing audio. The task forbids playing audio in tests and in the smoke check.
//   * Measured on this Mac (ffmpeg 9.1, GP-200 on USB, no audio played):
//       - avfoundation delivers the pedal's 6 channels in 512-frame packets every ~11.6 ms (44.1 kHz): capture side 12-23 ms;
//       - the audiotoolbox muxer queues about 6 packets before it blocks, so its depth scales with the packet size
//         (256 frames ~35 ms, 1024 frames ~139 ms of silence, read from `-progress` out_time of an `anullsrc` write);
//       - `-f avfoundation` allows several readers: a second capture ran next to the level meter's own ffmpeg.
//       - the `volume` filter takes runtime commands from stdin ("c" key), verified on a sine source into `-f null`: -18 dB -> -38 dB
//         with no restart and no glitch.
//   * Estimated total (capture + queue upper bound + ~10 ms of hardware): Baja ~55-70 ms, Normal ~90-105 ms, Segura ~170-190 ms.
//     NOT measured end to end (that needs a sound). To play with no delay use the pedal's own outputs/headphones; this monitor is
//     for practising through the Mac speakers. A native AUHAL engine would reach ~10-20 ms; it is the follow-up if that matters, and
//     fits behind the same IAudioMonitorEngine interface.
//
// Channels: the pedal exposes 6 inputs; only channels 1-2 (the processed stereo pair) are routed. Which signals they carry depends
// on the pedal's "USB Rec Mode" (the meter has the same caveat). The Mac's DEFAULT output is used (no -audio_device_index); when that
// default is the GP-200 itself the engine refuses, because the pedal's USB return would feed its own input.
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Gp200.Replica;

internal sealed class FfmpegAudioMonitorEngine : IAudioMonitorEngine
{
    const int StdErrTail = 6;
    readonly Func<string?> listDevices;
    readonly Func<string?> readOutputReport;
    readonly Func<ProcessStartInfo, Process?> launch;
    readonly TimeSpan startup, grace;
    readonly object gate = new();
    Process? process;
    readonly Queue<string> tail = new();
    bool stopped;
    bool requestedStop;
    readonly EventHandler exitHook;

    /// <param name="startup">How long a fresh ffmpeg must stay alive to count as started (permission denied, busy device and bad filters exit within it).</param>
    /// <param name="grace">How long a "q" gets to end ffmpeg before it is killed.</param>
    internal FfmpegAudioMonitorEngine(Func<string?>? listDevices = null, Func<string?>? readOutputReport = null, Func<ProcessStartInfo, Process?>? launch = null,
        TimeSpan? startup = null, TimeSpan? grace = null)
    {
        this.listDevices = listDevices ?? (() => Run("ffmpeg", "-hide_banner", "-f", "avfoundation", "-list_devices", "true", "-i", ""));
        this.readOutputReport = readOutputReport ?? (() => Run("system_profiler", "SPAudioDataType", "-json"));
        this.launch = launch ?? Process.Start;
        this.startup = startup ?? TimeSpan.FromMilliseconds(900);
        this.grace = grace ?? TimeSpan.FromMilliseconds(400);
        exitHook = (_, _) => Stop(); // a normal app exit never leaves ffmpeg playing
        AppDomain.CurrentDomain.ProcessExit += exitHook;
    }

    /// <summary>Squared curve (a slider at half is a quarter of the amplitude, about -12 dB); never above unity, so a monitor cannot be louder than the pedal.</summary>
    internal static double Gain(double volume)
    {
        double v = double.IsNaN(volume) ? 0 : Math.Clamp(volume, 0, 1);
        return Math.Round(v * v, 4);
    }

    /// <summary>The ffmpeg arguments for the pedal at <paramref name="device"/> (index in the avfoundation audio list).</summary>
    internal static List<string> BuildArguments(int device, AudioMonitorSettings settings) =>
    [
        "-hide_banner", "-loglevel", "error",
        "-fflags", "nobuffer", "-flags", "low_delay", "-probesize", "32", "-analyzeduration", "0",
        "-f", "avfoundation", "-i", $":{device}",
        "-af", $"pan=stereo|c0=c0|c1=c1,volume@mon={Format(Gain(settings.Volume))},asetnsamples=n={settings.BufferFrames}:p=0",
        "-f", "audiotoolbox", "-",
    ];

    static string Format(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>True when the system report names the GP-200 as the default output device.</summary>
    internal static bool DefaultOutputIsPedal(string? systemProfilerJson)
    {
        if (string.IsNullOrWhiteSpace(systemProfilerJson)) return false;
        try
        {
            using var json = JsonDocument.Parse(systemProfilerJson);
            if (!json.RootElement.TryGetProperty("SPAudioDataType", out var groups) || groups.ValueKind != JsonValueKind.Array) return false;
            foreach (var group in groups.EnumerateArray())
            {
                if (!group.TryGetProperty("_items", out var items) || items.ValueKind != JsonValueKind.Array) continue;
                foreach (var item in items.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object
                        || !item.TryGetProperty("coreaudio_default_audio_output_device", out var flag) || flag.GetString() != "spaudio_yes") continue;
                    string name = item.TryGetProperty("_name", out var n) ? n.GetString() ?? "" : "";
                    name = name.Replace(" ", "", StringComparison.Ordinal);
                    if (name.Contains("GP-200", StringComparison.OrdinalIgnoreCase) || name.Contains("GP200", StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
        }
        catch (JsonException) { /* unreadable report: do not block the monitor on it */ }
        return false;
    }

    public AudioMonitorStartResult Start(AudioMonitorSettings settings, Action<string?> onEnded)
    {
        lock (gate) if (stopped) return new(AudioMonitorFailure.Failed, "detenido");
        if (listDevices() is not { } listing) return new(AudioMonitorFailure.FfmpegMissing);
        if (UsbAudioMeter.FindDevice(listing) is not int device) return new(AudioMonitorFailure.DeviceAbsent);
        if (DefaultOutputIsPedal(readOutputReport())) return new(AudioMonitorFailure.OutputIsPedal);

        var info = new ProcessStartInfo(Gp200.Ai.Audio.AudioAnalysis.FfmpegPath)
        {
            RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false,
        };
        foreach (string argument in BuildArguments(device, settings)) info.ArgumentList.Add(argument);
        Process? started;
        try { started = launch(info); }
        catch (System.ComponentModel.Win32Exception) { return new(AudioMonitorFailure.FfmpegMissing); }
        if (started is null) return new(AudioMonitorFailure.Failed, "ffmpeg no arrancó");
        lock (gate)
        {
            if (stopped) { Kill(started); return new(AudioMonitorFailure.Failed, "detenido"); }
            process = started;
        }
        _ = started.StandardOutput.ReadToEndAsync(); // drained: a chatty ffmpeg never blocks
        _ = Task.Run(() => DrainErrors(started));
        var exited = Task.Run(async () =>
        {
            await started.WaitForExitAsync();
            await Task.Delay(100); // let the stderr reader take the last line
        });
        if (exited.Wait(startup))
        {
            lock (gate) if (process == started) process = null;
            return new(AudioMonitorFailure.Failed, LastError() ?? $"ffmpeg terminó (código {started.ExitCode})");
        }
        _ = exited.ContinueWith(_ =>
        {
            bool requested;
            lock (gate) { requested = requestedStop; if (process == started) process = null; }
            if (!requested) onEnded(LastError());
        }, TaskScheduler.Default);
        return AudioMonitorStartResult.Started;
    }

    void DrainErrors(Process started)
    {
        try
        {
            string? line;
            while ((line = started.StandardError.ReadLine()) is not null)
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("Enter command:", StringComparison.Ordinal) || line.StartsWith("Command reply", StringComparison.Ordinal)) continue;
                lock (tail)
                {
                    tail.Enqueue(line.Trim());
                    while (tail.Count > StdErrTail) tail.Dequeue();
                }
            }
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or ObjectDisposedException) { /* process gone */ }
    }

    string? LastError()
    {
        lock (tail) return tail.Count == 0 ? null : tail.Last();
    }

    public void SetVolume(double volume)
    {
        lock (gate)
        {
            if (process is not { HasExited: false } running) return;
            try
            {
                // ffmpeg's interactive "c" key: <target> <time|-1> <command> <argument>, ended by a newline.
                running.StandardInput.Write($"cvolume@mon -1 volume {Format(Gain(volume))}\n");
                running.StandardInput.Flush();
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or ObjectDisposedException) { /* ended meanwhile */ }
        }
    }

    public void Stop()
    {
        Process? running;
        lock (gate)
        {
            stopped = true;
            requestedStop = true;
            running = process;
            process = null;
        }
        if (running is null) return;
        try
        {
            running.StandardInput.Write('q'); // ffmpeg's own quit key: closes the audio queue cleanly
            running.StandardInput.Flush();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or ObjectDisposedException) { /* already gone */ }
        try { if (!running.WaitForExit(grace)) Kill(running); }
        catch (InvalidOperationException) { /* already gone */ }
    }

    static void Kill(Process running)
    {
        try { if (!running.HasExited) running.Kill(); }
        catch (InvalidOperationException) { /* already gone */ }
    }

    public void Dispose()
    {
        AppDomain.CurrentDomain.ProcessExit -= exitHook;
        Stop();
    }

    /// <summary>Runs a short tool and returns what it printed (stderr for ffmpeg listings, stdout otherwise); null if it is missing or hangs.</summary>
    static string? Run(string tool, params string[] args)
    {
        try
        {
            string path = tool == "ffmpeg" ? Gp200.Ai.Audio.AudioAnalysis.FfmpegPath : tool;
            var info = new ProcessStartInfo(path) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
            foreach (string a in args) info.ArgumentList.Add(a);
            using var p = Process.Start(info)!;
            var err = p.StandardError.ReadToEndAsync();
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(10000))
            {
                p.Kill();
                return null;
            }
            return tool == "ffmpeg" ? err.Result : output.Result;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
