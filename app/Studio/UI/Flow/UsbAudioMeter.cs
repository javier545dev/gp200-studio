// Our own (redesign T7): input/output level of the GP-200 USB audio, captured with ffmpeg's AVFoundation input.
// The editor protocol has no level or DSP read ("The pedal displays DSP load locally", Custom 0.8.4 public protocol),
// but the pedal is a USB audio interface, so its signal can be measured on the Mac.
using System.Diagnostics;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Gp200.Replica;

internal sealed class UsbAudioMeter : IDisposable
{
    internal const double FloorDb = -60;
    const int Rate = 48000, Block = Rate / 20; // 50 ms of stereo frames
    // ffmpeg 7+ appends "[uid:...]"; older builds end the line after the name.
    static readonly Regex DeviceLine = new(@"\[(\d+)\]\s+(.+?)\s*(?:\[uid:[^\]]*\])?\s*$", RegexOptions.CultureInvariant | RegexOptions.Multiline);
    Process? process;
    CancellationTokenSource? cancel;
    readonly object gate = new();
    bool disposed;
    readonly Func<string?> listDevices;
    readonly Func<ProcessStartInfo, Process?> launch;

    internal UsbAudioMeter(Func<string?>? listDevices = null, Func<ProcessStartInfo, Process?>? launch = null)
    {
        this.listDevices = listDevices ?? (() => Run("-hide_banner", "-f", "avfoundation", "-list_devices", "true", "-i", ""));
        this.launch = launch ?? Process.Start;
    }

    /// <summary>Index of the GP-200 in the audio section of `ffmpeg -f avfoundation -list_devices true -i ""`.</summary>
    internal static int? FindDevice(string listing)
    {
        int audio = listing.IndexOf("AVFoundation audio devices:", StringComparison.Ordinal);
        if (audio < 0) return null;
        foreach (Match m in DeviceLine.Matches(listing[audio..]))
        {
            string name = m.Groups[2].Value.Replace(" ", "", StringComparison.Ordinal);
            if (name.Contains("GP-200", StringComparison.OrdinalIgnoreCase) || name.Contains("GP200", StringComparison.OrdinalIgnoreCase))
                return int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }
        return null;
    }

    /// <summary>Peak of each channel of interleaved stereo samples, in dBFS (floored at <see cref="FloorDb"/>).</summary>
    internal static (double Left, double Right) PeakDb(ReadOnlySpan<float> interleaved)
    {
        float left = 0, right = 0;
        for (int i = 0; i + 1 < interleaved.Length; i += 2)
        {
            left = Math.Max(left, Math.Abs(interleaved[i]));
            right = Math.Max(right, Math.Abs(interleaved[i + 1]));
        }
        static double Db(float peak) => peak <= 0 ? FloorDb : Math.Max(FloorDb, 20 * Math.Log10(peak));
        return (Db(left), Db(right));
    }

