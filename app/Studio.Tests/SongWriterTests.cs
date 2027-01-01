using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Gp200.Ai.Song;
using Gp200.Replica.Songs;
using Xunit;

namespace Gp200.Replica;

/// <summary>Songs files and presets the song-writer tests share (no pedal, no MIDI).</summary>
internal static class SongFixtures
{
    internal static string RepoFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(Path.Combine(parts));
    }

    internal static SongsFile The1975() => SongsFile.Load(RepoFile("presets", "songs", "the-1975.json"));

    /// <summary>A copy of one song's spec from the real file, to edit.</summary>
    internal static JsonObject Spec(string key) => (JsonObject)The1975().Find(key).Single().Spec.DeepClone();

    internal static SongsFile FileOf(params JsonObject[] songs) =>
        SongsFile.Parse(new JsonObject { ["artist"] = "Test Band", ["author"] = "tester", ["songs"] = new JsonArray([.. songs.Select(s => (JsonNode)s.DeepClone())]) }.ToJsonString(), "test.json");

    internal static byte[] Cleared() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "clear-default-gp200-1.8.2.prst"));

    /// <summary>An empty slot, by the name the gateway's fakes use (the real test for it is a hardware capture).</summary>
    internal static byte[] Empty() => Named("EMPTY");

    internal static byte[] Named(string name)
    {
        var document = new PresetDocument(Cleared());
        document.SetGeneral(name, document.Volume, document.Tempo);
        return document.ToBytes();
    }
}

/// <summary>
/// The pedal in memory. Every call is logged in <see cref="Calls"/> (shared with the host fake, so the order between the backup and the first write can be
/// asserted). A plain preset write clears the slot's Scene bank and its names, a bank import stores the bundle's BASE as the slot, the names an import
/// sets live in RAM until the persisting step (Custom 0.8.5), and an import of a bank nobody read after the plain write is refused like the firmware
/// refuses a bank whose identity keys are the previous preset's ("Scene identity/order does not match the native preset.").
/// </summary>
sealed class FakeSongDevice : ISongDevice
{
    const uint Magic = 0x3153424d;
    readonly List<string> log;
    readonly HashSet<int> bankRead = [];
    readonly Dictionary<int, byte[]?> pending = [];
    readonly Dictionary<int, byte[]?> persisted = [];

    public FakeSongDevice(List<string> log)
    {
        this.log = log;
        for (int i = 0; i < Slots.Length; i++) Slots[i] = SongFixtures.Empty();
    }

    public List<string> Calls => log;
    public byte[][] Slots { get; } = new byte[256][];
    public Dictionary<int, Mx42PresetBundle> Banks { get; } = [];
    public List<(int Slot, byte[] Ids)> Persisted { get; } = [];
    public SongDrumsState Drums { get; set; } = new(1, 120);

    public static DetectedFirmware Firmware(bool names = false, bool chain = true, bool scenes = true) =>
        DetectedFirmware.Custom(
            (chain ? FirmwareFlags.Chain : 0) | (scenes ? FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission | FirmwareFlags.SceneBase : 0),
            0, scenes, false, 7, [], names);

    public DetectedFirmware Detected { get; set; } = Firmware();
    public Catalog Catalog { get; } = Catalog.Configured(new AppPreferences { DeviceProfile = "MX42" });
    public string? WriteRefusal { get; set; }
    public bool ScenesAvailable { get; set; } = true;
    /// <summary>The words each block's Scenes own (11 masks); all 15 by default.</summary>
    public ushort[] Owned { get; set; } = [.. Enumerable.Repeat((ushort)0x7FFF, 11)];

    public Func<int, Exception?>? FailWritePresetAt { get; set; }
    public Func<int, Exception?>? FailAfterWritePresetAt { get; set; }
    public Func<int, Exception?>? FailWriteBankAt { get; set; }
    public Exception? FailPersist { get; set; }
    public Exception? FailReadDrums { get; set; }
    public Exception? FailSetDrums { get; set; }
    public bool ActiveHasUnsavedEdits { get; set; }
    /// <summary>What the pedal reports after the drums were sent, when it differs from what was asked.</summary>
    public SongDrumsState? DrumsReadback { get; set; }
    /// <summary>What a preset read returns after a write instead of what was stored (a readback that differs).</summary>
    public Func<int, byte[]?>? ReadbackOf { get; set; }

    public void Occupy(int slot, string name) => Slots[slot] = SongFixtures.Named(name);

    public bool WroteAnything => log.Any(c => c.StartsWith("write-", StringComparison.Ordinal) || c.StartsWith("persist ", StringComparison.Ordinal) || c.StartsWith("set-drums", StringComparison.Ordinal));

    public Task<bool> IsEmptyAsync(int slot)
    {
        log.Add($"is-empty {slot}");
        return Task.FromResult(new PresetDocument(Slots[slot]).Name == "EMPTY");
    }

    public Task<byte[]> ReadPresetAsync(int slot)
    {
        log.Add($"read-preset {slot}");
        return Task.FromResult((byte[])(ReadbackOf?.Invoke(slot) ?? Slots[slot]).Clone());
    }

    public Task WritePresetAsync(int slot, byte[] preset)
    {
        log.Add($"write-preset {slot}");
        if (FailWritePresetAt?.Invoke(slot) is { } error) throw error;
        Slots[slot] = (byte[])preset.Clone();
        Banks.Remove(slot);
        bankRead.Remove(slot);
        pending.Remove(slot);
        persisted.Remove(slot);
        if (FailAfterWritePresetAt?.Invoke(slot) is { } late) throw late;
        return Task.CompletedTask;
    }

    public Task<Mx42PresetBundle> ReadBankAsync(int slot)
    {
        log.Add($"read-bank {slot}");
        bankRead.Add(slot);
        if (!Banks.TryGetValue(slot, out var held)) return Task.FromResult(NoScenes(slot));
        // The export loads the slot from the pedal's memory: names that were only in RAM are gone.
        if (pending.Remove(slot)) Banks[slot] = held = held with { NameIds = persisted.GetValueOrDefault(slot) };
        return Task.FromResult(held);
    }

    public Task WriteBankAsync(int slot, Mx42PresetBundle bank)
    {
        log.Add($"write-bank {slot}");
        if (FailWriteBankAt?.Invoke(slot) is { } error) throw error;
        if (!bankRead.Contains(slot)) throw new InvalidDataException("Scene identity/order does not match the native preset.");
        // Upstream Mx42PresetBundle.Validate: the snapshot's slot word (SceneLayout.Slot, offset 16) must be the stored preset's index. A bank rebuilt from
        // ANOTHER slot's bundle (a pedal copy started from its source) keeps the source's slot and is refused.
        if (BinaryPrimitives.ReadUInt32LittleEndian(bank.Snapshot.AsSpan(16)) != (uint)slot) throw new InvalidDataException("Scene identity/order does not match the native preset.");
        Banks[slot] = bank;
        Slots[slot] = (byte[])bank.BasePreset.Clone();
        pending[slot] = bank.NameIds;
        return Task.CompletedTask;
    }

    public Task RequireNamesPersistableAsync(int slot)
    {
        log.Add($"check-persist {slot}");
        if (ActiveHasUnsavedEdits) throw new SceneNamePersistence.UnsavedEditsException("El preset activo (06-B) tiene cambios sin guardar y se perderían al ir a otra posición. No se guardó el nombre.");
        return Task.CompletedTask;
    }

    public Task PersistNamesAsync(int slot, byte[] ids)
    {
        log.Add($"persist {slot}");
        if (FailPersist is { } error) throw error;
        Persisted.Add((slot, ids));
        if (pending.Remove(slot, out var names)) persisted[slot] = names;
        return Task.CompletedTask;
    }

    public Task<SongDrumsState> ReadDrumsAsync()
    {
        log.Add("read-drums");
        if (FailReadDrums is { } error) throw error;
        return Task.FromResult(Drums);
    }

    public Task<SongDrumsState> SetDrumsAsync(SongDrumsState wanted)
    {
        log.Add($"set-drums {wanted.Pattern}/{wanted.Bpm}");
        if (FailSetDrums is { } error) throw error;
        Drums = DrumsReadback ?? wanted;
        return Task.FromResult(Drums);
    }

    // ---- the snapshot a preset without Scenes reports (protocol layout: header, ownership masks at 138, order at 77, BASE at 2816, LIVE at 3480) ----

