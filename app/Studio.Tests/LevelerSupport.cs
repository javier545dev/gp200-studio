namespace Gp200.Replica;

/// <summary>Presets, a pedal and a window the leveler tests share (no MIDI, no real dialogs).</summary>
internal static class LevelFixtures
{
    /// <summary>A stored preset with a name and an own volume.</summary>
    internal static byte[] Preset(string name, int level)
    {
        var document = new PresetDocument(SongFixtures.Cleared());
        document.SetGeneral(name, level, document.Tempo);
        return document.ToBytes();
    }

    /// <summary>A preset whose name the editor's setter refuses (Latin-1 accent), so its volume cannot be rewritten.</summary>
    internal static byte[] UnnamablePreset()
    {
        byte[] bytes = Preset("Placeholder", 50);
        // Rewrite the first letter of the name with a non-ASCII byte, then fix the checksum.
        bytes[FindName(bytes, "Placeholder")] = 0xE9;
        uint sum = 0;
        foreach (byte b in bytes.AsSpan(0, bytes.Length - 4)) sum = unchecked(sum + b);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(bytes.Length - 4), sum);
        return bytes;
    }

    static int FindName(byte[] bytes, string name)
    {
        var needle = System.Text.Encoding.ASCII.GetBytes(name);
        for (int i = 0; i + needle.Length <= bytes.Length; i++)
            if (bytes.AsSpan(i, needle.Length).SequenceEqual(needle)) return i;
        throw new InvalidOperationException("name not found");
    }
}

/// <summary>The pedal in memory: 256 stored presets, every call logged in the shared list so the order of the run can be asserted.</summary>
sealed class FakeLevelDevice : ILevelDevice
{
    readonly List<string> log;

    public FakeLevelDevice(List<string> log)
    {
        this.log = log;
        for (int i = 0; i < Slots.Length; i++) Slots[i] = SongFixtures.Cleared();
    }

    public byte[][] Slots { get; } = new byte[256][];
    public Catalog Catalog { get; } = Catalog.Configured(new AppPreferences { DeviceProfile = "MX42" });
    public string? WriteRefusal { get; set; }
    /// <summary>Slots whose write throws.</summary>
    public HashSet<int> FailOn { get; } = [];
    /// <summary>When set, the pedal "stores" this level whatever was asked (a readback that disagrees).</summary>
    public int? StoreAs { get; set; }
    public HashSet<int> Unreadable { get; } = [];

    public void Put(int slot, string name, int level) => Slots[slot] = LevelFixtures.Preset(name, level);
    public int LevelAt(int slot) => LevelEdit.LevelOf(Slots[slot]);

    public Task<byte[]> ReadPresetAsync(int slot)
    {
        log.Add($"read {slot}");
        if (Unreadable.Contains(slot)) throw new IOException("sin respuesta");
        return Task.FromResult((byte[])Slots[slot].Clone());
    }

    public Task WriteLevelAsync(int slot, int level)
    {
        log.Add($"write {slot} {level}");
        if (FailOn.Contains(slot)) throw new IOException("la GP-200 no respondió");
        Slots[slot] = LevelEdit.WithLevel(Slots[slot], StoreAs ?? level).ToBytes();
        return Task.CompletedTask;
    }
}

sealed class FakeLevelMeter : ILevelMeter
{
    public bool Available { get; set; } = true;
    public Queue<LevelMeasure> Answers { get; } = [];
    public int Calls { get; private set; }

    public Task<LevelMeasure> MeasureAsync(CancellationToken cancel)
    {
        Calls++;
        return Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : new LevelMeasure(null, "Sin señal."));
    }
}

sealed class FakeLevelHost : ILevelHost
{
    public FakeLevelHost(List<string>? log = null)
    {
        Log = log ?? [];
        DeviceFake = new FakeLevelDevice(Log);
        JournalRoot = Directory.CreateTempSubdirectory("gp200-level-").FullName;
    }

    public List<string> Log { get; }
    public FakeLevelDevice DeviceFake { get; }
    public List<string> Confirmations { get; } = [];
    public List<string> Progresses { get; } = [];
    public List<int> WrittenSlots { get; } = [];
    public int AfterWrites { get; private set; }
    public bool ConfirmAnswer { get; set; } = true;
    public string? BackupFolder { get; set; } = "/tmp/backup-1";
    public bool Connected { get; set; } = true;
    public bool Busy { get; set; }
    public FakeLevelMeter? MeterFake { get; set; }
    public string JournalRoot { get; }

    public ILevelDevice Device => DeviceFake;
    public ILevelMeter? Meter => MeterFake;

    public Task SelectSlotAsync(int slot) { Log.Add($"select {slot}"); return Task.CompletedTask; }
    public void Begin() => Log.Add("begin");
    public void End() => Log.Add("end");

    public Task<bool> ConfirmAsync(string message)
    {
        Log.Add("confirm");
        Confirmations.Add(message);
        return Task.FromResult(ConfirmAnswer);
    }

    public Task<string?> BackupAsync() { Log.Add("backup"); return Task.FromResult(BackupFolder); }
    public void Progress(string message) => Progresses.Add(message);
    public void SlotsWritten(IReadOnlyCollection<int> slots) { Log.Add("stale"); WrittenSlots.AddRange(slots); }
    public Task AfterWritesAsync() { Log.Add("after"); AfterWrites++; return Task.CompletedTask; }
}