    static string? Run(params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(Gp200.Ai.Audio.AudioAnalysis.FfmpegPath) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var a in args) info.ArgumentList.Add(a);
            using var p = Process.Start(info)!;
            var err = p.StandardError.ReadToEndAsync();
            _ = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(10000))
            {
                p.Kill();
                return null; // listing hung: treat as no device
            }
            return err.Result;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null; // ffmpeg not installed: no meters.
        }
    }

    /// <summary>Starts capturing the GP-200 audio input; returns false (and reports nothing) when it is not present.</summary>
    internal bool Start(Action<double, double> onLevels, Action? onEnded = null)
    {
        if (listDevices() is not { } listing || FindDevice(listing) is not int device)
            return false;
        var info = new ProcessStartInfo(Gp200.Ai.Audio.AudioAnalysis.FfmpegPath) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-hide_banner", "-loglevel", "error", "-f", "avfoundation", "-i", $":{device}", "-ac", "2", "-ar", $"{Rate}", "-f", "f32le", "-" })
            info.ArgumentList.Add(a);
        // Start runs off the UI thread: a disconnect (Dispose) during the listing must win, never leave a capture behind.
        lock (gate)
        {
            if (disposed) return false;
            process = launch(info);
            if (process is null) return false;
            cancel = new CancellationTokenSource();
        }
        var token = cancel.Token;
        var stdout = process.StandardOutput.BaseStream;
        _ = process.StandardError.ReadToEndAsync(); // drained so a chatty ffmpeg never blocks
        _ = Task.Run(async () =>
        {
            var bytes = new byte[Block * 2 * sizeof(float)];
            while (!token.IsCancellationRequested)
            {
                int read = 0;
                while (read < bytes.Length)
                {
                    int n;
                    try { n = await stdout.ReadAsync(bytes.AsMemory(read), token); }
                    catch (OperationCanceledException) { return; }
                    if (n == 0)
                    {
                        if (!token.IsCancellationRequested) onEnded?.Invoke(); // capture stopped by itself
                        return;
                    }
                    read += n;
                }
                var (l, r) = PeakDb(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes));
                onLevels(l, r);
            }
        }, token);
        return true;
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            cancel?.Cancel();
            try { if (process is { HasExited: false }) process.Kill(); }
            catch (InvalidOperationException) { /* already gone */ }
            process?.Dispose();
        }
    }
}

/// <summary>Two thin vertical bars (L, R); empty with a dashed outline when there is no USB audio.</summary>
internal sealed class LevelMeter : Control
{
    static readonly IBrush Good = Brush.Parse("#4ADE80"), Hot = Brush.Parse("#F5B942"), Clipping = Brush.Parse("#FF7B72");
    static readonly Pen Outline = new(UiTheme.Text3, 1, new DashStyle([2, 2], 0));

    internal LevelMeter()
    {
        Width = 12; // two 5 px bars, 2 px apart (artboard .mtr .bars)
        Height = 40;
        ToolTip.SetTip(this, MacText.T("Nivel L/R del audio USB de la GP-200. Lo que lleva cada canal depende de «USB Rec Mode» en los ajustes del pedal."));
    }

    internal bool HasSignal { get; private set; }
    internal double LeftFill { get; private set; }
    internal double RightFill { get; private set; }
    /// <summary>The louder channel, in dB, for the reading over the bars.</summary>
    internal double PeakDb { get; private set; } = UsbAudioMeter.FloorDb;
    internal event Action? Updated;

    static double Fill(double db) => Math.Clamp((db - UsbAudioMeter.FloorDb) / -UsbAudioMeter.FloorDb, 0, 1);

    internal void Reset()
    {
        HasSignal = false;
        LeftFill = RightFill = 0;
        PeakDb = UsbAudioMeter.FloorDb;
        InvalidateVisual();
        Updated?.Invoke();
    }

    internal void SetLevels(double leftDb, double rightDb)
    {
        HasSignal = true;
        LeftFill = Fill(leftDb);
        RightFill = Fill(rightDb);
        PeakDb = Math.Max(leftDb, rightDb);
        void Show() { InvalidateVisual(); Updated?.Invoke(); }
        if (Dispatcher.UIThread.CheckAccess()) Show();
        else Dispatcher.UIThread.Post(Show);
    }

    public override void Render(DrawingContext context)
    {
        double bar = (Bounds.Width - 2) / 2;
        for (int i = 0; i < 2; i++)
        {
            var rect = new Rect(i * (bar + 2), 0, bar, Bounds.Height);
            // Without USB audio the bars are empty dashed outlines; with it, a dim track filled from the bottom.
            if (HasSignal) context.DrawRectangle(UiTheme.Line2, null, rect, 2, 2);
            else context.DrawRectangle(null, Outline, rect.Deflate(0.5), 2, 2);
            double fill = i == 0 ? LeftFill : RightFill;
            if (!HasSignal || fill <= 0) continue;
            var brush = fill > 0.95 ? Clipping : fill > 0.8 ? Hot : Good;
            context.DrawRectangle(brush, null, new Rect(rect.X, rect.Bottom - rect.Height * fill, rect.Width, rect.Height * fill), 2, 2);
        }
    }
}