    static uint Crc(byte[] p)
    {
        uint c = uint.MaxValue;
        for (int i = 0; i < p.Length; i++)
        {
            c ^= i is >= 36 and < 40 ? (byte)0 : p[i];
            for (int b = 0; b < 8; b++) c = (c >> 1) ^ ((0u - (c & 1)) & 0xedb88320);
        }
        return ~c;
    }

    static void Put(byte[] p, int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(at), value);

    Mx42PresetBundle NoScenes(int slot)
    {
        byte[] preset = Slots[slot];
        var p = new byte[4144];
        Put(p, 0, Magic); Put(p, 4, 1); Put(p, 8, 4144); Put(p, 16, (uint)slot); Put(p, 20, 3); Put(p, 24, 0); Put(p, 28, 255); Put(p, 32, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(64), (ushort)slot);
        for (int m = 0; m < 11; m++) BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(138 + 2 * m), Owned[m]);
        new PresetDocument(preset).Chain.CopyTo(p, 77);
        Put(p, 36, Crc(p));
        return new Mx42PresetBundle("gp200-mx42-scene-preset/v1", preset, preset, p, "");
    }
}

sealed class FakeSongHost(FakeSongDevice device, List<string> log) : ISongWriterHost
{
    public bool Connected { get; set; } = true;
    public bool Busy { get; set; }
    public ISongDevice Device => device;
    public bool Answer { get; set; } = true;
    public Action? OnConfirm { get; set; }
    public Exception? BackupError { get; set; }
    public string? BackupFolder { get; set; } = "/tmp/gp200-respaldo";
    public List<string> Confirmations { get; } = [];
    public List<string> ProgressLines { get; } = [];
    public List<int> Written { get; } = [];
    public int Begins { get; private set; }
    public int Ends { get; private set; }
    public int AfterWrites { get; private set; }

    public void Begin() { Begins++; log.Add("begin"); }
    public void End() { Ends++; log.Add("end"); }

    public Task<bool> ConfirmAsync(string message)
    {
        log.Add("confirm");
        Confirmations.Add(message);
        OnConfirm?.Invoke();
        return Task.FromResult(Answer);
    }

    public Task<string?> BackupAsync()
    {
        log.Add("backup");
        if (BackupError is { } error) throw error;
        return Task.FromResult(BackupFolder);
    }

    public void Progress(string message) => ProgressLines.Add(message);
    public void SlotsWritten(IReadOnlyCollection<int> slots) { log.Add("slots-written"); Written.AddRange(slots); }
    public Task AfterWritesAsync() { AfterWrites++; log.Add("after-writes"); return Task.CompletedTask; }
}

/// <summary>
/// odd/tasks/roadmap-songs-live.md T15, S11: the song writer of GP200 Studio. It is the gateway's load_song / load_setlist logic over the app's device
/// primitives: the preset is written plainly and read back, the bank the pedal then reports seeds the first Scene bank, scenes A-D are filled and
/// imported, names are persisted on 0.8.5 only when they change, the drums and Dual Chain come with it, and every refusal leaves the pedal untouched.
/// </summary>
[Collection("UiLanguage")]
public sealed class SongWriterTests : IDisposable
{
    readonly string language = UiText.Language;
    public void Dispose() => UiText.Language = language;

    sealed class Harness
    {
        internal readonly List<string> Log = [];
        internal readonly FakeSongDevice Device;
        internal readonly FakeSongHost Host;
        internal SongsFile File = SongFixtures.The1975();

        internal Harness()
        {
            UiText.Language = "es";
            Device = new FakeSongDevice(Log);
            Host = new FakeSongHost(Device, Log);
        }

        internal Task<SongWriteResult> Run(string[] songs, int first, bool scenes = true, bool drums = true, bool setlist = false) =>
            new SongWriter(Host).RunAsync(new SongWriteRequest(File, songs, first, scenes, drums, setlist));

        /// <summary>The calls of the write phase: from the first plain preset write on.</summary>
        internal List<string> FromFirstWrite() => [.. Log.SkipWhile(c => !c.StartsWith("write-preset", StringComparison.Ordinal))];
    }

    static string Why(SongWriteResult result) => result.Refusal ?? result.Stopped ?? string.Join(" | ", result.Slots.Select(s => $"{s.Position} {s.State} {s.Detail}"));

    static int ParamSlot(FakeSongDevice device, PresetDocument document, int module, string name) =>
        device.Catalog.Find(module, document.GetEffect(module).Code)!.Parameters.First(p => p.Name == name).Slot;

    static void AssertNothingSent(Harness h)
    {
        Assert.False(h.Device.WroteAnything, "something was written: " + string.Join(", ", h.Log));
        Assert.DoesNotContain("backup", h.Log);
    }

    // ---------- the two-phase write ----------

    [Fact]
    public async Task A_song_is_written_plainly_then_the_bank_the_pedal_reports_seeds_the_scenes_and_the_drums_follow()
    {
        var h = new Harness();
        h.Device.Occupy(5, "Old Preset");

        var result = await h.Run(["01-Chocolate"], 5);

        Assert.True(result.AllWritten, Why(result));
        // Phase 1 (plain write + its readback), phase 2 (the bank AFTER that write, the import, then the readback of preset and bank), then the drums.
        Assert.Equal(
            ["write-preset 5", "read-preset 5", "read-bank 5", "write-bank 5", "read-preset 5", "read-bank 5", "set-drums 48/100"],
            h.FromFirstWrite().Where(c => !c.StartsWith("slots-written") && c != "after-writes" && c != "end").ToList());
        var outcome = Assert.Single(result.Slots);
        Assert.Equal((5, SongSlotState.Written, true), (outcome.Slot, outcome.State, outcome.Verified));
        Assert.Equal(["A", "B", "C", "D"], outcome.Scenes);
        Assert.Equal("75 Chocolate", new PresetDocument(h.Device.Slots[5]).Name);

        // Scenes A-D as the spec says (01-Chocolate: A = MOD off and DLY Mix 8, B = DST on, D = VOL Volume 95), the other four copies of BASE.
        var view = SceneBanks.View(h.Device.Banks[5]);
        var stored = new PresetDocument(h.Device.Slots[5]);
        Assert.True(view.HasScenes);
        Assert.Equal(8, view.Count);
        Assert.False(view.Scenes[0][7].Enabled);
        Assert.Equal(8f, view.Scenes[0][8].Values[ParamSlot(h.Device, stored, 8, "Mix")]);
        Assert.True(view.Scenes[1][2].Enabled);
        Assert.Equal(95f, view.Scenes[3][10].Values[ParamSlot(h.Device, stored, 10, "Volume")]);
        Assert.Equal(view.Base![8].Values, view.Scenes[5][8].Values);
    }

    [Fact]
    public async Task The_bank_is_never_seeded_from_the_slots_previous_bank()
    {
        var h = new Harness();
        // The slot already holds a song with Scenes: a bank seeded from it would carry the old models' identity and be refused (L11).
        Assert.True((await h.Run(["03-Robbers"], 9, drums: false)).AllWritten);
        h.Log.Clear();

        var again = await h.Run(["01-Chocolate"], 9, drums: false);

        Assert.True(again.AllWritten, Why(again));
        int plain = h.Log.IndexOf("write-preset 9"), reread = h.Log.FindIndex(plain, c => c == "read-bank 9"), import = h.Log.IndexOf("write-bank 9");
        Assert.True(0 <= plain && plain < reread && reread < import, string.Join(", ", h.Log));
        Assert.Equal("75 Chocolate", new PresetDocument(h.Device.Slots[9]).Name);
    }

    [Fact]
    public async Task Without_scenes_only_the_preset_is_written_and_verified()
    {
        var h = new Harness();

        var result = await h.Run(["01-Chocolate"], 5, scenes: false, drums: false);

        Assert.True(result.AllWritten, Why(result));
        Assert.DoesNotContain(h.Log, c => c.Contains("-bank"));
        Assert.Empty(result.Slots[0].Scenes);
        Assert.Empty(h.Device.Banks);
        Assert.Equal("75 Chocolate", new PresetDocument(h.Device.Slots[5]).Name);
    }

    // ---------- names on 0.8.5 ----------

    static byte[] ExpectedNames(SongsFile file, string key) =>
        [.. Enumerable.Range(0, 8).Select(i => SongBuilds.Build(file, file.Find(key).Single()).Scenes.FirstOrDefault(s => s.Index == i) is { } scene ? SceneNameCatalog.ForSpecLabel(scene.Label) ?? 0 : (byte)0)];

