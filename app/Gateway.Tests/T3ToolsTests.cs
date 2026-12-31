using System.Buffers.Binary;
using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// T3 (odd/tasks/agent-gateway.md S12-S15) through the public MCP tool interface: drums, library bank operations, IR and
/// SnapTone uploads, footswitch and global settings. Every persistent tool keeps the guarded flow (journal, approval
/// dialog listing the change, re-read before writing, readback, undo).
/// </summary>
public class T3ToolsTests
{
    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    static string Journal(JsonNode json) => json["journal"]!.GetValue<string>();

    /// <summary>The encoded pattern a .gpdrum file (written by build_drum_pattern) carries.</summary>
    static byte[] PatternOf(string file) => Convert.FromBase64String(JsonNode.Parse(File.ReadAllText(file))!["pattern"]!.GetValue<string>());

    // ---------- S12 drums ----------

    static object Rock(string name = "Rock agente") => new
    {
        name, bpm = 96, meter = "4/4", bars = 1,
        steps = new Dictionary<string, object>
        {
            ["Kick"] = "x.......x.......",
            ["Snare"] = new[] { 4, 12 },
            ["Closed Hi-Hat"] = "X.x.X.x.X.x.X.x.",
        },
    };

    async Task<string> Built(Harness harness, object? spec = null) =>
        Json(await harness.Call("build_drum_pattern", spec ?? Rock()))["file"]!.GetValue<string>();

    [Fact]
    public async Task BuildDrumPatternWritesTheGridFormatWithoutThePedal()
    {
        using var harness = new Harness();
        harness.Link.Available = false;
        var json = Json(await harness.Call("build_drum_pattern", Rock()));

        Assert.Equal(12, json["hits"]!.GetValue<int>());
        Assert.Equal(16, json["steps"]!.GetValue<int>());
        Assert.Equal("4/4", json["meter"]!.GetValue<string>());
        string file = json["file"]!.GetValue<string>();
        Assert.True(File.Exists(file));
        Assert.StartsWith(Path.Combine(harness.Paths.AgentBackups, "ritmos"), file);
        var pattern = Convert.FromBase64String(json["pattern"]!.GetValue<string>());
        var info = DrumPatterns.Decode(pattern);
        Assert.Equal(480, info.Duration); // 4/4 at 120 ticks per quarter
        Assert.Contains((0, DrumPatterns.Voices[1], 100), info.Hits);
        Assert.Contains((120, DrumPatterns.Voices[5], 100), info.Hits);
        Assert.Contains((0, DrumPatterns.Voices[6], 127), info.Hits);
        Assert.Equal("x.......x.......", json["grid"]!["Kick"]!.GetValue<string>());
        Assert.Equal(0, harness.Link.Opened);
    }

    [Fact]
    public async Task BuildDrumPatternRefusesWhatTheGridCannotHold()
    {
        using var harness = new Harness();
        var unknown = await harness.Call("build_drum_pattern", new { name = "x", steps = new Dictionary<string, object> { ["Cowbell"] = "x" } });
        Assert.True(unknown.IsError);
        Assert.Contains("Cowbell", unknown.Text);
        var outside = await harness.Call("build_drum_pattern", new { name = "x", steps = new Dictionary<string, object> { ["Kick"] = new[] { 16 } } });
        Assert.True(outside.IsError);
        Assert.Contains("0 … 15", outside.Text);
        var crowded = await harness.Call("build_drum_pattern", new
        {
            name = "x",
            steps = new Dictionary<string, object> { ["Kick"] = "x", ["Snare"] = "x", ["Clap"] = "x", ["Ride"] = "x", ["E-Kick"] = "x" },
        });
        Assert.True(crowded.IsError);
        Assert.Contains("cuatro", crowded.Text);
        var meter = await harness.Call("build_drum_pattern", new { name = "x", meter = "13/4", steps = new Dictionary<string, object> { ["Kick"] = "x" } });
        Assert.True(meter.IsError);
        Assert.False(Directory.Exists(Path.Combine(harness.Paths.AgentBackups, "ritmos")));
    }

