// Port of gp-200-presets/tools/lib/audio.mjs: measure a recording with code (ffmpeg decode + FFT).
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Gp200.Ai.Song;

namespace Gp200.Ai.Audio;

public sealed record Section(double Start, double End);

public sealed record AudioFeatures(double DurationSec, double RmsDb, double PeakDb, double CrestDb, double CentroidHz, IReadOnlyList<KeyValuePair<string, double>> BandsDb);

public static class AudioAnalysis
{
    public const int Rate = 22050;
    const int Frame = 2048;
    const int Hop = 1024;
    const int MaxFrames = 1500;
    const double SilenceDb = -60;
    public static readonly (string Name, double Lo, double Hi)[] Bands =
    [
        ("low 80-250 Hz", 80, 250),
        ("lowMid 250-800 Hz", 250, 800),
        ("mid 800 Hz-2 kHz", 800, 2000),
        ("highMid 2-5 kHz", 2000, 5000),
        ("high 5-10 kHz", 5000, 10000),
    ];
    static readonly Regex Time = new(@"^(?:(\d+):)?(\d+(?:\.\d+)?)$");

    /// <summary>"1:30-2:10" or "90-130" -> seconds.</summary>
    public static Section ParseSection(string text)
    {
        static double ToSeconds(string? t)
        {
            var m = Time.Match((t ?? "").Trim());
            return m.Success ? (m.Groups[1].Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0) * 60 + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : double.NaN;
        }
        var parts = text.Split('-');
        double start = ToSeconds(parts.ElementAtOrDefault(0));
        double end = ToSeconds(parts.ElementAtOrDefault(1));
        if (parts.Length > 2 || !(start >= 0) || !(end > start)) throw new SongException("--section must look like 1:30-2:10 with start before end");
        return new Section(start, end);
    }

    /// <summary>ffmpeg from Homebrew or /usr/local when present (an app opened from Finder has no Homebrew PATH), else PATH.</summary>
    public static string FfmpegPath { get; } =
        new[] { "/opt/homebrew/bin/ffmpeg", "/usr/local/bin/ffmpeg" }.FirstOrDefault(File.Exists) ?? "ffmpeg";

    static byte[] Ffmpeg(string path, Section? section, string format)
    {
        var info = new ProcessStartInfo(FfmpegPath) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-nostdin" }) info.ArgumentList.Add(a);
        if (section is not null)
        {
            info.ArgumentList.Add("-ss");
            info.ArgumentList.Add(Js.Number(section.Start));
            info.ArgumentList.Add("-to");
            info.ArgumentList.Add(Js.Number(section.End));
        }
        foreach (var a in new[] { "-i", path, "-vn", "-ac", "1", "-ar", Rate.ToString(CultureInfo.InvariantCulture), "-f", format, "-" }) info.ArgumentList.Add(a);
        Process process;
        try
        {
            process = Process.Start(info)!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new SongException("ffmpeg is required to read audio (brew install ffmpeg)");
        }
        using (process)
        {
            using var output = new MemoryStream();
            var stderr = process.StandardError.ReadToEndAsync();
            process.StandardOutput.BaseStream.CopyTo(output);
            process.WaitForExit();
            _ = stderr.Result;
            if (process.ExitCode != 0 || output.Length == 0) throw new SongException($"could not decode {Path.GetFileName(path)}");
            return output.ToArray();
        }
    }

    /// <summary>Decode a file (or a section of it) to mono float samples at <see cref="Rate"/>.</summary>
    public static float[] DecodeAudio(string path, Section? section = null)
    {
        var raw = Ffmpeg(path, section, "f32le");
        var samples = new float[raw.Length / 4];
        Buffer.BlockCopy(raw, 0, samples, 0, samples.Length * 4);
        return samples;
    }

    /// <summary>The same section as mono 16-bit WAV, for models that listen to audio.</summary>
    public static byte[] SectionWav(string path, Section? section = null) => Ffmpeg(path, section, "wav");