    [Fact]
    public async Task Names_are_persisted_only_when_a_song_names_its_scenes_on_a_firmware_that_stores_them()
    {
        var h = new Harness();
        h.Device.Detected = FakeSongDevice.Firmware(names: true);
        // 14 names scene A "Verse" (one of the 31); 01-Chocolate's labels are free phrases: its bank carries no names, so there is nothing to persist.
        var result = await h.Run(["01-Chocolate", "14-I-Always-Wanna-Die"], 20, drums: false);

        Assert.True(result.AllWritten, Why(result));
        var (slot, ids) = Assert.Single(h.Device.Persisted);
        Assert.Equal(21, slot);
        Assert.Equal(ExpectedNames(h.File, "14-I-Always-Wanna-Die"), ids);
        Assert.Equal(14, ids[0]); // "Verse"
        Assert.Contains("persist 21", h.Log);
        Assert.DoesNotContain("persist 20", h.Log);
        // The names survived the reload the readback does: the pedal reports them for that slot.
        Assert.Equal(ids, SceneBanks.View(h.Device.Banks[21]).NameIds);
    }

    [Fact]
    public async Task Names_are_not_persisted_on_a_firmware_without_scene_names()
    {
        var h = new Harness();
        h.Device.Detected = FakeSongDevice.Firmware(names: false);

        var result = await h.Run(["14-I-Always-Wanna-Die"], 20, drums: false);

        Assert.True(result.AllWritten, Why(result));
        Assert.Empty(h.Device.Persisted);
        Assert.DoesNotContain(h.Log, c => c.StartsWith("persist") || c.StartsWith("check-persist"));
        Assert.Null(SceneBanks.View(h.Device.Banks[20]).NameIds);
    }

    [Fact]
    public async Task The_persisting_step_is_checked_before_anything_is_sent()
    {
        var h = new Harness();
        h.Device.Detected = FakeSongDevice.Firmware(names: true);
        h.Device.ActiveHasUnsavedEdits = true;

        var result = await h.Run(["14-I-Always-Wanna-Die"], 20, drums: false);

        Assert.NotNull(result.Refusal);
        Assert.Contains("06-B", result.Refusal);
        Assert.EndsWith("No se escribió nada.", result.Refusal);
        AssertNothingSent(h);
    }

    [Fact]
    public async Task Scene_names_that_are_not_one_of_the_31_are_reported_as_not_applied()
    {
        var h = new Harness();
        h.Device.Detected = FakeSongDevice.Firmware(names: true);

        var result = await h.Run(["14-I-Always-Wanna-Die"], 20, drums: false);

        // "Build", "Wash" and "Solo/level boost" are not firmware names: those scenes keep their letter, and the result says so.
        Assert.Contains(result.NotApplied, line => line.Contains("B, C, D") && line.Contains("I Always Wanna Die"));
    }

    // ---------- drums ----------

    [Fact]
    public async Task The_songs_drums_are_sent_after_the_preset_was_verified_and_read_back()
    {
        var h = new Harness();

        var result = await h.Run(["01-Chocolate"], 5);

        var drums = Assert.IsType<SongDrumsOutcome>(result.Drums);
        Assert.Equal(new SongDrumsState(48, 100), drums.Wanted);
        Assert.Equal(new SongDrumsState(1, 120), drums.Before);
        Assert.True(drums.Changed && drums.Verified);
        Assert.Equal(new SongDrumsState(48, 100), h.Device.Drums);
        Assert.True(h.Log.IndexOf("set-drums 48/100") > h.Log.LastIndexOf("read-bank 5"));
        Assert.True(h.Log.IndexOf("read-drums") < h.Log.IndexOf("write-preset 5")); // the state is read while nothing was sent
    }

    [Fact]
    public async Task Drums_switched_off_or_already_set_are_not_sent()
    {
        var off = new Harness();
        var offResult = await off.Run(["01-Chocolate"], 5, drums: false);
        Assert.True(offResult.AllWritten);
        Assert.Null(offResult.Drums);
        Assert.DoesNotContain(off.Log, c => c.StartsWith("read-drums") || c.StartsWith("set-drums"));

        var same = new Harness();
        same.Device.Drums = new SongDrumsState(48, 100);
        var sameResult = await same.Run(["01-Chocolate"], 5);
        Assert.True(sameResult.AllWritten);
        Assert.False(sameResult.Drums!.Changed);
        Assert.DoesNotContain(same.Log, c => c.StartsWith("set-drums"));

        var none = new Harness(); // 02-The-Sound defines no drums
        var noneResult = await none.Run(["02-The-Sound"], 5);
        Assert.True(noneResult.AllWritten, Why(noneResult));
        Assert.Null(noneResult.Drums);
        Assert.DoesNotContain(none.Log, c => c.StartsWith("read-drums"));
    }

    [Fact]
    public async Task A_setlist_applies_only_the_first_songs_drums_and_names_the_ones_it_ignores()
    {
        var h = new Harness();

        // 15-Oh-Caroline defines drums too, but the pedal has ONE drum state: the first song's.
        var result = await h.Run(["01-Chocolate", "15-Oh-Caroline"], 5, setlist: true);

        Assert.True(result.AllWritten, Why(result));
        Assert.Equal(new SongDrumsState(48, 100), h.Device.Drums);
        Assert.Single(h.Log, c => c.StartsWith("set-drums"));
        Assert.Contains(result.NotApplied, line => line.Contains("Oh Caroline"));
        Assert.Contains("Oh Caroline", h.Host.Confirmations.Single()); // said before anything is written
    }

    [Fact]
    public async Task Drums_the_pedal_does_not_confirm_are_reported_and_the_run_is_not_a_clean_success()
    {
        var h = new Harness();
        h.Device.DrumsReadback = new SongDrumsState(1, 120);

        var result = await h.Run(["01-Chocolate"], 5);

        Assert.False(result.Drums!.Verified);
        Assert.False(result.AllWritten);
        Assert.Equal(SongSlotState.Written, result.Slots[0].State); // the stored write stays
        Assert.NotNull(result.Drums.Problem ?? result.Drums.Applied?.Text);
    }

    [Fact]
    public async Task Drums_that_cannot_be_read_refuse_before_anything_is_sent()
    {
        var h = new Harness();
        h.Device.FailReadDrums = new IOException("USB dropped");

        var result = await h.Run(["01-Chocolate"], 5);

        Assert.Contains("USB dropped", result.Refusal);
        AssertNothingSent(h);
        Assert.DoesNotContain("confirm", h.Log);
    }

    // ---------- Dual Chain ----------

    [Fact]
    public async Task A_dual_chain_song_is_written_with_its_chain_mode_and_send_return_bytes()
    {
        var h = new Harness();
        var build = SongBuilds.Build(h.File, h.File.Find("14-I-Always-Wanna-Die").Single());
        var routing = Assert.IsType<SongRouting>(build.Routing);

        var result = await h.Run(["14-I-Always-Wanna-Die"], 30, drums: false);

        Assert.True(result.AllWritten, Why(result));
        byte[] stored = h.Device.Slots[30];
        // The bytes the routing documents (AGENTS.md): chain permutation 0x94..0x9E, mode 0x42 = 0x80|Split, Send/Return 0x92/0x93 = Start/End.
        Assert.Equal(routing.Chain.Select(m => (byte)m), stored.AsSpan(0x94, 11).ToArray());
        Assert.Equal((byte)(0x80 | routing.Split), stored[0x42]);
        Assert.Equal((byte)routing.Start, stored[0x92]);
        Assert.Equal((byte)routing.End, stored[0x93]);
        Assert.Equal(build.Preset.AsSpan(0x42, 1).ToArray(), stored.AsSpan(0x42, 1).ToArray());
        // VOL word 13 = the packed CHAIN word, word 14 = BLEND (the preset's own values).
        var vol = new PresetDocument(stored).GetEffect(10);
        Assert.Equal(routing.ChainWord, BitConverter.SingleToUInt32Bits(vol.Parameters[13]));
        Assert.Equal(45f, vol.Parameters[14]);
    }

