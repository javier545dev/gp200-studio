using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/gateway-create-scenes.md S2-S5: create_scenes builds the first Scene bank of a preset that has none (every
/// Scene A..H a copy of BASE) through the same guarded flow as write_scene. Default preset: DLY = block 8, Mix = word 0 = 20.
/// </summary>
public class CreateScenesTests
{
    const int Dly = 8, Mix = 0;
    const string Nothing = " No se escribió nada.";

    static ushort[] OwnsDlyMix() { var owned = new ushort[11]; owned[Dly] = 1 << Mix; return owned; }
    static object Change(object module, string parameter, object value) => new { module, parameter, value };

    /// <summary>A pedal whose slot 2 (01-C) has no Scenes but whose firmware reports the words Scenes own.</summary>
    static Harness Pedal()
    {
        var harness = new Harness();
        harness.Link.Scenes!.EmptyOwned = OwnsDlyMix();
        return harness;
    }

    static string Journal(ToolResult result) => JsonNode.Parse(result.Text)!["journal"]!.GetValue<string>();

    [Fact]
    public async Task CreateScenesBuildsTheBankWithTheGuardedFlow()
    {
        using var harness = Pedal();
        var scenes = harness.Link.Scenes!;
        byte[] original = (byte[])harness.Link.Bank.Slots[2].Clone();

        var result = await harness.Call("create_scenes", new { slot = 2 });

        Assert.False(result.IsError, result.Text);
        var request = Assert.Single(harness.Approver.Requests);
        Assert.Contains("01-C", request.Message);
        Assert.Contains("8 escenas", request.Message);
        string folder = Journal(result);
        var entry = WriteJournal.Read(folder);
        Assert.Equal("create_scenes", entry.Tool);
        Assert.Equal(WriteJournal.Applied, entry.Status);
        Assert.True(File.Exists(Path.Combine(folder, WriteJournal.NewScenesFile)));
        Assert.False(File.Exists(Path.Combine(folder, WriteJournal.BeforeScenesFile)));
        Assert.True(File.Exists(Path.Combine(folder, WriteJournal.AfterScenesFile)));
        // The bank goes in through the Scene import (preset and bank together); the preset itself is not rewritten.
        // The bank is reread once more before the write (S3: scenes captured on the pedal during the dialog).
        Assert.Equal(["read 2", "create 8", "read 2", "write 2", "read 2"], scenes.Calls);
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Equal(original, harness.Link.Bank.Slots[2]);
        var view = scenes.Banks[2].View;
        Assert.True(view.HasScenes);
        Assert.Equal(8, view.Count);
        Assert.Equal(255, view.Active);
        for (int scene = 0; scene < 8; scene++)
            for (int module = 0; module < 11; module++)
            {
                Assert.Equal(view.Base![module].Enabled, view.Scenes[scene][module].Enabled);
                Assert.Equal(view.Base[module].Values, view.Scenes[scene][module].Values);
            }
        var json = JsonNode.Parse(result.Text)!;
        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.Equal(8, json["scenes"]!.GetValue<int>());
    }

    [Fact]
    public async Task CreateScenesRejectedByThePersonWritesNothing()
    {
        using var harness = Pedal();
        harness.Approver.Answer = false;
        byte[] original = (byte[])harness.Link.Bank.Slots[2].Clone();

        var result = await harness.Call("create_scenes", new { slot = "01-C" });

        Assert.True(result.IsError);
        Assert.Contains("No se escribió nada.", result.Text);
        Assert.Single(harness.Approver.Requests);
        Assert.DoesNotContain(harness.Link.Scenes!.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Equal(original, harness.Link.Bank.Slots[2]);
        Assert.False(harness.Link.Scenes.Banks.ContainsKey(2));
        Assert.Equal(WriteJournal.Cancelled, WriteJournal.Read(Directory.GetDirectories(harness.Paths.Journal).Single()).Status);
    }

    [Fact]
    public async Task CreateScenesRefusesAPresetThatAlreadyHasScenesAndPointsToWriteScene()
    {
        using var harness = Pedal();
        var scenes = harness.Link.Scenes!;
        var bank = scenes.Bank(2, 4, OwnsDlyMix());
        byte[] original = (byte[])harness.Link.Bank.Slots[2].Clone();

        var result = await harness.Call("create_scenes", new { slot = 2 });

        Assert.True(result.IsError);
        Assert.Equal("El preset de 01-C ya tiene 4 escenas; para cambiarlas usa write_scene." + Nothing, result.Text);
        Assert.Empty(harness.Approver.Requests);
        Assert.DoesNotContain(scenes.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.Same(bank, scenes.Banks[2]);
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Equal(original, harness.Link.Bank.Slots[2]);
        Assert.False(Directory.Exists(harness.Paths.Journal)); // refused before anything was journaled
    }

    [Fact]
    public async Task CreateScenesRefusesWhenTheSceneServiceIsMissing()
    {
        using var harness = Pedal();
        harness.Link.Scenes = null;
        byte[] original = (byte[])harness.Link.Bank.Slots[2].Clone();

        var result = await harness.Call("create_scenes", new { slot = 2 });

        Assert.True(result.IsError);
        Assert.Equal("La pedalera no ofrece las escenas completas: hacen falta el firmware Custom con Scenes (snapshot, restore y admisión de presets) y el catálogo Custom." + Nothing, result.Text);
        Assert.Empty(harness.Approver.Requests);
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Equal(original, harness.Link.Bank.Slots[2]);
    }

    [Fact]
    public async Task CreateScenesRefusesFirmwareWithoutScenes()
    {
        using var harness = Pedal();
        harness.Link.Detected = DetectedFirmware.Custom(FirmwareFlags.PresetAdmission, 1024, false, true, 7, [1, 2, 3, 4]);

        var result = await harness.Call("create_scenes", new { slot = 2 });

        Assert.True(result.IsError);
        Assert.Equal("La pedalera no ofrece las escenas completas: hacen falta el firmware Custom con Scenes (snapshot, restore y admisión de presets) y el catálogo Custom." + Nothing, result.Text);
        Assert.Empty(harness.Approver.Requests);
        Assert.Empty(harness.Link.Scenes!.Calls);
        Assert.False(harness.Link.Bank.Wrote);
    }

    [Fact]
    public async Task CreateScenesRefusesWhenTheSceneMemoryEstimateExceedsTheLimit()
    {
        using var harness = Pedal();
        harness.Link.Scenes!.FirstBankBytes = 381;
        byte[] original = (byte[])harness.Link.Bank.Slots[2].Clone();

        var result = await harness.Call("create_scenes", new { slot = 2 });

        Assert.True(result.IsError);
        Assert.Equal("Las escenas no caben en la memoria de escenas de la pedalera: se estiman 381 bytes y el límite es 380." + Nothing, result.Text);
        Assert.Empty(harness.Approver.Requests);
        Assert.DoesNotContain(harness.Link.Scenes.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Equal(original, harness.Link.Bank.Slots[2]);
        Assert.False(harness.Link.Scenes.Banks.ContainsKey(2));
        Assert.False(Directory.Exists(harness.Paths.Journal)); // refused before anything was journaled
    }

    [Fact]
    public async Task CreateScenesAtExactlyTheLimitIsAllowed()
    {
        using var harness = Pedal();
        harness.Link.Scenes!.FirstBankBytes = 380;
        Assert.False((await harness.Call("create_scenes", new { slot = 2 })).IsError);
        Assert.True(harness.Link.Scenes.Banks[2].View.HasScenes);
    }

    [Fact]
    public async Task CreateScenesRejectsUnknownArgumentsAndMissingSlot()
    {
        using var harness = Pedal();
        var extra = await harness.Call("create_scenes", new { slot = 2, count = 4 });
        Assert.True(extra.IsError);
        Assert.StartsWith("Argumento desconocido «count» para create_scenes", extra.Text);
        var missing = await harness.Call("create_scenes", new { });
        Assert.True(missing.IsError);
        Assert.Empty(harness.Approver.Requests);
        Assert.False(harness.Link.Bank.Wrote);
    }

    [Fact]
    public async Task UndoAfterCreateScenesReturnsThePresetToNoScenesAndVerifiesIt()
    {
        using var harness = Pedal();
        var scenes = harness.Link.Scenes!;
        byte[] original = (byte[])harness.Link.Bank.Slots[2].Clone();
        Assert.False((await harness.Call("create_scenes", new { slot = 2 })).IsError);
        Assert.True(scenes.Banks[2].View.HasScenes);

        var undo = await harness.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(2, harness.Approver.Requests.Count);
        Assert.Contains("Deshacer", harness.Approver.Requests[1].Title + harness.Approver.Requests[1].Message);
        Assert.Contains("escenas", harness.Approver.Requests[1].Message);
        Assert.Equal(original, harness.Link.Bank.Slots[2]);
        Assert.False(scenes.Banks.ContainsKey(2));
        Assert.False((await scenes.ReadAsync(2)).View.HasScenes);
        Assert.True(JsonNode.Parse(undo.Text)!["verified"]!.GetValue<bool>());
        // Nothing is left to undo.
        Assert.True((await harness.Call("undo_last_write")).IsError);
    }

    [Fact]
    public async Task UndoAfterCreateScenesReportsABankThePedalKept()
    {
        using var harness = Pedal();
        Assert.False((await harness.Call("create_scenes", new { slot = 2 })).IsError);
        harness.Link.Bank.Stored = null; // the plain write no longer clears the bank

        var undo = await harness.Call("undo_last_write");

        Assert.True(undo.IsError);
        Assert.Contains("escenas", undo.Text);
        Assert.Contains("sigue teniendo", undo.Text);
        Assert.True(harness.Link.Scenes!.Banks[2].View.HasScenes);
    }

    [Fact]
    public async Task CreateScenesStopsWhenScenesAppearOnThePedalWhileTheDialogIsOpen()
    {
        using var harness = Pedal();
        var scenes = harness.Link.Scenes!;
        byte[] original = (byte[])harness.Link.Bank.Slots[2].Clone();
        SceneBank? captured = null;
        // The human captures Scenes on the pedal while the macOS dialog is still open.
        harness.Approver.During = _ => { captured = scenes.Bank(2, 4, OwnsDlyMix()); return Task.CompletedTask; };

        var result = await harness.Call("create_scenes", new { slot = 2 });

        string folder = Directory.GetDirectories(harness.Paths.Journal).Single();
        Assert.True(result.IsError);
        Assert.Equal($"Las escenas de 01-C cambiaron mientras se pedía la aprobación; vuelve a pedir la escritura.{Nothing} Diario: {folder}", result.Text);
        Assert.Equal(WriteJournal.Changed, WriteJournal.Read(folder).Status);
        Assert.DoesNotContain(scenes.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
        Assert.False(harness.Link.Bank.Wrote);
        Assert.Equal(original, harness.Link.Bank.Slots[2]);
        Assert.Same(captured, scenes.Banks[2]);
        Assert.Equal(4, scenes.Banks[2].View.Count);
    }

    [Fact]
    public async Task UndoOfAnotherToolsEntryWithoutABeforeBankDoesNotDemandTheSceneServiceToRemoveOne()
    {
        using var harness = Pedal();
        byte[] original = (byte[])harness.Link.Bank.Slots[2].Clone();
        // A scene-only entry from another tool (never create_scenes) that has the written bank but no previous one.
        var journal = new WriteJournal(harness.Paths.Journal);
        string folder = journal.Begin(WriteJournal.Write, 2, original, original, "x.prst", new DateTime(2026, 12, 29, 10, 0, 0), tool: "write_scene");
        File.WriteAllBytes(Path.Combine(folder, WriteJournal.NewScenesFile), [1, 2, 3]);
        journal.MarkWriting(folder);
        harness.Link.Scenes = null;

        var undo = await harness.Call("undo_last_write");

        Assert.DoesNotContain("creó las escenas", undo.Text);
        Assert.False(undo.IsError, undo.Text);
    }

    [Fact]
    public async Task WriteSceneEditsASceneOfTheCreatedBank()
    {
        using var harness = Pedal();
        var scenes = harness.Link.Scenes!;
        Assert.False((await harness.Call("create_scenes", new { slot = 2 })).IsError);

        var result = await harness.Call("write_scene", new { slot = 2, scene = "H", changes = new[] { Change("DLY", "Mix", 70) } });

        Assert.False(result.IsError, result.Text);
        var view = scenes.Banks[2].View;
        Assert.Equal(8, view.Count);
        Assert.Equal(70f, view.Scenes[7][Dly].Values[Mix]);
        Assert.Equal(20f, view.Scenes[0][Dly].Values[Mix]);
        Assert.Equal(20f, view.Base![Dly].Values[Mix]);
    }

    [Fact]
    public async Task WriteSceneStillRefusesAPresetWithoutScenes()
    {
        using var harness = Pedal();
        byte[] original = (byte[])harness.Link.Bank.Slots[2].Clone();

        var result = await harness.Call("write_scene", new { slot = 2, scene = "A", changes = new[] { Change("DLY", "Mix", 30) } });

        Assert.True(result.IsError);
        Assert.Equal("El preset de 01-C no tiene escenas; créalas primero en la pedalera o en la app." + Nothing, result.Text);
        Assert.Empty(harness.Approver.Requests);
        Assert.DoesNotContain(harness.Link.Scenes!.Calls, c => c.StartsWith("write", StringComparison.Ordinal) || c.StartsWith("create", StringComparison.Ordinal));
        Assert.Equal(original, harness.Link.Bank.Slots[2]);
    }
}
