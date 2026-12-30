using System.Buffers.Binary;
using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// The T3 verification defects (odd/tasks/agent-gateway-t3-verify.md D1-D8), through the public MCP tool interface.
/// </summary>
public class T3DefectsTests
{
    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    static byte[] WavBytes(int seed = 0)
    {
        const int frames = 1024;
        byte[] data = new byte[frames * 3];
        for (int i = 0; i < frames; i++) data[i * 3 + 2] = (byte)((i + seed) % 64);
        var bytes = new List<byte>();
        void Text(string s) => bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(s));
        void U32(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); bytes.AddRange(b); }
        void U16(ushort v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, v); bytes.AddRange(b); }
        Text("RIFF"); U32((uint)(36 + data.Length)); Text("WAVE");
        Text("fmt "); U32(16); U16(1); U16(1); U32(44100); U32(44100 * 3); U16(3); U16(24);
        Text("data"); U32((uint)data.Length); bytes.AddRange(data);
        return [.. bytes];
    }

    static byte[] CloBytes()
    {
        byte[] bytes = new byte[0x2288];
        "VTSI"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 0x1288);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x14), 0x1200);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x7c), 128);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x80), 128);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x84), 1024);
        ushort crc = 65535;
        foreach (byte b in bytes.AsSpan(12, 0x1288 - 12))
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++) crc = (ushort)((crc & 1) != 0 ? (crc >> 1) ^ 0xa001 : crc >> 1);
        }
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(8), crc);
        return bytes;
    }

    static object Rock => new
    {
        name = "Rock agente", bpm = 96, meter = "4/4", bars = 1,
        steps = new Dictionary<string, object> { ["Kick"] = "x.......x.......", ["Snare"] = new[] { 4, 12 } },
    };

    // ---------- D1: undo is strictly the newest write ----------

    [Fact]
    public async Task UndoRefusesWhenTheNewestWriteIsAnIrOverwriteAndNeverDeletesIt()
    {
        using var harness = new Harness();
        Json(await harness.Call("upload_ir", new { slot = 5, wavPath = harness.File("a.wav", WavBytes(1)), name = "Cab" }));
        // Same name: the old check only warned when the names differed.
        Json(await harness.Call("upload_ir", new { slot = 5, wavPath = harness.File("b.wav", WavBytes(2)), name = "Cab" }));
        int sent = harness.Link.Resources.Sent.Count;

        var undo = await harness.Call("undo_last_write");

        Assert.True(undo.IsError);
        Assert.Contains("no se puede deshacer", undo.Text);
        Assert.Contains("upload_ir", undo.Text);
        Assert.Equal("Cab", harness.Link.Resources.Ir[4].Name);
        Assert.Equal(0, harness.Link.Resources.Ir[4].State);
        Assert.Equal(sent, harness.Link.Resources.Sent.Count);
        Assert.Equal(2, harness.Approver.Requests.Count);
    }

    [Fact]
    public async Task UndoAfterASnapToneUploadDoesNotSilentlyUndoAnOlderPresetWrite()
    {
        using var harness = new Harness();
        Json(await harness.Call("rename_preset", new { slot = 1, name = "Nuevo" }));
        byte[] renamed = (byte[])harness.Link.Bank.Slots[0].Clone();
        Json(await harness.Call("upload_snaptone", new { slot = 2, cloPath = harness.File("t.clo", CloBytes()), name = "Plexi" }));

        var undo = await harness.Call("undo_last_write");

        Assert.True(undo.IsError);
        Assert.Contains("upload_snaptone", undo.Text);
        Assert.Equal(renamed, harness.Link.Bank.Slots[0]);
        Assert.Equal(2, harness.Approver.Requests.Count);
    }

    // ---------- D2/D6: the bytes validated are the bytes sent and journaled ----------

    [Fact]
    public async Task UploadSnapToneSendsTheValidatedBytesEvenIfTheFileChangesWhileAsking()
    {
        using var harness = new Harness();
        byte[] original = CloBytes();
        string clo = harness.File("tone.clo", original);
        harness.Approver.During = _ => { File.WriteAllBytes(clo, new byte[original.Length]); return Task.CompletedTask; };

        var json = Json(await harness.Call("upload_snaptone", new { slot = 2, cloPath = clo, name = "Plexi" }));

        Assert.Equal(original, harness.Link.Resources.LoadedClo);
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(json["journal"]!.GetValue<string>(), "nuevo.clo")));
        Assert.False(File.Exists(harness.Link.Resources.LoadedPath), "the private copy is removed after the upload");
    }

    [Fact]
    public async Task UploadIrJournalsAndSendsTheBytesItValidated()
    {
        using var harness = new Harness();
        byte[] original = WavBytes(3);
        string wav = harness.File("c.wav", original);
        harness.Approver.During = _ => { File.WriteAllBytes(wav, WavBytes(9)); return Task.CompletedTask; };

        var json = Json(await harness.Call("upload_ir", new { slot = 4, wavPath = wav, name = "C" }));

        Assert.Equal(original, File.ReadAllBytes(Path.Combine(json["journal"]!.GetValue<string>(), "nuevo.wav")));
        var expected = IrService.ReadWav(harness.File("check.wav", original), 3, "C", useLeftChannelForStereo24: true).Record;
        Assert.Equal(expected.Value, Assert.Single(harness.Link.Resources.Sent).Value);
    }

    // ---------- D3: audition_drums is reverted ----------

    [Fact]
    public async Task DrumsRevertRestoresTempoSelectionAndRamAfterAnAudition()
    {
        using var harness = new Harness();
        string file = Json(await harness.Call("build_drum_pattern", Rock))["file"]!.GetValue<string>();
        byte[] active = (byte[])harness.Link.Drums.Active.Bytes.Clone();

        var audition = Json(await harness.Call("audition_drums", new { patternFile = file, slot = 5, bpm = 96 }));
        Assert.Contains("drums_revert", audition["note"]!.GetValue<string>());
        Json(await harness.Call("audition_drums", new { patternFile = file, slot = 7, bpm = 100 }));
        var revert = Json(await harness.Call("drums_revert"));

        Assert.True(revert["verified"]!.GetValue<bool>());
        var settings = new DeviceSettings(harness.Link.Settings.Records);
        Assert.Equal(120, settings.Drum(2));
        Assert.Equal(0, settings.Drum(0));
        Assert.Equal(0, harness.Link.Drums.Active.Slot);
        Assert.Equal(active, harness.Link.Drums.Active.Bytes);
        Assert.False(harness.Link.Drums.Active.Playing);
        Assert.False(harness.Link.Drums.StoredBank);
        Assert.Empty(harness.Approver.Requests);

        var again = await harness.Call("drums_revert");
        Assert.True(again.IsError);
        Assert.Contains("No hay", again.Text);
    }

    [Fact]
    public async Task DrumsRevertOnTheActivePatternPutsItsRamBack()
    {
        using var harness = new Harness();
        string file = Json(await harness.Call("build_drum_pattern", Rock))["file"]!.GetValue<string>();
        byte[] active = (byte[])harness.Link.Drums.Active.Bytes.Clone();

        Json(await harness.Call("audition_drums", new { patternFile = file }));
        Assert.NotEqual(active, harness.Link.Drums.Active.Bytes);
        Json(await harness.Call("drums_revert"));

        Assert.Equal(active, harness.Link.Drums.Active.Bytes);
        Assert.Equal(120, new DeviceSettings(harness.Link.Settings.Records).Drum(2));
    }

    // ---------- D4: no stray Scenes after a bank operation ----------

    [Fact]
    public async Task SwapReadbackFailsWhenASlotKeepsScenesItShouldNotHave()
    {
        using var harness = new Harness();
        harness.Link.Scenes!.Bank(0, 2, new ushort[11]);
        // The transaction copies the Scenes along but leaves them behind on the first slot as well.
        harness.Link.Bank.Swapped = (a, b) => harness.Link.Scenes.Banks[b] = harness.Link.Scenes.Banks[a];

        var result = await harness.Call("swap_presets", new { first = "01-A", second = "01-C" });

        Assert.True(result.IsError);
        Assert.Contains("01-A", result.Text);
        Assert.Contains("no debía tener escenas", result.Text);
    }

    [Fact]
    public async Task MoveReadbackFailsWhenTheDestinationKeepsStaleScenes()
    {
        using var harness = new Harness();
        harness.Link.Scenes!.Bank(1, 2, new ushort[11]);
        // Source without Scenes; the destination's old bank is not cleared.
        harness.Link.Bank.Moved = (source, destination, move) => { };

        var result = await harness.Call("move_preset", new { source = "01-A", destination = "01-B" });

        Assert.True(result.IsError);
        Assert.Contains("01-B", result.Text);
        Assert.Contains("no debía tener escenas", result.Text);
    }

    // ---------- D5: input files ----------

    [Fact]
    public async Task InputFilesOutsideHomeLinksOutsideAndSpecialFilesAreRefused()
    {
        using var harness = new Harness();
        string outside = Path.Combine(TestIsolation.Root, "fuera-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outside);
        string wavOutside = Path.Combine(outside, "a.wav");
        File.WriteAllBytes(wavOutside, WavBytes());
        string link = Path.Combine(harness.Folder, "link.wav");
        File.CreateSymbolicLink(link, wavOutside);
        string directory = Path.Combine(harness.Folder, "carpeta.wav");
        Directory.CreateDirectory(directory);
        string fifo = Path.Combine(harness.Folder, "fifo.clo");
        using (var mkfifo = System.Diagnostics.Process.Start("/usr/bin/mkfifo", fifo)) mkfifo.WaitForExit();
        string gpdrumOutside = Path.Combine(outside, "r.gpdrum");
        File.Copy(Json(await harness.Call("build_drum_pattern", Rock))["file"]!.GetValue<string>(), gpdrumOutside);

        foreach (var (tool, args) in new (string, object)[]
        {
            ("upload_ir", new { slot = 3, wavPath = wavOutside }),
            ("upload_ir", new { slot = 3, wavPath = link }),
            ("upload_ir", new { slot = 3, wavPath = directory }),
            ("upload_snaptone", new { slot = 3, cloPath = fifo, name = "x" }),
            ("audition_drums", new { patternFile = gpdrumOutside }),
            ("save_drum_pattern", new { slot = 3, patternFile = gpdrumOutside }),
        })
        {
            var result = await harness.Call(tool, args);
            Assert.True(result.IsError, $"{tool} {args}");
            Assert.Contains("No se escribió nada", result.Text);
        }
        Assert.Empty(harness.Approver.Requests);
        Assert.Empty(harness.Link.Resources.Sent);
        Assert.DoesNotContain(harness.Link.Drums.Calls, c => c.StartsWith("ram", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALinkInsideHomeToAFileInsideHomeIsAccepted()
    {
        using var harness = new Harness();
        string wav = harness.File("real.wav", WavBytes());
        string link = Path.Combine(harness.Folder, "alias.wav");
        File.CreateSymbolicLink(link, wav);
        Json(await harness.Call("upload_ir", new { slot = 3, wavPath = link, name = "Alias" }));
    }

    // ---------- D7: one rule for an occupied IR slot ----------

    [Fact]
    public async Task ANamelessStoredIrCountsAsOccupied()
    {
        using var harness = new Harness();
        harness.Link.Resources.Ir[5] = new IrSlot(5, 0, 0x99, "");
        var json = Json(await harness.Call("upload_ir", new { slot = 6, wavPath = harness.File("n.wav", WavBytes()), name = "N" }));

        Assert.Contains("sobrescribe", Assert.Single(harness.Approver.Requests).Message);
        Assert.Contains("no se puede deshacer", json["undo"]!.GetValue<string>());
        Assert.True((await harness.Call("undo_last_write")).IsError);
        Assert.Equal("N", harness.Link.Resources.Ir[5].Name);
    }

    // ---------- D8: partial multi-edit footswitch failure ----------

    [Fact]
    public async Task SetFootswitchFailingHalfwayIsUndoneCompletely()
    {
        using var harness = new Harness();
        var before = new DeviceSettings(harness.Link.Settings.Records);
        int applies = 0;
        harness.Link.Settings.OnApply = () => { if (++applies == 2) throw new IOException("USB cortado"); };

        var result = await harness.Call("set_footswitch", new
        {
            changes = new object[]
            {
                new { template = "User", footswitch = "FS1", press = "TAP", action = "Tuner" },
                new { mode = "Initial" },
            },
        });
        Assert.True(result.IsError);
        Assert.Equal(7, new DeviceSettings(harness.Link.Settings.Records).Footswitch(2, 0));

        harness.Link.Settings.OnApply = null;
        Assert.False((await harness.Call("undo_last_write")).IsError);
        var after = new DeviceSettings(harness.Link.Settings.Records);
        Assert.Equal(before.Footswitch(2, 0), after.Footswitch(2, 0));
        Assert.Equal(before.Global(35), after.Global(35));
    }
}