    [Fact]
    public async Task A_dual_chain_songs_scenes_change_only_blend_align_and_inverted()
    {
        var h = new Harness();

        var result = await h.Run(["14-I-Always-Wanna-Die"], 30, drums: false);

        Assert.True(result.AllWritten, Why(result));
        var view = SceneBanks.View(h.Device.Banks[30]);
        Assert.Equal([35f, 60f, 85f], new[] { 0, 1, 2 }.Select(i => view.Scenes[i][10].Values[14]));
        // Scene D changes only the volume: blend stays what BASE holds, the topology word is untouched in every scene.
        Assert.Equal(45f, view.Scenes[3][10].Values[14]);
        Assert.All(Enumerable.Range(0, 8), i => Assert.Equal(view.Base![10].Values[13], view.Scenes[i][10].Values[13]));
    }

    [Fact]
    public async Task The_live_pan_of_a_dual_chain_song_is_reported_as_not_applied()
    {
        var h = new Harness();

        var result = await h.Run(["14-I-Always-Wanna-Die"], 30, drums: false);

        Assert.Contains(result.NotApplied, line => line.Contains("-30") && line.Contains("30"));
        Assert.Contains("-30", h.Host.Confirmations.Single());
    }

    [Fact]
    public async Task A_dual_chain_song_is_refused_without_the_firmwares_chain_capability()
    {
        var h = new Harness();
        h.Device.Detected = FakeSongDevice.Firmware(chain: false);

        var result = await h.Run(["14-I-Always-Wanna-Die"], 30);

        Assert.Contains("Cadena doble", result.Refusal);
        Assert.Contains("14-I-Always-Wanna-Die", result.Refusal);
        AssertNothingSent(h);
    }

    // ---------- refusals: nothing is written, nothing is asked ----------

    [Fact]
    public async Task Refusals_decided_from_the_songs_file_never_touch_the_pedal()
    {
        var h = new Harness();
        var ambiguous = SongFixtures.Spec("01-Chocolate");
        var twin = SongFixtures.Spec("02-The-Sound");
        twin["song"] = "Chocolate";
        var noScenes = SongFixtures.Spec("01-Chocolate");
        noScenes.Remove("scenes");
        var invalid = SongFixtures.Spec("01-Chocolate");
        invalid["blocks"]!["AMP"]!["params"]!["Gain"] = 150;

        var cases = new (SongsFile File, string[] Songs, int First, bool Scenes, string Expected)[]
        {
            (h.File, ["No Such Song"], 5, true, "No Such Song"),
            (SongFixtures.FileOf(ambiguous, twin), ["Chocolate"], 5, true, "varias canciones"),
            (h.File, ["01-Chocolate", "chocolate"], 5, true, "repite la canción"),
            (h.File, ["01-Chocolate", "02-The-Sound"], 255, true, "64-D"),
            (h.File, [], 5, true, "al menos una canción"),
            (SongFixtures.FileOf(noScenes), ["01-Chocolate"], 5, true, "no define escenas"),
            (SongFixtures.FileOf(invalid), ["01-Chocolate"], 5, true, "Gain=150 outside 0..100"),
        };
        foreach (var (file, songs, first, scenes, expected) in cases)
        {
            h.File = file;
            var result = await h.Run(songs, first, scenes);
            Assert.True(result.Refusal is not null && result.Refusal.Contains(expected), $"{expected}: {result.Refusal}");
            Assert.EndsWith("No se escribió nada.", result.Refusal);
            Assert.False(result.Ran);
        }
        Assert.Empty(h.Log); // not even a read: the pedal was never opened
        Assert.Equal(0, h.Host.Begins);
    }

    [Fact]
    public async Task Refusals_decided_from_the_pedal_send_nothing_and_ask_nothing()
    {
        var cases = new List<(string Expected, Action<Harness> Setup, bool Scenes)>
        {
            ("No se escribió nada", h => h.Host.Connected = false, true),
            ("ocupada", h => h.Host.Busy = true, true),
            ("catálogo Custom", h => h.Device.WriteRefusal = "La pedalera no responde como Custom y la app usa el catálogo Custom (MX42). No se escribió nada.", true),
            ("escenas", h => h.Device.ScenesAvailable = false, true),
            ("escenas", h => h.Device.Detected = FakeSongDevice.Firmware(scenes: false), true),
            // 01-Chocolate scene B sets DLY Feedback: a pedal whose DLY Scenes own only Mix cannot take it.
            ("no guardan", h => h.Device.Owned = [.. Enumerable.Repeat((ushort)0x7FFF, 11).Select((mask, m) => m == 8 ? (ushort)0x0001 : mask)], true),
        };
        foreach (var (expected, setup, scenes) in cases)
        {
            var h = new Harness();
            setup(h);
            var result = await h.Run(["01-Chocolate"], 5, scenes);
            Assert.True(result.Refusal is not null && result.Refusal.Contains(expected), $"{expected}: {result.Refusal}");
            Assert.False(result.Ran);
            AssertNothingSent(h);
            Assert.DoesNotContain("confirm", h.Log);
            Assert.Equal(h.Host.Begins, h.Host.Ends); // a run that began always ends
        }
    }

    [Fact]
    public async Task A_pedal_without_scenes_is_offered_the_preset_only_write_and_that_write_works()
    {
        var h = new Harness();
        h.Device.ScenesAvailable = false;

        var refused = await h.Run(["01-Chocolate"], 5);
        Assert.Contains("Escenas", refused.Refusal);
        AssertNothingSent(h);

        var presetOnly = await h.Run(["01-Chocolate"], 5, scenes: false, drums: false);
        Assert.True(presetOnly.AllWritten, Why(presetOnly));
        Assert.Equal("75 Chocolate", new PresetDocument(h.Device.Slots[5]).Name);
    }

    [Fact]
    public async Task Declining_the_confirmation_writes_nothing_and_makes_no_backup()
    {
        var h = new Harness();
        h.Host.Answer = false;

        var result = await h.Run(["01-Chocolate", "02-The-Sound"], 5, setlist: true);

        Assert.True(result.Cancelled);
        Assert.False(result.Ran);
        AssertNothingSent(h);
        Assert.Single(h.Host.Confirmations);
        Assert.Equal(h.Host.Begins, h.Host.Ends);
    }

    [Fact]
    public async Task A_slot_that_changed_while_the_confirmation_was_open_is_not_written()
    {
        var h = new Harness();
        h.Device.Occupy(5, "Before");
        h.Host.OnConfirm = () => h.Device.Occupy(5, "Human edit");

        var result = await h.Run(["01-Chocolate"], 5);

        Assert.Contains(BankService.Position(5), result.Refusal); // names the slot
        Assert.Contains("Human edit", result.Refusal);
        Assert.Contains("cambió", result.Refusal);
        AssertNothingSent(h);
    }

    // ---------- setlists: backup first, stop on failure ----------

    [Fact]
    public async Task A_setlist_takes_the_full_backup_after_the_confirmation_and_before_the_first_write()
    {
        var h = new Harness();

        var result = await h.Run(["01-Chocolate", "02-The-Sound", "03-Robbers"], 10, drums: false, setlist: true);

        Assert.True(result.AllWritten, Why(result));
        Assert.Equal("/tmp/gp200-respaldo", result.BackupFolder);
        int confirm = h.Log.IndexOf("confirm"), backup = h.Log.IndexOf("backup"), firstWrite = h.Log.FindIndex(c => c.StartsWith("write-preset"));
        Assert.True(0 < confirm && confirm < backup && backup < firstWrite, string.Join(", ", h.Log));
        Assert.Single(h.Log, c => c == "confirm");
        Assert.Single(h.Log, c => c == "backup");
        Assert.Equal([10, 11, 12], result.Slots.Select(s => s.Slot));
        Assert.Equal(["75 Chocolate", "75 The Sound", "75 Robbers"], new[] { 10, 11, 12 }.Select(s => new PresetDocument(h.Device.Slots[s]).Name));
    }

    [Fact]
    public async Task A_single_song_makes_no_full_backup_of_its_own()
    {
        var h = new Harness();

        var result = await h.Run(["01-Chocolate"], 5, drums: false);

        Assert.True(result.AllWritten);
        Assert.Null(result.BackupFolder);
        Assert.DoesNotContain("backup", h.Log); // the upstream write makes its own automatic backup of the slot
    }