    [Fact]
    public async Task ReadDrumsReportsTempoActivePatternAndTheBank()
    {
        using var harness = new Harness();
        var json = Json(await harness.Call("read_drums"));

        Assert.Equal(120, json["bpm"]!.GetValue<int>());
        Assert.Equal(1, json["active"]!["slot"]!.GetValue<int>());
        Assert.Equal("Classic Rock 1", json["active"]!["style"]!.GetValue<string>());
        Assert.Equal(100, json["bank"]!.AsArray().Count);
        Assert.Equal("Rock5/4", json["bank"]![29]!["style"]!.GetValue<string>());
        Assert.Equal("5/4", json["bank"]![29]!["meter"]!.GetValue<string>());
        string file = json["file"]!.GetValue<string>();
        Assert.Equal(harness.Link.Drums.Bank.Select(p => Convert.ToBase64String(p)), DrumPatterns.LoadBank(file).Select(p => Convert.ToBase64String(p)));
    }

    [Fact]
    public async Task ReadDrumsWithoutDrumLiveIsAClearRefusal()
    {
        using var harness = new Harness();
        harness.Link.Drums.Supported = false;
        var result = await harness.Call("read_drums");
        Assert.True(result.IsError);
        Assert.Contains("Drum Live", result.Text);
    }

    [Fact]
    public async Task AuditionDrumsPlaysInRamWithoutApprovalAndStoresNothing()
    {
        using var harness = new Harness();
        string file = await Built(harness);
        var json = Json(await harness.Call("audition_drums", new { patternFile = file, slot = 5, bpm = 96 }));

        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.True(json["playing"]!.GetValue<bool>());
        Assert.Equal(120, json["previousBpm"]!.GetValue<int>());
        Assert.Equal(96, new DeviceSettings(harness.Link.Settings.Records).Drum(2));
        Assert.Equal(4, harness.Link.Drums.Active.Slot);
        Assert.Equal(DrumPatterns.ForSlot(PatternOf(file), 4), harness.Link.Drums.Active.Bytes);
        Assert.False(harness.Link.Drums.StoredBank);
        Assert.Empty(harness.Approver.Requests);
    }

    [Fact]
    public async Task SaveDrumPatternIsGuardedAndUndoRestoresTheSlot()
    {
        using var harness = new Harness();
        string file = await Built(harness);
        byte[] original = (byte[])harness.Link.Drums.Bank[6].Clone();

        var json = Json(await harness.Call("save_drum_pattern", new { slot = 7, patternFile = file }));

        Assert.True(json["verified"]!.GetValue<bool>());
        var request = Assert.Single(harness.Approver.Requests);
        Assert.Contains("07 «Hard Rock 1»", request.Message);
        Assert.Contains("12 golpes", request.Message);
        Assert.Contains(Journal(json), request.Message);
        Assert.True(File.Exists(Path.Combine(Journal(json), "antes.gpdrums")));
        Assert.Equal(DrumPatterns.ForSlot(PatternOf(file), 6), harness.Link.Drums.Bank[6]);
        Assert.Equal(DrumPatterns.FactoryPattern(5), harness.Link.Drums.Bank[5]);

        var undo = Json(await harness.Call("undo_last_write"));
        Assert.True(undo["verified"]!.GetValue<bool>());
        Assert.Equal(original, harness.Link.Drums.Bank[6]);
        Assert.Equal(2, harness.Approver.Requests.Count);
        Assert.True((await harness.Call("undo_last_write")).IsError);
    }

    [Fact]
    public async Task SaveDrumPatternCancelledOrChangedWritesNothing()
    {
        using var harness = new Harness();
        string file = await Built(harness);
        harness.Approver.Answer = false;
        var cancelled = await harness.Call("save_drum_pattern", new { slot = 7, patternFile = file });
        Assert.True(cancelled.IsError);
        Assert.Contains("no aprobó", cancelled.Text);
        Assert.False(harness.Link.Drums.StoredBank);

        harness.Approver.Answer = true;
        harness.Approver.During = _ => { harness.Link.Drums.Bank[6] = DrumPatterns.FactoryPattern(0); return Task.CompletedTask; };
        var changed = await harness.Call("save_drum_pattern", new { slot = 7, patternFile = file });
        Assert.True(changed.IsError);
        Assert.Contains("cambió", changed.Text);
        Assert.False(harness.Link.Drums.StoredBank);
        Assert.True((await harness.Call("undo_last_write")).IsError);
    }

