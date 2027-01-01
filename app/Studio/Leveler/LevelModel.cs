// Our own (odd/tasks/live-studio-ideas.md T2, S1): "Nivelar volumen". UI-free model of the volume leveler: one row per preset of a bank (4 slots) or of a
// concert, each with the preset's OWN volume (the "Volumen del preset" / Patch Volume of the editor: PresetDocument.Volume, 0-100, the header record of the
// preset, so it exists in every preset, is not moved by an EXP pedal assigned to the VOL block and is not owned by any Scene), a manual adjustment and, when
// the USB audio is there, a measured peak that only SUGGESTS levels. Nothing here talks to the pedal: the seams below are lent by the window.
namespace Gp200.Replica;

/// <summary>One preset of the leveler: what the pedal held when the rows were read, and the level the user wants.</summary>
internal sealed class LevelRow
{
    internal const int Min = 0, Max = 100;

    internal LevelRow(int slot, string name, int? original, string? skip)
    {
        Slot = slot;
        Name = name;
        Original = original;
        Level = original;
        Skip = skip;
    }

    internal int Slot { get; }
    internal string Position => BankService.Position(Slot);
    internal string Name { get; }
    /// <summary>The level the pedal held when the rows were read; null when the row cannot be leveled (see <see cref="Skip"/>).</summary>
    internal int? Original { get; }
    /// <summary>The wanted level (starts at <see cref="Original"/>).</summary>
    internal int? Level { get; set; }
    /// <summary>Why this preset is left alone ("vacío", unreadable, no level to change), or null.</summary>
    internal string? Skip { get; }
    /// <summary>Peak of the last measurement, dBFS; null = not measured. It is a peak of the USB audio, not a loudness (LUFS).</summary>
    internal double? MeasuredDb { get; set; }
    internal bool Changed => Level is int wanted && Original is int now && wanted != now;
    internal string Label => $"{Position} «{Name}»";
}

/// <summary>One level change of a run: what the confirmation lists as "20-A «Name»: 70 -> 64".</summary>
internal sealed record LevelChange(int Slot, string Position, string Name, int From, int To)
{
    internal string Text => $"{Position} «{Name}»: {From} -> {To}";
}

internal enum LevelState { Written, NotWritten, Failed, Unknown }

/// <summary>What happened to one change: <see cref="LevelState.Written"/> means written AND read back equal.</summary>
internal sealed record LevelOutcome(LevelChange Change, LevelState State, string? Detail = null);

/// <summary>
/// The outcome of a run. <see cref="Refusal"/> = nothing was sent and why; <see cref="Cancelled"/> = the confirmation was declined;
/// <see cref="Skipped"/> = changes dropped before sending (the preset changed on the pedal, or cannot be edited) and why; <see cref="Stopped"/> = the run
/// stopped half way (which slots were written, which were not, which are unknown).
/// </summary>
internal sealed record LevelResult(
    string? Refusal, bool Cancelled, string? Backup, IReadOnlyList<LevelOutcome> Outcomes, IReadOnlyList<string> Skipped, string? Stopped, bool Undo = false)
{
    internal static LevelResult Refused(string reason) => new(reason, false, null, [], [], null);
    internal int Written => Outcomes.Count(o => o.State == LevelState.Written);
    internal bool Ran => Outcomes.Count > 0;
}

/// <summary>A peak measurement: <paramref name="Db"/> (dBFS) or, when none could be taken, why.</summary>
internal sealed record LevelMeasure(double? Db, string? Problem);

/// <summary>Which measured preset the others are brought to.</summary>
internal enum LevelReference { Quietest, Loudest }

/// <summary>The pedal as the leveler uses it: one read and one guarded write per preset. Tests replace it with a fake; nothing here opens MIDI by itself.</summary>
internal interface ILevelDevice
{
    /// <summary>The catalog this process runs (for the readback comparison).</summary>
    Catalog Catalog { get; }
    /// <summary>Why the pedal cannot be written with this catalog, else null (the same refusal as the song writer).</summary>
    string? WriteRefusal { get; }
    Task<byte[]> ReadPresetAsync(int slot);
    /// <summary>
    /// Sets the preset's own volume on the slot and nothing else: the app's existing guarded write of ONE preset (automatic backup, STORE and its own
    /// readback; on a Custom pedal through the preset + Scene bank import so the Scenes stay). The caller reads it back.
    /// </summary>
    Task WriteLevelAsync(int slot, int level);
}

/// <summary>Peak measurement of the GP-200's USB audio (the same capture as the signal-flow meter); optional.</summary>
internal interface ILevelMeter
{
    /// <summary>The capture tool is there (a missing device is reported by <see cref="MeasureAsync"/>).</summary>
    bool Available { get; }
    Task<LevelMeasure> MeasureAsync(CancellationToken cancel);
}

/// <summary>What the main window lends the leveler (like <c>ISongWriterHost</c> for the song writer): connection, audition, the one confirmation, the backup.</summary>
internal interface ILevelHost
{
    bool Connected { get; }
    /// <summary>A live edit or another pedal operation is running: pedal writes must wait.</summary>
    bool Busy { get; }
    ILevelDevice Device { get; }
    /// <summary>Null = this window cannot measure (the manual adjustment is all there is).</summary>
    ILevelMeter? Meter { get; }
    /// <summary>"Escuchar": selects the slot through the preset-click path of the library. Never a write.</summary>
    Task SelectSlotAsync(int slot);
    /// <summary>Where the run journals what it changed (for "Deshacer nivelado").</summary>
    string JournalRoot { get; }
    void Begin();
    void End();
    Task<bool> ConfirmAsync(string message);
    /// <summary>The full backup through the existing path; null when none could be made. May throw.</summary>
    Task<string?> BackupAsync();
    void Progress(string message);
    /// <summary>Called before the first send: what the app remembered about these slots (scene counts, fingerprints) is stale from now on.</summary>
    void SlotsWritten(IReadOnlyCollection<int> slots);
    /// <summary>Called once after the run (also when it stopped half way) so the window rereads what it shows.</summary>
    Task AfterWritesAsync();
}

/// <summary>Levels suggested from measured peaks. The pedal has no dB scale for the preset volume, so the step assumes amplitude proportional to the value: approximate, measure again after applying.</summary>
internal static class LevelSuggester
{
    /// <summary>
    /// For every row that has a measurement, the level that would bring its peak to the quietest (never raises anything) or the loudest measured one.
    /// Needs two measured rows; otherwise empty. A row's basis is its ORIGINAL level (what the pedal held when it was measured).
    /// </summary>
    internal static IReadOnlyDictionary<int, int> Suggest(IReadOnlyList<LevelRow> rows, LevelReference reference)
    {
        var measured = rows.Where(r => r is { MeasuredDb: not null, Original: not null }).ToList();
        if (measured.Count < 2) return new Dictionary<int, int>();
        double target = reference == LevelReference.Quietest ? measured.Min(r => r.MeasuredDb!.Value) : measured.Max(r => r.MeasuredDb!.Value);
        var result = new Dictionary<int, int>();
        foreach (var row in measured)
        {
            double gain = Math.Pow(10, (target - row.MeasuredDb!.Value) / 20);
            result[row.Slot] = Math.Clamp((int)Math.Round(row.Original!.Value * gain, MidpointRounding.AwayFromZero), LevelRow.Min, LevelRow.Max);
        }
        return result;
    }
}