    [Fact]
    public async Task A_setlist_whose_backup_fails_writes_nothing()
    {
        var failing = new Harness();
        failing.Host.BackupError = new IOException("disk full");
        var missing = new Harness();
        missing.Host.BackupFolder = null;

        foreach (var (h, expected) in new[] { (failing, "disk full"), (missing, "respaldo") })
        {
            var result = await h.Run(["01-Chocolate", "02-The-Sound"], 10, setlist: true, drums: false);
            Assert.True(result.Refusal is not null && result.Refusal.Contains(expected), result.Refusal);
            Assert.False(result.Ran);
            Assert.False(h.Device.WroteAnything);
            Assert.Equal(h.Host.Begins, h.Host.Ends);
        }
    }

    [Fact]
    public async Task A_failed_plain_write_stops_the_run_and_reports_written_and_unwritten_slots()
    {
        var h = new Harness();
        h.Device.FailWritePresetAt = slot => slot == 11 ? new IOException("STORE refused") : null;

        var result = await h.Run(["01-Chocolate", "02-The-Sound", "03-Robbers"], 10, setlist: true);

        Assert.True(result.Ran);
        Assert.False(result.AllWritten);
        Assert.Equal([SongSlotState.Written, SongSlotState.NotWritten, SongSlotState.NotWritten], result.Slots.Select(s => s.State));
        Assert.Contains("STORE refused", result.Stopped);
        Assert.Contains(BankService.Position(11), result.Stopped);
        Assert.Contains(BankService.Position(10), result.Stopped); // written: the first slot
        Assert.Contains(BankService.Position(12), result.Stopped); // unwritten: the last slot
        Assert.Equal("75 Chocolate", new PresetDocument(h.Device.Slots[10]).Name);
        Assert.Equal(SongFixtures.Empty(), h.Device.Slots[12]);
        // The drums of a run that stopped are never applied, and the window still rereads what it shows.
        Assert.DoesNotContain(h.Log, c => c.StartsWith("set-drums"));
        Assert.Equal(1, h.Host.AfterWrites);
        Assert.Equal(h.Host.Begins, h.Host.Ends);
    }

    [Fact]
    public async Task A_write_that_threw_after_the_pedal_stored_it_is_reported_as_unknown_not_as_unwritten()
    {
        var h = new Harness();
        h.Device.FailAfterWritePresetAt = slot => slot == 11 ? new IOException("link dropped") : null;

        var result = await h.Run(["01-Chocolate", "02-The-Sound", "03-Robbers"], 10, setlist: true, drums: false);

        Assert.Equal([SongSlotState.Written, SongSlotState.Unknown, SongSlotState.NotWritten], result.Slots.Select(s => s.State));
        Assert.Contains("link dropped", result.Stopped);
        Assert.Contains("desconocido", result.Stopped);
        Assert.Contains(BankService.Position(11), result.Slots[1].Detail + result.Stopped);
    }

    [Fact]
    public async Task Scenes_that_fail_after_the_preset_was_written_leave_it_as_preset_only_and_stop_the_run()
    {
        var h = new Harness();
        h.Device.FailWriteBankAt = slot => slot == 11 ? new IOException("bank import refused") : null;

        var result = await h.Run(["01-Chocolate", "02-The-Sound", "03-Robbers"], 10, setlist: true);

        Assert.Equal([SongSlotState.Written, SongSlotState.PresetOnly, SongSlotState.NotWritten], result.Slots.Select(s => s.State));
        Assert.Contains("bank import refused", result.Slots[1].Detail);
        Assert.Contains("preset escrito, escenas no", result.Stopped);
        Assert.Equal("75 The Sound", new PresetDocument(h.Device.Slots[11]).Name); // the preset is on the pedal
        Assert.False(result.AllWritten);
        Assert.DoesNotContain(h.Log, c => c.StartsWith("set-drums"));
    }

    [Fact]
    public async Task A_preset_whose_readback_differs_is_reported_as_a_mismatch_and_stops_before_any_scene_is_sent()
    {
        var h = new Harness();
        h.Device.ReadbackOf = slot => slot == 5 && h.Log.Contains("write-preset 5") ? SongFixtures.Named("Other") : null;

        var result = await h.Run(["01-Chocolate"], 5);

        Assert.Equal(SongSlotState.Mismatch, result.Slots[0].State);
        Assert.False(result.Slots[0].Verified);
        Assert.DoesNotContain("write-bank 5", h.Log);
        Assert.False(result.AllWritten);
    }

    [Fact]
    public async Task A_malformed_readback_is_a_reported_mismatch_not_an_escaping_error()
    {
        var h = new Harness();
        h.Device.ReadbackOf = slot => slot == 6 && h.Log.Contains("write-preset 6") ? new byte[10] : null;

        var result = await h.Run(["01-Chocolate", "02-The-Sound"], 5);

        Assert.Equal(SongSlotState.Written, result.Slots[0].State);
        Assert.Equal(SongSlotState.Mismatch, result.Slots[1].State);
        Assert.Contains("se escribió pero no se pudo verificar", result.Slots[1].Detail);
        Assert.DoesNotContain("write-bank 6", h.Log);
        Assert.False(result.AllWritten);
    }

    [Fact]
    public async Task A_failed_names_step_is_not_a_verified_write()
    {
        var h = new Harness();
        h.Device.Detected = FakeSongDevice.Firmware(names: true);
        // The names are in RAM only until the persisting step: when that step fails the scenes are not a verified write.
        h.Device.FailPersist = new IOException("STORE refused");

        var result = await h.Run(["14-I-Always-Wanna-Die"], 20, drums: false);

        Assert.Equal(SongSlotState.PresetOnly, result.Slots[0].State);
        Assert.Contains("STORE refused", result.Slots[0].Detail);
        Assert.False(result.AllWritten);
    }

    // ---------- bookkeeping ----------

    [Fact]
    public async Task The_window_is_told_what_is_written_before_the_first_send_and_after_the_run()
    {
        var h = new Harness();

        var result = await h.Run(["01-Chocolate", "02-The-Sound"], 40, setlist: true, drums: false);

        Assert.True(result.AllWritten);
        Assert.Equal([40, 41], h.Host.Written);
        Assert.True(h.Log.IndexOf("slots-written") < h.Log.FindIndex(c => c.StartsWith("write-preset")));
        Assert.Equal(1, h.Host.AfterWrites);
        Assert.Equal((1, 1), (h.Host.Begins, h.Host.Ends));
        Assert.Equal(2, h.Host.ProgressLines.Count(line => line.Contains("75 ")));
        Assert.Contains("2", h.Host.ProgressLines[0]);
    }

    // ---------- the one confirmation ----------

    [Fact]
    public async Task The_one_confirmation_lists_slots_songs_and_the_names_it_overwrites()
    {
        var h = new Harness();
        h.Device.Occupy(10, "My Lead Tone");

        var result = await h.Run(["01-Chocolate", "02-The-Sound"], 10, setlist: true);

        Assert.True(result.AllWritten, Why(result));
        string message = Assert.Single(h.Host.Confirmations);
        Assert.Contains(BankService.Position(10), message);
        Assert.Contains(BankService.Position(11), message);
        Assert.Contains("«My Lead Tone»", message);       // what is overwritten
        Assert.Contains("(vacía)", message);                // the empty slot
        Assert.Contains("«75 Chocolate»", message);
        Assert.Contains("«75 The Sound»", message);
        Assert.Contains("Chocolate", message);
        Assert.Contains("A, B, C, D", message);
        Assert.Contains("Pop 1", message);                  // the drums line
        Assert.Contains("respaldo completo", message);      // a setlist's backup
    }

    [Fact]
    public async Task The_confirmation_speaks_English_when_the_app_does()
    {
        var h = new Harness();
        h.Device.Occupy(10, "My Lead Tone");
        UiText.Language = "en";

        var result = await h.Run(["01-Chocolate", "02-The-Sound"], 10, setlist: true);

        UiText.Language = "en";
        Assert.True(result.AllWritten, Why(result));
        string message = Assert.Single(h.Host.Confirmations);
        Assert.Contains("(empty)", message);
        Assert.Contains("full backup", message);
        Assert.Contains("Drums", message);
        Assert.DoesNotContain("(vacía)", message);
        Assert.DoesNotContain("respaldo", message);
    }

    [Fact]
    public async Task A_songs_refusal_is_translated_too()
    {
        var h = new Harness();
        UiText.Language = "en";

        var result = await h.Run(["Nope"], 5);

        Assert.EndsWith("Nothing was written.", result.Refusal);
        Assert.DoesNotContain("No se escribió nada", result.Refusal);
    }

    // ---------- the result as text ----------