    [Fact]
    public async Task SaveDrumPatternRetimedWithoutDrumLengthIsRefusedBeforeAsking()
    {
        using var harness = new Harness();
        string file = await Built(harness, new { name = "Largo", meter = "4/4", bars = 2, steps = new Dictionary<string, object> { ["Kick"] = "x" } });
        harness.Link.Drums.LengthSupported = false;
        var result = await harness.Call("save_drum_pattern", new { slot = 1, patternFile = file });
        Assert.True(result.IsError);
        Assert.Contains("Drum Length", result.Text);
        Assert.Empty(harness.Approver.Requests);
    }

    [Fact]
    public async Task SaveDrumPatternReadbackMismatchIsReportedAndUndoable()
    {
        using var harness = new Harness();
        string file = await Built(harness);
        harness.Link.Drums.StoreDifferent = bank => { bank[6] = DrumPatterns.FactoryPattern(1); return bank; };
        var result = await harness.Call("save_drum_pattern", new { slot = 7, patternFile = file });
        Assert.True(result.IsError);
        Assert.Contains("no coincide", result.Text);
        harness.Link.Drums.StoreDifferent = null;
        Assert.False((await harness.Call("undo_last_write")).IsError);
        Assert.Equal(DrumPatterns.FactoryPattern(6), harness.Link.Drums.Bank[6]);
    }

    // ---------- S13 library bank operations ----------

    [Fact]
    public async Task RenamePresetIsGuardedVerifiedAndUndone()
    {
        using var harness = new Harness();
        var json = Json(await harness.Call("rename_preset", new { slot = "01-B", name = "Lead Solo" }));

        Assert.Equal("Lead Solo", new PresetDocument(harness.Link.Bank.Slots[1]).Name);
        var request = Assert.Single(harness.Approver.Requests);
        Assert.Contains("01-B: «Preset 1» -> «Lead Solo»", request.Message);
        Assert.True(File.Exists(Path.Combine(Journal(json), "antes-01-B.prst")));
        Assert.Contains("rename 1", harness.Link.Bank.Calls);

        Assert.False((await harness.Call("undo_last_write")).IsError);
        Assert.Equal("Preset 1", new PresetDocument(harness.Link.Bank.Slots[1]).Name);
    }

    [Fact]
    public async Task RenamePresetRefusesBadNamesWithoutAsking()
    {
        using var harness = new Harness();
        foreach (string name in new[] { "", "Diecisiete letras", "Ñandú" })
        {
            var result = await harness.Call("rename_preset", new { slot = 1, name });
            Assert.True(result.IsError);
            Assert.Contains("1 a 16", result.Text);
        }
        Assert.Empty(harness.Approver.Requests);
        Assert.False(harness.Link.Bank.Wrote);
    }

    [Fact]
    public async Task SwapPresetsKeepsScenesAndUndoSwapsBack()
    {
        using var harness = new Harness();
        harness.Link.Scenes!.Bank(0, 2, new ushort[11]);
        byte[] a = (byte[])harness.Link.Bank.Slots[0].Clone(), b = (byte[])harness.Link.Bank.Slots[2].Clone();

        var json = Json(await harness.Call("swap_presets", new { first = "01-A", second = "01-C" }));

        Assert.Equal(b, harness.Link.Bank.Slots[0]);
        Assert.Equal(a, harness.Link.Bank.Slots[2]);
        Assert.True(harness.Link.Scenes.Banks.ContainsKey(2));
        Assert.Contains("01-A «Preset 0» <-> 01-C «Preset 2»", Assert.Single(harness.Approver.Requests).Message);
        Assert.True(File.Exists(Path.Combine(Journal(json), "antes-01-A.gpscene")));

        Assert.False((await harness.Call("undo_last_write")).IsError);
        Assert.Equal(a, harness.Link.Bank.Slots[0]);
        Assert.Equal(b, harness.Link.Bank.Slots[2]);
        Assert.True(harness.Link.Scenes.Banks.ContainsKey(0));
    }

