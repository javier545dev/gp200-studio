// Our own (odd/tasks/live-studio-ideas.md T2, S1): the production seams of the leveler. The device adds NO protocol code: it reads through BankPedal and writes ONE preset
// through the app's existing guarded paths, like UsbSongDevice: on a Custom pedal with Scenes the preset + Scene bank export / import of the upstream
// Mx42PresetTransactions (automatic backup, STORE, the bank verified after the reload, so the Scenes, their words and their names stay), otherwise the plain
// BankService write. The meter is the capture of the signal-flow meter (ffmpeg AVFoundation on "GP-200 Audio"): a PEAK, not a loudness. Tests replace both.
namespace Gp200.Replica;

/// <summary>Production <see cref="ILevelDevice"/>: the app's own primitives, one call each. Used only while the window is connected.</summary>
internal sealed class UsbLevelDevice(DetectedFirmware detected) : ILevelDevice
{
    readonly BankPedal bank = new();
    readonly UsbSongDevice song = new(detected); // the same refusal rules and the same "Scenes available" decision as the song writer

    public Catalog Catalog => song.Catalog;
    public string? WriteRefusal => Refusal(Catalog.IsMx42, song.ScenesAvailable, song.WriteRefusal);

    /// <summary>
    /// Review R1-001: on the MX42 (Custom) catalog only the export/import write keeps the slot's Scene bank; a plain ReplaceManyAsync would clear
    /// it, so without that capability the leveler refuses instead of falling back.
    /// </summary>
    internal static string? Refusal(bool isMx42, bool scenesAvailable, string? songRefusal) =>
        songRefusal ?? (isMx42 && !scenesAvailable
            ? MacText.T("El firmware de la GP-200 no ofrece la escritura que conserva las escenas, así que no se puede cambiar el volumen sin borrarlas. No se escribió nada.")
            : null);
    public Task<byte[]> ReadPresetAsync(int slot) => bank.ReadAsync(slot);

    public async Task WriteLevelAsync(int slot, int level)
    {
        if (song.ScenesAvailable)
        {
            var bundle = await new Mx42PresetTransactions("studio-level-read").ExportAsync(slot);
            await new Mx42PresetTransactions("studio-level-write").ImportAsync(slot, LevelEdit.WithLevel(bundle, level));
            return;
        }
        byte[] stored = await bank.ReadAsync(slot);
        await bank.ReplaceManyAsync(slot, [LevelEdit.WithLevel(stored, level).ToBytes()]);
    }
}

/// <summary>Production <see cref="ILevelMeter"/>: listens to the GP-200's USB audio for a few seconds and reports the level of the loud part as a peak.</summary>
internal sealed class UsbLevelMeter : ILevelMeter
{
    /// <summary>Peaks quieter than this are silence between notes and do not count.</summary>
    internal const double SilenceDb = -50;
    /// <summary>Fewer loud blocks than this (of 50 ms) is not a played signal.</summary>
    internal const int MinimumBlocks = 5;

    public bool Available =>
        File.Exists(Gp200.Ai.Audio.AudioAnalysis.FfmpegPath)
        || (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(dir => dir.Length > 0 && File.Exists(Path.Combine(dir, "ffmpeg")));

    public async Task<LevelMeasure> MeasureAsync(CancellationToken cancel)
    {
        var peaks = new List<double>();
        using var meter = new UsbAudioMeter();
        bool started = await Task.Run(() => meter.Start((left, right) => { lock (peaks) peaks.Add(Math.Max(left, right)); }), cancel);
        if (!started) return new LevelMeasure(null, MacText.T("No se encontró el audio USB de la GP-200 (¿está ffmpeg instalado y la pedalera conectada?)."));
        try { await Task.Delay(LevelerDialog.MeasureSeconds, cancel); }
        catch (OperationCanceledException) { return new LevelMeasure(null, MacText.T("Medición cancelada.")); }
        double[] taken;
        lock (peaks) taken = [.. peaks];
        return Summarize(taken);
    }

    /// <summary>The 90th percentile of the block peaks above the silence floor (so one click does not decide), or why there is none.</summary>
    internal static LevelMeasure Summarize(IReadOnlyList<double> blockPeaksDb)
    {
        var loud = blockPeaksDb.Where(p => p > SilenceDb).Order().ToList();
        if (loud.Count < MinimumBlocks) return new LevelMeasure(null, MacText.T("No se oyó señal: toca la guitarra mientras se mide."));
        return new LevelMeasure(Math.Round(loud[(int)Math.Floor(0.9 * (loud.Count - 1))], 1), null);
    }
}