    [Fact]
    public async Task The_result_says_what_was_written_verified_and_not_applied()
    {
        var h = new Harness();

        var result = await h.Run(["14-I-Always-Wanna-Die"], 30);
        string text = SongWriter.Describe(result);

        Assert.Contains(BankService.Position(30), text);
        Assert.Contains("75 Always Wanna", text);
        Assert.Contains("verificad", text);
        Assert.Contains("Pan en vivo", text);
    }

    [Fact]
    public async Task A_stopped_run_is_described_with_its_stop_sentence()
    {
        var h = new Harness();
        h.Device.FailWritePresetAt = slot => slot == 11 ? new IOException("STORE refused") : null;

        var result = await h.Run(["01-Chocolate", "02-The-Sound"], 10, setlist: true);
        string text = SongWriter.Describe(result);

        Assert.Contains("STORE refused", text);
        Assert.Contains(result.Stopped!, text);
    }

    // ---------- a concert: an explicit slot per song (odd/tasks/concert-mode.md T2, S3) ----------

    static SongWriteRequest Concert(SongsFile file, bool scenes, bool drums, params (string Song, int Slot)[] songs) =>
        SongWriteRequest.ForConcert("Mi concierto", [.. songs.Select(s => new SongPlacement(file, s.Song, s.Slot))], scenes, drums);

    [Fact]
    public async Task A_concert_writes_each_song_to_its_own_slot_in_its_order_with_one_confirmation_and_a_full_backup_first()
    {
        var h = new Harness();
        h.Device.Occupy(3, "Old Tone");

        var result = await new SongWriter(h.Host).RunAsync(Concert(h.File, true, false, ("01-Chocolate", 40), ("02-The-Sound", 3), ("03-Robbers", 200)));

        Assert.True(result.AllWritten, Why(result));
        Assert.Equal([40, 3, 200], result.Slots.Select(s => s.Slot));
        Assert.Equal(["write-preset 40", "write-preset 3", "write-preset 200"], h.Log.Where(c => c.StartsWith("write-preset", StringComparison.Ordinal)));
        Assert.Equal(["75 Chocolate", "75 The Sound", "75 Robbers"], new[] { 40, 3, 200 }.Select(slot => new PresetDocument(h.Device.Slots[slot]).Name));
        Assert.All(new[] { 40, 3, 200 }, slot => Assert.Equal(8, SceneBanks.View(h.Device.Banks[slot]).Count));
        Assert.Single(h.Host.Confirmations);
        Assert.Equal(1, h.Log.Count(c => c == "confirm"));
        Assert.True(h.Log.IndexOf("confirm") < h.Log.IndexOf("backup") && h.Log.IndexOf("backup") < h.Log.IndexOf("write-preset 40"), string.Join(", ", h.Log));
        Assert.Equal("/tmp/gp200-respaldo", result.BackupFolder);
        Assert.Equal([40, 3, 200], h.Host.Written);
    }

    [Fact]
    public async Task A_concert_confirmation_names_the_concert_every_slot_song_and_overwritten_preset()
    {
        var h = new Harness();
        h.Device.Occupy(3, "Old Tone");

        await new SongWriter(h.Host).RunAsync(Concert(h.File, true, false, ("01-Chocolate", 40), ("02-The-Sound", 3)));

        string message = Assert.Single(h.Host.Confirmations);
        Assert.Contains("Se cargará el concierto «Mi concierto» (2 canciones) en la GP-200:", message);
        Assert.Contains("• 11-A: (vacía) → «75 Chocolate» · Chocolate · escenas A, B, C, D", message);
        Assert.Contains("• 01-D: «Old Tone» → «75 The Sound» · The Sound · escenas A, B, C, D", message);
        Assert.Contains("Atención: se sobrescribe 1 preset que ya tiene contenido.", message);
        Assert.Contains("respaldo completo", message);
    }

    [Fact]
    public async Task A_concert_may_write_a_song_twice_but_never_a_slot_twice_or_a_slot_out_of_range()
    {
        var h = new Harness();
        var twice = await new SongWriter(h.Host).RunAsync(Concert(h.File, false, false, ("01-Chocolate", 10), ("01-Chocolate", 20)));
        Assert.True(twice.AllWritten, Why(twice));
        Assert.Equal("75 Chocolate", new PresetDocument(h.Device.Slots[20]).Name);

        var fresh = new Harness();
        var repeated = await new SongWriter(fresh.Host).RunAsync(Concert(fresh.File, true, false, ("01-Chocolate", 10), ("02-The-Sound", 10)));
        Assert.Contains("La posición 03-C aparece más de una vez en el concierto. No se escribió nada.", repeated.Refusal);
        AssertNothingSent(fresh);

        var range = new Harness();
        var outside = await new SongWriter(range.Host).RunAsync(Concert(range.File, true, false, ("01-Chocolate", 256)));
        Assert.Equal("Posición no válida: usa de 01-A a 64-D. No se escribió nada.", outside.Refusal);
        AssertNothingSent(range);
    }

    [Fact]
    public async Task A_concert_with_an_unknown_song_or_no_songs_is_refused_before_the_pedal_is_read()
    {
        var h = new Harness();

        var unknown = await new SongWriter(h.Host).RunAsync(Concert(h.File, true, false, ("01-Chocolate", 10), ("Nope", 11)));
        Assert.Contains("No hay ninguna canción «Nope»", unknown.Refusal);
        Assert.Empty(h.Log);

        var none = await new SongWriter(h.Host).RunAsync(SongWriteRequest.ForConcert("Vacío", [], true, false));
        Assert.StartsWith("Elige al menos una canción", none.Refusal);
        Assert.Empty(h.Log);
    }

    [Fact]
    public async Task A_concert_that_stops_half_way_names_its_scattered_slots_and_leaves_the_rest_alone()
    {
        var h = new Harness();
        h.Device.FailWritePresetAt = slot => slot == 3 ? new IOException("STORE refused") : null;

        var result = await new SongWriter(h.Host).RunAsync(Concert(h.File, true, true, ("01-Chocolate", 40), ("02-The-Sound", 3), ("03-Robbers", 200)));

        Assert.False(result.AllWritten);
        Assert.Equal("se detuvo en 01-D: STORE refused; escritas: 11-A; sin escribir: 01-D, 51-A", result.Stopped);
        Assert.Equal("EMPTY", new PresetDocument(h.Device.Slots[200]).Name);
        Assert.DoesNotContain("set-drums 48/100", h.Log); // a run that stopped never touches the drums
    }

