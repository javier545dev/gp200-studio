using System.Diagnostics;
using Gp200.Ai.Audio;
using Gp200.Ai.Song;

namespace Gp200.Ai.Tests;

/// <summary>fixtures/ai/audio.json plus the parsing and prompt text of audio.mjs.</summary>
public sealed class AudioContractTests
{
    public static TheoryData<string> Names() => new(Contract.Load("audio.json").GetProperty("cases").EnumerateArray().Select(v => v.GetProperty("name").GetString()!));

    static string Tone(IEnumerable<string> ffmpegArgs)
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory("gp200-ai-audio-").FullName, "tone.wav");
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-y" }.Concat(ffmpegArgs).Concat(["-ac", "1", file])) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        string err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, err);
        return file;
    }

    static void Near(double expected, double actual, double tolerance, string what) =>
        Assert.True(Math.Abs(actual - expected) <= tolerance, $"{what}: expected {expected} +- {tolerance}, got {actual}");

    [Theory]
    [MemberData(nameof(Names))]
    public void Audio_vector_matches_the_js_tools(string name)
    {
        var all = Contract.Load("audio.json");
        var tol = all.GetProperty("tolerance");
        var v = all.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);
        var file = Tone(v.GetProperty("ffmpeg").EnumerateArray().Select(a => a.GetString()!));
        var section = v.GetProperty("section").GetString() is { } s ? AudioAnalysis.ParseSection(s) : null;
        var got = AudioAnalysis.MeasureAudio(AudioAnalysis.DecodeAudio(file, section));
        var e = v.GetProperty("expect");
        double db = tol.GetProperty("db").GetDouble();
        Near(e.GetProperty("durationSec").GetDouble(), got.DurationSec, tol.GetProperty("durationSec").GetDouble(), "duration");
        double centroid = e.GetProperty("centroidHz").GetDouble();
        Near(centroid, got.CentroidHz, centroid * tol.GetProperty("centroidRatio").GetDouble(), "centroid");
        Near(e.GetProperty("rmsDb").GetDouble(), got.RmsDb, db, "rms");
        Near(e.GetProperty("peakDb").GetDouble(), got.PeakDb, db, "peak");
        Near(e.GetProperty("crestDb").GetDouble(), got.CrestDb, db, "crest");
        var bands = got.BandsDb.ToDictionary();
        foreach (var band in e.GetProperty("bandsDb").EnumerateObject())
        {
            // Bands far below the dominant one are numerically noisy; the JS contract test skips them too.
            if (band.Value.GetDouble() <= -40) continue;
            Near(band.Value.GetDouble(), bands[band.Name], db, band.Name);
        }
    }

    [Fact]
    public void Sections_parse_like_the_js_tools()
    {
        Assert.Equal(new Section(90, 130), AudioAnalysis.ParseSection("1:30-2:10"));
        Assert.Equal(new Section(12, 20.5), AudioAnalysis.ParseSection("12-20.5"));
        foreach (var bad in new[] { "2:10-1:30", "abc", "1-2-3" })
            Assert.Equal("--section must look like 1:30-2:10 with start before end", Assert.Throws<SongException>(() => AudioAnalysis.ParseSection(bad)).Message);
    }

    [Fact]
    public void Silence_and_missing_files_fail_with_the_js_messages()
    {
        var quiet = Tone(["-f", "lavfi", "-i", "anullsrc=r=22050:cl=mono:d=1"]);
        Assert.Equal("the selected audio is silent", Assert.Throws<SongException>(() => AudioAnalysis.MeasureAudio(AudioAnalysis.DecodeAudio(quiet))).Message);
        Assert.Equal("could not decode missing.mp3", Assert.Throws<SongException>(() => AudioAnalysis.DecodeAudio(Path.Combine(Path.GetTempPath(), "missing.mp3"))).Message);
    }

    [Fact]
    public void The_prompt_text_equals_the_js_text()
    {
        var f = new AudioFeatures(1.5, -3, 0, 3, 1000,
        [
            new("low 80-250 Hz", -40.2), new("lowMid 250-800 Hz", -20.5), new("mid 800 Hz-2 kHz", -0.1), new("highMid 2-5 kHz", -30), new("high 5-10 kHz", -55.3),
        ]);
        // Output of tools/lib/audio.mjs describeFeatures for the same features and section "0:01-0:02".
        const string expected = "Measured from the recording by code (section 0:01-0:02), not by listening:\n- duration: 1.5 s; level: -3 dBFS RMS, peak 0 dBFS; crest factor: 3 dB\n- spectral centroid: 1000 Hz\n- band balance (dB relative to the 80 Hz-10 kHz total): low 80-250 Hz -40.2, lowMid 250-800 Hz -20.5, mid 800 Hz-2 kHz -0.1, highMid 2-5 kHz -30, high 5-10 kHz -55.3\nHow to read it: a crest factor under about 10 dB points to heavy compression or distortion, 15 dB or more to a clean, dynamic part;\na centroid under about 1.2 kHz is dark, over about 2.5 kHz bright; use the band balance to set the amp and EQ tone controls.\nIt is a full-mix measurement unless the recording is an isolated guitar: bass, drums and vocals also move these numbers.";
        Assert.Equal(expected, AudioAnalysis.DescribeFeatures(f, "0:01-0:02"));
    }
}
