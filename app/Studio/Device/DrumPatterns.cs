// Our own (odd/tasks/agent-gateway.md S12): UI-free access to the drum patterns the drum grid edits (upstream DrumBank,
// DrumLive), so the agent gateway builds, auditions and saves patterns in exactly the grid's format. Patterns travel
// encoded, as in IDrumHost.
namespace Gp200.Replica;

internal static class DrumPatterns
{
    internal const int Count = 100;
    /// <summary>One sixteenth at 120 ticks per quarter (the grid's column).</summary>
    internal const int Step = 30;
    /// <summary>The grid's rows, in the order of <see cref="Voices"/>.</summary>
    internal static readonly string[] Instruments = ["E-Kick", "Kick", "Rim / Snare", "E-Snare", "Clap", "Snare", "Closed Hi-Hat", "Open Hi-Hat", "Ride"];
    internal static IReadOnlyList<int> Voices => DrumBank.Voices;
    internal static string FactoryPath => Path.Combine(AppContext.BaseDirectory, "Data", "factory.gpdrums");
    static readonly Lazy<DrumPattern[]> Factory = new(() => DrumBank.Load(FactoryPath));

    /// <summary>The pattern's style name on the pedal (0-based).</summary>
    internal static string Style(int slot) => DeviceSettings.DrumPatterns[slot];

    /// <summary>The factory loop length of every pattern (what DrumLive checks unretimed patterns against).</summary>
    internal static int[] FactoryLengths() => [.. Factory.Value.Select(p => p.Duration)];

    internal static (int Beats, int Unit) FactoryMeter(int slot)
    {
        var meter = DrumMeter.Factory(slot);
        return (meter.Beats, meter.Unit);
    }

    internal static int BarTicks(int beats, int unit) => new DrumMeter(beats, unit).BarTicks;

    /// <summary>A meter and length the firmware accepts (1-12 beats of quarters or eighths, 1-16 bars).</summary>
    internal static bool Accepts(int beats, int unit, int bars) =>
        bars is >= 1 and <= DrumMeter.MaxBars && new DrumMeter(beats, unit).Accepts(new DrumMeter(beats, unit).BarTicks * bars);

    /// <summary>Encodes a pattern that carries its meter (DrumLive checks: at most four hits per tick, 400 bytes).</summary>
    internal static byte[] Build(int beats, int unit, int bars, IEnumerable<(int Tick, int Voice, int Value)> hits)
    {
        var meter = new DrumMeter(beats, unit);
        int ticks = checked(meter.BarTicks * bars);
        if (!Accepts(beats, unit, bars)) throw new InvalidDataException("Invalid drum length.");
        return DrumLive.Encode(new DrumPattern(ticks, [.. hits.Select(h => new DrumHit(h.Tick, h.Voice, h.Value))], meter));
    }

    internal sealed record Info(int Duration, int Beats, int Unit, bool Retimed, IReadOnlyList<(int Tick, int Voice, int Value)> Hits)
    {
        internal int Bars => Duration / Math.Max(1, BarTicks(Beats, Unit));
    }

    /// <summary>The decoded pattern; an unretimed one has the factory meter of <paramref name="slot"/> (4/4 without a slot).</summary>
    internal static Info Decode(byte[] pattern, int? slot = null)
    {
        var decoded = DrumBank.DecodePattern(pattern);
        var meter = decoded.Meter ?? (slot is { } s ? DrumMeter.Factory(s) : new DrumMeter(4, 4));
        return new(decoded.Duration, meter.Beats, meter.Unit, decoded.Meter.HasValue, [.. decoded.Hits.Select(h => (h.Tick, h.Voice, h.Value))]);
    }

    /// <summary>
    /// The pattern as the grid stores it in <paramref name="slot"/>: the meter word is dropped when the length and meter
    /// are the slot's factory ones (as DrumPattern.Resize does), so only real retimes need the Drum Length firmware.
    /// </summary>
    internal static byte[] ForSlot(byte[] pattern, int slot)
    {
        var decoded = DrumBank.DecodePattern(pattern);
        var meter = decoded.Meter ?? DrumMeter.Factory(slot);
        bool factory = decoded.Duration == Factory.Value[slot].Duration && meter == DrumMeter.Factory(slot);
        return DrumLive.Encode(decoded with { Meter = factory ? null : meter });
    }

    /// <summary>The pattern has a length the slot accepts (its factory length, or a retime the firmware accepts).</summary>
    internal static bool ValidFor(byte[] pattern, int slot) => DrumBank.DecodePattern(pattern).ValidLength(Factory.Value[slot].Duration);

    internal static bool Retimed(byte[] pattern) => DrumBank.DecodePattern(pattern).Meter.HasValue;

    internal static byte[] FactoryPattern(int slot) => DrumLive.Encode(Factory.Value[slot]);

    /// <summary>Saves 100 patterns as a .gpdrums bank file (the grid's import/export format).</summary>
    internal static void SaveBank(string path, IReadOnlyList<byte[]> patterns) =>
        DrumBank.Save(path, [.. patterns.Select(bytes => DrumBank.DecodePattern(bytes))]);

    internal static byte[][] LoadBank(string path) => [.. DrumBank.Load(path).Select(DrumBank.EncodePattern)];

    /// <summary>The bytes of a .gpdrums bank file with these 100 patterns.</summary>
    internal static byte[] EncodeBank(IReadOnlyList<byte[]> patterns) => DrumBank.Encode([.. patterns.Select(bytes => DrumBank.DecodePattern(bytes))]);
}

/// <summary>The production drum services (upstream DrumLive over the Custom Drum Live / Drum Bank firmware), UI-free.</summary>
internal sealed class DrumPedal
{
    readonly DrumLive device = new();

    static DrumLiveState State(DrumSnapshot s) => new(s.Slot, s.Revision, s.Playing, s.Bytes);
    static DrumSnapshot Snapshot(DrumLiveState s) => new(s.Slot, s.Revision, s.Playing, s.Bytes);

    internal bool SupportsBank => device.SupportsBank;
    internal async Task<DrumLiveState> ConnectAsync() => State(await device.Connect());
    internal async Task<byte[][]> ReadBankAsync(int[] lengths) => [.. (await device.ReadBank(lengths, _ => { })).Select(DrumBank.EncodePattern)];
    internal async Task<(DrumLiveState Pattern, int Bpm)> SelectAsync(int slot)
    {
        var (pattern, bpm) = await device.Select(slot);
        return (State(pattern), bpm);
    }
    internal async Task<DrumLiveState> WriteAsync(DrumLiveState before, byte[] pattern) => State(await device.Write(Snapshot(before), pattern));
    internal Task<bool> PlayAsync(DrumLiveState before, bool on) => device.Play(Snapshot(before), on);
    /// <summary>Upstream bank upload; <paramref name="confirm"/> gets the number of changed patterns (false = nothing sent).</summary>
    internal Task<bool> WriteBankAsync(byte[][] patterns, int[] lengths, Func<int, bool> confirm) =>
        Task.Run(() => device.WriteBank([.. patterns.Select(bytes => DrumBank.DecodePattern(bytes))], lengths, confirm, _ => { }));
    internal void RequireLengthSupport(bool changed) => device.RequireLengthSupport(changed);
}