    [Fact]
    public async Task A_concerts_later_drums_are_named_as_not_applied_in_concert_words()
    {
        var h = new Harness();

        var result = await new SongWriter(h.Host).RunAsync(Concert(h.File, true, true, ("02-The-Sound", 10), ("01-Chocolate", 11)));

        Assert.True(result.AllWritten, Why(result));
        Assert.Contains("La batería de «Chocolate» no se aplica: la pedalera tiene una sola batería y un concierto usa la de la primera canción.", result.NotApplied);
        Assert.DoesNotContain(h.Log, c => c.StartsWith("set-drums", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_concert_request_is_translated()
    {
        var h = new Harness();
        UiText.Language = "en";

        var result = await new SongWriter(h.Host).RunAsync(Concert(h.File, true, false, ("01-Chocolate", 40), ("02-The-Sound", 3)));

        string message = Assert.Single(h.Host.Confirmations);
        Assert.Contains("The concert «Mi concierto» (2 songs) will be loaded into the GP-200:", message);
        Assert.DoesNotContain("Se cargará", message);
        Assert.True(result.AllWritten, Why(result));
    }

    [Fact]
    public async Task A_setlist_keeps_consecutive_slots_and_still_refuses_a_repeated_song()
    {
        var h = new Harness();
        var ok = await h.Run(["01-Chocolate", "02-The-Sound"], 30, drums: false, setlist: true);
        Assert.Equal([30, 31], ok.Slots.Select(s => s.Slot));

        var repeated = await h.Run(["01-Chocolate", "01-Chocolate"], 40, drums: false, setlist: true);
        Assert.Contains("repite la canción", repeated.Refusal);
    }

    // ---------- pedal presets in a concert (odd/tasks/concert-mode.md T8, S7) ----------

    const int Source = 177, Target = 77; // 45-B and 20-B

    static SongWriteRequest Mixed(bool scenes, bool drums, params SongPlacement[] items) => SongWriteRequest.ForConcert("Mi concierto", items, scenes, drums);

    /// <summary>A pedal whose 45-B holds a song written the normal way (preset and Scene bank), with the log of that first write cleared.</summary>
    static async Task<Harness> WithSource(string song = "01-Chocolate", bool scenes = true, bool names = false)
    {
        var h = new Harness();
        if (names) h.Device.Detected = FakeSongDevice.Firmware(names: true);
        var first = await h.Run([song], Source, scenes, drums: false);
        Assert.True(first.AllWritten, Why(first));
        h.Log.Clear();
        h.Host.Confirmations.Clear();
        h.Host.Written.Clear();
        return h;
    }

    static void AssertSameScenes(FakeSongDevice device, int from, int to)
    {
        var a = SceneBanks.View(device.Banks[from]);
        var b = SceneBanks.View(device.Banks[to]);
        Assert.Equal(a.Count, b.Count);
        for (int scene = 0; scene < a.Count; scene++)
            for (int module = 0; module < 11; module++)
            {
                Assert.Equal(a.Scenes[scene][module].Enabled, b.Scenes[scene][module].Enabled);
                for (int slot = 0; slot < 15; slot++)
                    if (b.Owns(module, slot)) Assert.Equal(a.Scenes[scene][module].Values[slot], b.Scenes[scene][module].Values[slot]);
            }
    }

    [Fact]
    public async Task A_pedal_entry_is_copied_with_its_scene_bank_in_list_order_inside_the_same_run_as_songs_and_the_original_is_untouched()
    {
        var h = await WithSource();
        h.Device.Occupy(Target, "Old Tone");
        byte[] original = (byte[])h.Device.Slots[Source].Clone();
        var originalBank = h.Device.Banks[Source];

        var result = await new SongWriter(h.Host).RunAsync(Mixed(true, false,
            new SongPlacement(h.File, "02-The-Sound", 3), SongPlacement.FromPedal(Source, Target), new SongPlacement(h.File, "03-Robbers", 200)));

        Assert.True(result.AllWritten, Why(result));
        Assert.Equal([3, Target, 200], result.Slots.Select(s => s.Slot));
        Assert.Equal(["write-preset 3", "write-preset 77", "write-preset 200"], h.Log.Where(c => c.StartsWith("write-preset", StringComparison.Ordinal)));
        // Every source is read before the confirmation and before anything is written; one confirmation, the backup between it and the first write.
        int firstWrite = h.Log.FindIndex(c => c.StartsWith("write-", StringComparison.Ordinal));
        Assert.InRange(h.Log.IndexOf("read-preset 177"), 0, h.Log.IndexOf("confirm") - 1);
        Assert.InRange(h.Log.IndexOf("read-bank 177"), 0, h.Log.IndexOf("confirm") - 1);
        Assert.True(h.Log.IndexOf("confirm") < h.Log.IndexOf("backup") && h.Log.IndexOf("backup") < firstWrite, string.Join(", ", h.Log));
        Assert.Single(h.Host.Confirmations);
        // The two-phase rule of songs for the copy: plain write, the bank the pedal reports NOW, import, readback of both.
        var copy = h.Log.SkipWhile(c => c != "write-preset 77").TakeWhile(c => c != "write-preset 200").Where(c => c.EndsWith(" 77", StringComparison.Ordinal)).ToList();
        Assert.Equal(["write-preset 77", "read-preset 77", "read-bank 77", "write-bank 77", "read-preset 77", "read-bank 77"], copy);
        // The copy is the source: same preset, same scenes; the original is exactly as it was.
        Assert.True(SongReadback.SameContent(new PresetDocument(original), new PresetDocument(h.Device.Slots[Target]), h.Device.Catalog));
        AssertSameScenes(h.Device, Source, Target);
        // Real failure (0.8.5, 01-A -> 21-D): the copy's bank is built on the TARGET's fresh bank, so its snapshot names the target's slot, never the source's.
        Assert.Equal((uint)Target, BinaryPrimitives.ReadUInt32LittleEndian(h.Device.Banks[Target].Snapshot.AsSpan(16)));
        Assert.False(SceneBanks.View(h.Device.Banks[Target]).Scenes[0][7].Enabled); // 01-Chocolate scene A: MOD off
        Assert.Equal(["A", "B", "C", "D", "E", "F", "G", "H"], result.Slots[1].Scenes);
        Assert.Equal(original, h.Device.Slots[Source]);
        Assert.Same(originalBank, h.Device.Banks[Source]);
        Assert.DoesNotContain(h.Log, c => c.StartsWith("write-", StringComparison.Ordinal) && c.EndsWith(" 177", StringComparison.Ordinal));
        Assert.Equal([3, Target, 200], h.Host.Written);
    }

    [Fact]
    public async Task The_confirmation_names_each_pedal_copy_with_its_source_target_and_the_preset_it_replaces_and_each_in_place_entry()
    {
        var h = await WithSource();
        h.Device.Occupy(Target, "Old Tone");
        var inPlace = await h.Run(["02-The-Sound"], 100, drums: false);
        Assert.True(inPlace.AllWritten, Why(inPlace));
        h.Host.Confirmations.Clear();

        await new SongWriter(h.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target), SongPlacement.FromPedal(100, 100), SongPlacement.FromPedal(Source, 12)));

        string message = Assert.Single(h.Host.Confirmations);
        Assert.Contains("Se cargará el concierto «Mi concierto» (3 canciones) en la GP-200:", message);
        Assert.Contains("• 45-B «75 Chocolate» → 20-B (reemplaza «Old Tone») · escenas A, B, C, D, E, F, G, H", message);
        Assert.Contains("• 26-A «75 The Sound» · se usa en su sitio", message);
        Assert.Contains("• 45-B «75 Chocolate» → 04-A (posición vacía) · escenas A, B, C, D, E, F, G, H", message);
        Assert.Contains("Atención: se sobrescribe 1 preset que ya tiene contenido.", message); // the in-place preset is not overwritten
        Assert.Contains("respaldo completo", message);
    }

    [Fact]
    public async Task An_in_place_entry_is_used_where_it_is_and_nothing_is_written_for_it()
    {
        var h = await WithSource();
        byte[] original = (byte[])h.Device.Slots[Source].Clone();

        var result = await new SongWriter(h.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Source), new SongPlacement(h.File, "02-The-Sound", 3)));

        Assert.True(result.AllWritten, Why(result));
        Assert.Equal([SongSlotState.InPlace, SongSlotState.Written], result.Slots.Select(s => s.State));
        Assert.Equal(["write-preset 3"], h.Log.Where(c => c.StartsWith("write-preset", StringComparison.Ordinal)));
        Assert.Equal([3], h.Host.Written);
        Assert.Equal(original, h.Device.Slots[Source]);
        string text = SongWriter.Describe(result);
        Assert.Contains("• 45-B «75 Chocolate»: se usa en su sitio, sin escribir", text);
        Assert.StartsWith("2 canciones cargadas y verificadas.", text);