    [Fact]
    public async Task MovePresetWarnsWhenItReplacesAndUndoRestoresBoth()
    {
        using var harness = new Harness();
        byte[] source = (byte[])harness.Link.Bank.Slots[0].Clone(), target = (byte[])harness.Link.Bank.Slots[1].Clone();

        var json = Json(await harness.Call("move_preset", new { source = "01-A", destination = "01-B" }));

        Assert.Equal(source, harness.Link.Bank.Slots[1]);
        Assert.Equal("EMPTY", new PresetDocument(harness.Link.Bank.Slots[0]).Name);
        string message = Assert.Single(harness.Approver.Requests).Message;
        Assert.Contains("se reemplaza «Preset 1»", message);
        Assert.True(File.Exists(Path.Combine(Journal(json), "antes-01-B.prst")));

        Assert.False((await harness.Call("undo_last_write")).IsError);
        Assert.True(PresetValidator.SameContent(new PresetDocument(source), new PresetDocument(harness.Link.Bank.Slots[0]), harness.Link.Catalog));
        Assert.True(PresetValidator.SameContent(new PresetDocument(target), new PresetDocument(harness.Link.Bank.Slots[1]), harness.Link.Catalog));
    }

    [Fact]
    public async Task BankOperationOnTheCustomCatalogWithoutScenesIsRefusedLikeTheApp()
    {
        using var harness = new Harness();
        harness.Link.Scenes = null;
        var result = await harness.Call("rename_preset", new { slot = 1, name = "Nuevo" });
        Assert.True(result.IsError);
        Assert.Contains("Scenes", result.Text);
        Assert.Empty(harness.Approver.Requests);
        Assert.False(harness.Link.Bank.Wrote);
    }

    [Fact]
    public async Task BankOperationCancelledOrSameSlotChangesNothing()
    {
        using var harness = new Harness(new FakeApprover(false));
        Assert.True((await harness.Call("swap_presets", new { first = 0, second = 0 })).IsError);
        var cancelled = await harness.Call("move_preset", new { source = 0, destination = 5 });
        Assert.True(cancelled.IsError);
        Assert.False(harness.Link.Bank.Wrote);
        Assert.True((await harness.Call("undo_last_write")).IsError);
    }

    // ---------- S14 resources ----------

