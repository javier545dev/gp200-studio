using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// Defects D1-D10 of the independent T2 verification (odd/tasks/agent-gateway-t2-verify.md), through the public tool
/// interface. Default preset as in EditToolsTests: DLY = block 8, Mix = word 0 = 20, serial chain 0…10.
/// </summary>
public class T2DefectsTests
{
    const int Dly = 8, Mix = 0;
    static object Change(object module, string parameter, object value) => new { module, parameter, value };
    static ushort[] OwnsDlyMix() { var owned = new ushort[11]; owned[Dly] = 1 << Mix; return owned; }
    static Effect Effect(byte[] bytes, int module) => new PresetDocument(bytes).GetEffect(module);
    static readonly byte[][] Groups = [[0, 1], [2, 3, 5], [7, 8], [4, 6, 9, 10]];
    static readonly string[] Reordered = ["DLY", "PRE", "WAH", "DST", "AMP", "NR", "CAB", "EQ", "MOD", "RVB", "VOL"];

    static void WithChain(Harness harness) => harness.Link.Detected =
        DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission | FirmwareFlags.Chain, 1024, true, true, 7, [1, 2, 3, 4]);

    /// <summary>A serial preset with its FX loop inside the chain (Send 3, Return 6).</summary>
    static byte[] SerialWithLoop(byte[] preset)
    {
        var document = new PresetDocument(preset);
        document.SetLoopNode(false, 3);
        document.SetLoopNode(true, 6);
        return document.ToBytes();
    }

    static byte[] Dual(byte[] preset) => ChainEdits.WithDual(new PresetDocument(preset), Groups).ToBytes();

    // ---------- D1 reorder_chain(dual:false) ----------

    [Fact]
    public async Task D1DualFalseOnASerialPresetWithoutOrderIsRefused()
    {
        using var harness = new Harness();
        WithChain(harness);
        harness.Link.Bank.Slots[2] = SerialWithLoop(harness.Link.Bank.Slots[2]);

        var result = await harness.Call("reorder_chain", new { slot = 2, dual = false });

        Assert.True(result.IsError);
        Assert.Contains("ya está desactivada", result.Text);
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Empty(harness.Approver.Requests);
    }

    [Fact]
    public async Task D1DualFalseWithOrderOnASerialPresetKeepsTheRouting()
    {
        using var harness = new Harness(); // no Chain capability: a pure reorder needs none
        byte[] serial = SerialWithLoop(harness.Link.Bank.Slots[2]);
        harness.Link.Bank.Slots[2] = serial;

        var result = await harness.Call("reorder_chain", new { slot = 2, order = Reordered, dual = false });

        Assert.False(result.IsError, result.Text);
        var stored = new PresetDocument(harness.Link.Bank.Slots[2]);
        Assert.Equal(new PresetDocument(serial).RoutingRaw, stored.RoutingRaw);
        Assert.Equal(new PresetDocument(serial).FxLoopMode, stored.FxLoopMode);
        Assert.Equal((byte)Dly, stored.Chain[0]);
        string message = Assert.Single(harness.Approver.Requests).Message;
        Assert.Contains("Cadena:", message);
        Assert.DoesNotContain("Send/Return", message);
        Assert.DoesNotContain("Dual Chain", message);
    }

    [Fact]
    public async Task D1TurningDualChainOffNeedsTheChainCapability()
    {
        using var harness = new Harness(); // Custom without CHAIN
        harness.Link.Bank.Slots[2] = Dual(harness.Link.Bank.Slots[2]);

        var result = await harness.Call("reorder_chain", new { slot = 2, dual = false });

        Assert.True(result.IsError);
        Assert.Contains("Dual Chain necesita", result.Text);
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Empty(harness.Approver.Requests);
    }

    [Fact]
    public async Task D1TurningDualChainOffListsTheRoutingChange()
    {
        using var harness = new Harness();
        WithChain(harness);
        harness.Link.Bank.Slots[2] = Dual(harness.Link.Bank.Slots[2]);

        var result = await harness.Call("reorder_chain", new { slot = 2, dual = false });

        Assert.False(result.IsError, result.Text);
        string message = Assert.Single(harness.Approver.Requests).Message;
        Assert.Contains("Dual Chain: activada -> desactivada", message);
        Assert.Contains("Send/Return 2/7 -> 11/11", message);
        Assert.Contains("Send/Return 2/7 -> 11/11", result.Text);
    }

    [Fact]
    public async Task D1TurningDualChainOnListsTheRoutingChange()
    {
        using var harness = new Harness();
        WithChain(harness);
        var result = await harness.Call("reorder_chain", new { slot = 2, dual = new { pre = new[] { "PRE", "WAH" }, a = new[] { "DST", "AMP", "CAB" }, b = new[] { "MOD", "DLY" }, post = new[] { "NR", "EQ", "RVB", "VOL" } } });
        Assert.False(result.IsError, result.Text);
        Assert.Contains("-> 2/7", Assert.Single(harness.Approver.Requests).Message);
    }

    // ---------- D4 the upstream Scenes policy (MX42 catalog) ----------

    [Fact]
    public async Task D4DualChainNeedsTheMx42CatalogEvenWithTheChainCapability()
    {
        using var harness = new Harness();
        WithChain(harness);
        harness.Link.Catalog = Presets.Stock();
        harness.Link.Bank.Slots[2] = Dual(harness.Link.Bank.Slots[2]);

        var on = await harness.Call("reorder_chain", new { slot = 2, dual = new { pre = new[] { "PRE", "WAH" }, a = new[] { "DST", "AMP", "CAB" }, b = new[] { "MOD", "DLY" }, post = new[] { "NR", "EQ", "RVB", "VOL" } } });
        var off = await harness.Call("reorder_chain", new { slot = 2, dual = false });

        // Custom firmware with the Stock catalog is refused before planning (RequireMatchingFirmware), and the routing
        // gate repeats upstream's Mx42Policy.RequireScenes condition (catalog MX42) for any routing rewrite.
        Assert.True(on.IsError);
        Assert.True(off.IsError);
        Assert.Contains("Custom", off.Text);
        Assert.False(harness.Link.Bank.Wrote);
    }

    // ---------- D2 partial Scene service ----------

    [Fact]
    public async Task D2APartialSceneServiceWarnsInTheDialogThatScenesCannotBeKept()
    {
        using var harness = new Harness();
        harness.Link.Scenes = null; // SceneSnapshot detected, restore/admission missing

        var result = await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change("DLY", "Mix", 30) } });

        Assert.False(result.IsError, result.Text);
        Assert.Contains("no se pueden conservar las escenas", Assert.Single(harness.Approver.Requests).Message);
        Assert.True(JsonNode.Parse(result.Text)!["scenesUnknown"]!.GetValue<bool>());
    }

    [Fact]
    public async Task D2StockFirmwareHasNoSceneWarning()
    {
        using var harness = new Harness();
        harness.Link.Scenes = null;
        harness.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.PresetAdmission, 1024, false, false, 7, [1, 2, 3, 4]);

        var result = await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change("DLY", "Mix", 30) } });

        Assert.False(result.IsError, result.Text);
        Assert.DoesNotContain("escenas", Assert.Single(harness.Approver.Requests).Message);
    }

    // ---------- D3 write_scene and the stored preset ----------

    [Fact]
    public async Task D3WriteSceneListsTheStoredPresetChangesItWouldMake()
    {
        using var harness = new Harness();
        harness.Link.Scenes!.Bank(2, 4, OwnsDlyMix()); // BASE carries Mix 20
        var slot = new PresetDocument(harness.Link.Bank.Slots[2]);
        var dly = slot.GetEffect(Dly);
        dly.Parameters[Mix] = 25;
        slot.SetEffect(Dly, dly.Enabled, dly.Parameters);
        harness.Link.Bank.Slots[2] = slot.ToBytes(); // the slot itself says 25

        var result = await harness.Call("write_scene", new { slot = 2, scene = "A", changes = new[] { Change("DLY", "Mix", 30) } });

        Assert.False(result.IsError, result.Text);
        string message = Assert.Single(harness.Approver.Requests).Message;
        Assert.Contains("Escena A: DLY Mix 20 -> 30", message);
        Assert.Contains("Preset guardado: DLY Mix 25 -> 20", message);
    }

    [Fact]
    public async Task D3WriteSceneWithAnUnchangedPresetListsOnlyTheScene()
    {
        using var harness = new Harness();
        harness.Link.Scenes!.Bank(2, 4, OwnsDlyMix());
        var result = await harness.Call("write_scene", new { slot = 2, scene = "A", changes = new[] { Change("DLY", "Mix", 30) } });
        Assert.False(result.IsError, result.Text);
        Assert.DoesNotContain("Preset guardado", Assert.Single(harness.Approver.Requests).Message);
    }

    // ---------- D5 Scene reads switch presets ----------

    [Fact]
    public async Task D5AFailedSceneReadNamesThePresetThatWasActive()
    {
        using var harness = new Harness();
        harness.Link.Scenes!.FailRead = new IOException("timeout");

        var read = await harness.Call("read_scenes", new { slot = 2 });
        var edit = await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change("DLY", "Mix", 30) } });

        foreach (var result in new[] { read, edit })
        {
            Assert.True(result.IsError);
            Assert.Contains("timeout", result.Text);
            Assert.Contains("01-B", result.Text); // the active preset to check
            Assert.Contains("preset activo", result.Text);
        }
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Empty(harness.Approver.Requests);
    }

    [Fact]
    public async Task D5ReadScenesSaysItLoadsTheSlotAndComesBack()
    {
        Assert.Contains("vuelve al preset activo", GatewayTools.Definitions.Single(d => d.Name == "read_scenes").Description);
        await Task.CompletedTask;
    }

    // ---------- D6 undo after Scenes changed ----------

    [Fact]
    public async Task D6UndoWarnsWhenTheScenesChangedAfterTheAgentWrite()
    {
        using var harness = new Harness();
        var scenes = harness.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());
        Assert.False((await harness.Call("write_scene", new { slot = 2, scene = "B", changes = new[] { Change("DLY", "Mix", 70) } })).IsError);
        var edited = scenes.Banks[2].View;
        var human = edited.Scenes.Select(s => s.Select(b => new SceneBlockState(b.Enabled, (float[])b.Values.Clone())).ToArray()).ToArray();
        human[2][Dly].Values[Mix] = 90;
        scenes.Replace(2, edited with { Scenes = human });

        var undo = await harness.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Contains("las escenas del preset cambiaron", harness.Approver.Requests[^1].Message);
    }

    [Fact]
    public async Task D10UndoAfterWriteSceneRestoresTheBankWithoutWarning()
    {
        using var harness = new Harness();
        var scenes = harness.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());
        Assert.False((await harness.Call("write_scene", new { slot = 2, scene = "B", changes = new[] { Change("DLY", "Mix", 70) } })).IsError);
        Assert.Equal(70f, scenes.Banks[2].View.Scenes[1][Dly].Values[Mix]);

        var undo = await harness.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(20f, scenes.Banks[2].View.Scenes[1][Dly].Values[Mix]);
        Assert.Equal(4, scenes.Banks[2].View.Count);
        Assert.DoesNotContain("Atención", harness.Approver.Requests[^1].Message);
    }

    // ---------- D7 live readback ----------

    [Fact]
    public async Task D7LiveSetReportsAReadbackThatDiffers()
    {
        using var harness = new Harness();
        harness.Link.Live.Readback = sent =>
        {
            var document = new PresetDocument(sent);
            var dly = document.GetEffect(Dly);
            dly.Parameters[Mix] = 20; // the pedal kept the old value
            document.SetEffect(Dly, dly.Enabled, dly.Parameters);
            return document.ToBytes();
        };

        var result = await harness.Call("live_set", new { changes = new[] { Change("DLY", "Mix", 30) } });

        Assert.False(result.IsError, result.Text);
        var json = JsonNode.Parse(result.Text)!;
        Assert.False(json["verified"]!.GetValue<bool>());
        Assert.Contains("DLY Mix 30 -> 20", json["differences"]!.AsArray().Select(d => d!.GetValue<string>()));
    }

    [Fact]
    public async Task D7LiveRevertThatDoesNotVerifyKeepsTheBaselineForAnotherTry()
    {
        using var harness = new Harness();
        Assert.False((await harness.Call("live_set", new { changes = new[] { Change("DLY", "Mix", 30) } })).IsError);
        byte[] stuck = harness.Link.Live.Current;
        harness.Link.Live.Readback = _ => (byte[])stuck.Clone();

        var first = await harness.Call("live_revert");
        harness.Link.Live.Readback = null;
        var second = await harness.Call("live_revert");

        Assert.False(first.IsError, first.Text);
        Assert.False(JsonNode.Parse(first.Text)!["verified"]!.GetValue<bool>());
        Assert.False(second.IsError, second.Text);
        Assert.True(JsonNode.Parse(second.Text)!["verified"]!.GetValue<bool>());
        Assert.Equal(20f, Effect(harness.Link.Live.Current, Dly).Parameters[Mix]);
    }

    [Fact]
    public async Task D7LiveSetThatVerifiesSaysSo()
    {
        using var harness = new Harness();
        var result = await harness.Call("live_set", new { changes = new[] { Change("DLY", "Mix", 30) } });
        Assert.True(JsonNode.Parse(result.Text)!["verified"]!.GetValue<bool>());
    }

    // ---------- D8 Scene readback: ownership masks and active Scene ----------

    [Fact]
    public async Task D8ASceneReadbackWithOtherOwnershipIsAMismatch()
    {
        using var harness = new Harness();
        var scenes = harness.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());
        scenes.StoreDifferent = view => view with { Owned = new ushort[11] };

        var result = await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change("DLY", "Mix", 30) } });

        Assert.True(result.IsError);
        Assert.Contains("no coinciden", result.Text);
        Assert.Equal(WriteJournal.ScenesLost, WriteJournal.Read(Directory.GetDirectories(harness.Paths.Journal).Single()).Status);
    }

    [Fact]
    public async Task D10ASceneValueReadbackMismatchOnWriteSceneIsReported()
    {
        using var harness = new Harness();
        var scenes = harness.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());
        scenes.StoreDifferent = view =>
        {
            var copy = view.Scenes.Select(s => s.Select(b => new SceneBlockState(b.Enabled, (float[])b.Values.Clone())).ToArray()).ToArray();
            copy[0][Dly].Values[Mix] = 1;
            return view with { Scenes = copy };
        };

        var result = await harness.Call("write_scene", new { slot = 2, scene = "A", changes = new[] { Change("DLY", "Mix", 30) } });

        Assert.True(result.IsError);
        Assert.Contains("no coinciden", result.Text);
        Assert.Equal(WriteJournal.Mismatch, WriteJournal.Read(Directory.GetDirectories(harness.Paths.Journal).Single()).Status);
    }

    [Fact]
    public async Task D8AKeptBankSaysThePedalReturnsToBase()
    {
        using var harness = new Harness();
        var scenes = harness.Link.Scenes!;
        var bank = scenes.Bank(2, 4, OwnsDlyMix());
        scenes.Replace(2, bank.View with { Active = 2 });

        var result = await harness.Call("edit_preset", new { slot = 2, changes = new[] { Change("DLY", "Mix", 30) } });

        Assert.False(result.IsError, result.Text);
        Assert.Contains("vuelve a BASE (la escena activa era C)", Assert.Single(harness.Approver.Requests).Message);
        Assert.Equal("BASE", JsonNode.Parse(result.Text)!["activeScene"]!.GetValue<string>());
    }

    // ---------- D9 empty blocks ----------

    [Fact]
    public async Task D9EnablingAnEmptyBlockIsRefused()
    {
        using var harness = new Harness();
        var catalog = harness.Link.Catalog;
        var none = catalog.ForModule(Dly).First(a => a.IsNone);
        var document = new PresetDocument(harness.Link.Bank.Slots[2]);
        document.SetAlgorithm(Dly, none);
        var effect = document.GetEffect(Dly);
        document.SetEffect(Dly, false, effect.Parameters);
        harness.Link.Bank.Slots[2] = document.ToBytes();
        harness.Link.Bank.Slots[1] = document.ToBytes(); // the active preset for live_set

        var edit = await harness.Call("edit_preset", new { slot = 2, changes = new[] { new { module = Dly, enabled = true } } });
        var live = await harness.Call("live_set", new { changes = new[] { new { module = Dly, enabled = true } } });

        Assert.True(edit.IsError);
        Assert.Contains("vacío", edit.Text);
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Empty(harness.Approver.Requests);
        Assert.True(live.IsError);
        Assert.Empty(harness.Link.Live.Applied);
    }
}