    static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            for (int i = 0; i < n; i += len)
            {
                for (int k = 0; k < len / 2; k++)
                {
                    double wr = Math.Cos(ang * k), wi = Math.Sin(ang * k);
                    double ar = re[i + k + len / 2] * wr - im[i + k + len / 2] * wi;
                    double ai = re[i + k + len / 2] * wi + im[i + k + len / 2] * wr;
                    re[i + k + len / 2] = re[i + k] - ar;
                    im[i + k + len / 2] = im[i + k] - ai;
                    re[i + k] += ar;
                    im[i + k] += ai;
                }
            }
        }
    }

    static double Db(double power) => 10 * Math.Log10(Math.Max(power, 1e-20));
    // JS Math.round rounds halves up; C# Math.Round rounds them to even.
    static double JsRound(double v) => Math.Floor(v + 0.5);
    static double Round1(double v) => JsRound(v * 10) / 10;

    /// <summary>Level, crest factor, spectral centroid and five-band balance, as audio.mjs measureAudio.</summary>
    public static AudioFeatures MeasureAudio(float[] samples, int rate = Rate)
    {
        double sum = 0, peak = 0;
        foreach (float s in samples)
        {
            sum += (double)s * s;
            peak = Math.Max(peak, Math.Abs((double)s));
        }
        double rmsDb = Db(sum / Math.Max(samples.Length, 1));
        if (samples.Length < Frame || rmsDb < SilenceDb) throw new SongException("the selected audio is silent");

        var spectrum = new double[Frame / 2];
        var window = Enumerable.Range(0, Frame).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Frame - 1))).ToArray();
        int frames = (samples.Length - Frame) / Hop + 1;
        int step = Math.Max(1, (int)Math.Ceiling((double)frames / MaxFrames));
        for (int f = 0; f < frames; f += step)
        {
            var re = new double[Frame];
            var im = new double[Frame];
            for (int i = 0; i < Frame; i++) re[i] = samples[f * Hop + i] * window[i];
            Fft(re, im);
            for (int k = 0; k < Frame / 2; k++) spectrum[k] += re[k] * re[k] + im[k] * im[k];
        }
        double Hz(int k) => (double)k * rate / Frame;
        double weighted = 0, total = 0;
        for (int k = 1; k < spectrum.Length; k++)
        {
            weighted += Hz(k) * spectrum[k];
            total += spectrum[k];
        }
        var energy = Bands.Select(b =>
        {
            double e = 0;
            for (int k = 1; k < spectrum.Length; k++) if (Hz(k) >= b.Lo && Hz(k) < b.Hi) e += spectrum[k];
            return e;
        }).ToArray();
        double bandTotal = energy.Sum();
        double peakDb = Db(peak * peak);
        return new AudioFeatures(
            Round1((double)samples.Length / rate * 100) / 100,
            Round1(rmsDb),
            Round1(peakDb),
            Round1(peakDb - rmsDb),
            JsRound(weighted / total),
            Bands.Select((b, i) => new KeyValuePair<string, double>(b.Name, Round1(Db(energy[i]) - Db(bandTotal)))).ToList());
    }

    /// <summary>Text block for the prompt: the numbers plus how to read them (same text as audio.mjs).</summary>
    public static string DescribeFeatures(AudioFeatures f, string? section) => string.Join("\n",
        $"Measured from the recording by code{(section is null ? "" : $" (section {section})")}, not by listening:",
        $"- duration: {Js.Number(f.DurationSec)} s; level: {Js.Number(f.RmsDb)} dBFS RMS, peak {Js.Number(f.PeakDb)} dBFS; crest factor: {Js.Number(f.CrestDb)} dB",
        $"- spectral centroid: {Js.Number(f.CentroidHz)} Hz",
        $"- band balance (dB relative to the 80 Hz-10 kHz total): {string.Join(", ", f.BandsDb.Select(b => $"{b.Key} {Js.Number(b.Value)}"))}",
        "How to read it: a crest factor under about 10 dB points to heavy compression or distortion, 15 dB or more to a clean, dynamic part;",
        "a centroid under about 1.2 kHz is dark, over about 2.5 kHz bright; use the band balance to set the amp and EQ tone controls.",
        "It is a full-mix measurement unless the recording is an isolated guitar: bass, drums and vocals also move these numbers.");
}
