using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// S8-S11 (odd/tasks/agent-gateway.md): edit_preset, reorder_chain, read_scenes / write_scene and the Scene bank kept
/// around every write, live_set / live_revert. Default preset (bundled cleared preset): DLY = slot 8 "BBD Delay S", Mix
/// (word 0) = 20 in 0…100, Trail (word 7) a two-option switch; chain 0…10.
/// </summary>
public class EditToolsTests
{
    const int Dly = 8, Mix = 0, Trail = 7;
    static Effect Effect(byte[] bytes, int module) => new PresetDocument(bytes).GetEffect(module);
    static object Change(object module, string parameter, object value) => new { module, parameter, value };
    static ushort[] OwnsDlyMix() { var owned = new ushort[11]; owned[Dly] = 1 << Mix; return owned; }

    /// <summary>A Custom pedal with the CHAIN capability (Dual Chain allowed).</summary>
    static void WithChain(Harness harness) => harness.Link.Detected =
        DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission | FirmwareFlags.Chain, 1024, true, true, 7, [1, 2, 3, 4]);

    // ---------- S8 edit_preset ----------

    [Fact]
    public async Task EditPresetChangesParametersAndSwitchesFromThePedalPresetAfterApproval()
    {
        using var harness = new Harness();
        var pedal = new PresetDocument(harness.Link.Bank.Slots[2]);
        var dly = pedal.GetEffect(Dly);
        dly.Parameters[Mix] = 25;
        pedal.SetEffect(Dly, false, dly.Parameters);
        harness.Link.Bank.Slots[2] = pedal.ToBytes();

        var result = await harness.Call("edit_preset", new { slot = "01-C", changes = new object[] { Change("DLY", "Mix", 30), new { module = "dly", enabled = true } } });

        Assert.False(result.IsError, result.Text);
        var stored = Effect(harness.Link.Bank.Slots[2], Dly);
        Assert.Equal(30f, stored.Parameters[Mix]);
        Assert.True(stored.Enabled);
        Assert.Equal(dly.Parameters.Skip(1), stored.Parameters.Skip(1));
        Assert.Equal("Preset 2", new PresetDocument(harness.Link.Bank.Slots[2]).Name);
        string message = Assert.Single(harness.Approver.Requests).Message;
        Assert.Contains("DLY Mix 25 -> 30", message);
        Assert.Contains("DLY apagado -> encendido", message);
        var json = JsonNode.Parse(result.Text)!;
        Assert.True(json["verified"]!.GetValue<bool>());
        string folder = json["journal"]!.GetValue<string>();
        Assert.Equal(harness.Link.Bank.Slots[2], File.ReadAllBytes(Path.Combine(folder, WriteJournal.NewFile)));
        Assert.Equal(pedal.ToBytes(), File.ReadAllBytes(Path.Combine(folder, WriteJournal.BeforeFile)));
        Assert.Equal("edit_preset", WriteJournal.Read(folder).Tool);
    }

    [Theory]
    [InlineData("DLY", "Mix", 150, "0 … 100")]
    [InlineData("DLY", "Nope", 1, "Time")]
    [InlineData("XYZ", "Mix", 1, "DLY")]
    [InlineData("DLY", "Trail", 0.5, "Trail")]
    public async Task EditPresetRefusesInvalidChangesWithoutAskingOrWriting(string module, string parameter, double value, string hint)
    {
        using var harness = new Harness();
        byte[] before = (byte[])harness.Link.Bank.Slots[2].Clone();

        var result = await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change(module, parameter, value) } });

        Assert.True(result.IsError);
        Assert.Contains(hint, result.Text);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Empty(harness.Approver.Requests);
        Assert.Equal(before, harness.Link.Bank.Slots[2]);
    }

    [Fact]
    public async Task EditPresetAcceptsModuleIndexAndSwitchMenuValues()
    {
        using var harness = new Harness();
        var menus = Presets.Mx42().Find(Dly, Effect(harness.Link.Bank.Slots[2], Dly).Code)!.Parameters.Single(p => p.Slot == Trail).Menus;
        var on = menus.Single(m => m.Value != 0);

        var result = await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change(Dly, "trail", on.Name) } });

        Assert.False(result.IsError, result.Text);
        Assert.Equal(on.Value, Effect(harness.Link.Bank.Slots[2], Dly).Parameters[Trail]);
    }

    [Fact]
    public async Task EditPresetThatChangesNothingIsRefused()
    {
        using var harness = new Harness();
        var result = await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change("DLY", "Mix", 20) } });
        Assert.True(result.IsError);
        Assert.Contains("no cambian nada", result.Text);
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Empty(harness.Approver.Requests);
    }

    [Fact]
    public async Task EditPresetCancelledWritesNothingAndUndoRestoresAnAppliedEdit()
    {
        using var harness = new Harness();
        byte[] original = (byte[])harness.Link.Bank.Slots[2].Clone();
        harness.Approver.Answer = false;
        var cancelled = await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change("DLY", "Mix", 30) } });
        Assert.True(cancelled.IsError);
        Assert.False(harness.Link.Bank.Wrote);

        harness.Approver.Answer = true;
        Assert.False((await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change("DLY", "Mix", 30) } })).IsError);
        var undo = await harness.Call("undo_last_write");
        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(original, harness.Link.Bank.Slots[2]);
    }

    [Fact]
    public async Task EditPresetNeedsChanges()
    {
        using var harness = new Harness();
        var result = await harness.Call("edit_preset", new { slot = 2, changes = Array.Empty<object>() });
        Assert.True(result.IsError);
        Assert.Contains("changes", result.Text);
        Assert.Equal(0, harness.Link.Opened);
    }

    // ---------- S9 reorder_chain ----------

    [Fact]
    public async Task ReorderChainMovesBlocksAfterApproval()
    {
        using var harness = new Harness();
        string[] order = ["DLY", "PRE", "WAH", "DST", "AMP", "NR", "CAB", "EQ", "MOD", "RVB", "VOL"];

        var result = await harness.Call("reorder_chain", new { slot = 2, order });

        Assert.False(result.IsError, result.Text);
        Assert.Equal(new byte[] { 8, 0, 1, 2, 3, 4, 5, 6, 7, 9, 10 }, new PresetDocument(harness.Link.Bank.Slots[2]).Chain);
        Assert.Contains("Cadena: PRE WAH DST AMP NR CAB EQ MOD DLY RVB VOL -> DLY PRE WAH DST AMP NR CAB EQ MOD RVB VOL", Assert.Single(harness.Approver.Requests).Message);
    }

    [Theory]
    [InlineData(new[] { "PRE", "WAH" }, "11")]
    [InlineData(new[] { "PRE", "PRE", "DST", "AMP", "NR", "CAB", "EQ", "MOD", "DLY", "RVB", "VOL" }, "una vez")]
    public async Task ReorderChainRefusesAnIncompleteOrder(string[] order, string hint)
    {
        using var harness = new Harness();
        var result = await harness.Call("reorder_chain", new { slot = 2, order });
        Assert.True(result.IsError);
        Assert.Contains(hint, result.Text);
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Empty(harness.Approver.Requests);
    }

    static object Branches => new { pre = new[] { "PRE", "WAH" }, a = new[] { "DST", "AMP", "CAB" }, b = new[] { "MOD", "DLY" }, post = new[] { "NR", "EQ", "RVB", "VOL" } };

    [Fact]
    public async Task DualChainNeedsCustomWithTheChainCapability()
    {
        using var harness = new Harness(); // Custom without CHAIN
        var result = await harness.Call("reorder_chain", new { slot = 2, dual = Branches });
        Assert.True(result.IsError);
        Assert.Contains("Dual Chain", result.Text);
        Assert.False(harness.Link.Bank.Wrote);
    }

    [Fact]
    public async Task DualChainSetsPreABPostBranches()
    {
        using var harness = new Harness();
        WithChain(harness);

        var result = await harness.Call("reorder_chain", new { slot = 2, dual = Branches });

        Assert.False(result.IsError, result.Text);
        var stored = new PresetDocument(harness.Link.Bank.Slots[2]);
        Assert.True(ChainEdits.Dual(stored));
        var groups = ChainEdits.Groups(stored, mx42: true);
        Assert.Equal(new byte[] { 0, 1 }, groups[0]);
        Assert.Equal(new byte[] { 2, 3, 5 }, groups[1]);
        Assert.Equal(new byte[] { 7, 8 }, groups[2]);
        Assert.Equal(new byte[] { 4, 6, 9, 10 }, groups[3]);
        Assert.Contains("Dual Chain: Pre PRE WAH · A DST AMP CAB · B MOD DLY · Post NR EQ RVB VOL", Assert.Single(harness.Approver.Requests).Message);

        var serial = await harness.Call("reorder_chain", new { slot = 2, dual = false });
        Assert.False(serial.IsError, serial.Text);
        Assert.False(ChainEdits.Dual(new PresetDocument(harness.Link.Bank.Slots[2])));
    }

    // ---------- S10 scenes ----------

    [Fact]
    public async Task ReadScenesDescribesTheBankAndSavesItAsGpscene()
    {
        using var harness = new Harness();
        var bank = harness.Link.Scenes!.Bank(2, 4, OwnsDlyMix());

        var result = await harness.Call("read_scenes", new { slot = 2 });

        Assert.False(result.IsError, result.Text);
        var json = JsonNode.Parse(result.Text)!;
        Assert.Equal(4, json["scenes"]!.GetValue<int>());
        Assert.Equal("BASE", json["active"]!.GetValue<string>());
        Assert.Equal("DLY", json["owned"]![0]!["module"]!.GetValue<string>());
        Assert.Equal("Mix", json["owned"]![0]!["parameters"]![0]!.GetValue<string>());
        var states = json["states"]!.AsArray();
        Assert.Equal(["BASE", "A", "B", "C", "D"], states.Select(s => s!["scene"]!.GetValue<string>()));
        Assert.Equal(20, states[1]!["blocks"]!.AsArray().Single(b => b!["module"]!.GetValue<string>() == "DLY")!["values"]!["Mix"]!.GetValue<double>());
        string file = json["file"]!.GetValue<string>();
        Assert.EndsWith(".gpscene", file);
        Assert.StartsWith(Path.Combine(harness.Paths.AgentBackups, "escenas"), file);
        Assert.Equal(bank.File, File.ReadAllBytes(file));
        Assert.False(harness.Link.Bank.Wrote);
    }

    [Fact]
    public async Task ReadScenesNeedsTheSceneService()
    {
        using var harness = new Harness();
        harness.Link.Scenes = null;
        var result = await harness.Call("read_scenes", new { slot = 2 });
        Assert.True(result.IsError);
        Assert.Contains("escenas", result.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EditPresetKeepsTheScenesWhenTheBlocksStayTheSame()
    {
        using var harness = new Harness();
        var scenes = harness.Link.Scenes!;
        var bank = scenes.Bank(2, 4, OwnsDlyMix());

        var result = await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change("DLY", "Mix", 30) } });

        Assert.False(result.IsError, result.Text);
        Assert.Contains("se conservan las 4 escenas", Assert.Single(harness.Approver.Requests).Message);
        var kept = scenes.Banks[2];
        Assert.True(kept.View.HasScenes);
        Assert.Equal(4, kept.View.Count);
        Assert.Equal(30f, Effect(kept.Stored, Dly).Parameters[Mix]);
        Assert.Equal(30f, Effect(harness.Link.Bank.Slots[2], Dly).Parameters[Mix]);
        Assert.Equal(["read 2", "read 2", "rebase", "write 2", "read 2"], scenes.Calls);
        string folder = JsonNode.Parse(result.Text)!["journal"]!.GetValue<string>();
        Assert.Equal(bank.File, File.ReadAllBytes(Path.Combine(folder, WriteJournal.BeforeScenesFile)));
        Assert.Equal(4, JsonNode.Parse(result.Text)!["scenes"]!.GetValue<int>());
    }

    [Fact]
    public async Task ReorderChainKeepsTheScenes()
    {
        using var harness = new Harness();
        harness.Link.Scenes!.Bank(2, 4, OwnsDlyMix());
        var result = await harness.Call("reorder_chain", new { slot = 2, order = new[] { "DLY", "PRE", "WAH", "DST", "AMP", "NR", "CAB", "EQ", "MOD", "RVB", "VOL" } });
        Assert.False(result.IsError, result.Text);
        Assert.True(harness.Link.Scenes.Banks[2].View.HasScenes);
    }

    [Fact]
    public async Task WritePresetWithOtherBlocksWarnsThatTheScenesWillBeCleared()
    {
        using var harness = new Harness();
        harness.Link.Scenes!.Bank(2, 4, OwnsDlyMix());
        var incoming = new PresetDocument(Presets.Named("Otros bloques"));
        var catalog = Presets.Mx42();
        uint other = catalog.ForModule(Dly).First(a => a.Code != incoming.GetEffect(Dly).Code && a.ParametersKnown && !a.IsNone && catalog.Find(Dly, a.Code) is not null).Code;
        byte[] bytes = incoming.ToBytes();
        var record = incoming.Records.Single(r => r.Type == 20 && r.Length >= 72 && bytes[r.Offset + 4] == Dly);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(record.Offset + 8), other);
        string path = harness.File("otros.prst", Presets.Resum(bytes));

        var result = await harness.Call("write_preset", new { slot = 2, prstPath = path });

        Assert.False(result.IsError, result.Text);
        Assert.Contains("las escenas se borrarán", Assert.Single(harness.Approver.Requests).Message);
        Assert.False(harness.Link.Scenes.Banks.ContainsKey(2));
        Assert.DoesNotContain("rebase", harness.Link.Scenes.Calls);
    }

    [Fact]
    public async Task AFailedSceneRestoreIsJournaledAndUndoRestoresPresetAndScenes()
    {
        using var harness = new Harness();
        var scenes = harness.Link.Scenes!;
        var bank = scenes.Bank(2, 4, OwnsDlyMix());
        byte[] original = (byte[])harness.Link.Bank.Slots[2].Clone();
        scenes.FailWrite = new IOException("Scene restore readback differs");

        var result = await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change("DLY", "Mix", 30) } });

        Assert.True(result.IsError);
        Assert.Contains("escenas", result.Text);
        Assert.Contains("undo_last_write", result.Text);
        string folder = Directory.GetDirectories(harness.Paths.Journal).Single();
        Assert.Equal(WriteJournal.ScenesLost, WriteJournal.Read(folder).Status);

        scenes.FailWrite = null;
        var undo = await harness.Call("undo_last_write");
        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(original, harness.Link.Bank.Slots[2]);
        Assert.True(scenes.Banks[2].View.HasScenes);
        Assert.Equal(bank.View.Count, scenes.Banks[2].View.Count);
    }

    [Fact]
    public async Task WriteSceneEditsOneSceneWithTheGuardedFlow()
    {
        using var harness = new Harness();
        var scenes = harness.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());

        var result = await harness.Call("write_scene", new { slot = 2, scene = "B", changes = new object[] { Change("DLY", "Mix", 70), new { module = "DLY", enabled = true } } });

        Assert.False(result.IsError, result.Text);
        var view = scenes.Banks[2].View;
        Assert.Equal(70f, view.Scenes[1][Dly].Values[Mix]);
        Assert.True(view.Scenes[1][Dly].Enabled);
        Assert.Equal(20f, view.Scenes[0][Dly].Values[Mix]);
        string message = Assert.Single(harness.Approver.Requests).Message;
        Assert.Contains("Escena B: DLY Mix 20 -> 70", message);
        Assert.Contains("Escena B: DLY apagado -> encendido", message);
        Assert.Equal("write_scene", WriteJournal.Read(JsonNode.Parse(result.Text)!["journal"]!.GetValue<string>()).Tool);
        Assert.False(harness.Link.Bank.Wrote); // the import writes the preset and its bank together
    }

    [Theory]
    [InlineData("E", "Mix", "A … D")]
    [InlineData("A", "Feedback", "Mix")]
    public async Task WriteSceneRefusesScenesAndParametersTheBankDoesNotHave(string scene, string parameter, string hint)
    {
        using var harness = new Harness();
        harness.Link.Scenes!.Bank(2, 4, OwnsDlyMix());
        var result = await harness.Call("write_scene", new { slot = 2, scene, changes = new[] { Change("DLY", parameter, 30) } });
        Assert.True(result.IsError);
        Assert.Contains(hint, result.Text);
        Assert.Empty(harness.Approver.Requests);
        Assert.DoesNotContain(harness.Link.Scenes.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WriteSceneNeedsAPresetWithScenes()
    {
        using var harness = new Harness();
        var result = await harness.Call("write_scene", new { slot = 2, scene = "A", changes = new[] { Change("DLY", "Mix", 30) } });
        Assert.True(result.IsError);
        Assert.Contains("no tiene escenas", result.Text);
    }

    // ---------- S11 live_set / live_revert ----------

    [Fact]
    public async Task LiveSetAppliesWithoutApprovalOrSavingAndLiveRevertRestoresTheReadState()
    {
        using var harness = new Harness();
        byte[] read = harness.Link.Live.Current;

        var first = await harness.Call("live_set", new { changes = new[] { Change("DLY", "Mix", 30) } });
        var second = await harness.Call("live_set", new { changes = new[] { Change("DLY", "Mix", 40) } });

        Assert.False(first.IsError, first.Text);
        Assert.False(second.IsError, second.Text);
        Assert.Empty(harness.Approver.Requests);
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Equal(40f, Effect(harness.Link.Live.Current, Dly).Parameters[Mix]);
        Assert.Contains("DLY Mix 30 -> 40", second.Text);

        var revert = await harness.Call("live_revert");
        Assert.False(revert.IsError, revert.Text);
        Assert.Equal(read, harness.Link.Live.Applied[^1]);
        Assert.Equal(20f, Effect(harness.Link.Live.Current, Dly).Parameters[Mix]);
        Assert.False(harness.Link.Bank.Wrote);

        var again = await harness.Call("live_revert");
        Assert.True(again.IsError);
        Assert.Contains("No hay cambios en vivo", again.Text);
    }

    [Fact]
    public async Task LiveSetRefusesInvalidChangesWithoutSending()
    {
        using var harness = new Harness();
        var result = await harness.Call("live_set", new { changes = new[] { Change("DLY", "Mix", -5) } });
        Assert.True(result.IsError);
        Assert.Contains("0 … 100", result.Text);
        Assert.Empty(harness.Link.Live.Applied);
    }

    [Fact]
    public async Task LiveRevertAfterThePresetChangedSendsNothing()
    {
        using var harness = new Harness();
        Assert.False((await harness.Call("live_set", new { changes = new[] { Change("DLY", "Mix", 30) } })).IsError);
        harness.Link.ActiveSlot = 0;
        harness.Link.Live.Reset();

        var revert = await harness.Call("live_revert");

        Assert.True(revert.IsError);
        Assert.Contains("01-A", revert.Text);
        Assert.Single(harness.Link.Live.Applied);
    }
}