        // A concert of in-place entries only writes nothing: no backup, no write, no drums.
        var alone = await WithSource();
        var none = await new SongWriter(alone.Host).RunAsync(Mixed(true, true, SongPlacement.FromPedal(Source, Source)));
        Assert.True(none.AllWritten, Why(none));
        Assert.False(alone.Device.WroteAnything);
        Assert.DoesNotContain("backup", alone.Log);
        Assert.Single(alone.Host.Confirmations);
    }

    [Fact]
    public async Task A_pedal_preset_without_a_scene_bank_is_copied_as_the_preset_alone()
    {
        var h = await WithSource(scenes: false);
        Assert.Empty(h.Device.Banks);

        var result = await new SongWriter(h.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target)));

        Assert.True(result.AllWritten, Why(result));
        Assert.Equal("75 Chocolate", new PresetDocument(h.Device.Slots[Target]).Name);
        Assert.DoesNotContain("write-bank 77", h.Log);
        Assert.Empty(result.Slots[0].Scenes);
        Assert.Contains("solo el preset, sin escenas", Assert.Single(h.Host.Confirmations));
    }

    [Fact]
    public async Task Without_scenes_a_pedal_entry_copies_the_preset_and_never_reads_the_source_bank()
    {
        var h = await WithSource();

        var result = await new SongWriter(h.Host).RunAsync(Mixed(false, false, SongPlacement.FromPedal(Source, Target)));

        Assert.True(result.AllWritten, Why(result));
        Assert.DoesNotContain(h.Log, c => c.Contains("-bank"));
        Assert.DoesNotContain(Target, h.Device.Banks.Keys);
    }

    [Fact]
    public async Task A_pedal_entrys_scene_names_are_persisted_only_when_the_source_has_them_on_a_firmware_that_stores_them()
    {
        var named = await WithSource("14-I-Always-Wanna-Die", names: true);
        byte[] ids = SceneBanks.View(named.Device.Banks[Source]).NameIds!;

        var result = await new SongWriter(named.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target)));

        Assert.True(result.AllWritten, Why(result));
        var persisted = Assert.Single(named.Device.Persisted, p => p.Slot == Target);
        Assert.Equal(ids, persisted.Ids);
        Assert.Equal(ids, SceneBanks.View(named.Device.Banks[Target]).NameIds);

        var plain = await WithSource("01-Chocolate", names: true);
        var again = await new SongWriter(plain.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target)));
        Assert.True(again.AllWritten, Why(again));
        Assert.DoesNotContain(plain.Log, c => c.StartsWith("persist", StringComparison.Ordinal) || c.StartsWith("check-persist", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_sections_scene_the_source_bank_lacks_refuses_before_anything_is_sent()
    {
        var bare = await WithSource(scenes: false);
        var none = await new SongWriter(bare.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target, ["B"])));
        Assert.Equal("«75 Chocolate» (45-B) no tiene la escena B que piden las secciones del concierto: no tiene escenas. No se escribió nada.", none.Refusal);
        AssertNothingSent(bare);

        // In place it is checked too, whatever the scenes choice: the bank is the one on the pedal.
        var inPlace = await new SongWriter(bare.Host).RunAsync(Mixed(false, false, SongPlacement.FromPedal(Source, Source, ["A"])));
        Assert.StartsWith("«75 Chocolate» (45-B) no tiene la escena A", inPlace.Refusal);
        AssertNothingSent(bare);

        var full = await WithSource();
        var ok = await new SongWriter(full.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target, ["A", "H"])));
        Assert.True(ok.AllWritten, Why(ok));
    }

    [Fact]
    public async Task Sources_the_app_cannot_copy_are_refused_before_anything_is_sent()
    {
        var empty = new Harness();
        var vacant = await new SongWriter(empty.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target)));
        Assert.Equal("La posición 45-B está vacía: no hay ningún preset que usar. No se escribió nada.", vacant.Refusal);
        AssertNothingSent(empty);

        var fxLab = await WithSource();
        var document = new PresetDocument(fxLab.Device.Slots[Source]);
        document.SetAlgorithm(3, new AlgorithmInfo("AMP", 0xeb123456u, "Efecto", [], null));
        fxLab.Device.Slots[Source] = document.ToBytes();
        var refused = await new SongWriter(fxLab.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target)));
        Assert.StartsWith("«", refused.Refusal);
        Assert.Contains("(45-B) usa un bloque FX Lab o Drop Tune (AMP)", refused.Refusal);
        Assert.EndsWith("No se escribió nada.", refused.Refusal);
        AssertNothingSent(fxLab);

        var drop = await WithSource();
        var withDrop = new PresetDocument(drop.Device.Slots[Source]);
        withDrop.SetAlgorithm(3, new AlgorithmInfo("AMP", 0xe9000020u, "Drop Tune", [], null));
        drop.Device.Slots[Source] = withDrop.ToBytes();
        var dropped = await new SongWriter(drop.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target)));
        Assert.Contains("usa un bloque FX Lab o Drop Tune", dropped.Refusal);
        AssertNothingSent(drop);
    }

    [Fact]
    public async Task A_source_that_an_earlier_entry_overwrites_or_is_out_of_range_is_refused_and_a_repeated_target_still_is()
    {
        var h = await WithSource();
        var overwritten = await new SongWriter(h.Host).RunAsync(Mixed(true, false, new SongPlacement(h.File, "02-The-Sound", Source), SongPlacement.FromPedal(Source, Target)));
        Assert.Equal("El preset de 45-B se sobrescribe en la entrada 1 antes de copiarse. No se escribió nada.", overwritten.Refusal);
        AssertNothingSent(h);

        var range = await new SongWriter(h.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(256, Target)));
        Assert.Equal("Posición no válida: usa de 01-A a 64-D. No se escribió nada.", range.Refusal);

        var twice = await new SongWriter(h.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target), new SongPlacement(h.File, "02-The-Sound", Target)));
        Assert.Contains("La posición 20-B aparece más de una vez en el concierto.", twice.Refusal);
        AssertNothingSent(h);
    }

    [Fact]
    public async Task A_source_or_target_that_changes_while_the_confirmation_is_open_refuses_the_run()
    {
        var h = await WithSource();
        h.Host.OnConfirm = () => h.Device.Occupy(Source, "Otro");

        var result = await new SongWriter(h.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target)));

        Assert.StartsWith("La posición 45-B cambió mientras se pedía la confirmación (ahora «Otro»)", result.Refusal);
        Assert.False(h.Device.WroteAnything);
    }

    [Fact]
    public async Task A_copy_that_stops_names_the_scattered_slots_and_never_touches_the_source()
    {
        var h = await WithSource();
        byte[] original = (byte[])h.Device.Slots[Source].Clone();
        h.Device.FailWritePresetAt = slot => slot == Target ? new IOException("STORE refused") : null;

        var result = await new SongWriter(h.Host).RunAsync(Mixed(true, false,
            new SongPlacement(h.File, "02-The-Sound", 3), SongPlacement.FromPedal(Source, Target), new SongPlacement(h.File, "03-Robbers", 200)));

        Assert.False(result.AllWritten);
        Assert.Equal("se detuvo en 20-B: STORE refused; escritas: 01-D; sin escribir: 20-B, 51-A", result.Stopped);
        Assert.Equal("EMPTY", new PresetDocument(h.Device.Slots[200]).Name);
        Assert.Equal(original, h.Device.Slots[Source]);
    }

    [Fact]
    public async Task A_copy_whose_bank_is_refused_leaves_the_preset_written_and_says_so()
    {
        var h = await WithSource();
        h.Device.FailWriteBankAt = slot => slot == Target ? new IOException("bank refused") : null;

        var result = await new SongWriter(h.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target), new SongPlacement(h.File, "03-Robbers", 200)));

        Assert.Equal([SongSlotState.PresetOnly, SongSlotState.NotWritten], result.Slots.Select(s => s.State));
        Assert.Contains("preset escrito, escenas no: bank refused", result.Stopped);
        Assert.Equal("75 Chocolate", new PresetDocument(h.Device.Slots[Target]).Name);
        Assert.Equal("EMPTY", new PresetDocument(h.Device.Slots[200]).Name);
    }

    [Fact]
    public async Task A_copy_whose_readback_differs_is_reported_as_unverified()
    {
        var h = await WithSource();
        h.Device.ReadbackOf = slot => slot == Target ? SongFixtures.Named("Otra cosa") : null;

        var result = await new SongWriter(h.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target)));

        Assert.Equal(SongSlotState.Mismatch, result.Slots[0].State);
        Assert.Contains("la lectura posterior del preset no coincide con el enviado", result.Slots[0].Detail);
    }

    [Fact]
    public async Task The_drums_of_a_concert_with_a_pedal_entry_first_are_the_first_songs()
    {
        var h = await WithSource();

        var result = await new SongWriter(h.Host).RunAsync(Mixed(true, true, SongPlacement.FromPedal(Source, Target), new SongPlacement(h.File, "01-Chocolate", 10)));

        Assert.True(result.AllWritten, Why(result));
        Assert.Contains("set-drums 48/100", h.Log);
        Assert.Empty(result.NotApplied);
    }

    [Fact]
    public async Task A_pedal_entry_request_is_translated()
    {
        var h = await WithSource();
        h.Device.Occupy(Target, "Old Tone");
        UiText.Language = "en";

        var result = await new SongWriter(h.Host).RunAsync(Mixed(true, false, SongPlacement.FromPedal(Source, Target), SongPlacement.FromPedal(Source, Source)));

        string message = Assert.Single(h.Host.Confirmations);
        Assert.Contains("45-B «75 Chocolate» → 20-B (replaces «Old Tone»)", message);
        Assert.Contains("45-B «75 Chocolate» · used where it is", message);
        Assert.DoesNotContain("reemplaza", message);
        Assert.DoesNotContain("en su sitio", message);
        Assert.Contains("used where it is, nothing written", SongWriter.Describe(result));
    }
}