    internal static string Wav(Harness harness, string name)
    {
        const int frames = 1024;
        byte[] data = new byte[frames * 3];
        for (int i = 0; i < frames; i++) data[i * 3 + 2] = (byte)(i % 64);
        var bytes = new List<byte>();
        void Text(string s) => bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(s));
        void U32(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); bytes.AddRange(b); }
        void U16(ushort v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, v); bytes.AddRange(b); }
        Text("RIFF"); U32((uint)(36 + data.Length)); Text("WAVE");
        Text("fmt "); U32(16); U16(1); U16(1); U32(44100); U32(44100 * 3); U16(3); U16(24);
        Text("data"); U32((uint)data.Length); bytes.AddRange(data);
        return harness.File(name, [.. bytes]);
    }

    internal static string Clo(Harness harness, string name)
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
        return harness.File(name, bytes);
    }

    [Fact]
    public async Task UploadIrIntoAFreeSlotIsGuardedVerifiedAndUndoDeletesIt()
    {
        using var harness = new Harness();
        string wav = Wav(harness, "V30 cab.wav");
        var json = Json(await harness.Call("upload_ir", new { slot = 3, wavPath = wav, name = "V30 Agente" }));

        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.Equal("V30 Agente", harness.Link.Resources.Ir[2].Name);
        Assert.Equal(0, harness.Link.Resources.Ir[2].State);
        string message = Assert.Single(harness.Approver.Requests).Message;
        Assert.Contains("USER IR 03: vacía -> «V30 Agente»", message);
        Assert.DoesNotContain("sobrescribe", message);
        Assert.True(File.Exists(Path.Combine(Journal(json), "inventario-antes.json")));
        Assert.True(File.Exists(Path.Combine(Journal(json), "inventario-despues.json")));

        Assert.False((await harness.Call("undo_last_write")).IsError);
        Assert.Equal(1, harness.Link.Resources.Ir[2].State);
    }

    [Fact]
    public async Task UploadIrIntoAnOccupiedSlotSaysItOverwritesAndCannotBeUndone()
    {
        using var harness = new Harness();
        string wav = Wav(harness, "cab.wav");
        var json = Json(await harness.Call("upload_ir", new { slot = 1, wavPath = wav }));

        string message = Assert.Single(harness.Approver.Requests).Message;
        Assert.Contains("sobrescribe «Mesa 1»", message);
        Assert.Contains("no se puede deshacer", json["undo"]!.GetValue<string>());
        var undo = await harness.Call("undo_last_write");
        Assert.True(undo.IsError);
        Assert.Equal("cab", harness.Link.Resources.Ir[0].Name);
    }

    [Fact]
    public async Task UploadIrRefusesBadFilesWithoutAsking()
    {
        using var harness = new Harness();
        var missing = await harness.Call("upload_ir", new { slot = 3, wavPath = Path.Combine(harness.Folder, "nada.wav") });
        Assert.True(missing.IsError);
        var notWav = await harness.Call("upload_ir", new { slot = 3, wavPath = harness.File("x.wav", [1, 2, 3]) });
        Assert.True(notWav.IsError);
        var slot = await harness.Call("upload_ir", new { slot = 21, wavPath = Wav(harness, "a.wav") });
        Assert.True(slot.IsError);
        Assert.Empty(harness.Approver.Requests);
        Assert.Empty(harness.Link.Resources.Sent);
    }

    [Fact]
    public async Task UploadIrCatalogThatDoesNotConfirmIsAMismatch()
    {
        using var harness = new Harness();
        harness.Link.Resources.Ignore = true;
        var result = await harness.Call("upload_ir", new { slot = 4, wavPath = Wav(harness, "b.wav"), name = "B" });
        Assert.True(result.IsError);
        Assert.Contains("no confirma", result.Text);
    }

    [Fact]
    public async Task UploadSnapToneIsGuardedAndCatalogVerified()
    {
        using var harness = new Harness();
        string clo = Clo(harness, "tone.clo");
        var json = Json(await harness.Call("upload_snaptone", new { slot = 2, cloPath = clo, name = "Plexi" }));

        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.Equal("Plexi", harness.Link.Resources.SnapTone[1].Name);
        Assert.Contains("SnapTone AMP 2: vacía -> «Plexi»", Assert.Single(harness.Approver.Requests).Message);
        Assert.True(File.Exists(Path.Combine(Journal(json), "inventario-antes.json")));

        var occupied = await harness.Call("upload_snaptone", new { slot = 1, cloPath = clo, name = "Otro" });
        Assert.False(occupied.IsError, occupied.Text);
        Assert.Contains("sobrescribe «Fender»", harness.Approver.Requests[1].Message);
        Assert.True((await harness.Call("undo_last_write")).IsError);
    }

    [Fact]
    public async Task UploadSnapToneRefusesInvalidClo()
    {
        using var harness = new Harness();
        var result = await harness.Call("upload_snaptone", new { slot = 2, cloPath = harness.File("bad.clo", new byte[100]), name = "x" });
        Assert.True(result.IsError);
        Assert.Contains("CLO", result.Text);
        Assert.Empty(harness.Approver.Requests);
        Assert.DoesNotContain(harness.Link.Resources.Calls, c => c.StartsWith("load", StringComparison.Ordinal));
    }

    // ---------- S15 footswitch and settings ----------

    [Fact]
    public async Task ReadFootswitchListsTemplatesModeAndAssignments()
    {
        using var harness = new Harness();
        var json = Json(await harness.Call("read_footswitch"));
        Assert.Equal("Preset", json["activeTemplate"]!.GetValue<string>());
        Assert.Equal("Wait", json["mode"]!.GetValue<string>());
        var user = json["templates"]!.AsArray().Single(t => t!["template"]!.GetValue<string>() == "User")!;
        var fs1 = user["assignments"]!.AsArray().First()!;
        Assert.Equal("FS1", fs1["footswitch"]!.GetValue<string>());
        Assert.Equal("TAP", fs1["press"]!.GetValue<string>());
        Assert.Equal("CTRL 1", fs1["action"]!.GetValue<string>());
        Assert.Equal(20, user["assignments"]!.AsArray().Count);
    }

    [Fact]
    public async Task SetFootswitchIsGuardedAndUndoRestoresThePreviousAssignments()
    {
        using var harness = new Harness();
        var json = Json(await harness.Call("set_footswitch", new
        {
            changes = new object[]
            {
                new { template = "User", footswitch = "FS1", press = "TAP", action = "Tuner" },
                new { template = "User", footswitch = 8, press = "HOLD", action = "Looper" },
                new { mode = "Initial" },
            },
        }));

        var settings = new DeviceSettings(harness.Link.Settings.Records);
        Assert.Equal(7, settings.Footswitch(2, 0));
        Assert.Equal(5, settings.Footswitch(2, 15));
        Assert.Equal(1, settings.Global(35));
        Assert.Equal(1, settings.Footswitch(0, 0));
        string message = Assert.Single(harness.Approver.Requests).Message;
        Assert.Contains("User FS1 TAP: CTRL 1 -> Tuner", message);
        Assert.Contains("FS Mode: Wait -> Initial", message);
        Assert.True(File.Exists(Path.Combine(Journal(json), "ajustes-antes.json")));

        Assert.False((await harness.Call("undo_last_write")).IsError);
        settings = new DeviceSettings(harness.Link.Settings.Records);
        Assert.Equal(1, settings.Footswitch(2, 0));
        Assert.Equal(0, settings.Footswitch(2, 15));
        Assert.Equal(0, settings.Global(35));
    }

    // odd/tasks/studio-global-eq-graph.md L3: every word of the global EQ record, named or not, for the per-band on/off probe.
    [Fact]
    public async Task ReadSettingsListsEveryGlobalEqWord()
    {
        using var harness = new Harness();
        var words = Json(await harness.Call("read_settings"))["eqWords"]!.AsArray();
        Assert.Equal(Enumerable.Range(0, 31), words.Select(w => w!["word"]!.GetValue<int>()));
        var eq = new DeviceSettings(harness.Link.Settings.Records);
        Assert.Equal(eq.Eq(11).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), words[11]!["value"]!.GetValue<string>());
    }

    [Fact]
    public async Task ReadAndSetSettingsAreGuarded()
    {
        using var harness = new Harness();
        var read = Json(await harness.Call("read_settings"));
        Assert.Contains(read["globals"]!.AsArray(), g => g!["name"]!.GetValue<string>() == "Input Mode" && g["value"]!.GetValue<string>() == "A.GT");

        var json = Json(await harness.Call("set_setting", new { setting = "Input Mode", value = "Line" }));
        Assert.Equal(2, new DeviceSettings(harness.Link.Settings.Records).Global(2));
        Assert.Contains("Input Mode: A.GT -> Line", Assert.Single(harness.Approver.Requests).Message);
        Assert.True(json["verified"]!.GetValue<bool>());

        Assert.False((await harness.Call("undo_last_write")).IsError);
        Assert.Equal(0, new DeviceSettings(harness.Link.Settings.Records).Global(2));
    }

    [Fact]
    public async Task SetSettingRefusesInvalidValuesAndCancelChangesNothing()
    {
        using var harness = new Harness();
        var range = await harness.Call("set_setting", new { setting = "Input Level (dB)", value = 30 });
        Assert.True(range.IsError);
        Assert.Contains("-20 … 20", range.Text);
        var unknown = await harness.Call("set_setting", new { setting = "Firmware", value = 1 });
        Assert.True(unknown.IsError);
        Assert.Empty(harness.Approver.Requests);

        harness.Approver.Answer = false;
        Assert.True((await harness.Call("set_setting", new { setting = "Input Level (dB)", value = 5 })).IsError);
        Assert.Empty(harness.Link.Settings.Applied);
    }

    [Fact]
    public async Task SettingChangedWhileAskingIsNotWritten()
    {
        using var harness = new Harness();
        harness.Approver.During = async _ => await harness.Link.Settings.ApplyAsync(DeviceSettings.SetGlobal(2, 1));
        var result = await harness.Call("set_setting", new { setting = "Input Mode", value = "Line" });
        Assert.True(result.IsError);
        Assert.Contains("cambió", result.Text);
        Assert.Equal(1, new DeviceSettings(harness.Link.Settings.Records).Global(2));
    }

    [Fact]
    public async Task NewToolsAreListedAndFirmwareOrMidiStillAreNot()
    {
        string[] names = [.. GatewayTools.Definitions.Select(d => d.Name)];
        foreach (string tool in new[] { "read_drums", "build_drum_pattern", "audition_drums", "drums_revert", "save_drum_pattern", "rename_preset", "swap_presets", "move_preset",
                     "upload_ir", "upload_snaptone", "read_footswitch", "set_footswitch", "read_settings", "set_setting" })
            Assert.Contains(tool, names);
        Assert.DoesNotContain(names, n => n.Contains("firmware") || n.Contains("midi") || n.Contains("fxlab") || n.Contains("fx_lab"));
        await Task.CompletedTask;
    }
}
