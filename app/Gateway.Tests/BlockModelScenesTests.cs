using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// roadmap-songs-live S4: set_block_model / set_block_resource keep the Scenes. Two phases like load_song (L11/L13): the plain preset is written and
/// verified, the bank the pedal then reports (identity of the NEW models, FakeScenes enforces it) is rebuilt from the previous one: blocks that did not
/// change keep every Scene's values and bypass, the changed block keeps only its bypass per Scene, the Scene names stay.
/// Default preset of slot 2: DST = 2, AMP = 3 "Tweedy", CAB = 5, DLY = 8.
/// </summary>
public sealed class BlockModelScenesTests : IDisposable
{
    const int Dst = 2, Amp = 3, Cab = 5, Dly = 8;
    const uint Flags = FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission;
    readonly Harness h = new();
    readonly Catalog catalog = Presets.Mx42();
    public void Dispose() => h.Dispose();

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    void Firmware085() => h.Link.Detected = DetectedFirmware.Custom(Flags, 1024, true, true, 7, [1, 2, 3, 4], sceneNames: true);

    /// <summary>What each block's Scenes own with the old models: DST Mix-like word 0, AMP words 0-2, DLY word 0.</summary>
    static ushort[] OldOwned() { var owned = new ushort[11]; owned[Dst] = 1; owned[Amp] = 0b111; owned[Dly] = 1; return owned; }

    /// <summary>The same words as the pedal reports them once the new preset is stored; the new AMP model owns one more word.</summary>
    static ushort[] NewOwned() { var owned = OldOwned(); owned[Amp] = 0b1111; return owned; }

    /// <summary>
    /// Eight Scenes with their own data: A has DLY word 0 = 40, AMP words 0 = 77.5 and AMP off; C has DST word 0 = 55 and AMP word 1 = 12.5;
    /// F has DLY word 0 = 9, DST and CAB off.
    /// </summary>
    SceneBank EightScenes(byte[]? names = null)
    {
        var scenes = h.Link.Scenes!;
        var bank = scenes.Bank(2, 8, OldOwned(), names);
        bank = scenes.WithScene(bank, 0, [(Dly, 0, 40f), (Amp, 0, 77.5f)], [(Amp, false)]);
        bank = scenes.WithScene(bank, 2, [(Dst, 0, 55f), (Amp, 1, 12.5f)], []);
        bank = scenes.WithScene(bank, 5, [(Dly, 0, 9f)], [(Dst, false), (Cab, false)]);
        scenes.Banks[2] = bank;
        scenes.EmptyOwned = NewOwned();
        return bank;
    }

    AlgorithmInfo Other(int module, uint current) =>
        catalog.ForModule(module).Where(a => a.Code != current && a.ParametersKnown && !a.IsNone && a.Code >> 24 != 0xeb && GatewayTools.ResourceOf(module, a.Code) is null).First();

    uint CodeOf(byte[] preset, int module) => new PresetDocument(preset).GetEffect(module).Code;

    /// <summary>Owned values and bypass of every block except <paramref name="except"/> are the ones of the old bank, Scene by Scene.</summary>
    static void SameExcept(SceneBankView old, SceneBankView now, int except)
    {
        Assert.Equal(old.Count, now.Count);
        for (int s = 0; s < old.Count; s++)
            for (int m = 0; m < 11; m++)
            {
                Assert.Equal(old.Scenes[s][m].Enabled, now.Scenes[s][m].Enabled);
                if (m == except) continue;
                foreach (int i in Enumerable.Range(0, 15).Where(i => old.Owns(m, i)))
                    Assert.Equal(old.Scenes[s][m].Values[i], now.Scenes[s][m].Values[i]);
            }
    }

    [Fact]
    public async Task Scenes_survive_a_model_change_on_another_block_untouched_and_the_bank_is_rebuilt_after_the_preset_is_stored()
    {
        var scenes = h.Link.Scenes!;
        var old = EightScenes();
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var target = Other(Cab, CodeOf(original, Cab));

        var json = Json(await h.Call("set_block_model", new { slot = 2, module = "CAB", model = target.Name }));

        Assert.Equal(target.Code, CodeOf(h.Link.Bank.Slots[2], Cab));
        Assert.Equal(0, scenes.Rejected); // the firmware's identity check: keys are the new models
        Assert.False(json["scenesCleared"]!.GetValue<bool>());
        Assert.Equal(8, json["scenes"]!.GetValue<int>());
        Assert.True(scenes.Banks[2].View.HasScenes);
        SameExcept(old.View, scenes.Banks[2].View, except: Cab);
        Assert.Equal(40f, scenes.Banks[2].View.Scenes[0][Dly].Values[0]);
        Assert.Equal(55f, scenes.Banks[2].View.Scenes[2][Dst].Values[0]);
        Assert.Equal(12.5f, scenes.Banks[2].View.Scenes[2][Amp].Values[1]);
        Assert.False(scenes.Banks[2].View.Scenes[5][Dst].Enabled);
        Assert.False(scenes.Banks[2].View.Scenes[5][Cab].Enabled); // the changed block keeps its bypass too
        // Phase 1 plain preset, then the bank the pedal reports for the slot, then the import.
        int write = scenes.Calls.IndexOf("write 2"), read = scenes.Calls.LastIndexOf("read 2", write), create = scenes.Calls.IndexOf("create 8");
        Assert.True(read >= 0 && create > read && write > create, string.Join(", ", scenes.Calls));
        Assert.Equal(WriteJournal.Applied, WriteJournal.Read(json["journal"]!.GetValue<string>()).Status);
        Assert.Equal(old.File, File.ReadAllBytes(Path.Combine(json["journal"]!.GetValue<string>(), WriteJournal.BeforeScenesFile)));
    }

    [Fact]
    public async Task The_changed_block_keeps_its_on_off_per_scene_and_only_its_parameter_words_are_reset_and_the_dialog_says_exactly_that()
    {
        var scenes = h.Link.Scenes!;
        var old = EightScenes();
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var target = Other(Amp, CodeOf(original, Amp));

        Json(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = target.Name }));

        var view = scenes.Banks[2].View;
        Assert.Equal(0, scenes.Rejected);
        SameExcept(old.View, view, except: Amp);
        Assert.False(view.Scenes[0][Amp].Enabled); // A: AMP off, kept
        Assert.Equal(old.View.Scenes[1][Amp].Enabled, view.Scenes[1][Amp].Enabled);
        // The new model owns one more word; every Scene of the changed block follows the new model's BASE (factory defaults), nothing of the old one.
        var stored = new PresetDocument(h.Link.Bank.Slots[2]).GetEffect(Amp).Parameters;
        Assert.Equal(0b1111, view.Owned[Amp]);
        for (int s = 0; s < 8; s++)
            foreach (int word in Enumerable.Range(0, 4))
                Assert.Equal(stored[word], view.Scenes[s][Amp].Values[word]);
        var message = Assert.Single(h.Approver.Requests).Message;
        Assert.StartsWith("Atención: se pierden 2 valor(es) de escena de", message); // forces the dialog even with an agent grant
        Assert.Contains("Escenas: se conservan las 8 escenas", message);
        Assert.Contains("conserva su encendido en cada escena (A apagado, B ", message);
        Assert.Contains("se pierden 2 valor(es) de escena de", message);
        Assert.Contains("A:", message);
        Assert.Contains("C:", message);
        Assert.Contains("los de fábrica del modelo nuevo", message);
    }

    [Fact]
    public async Task A_changed_block_without_scene_values_of_its_own_loses_nothing_and_the_dialog_says_so()
    {
        var scenes = h.Link.Scenes!;
        EightScenes();
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();

        Json(await h.Call("set_block_model", new { slot = 2, module = "CAB", model = Other(Cab, CodeOf(original, Cab)).Name }));

        var message = Assert.Single(h.Approver.Requests).Message;
        Assert.DoesNotContain("Atención: se pierden", message);
        Assert.Contains("no tenía valores propios en las escenas (todos iguales a BASE): no se pierde ninguno", message);
        Assert.Equal(0, scenes.Rejected);
    }

    [Fact]
    public async Task Scene_names_are_kept_and_persisted_on_a_firmware_that_stores_them()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        byte[] names = [0, 4, 0, 9, 0, 0, 0, 0];
        EightScenes(names);
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();

        Json(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = Other(Amp, CodeOf(original, Amp)).Name }));

        Assert.Equal(names, scenes.Banks[2].View.NameIds);
        Assert.Equal(names, scenes.PersistedNames(2)); // the persisting step followed the import (7/9 is volatile)
        Assert.Equal(names, (await scenes.ReadAsync(2)).View.NameIds); // and a transactional read still finds them
        int check = scenes.Calls.IndexOf("check-persist 2"), write = scenes.Calls.IndexOf("write 2"), persist = scenes.Calls.IndexOf("persist 2");
        Assert.True(check >= 0 && write > check && persist == write + 1, string.Join(", ", scenes.Calls));
        Assert.Contains("nombres de escena", Assert.Single(h.Approver.Requests).Message);
    }

    [Fact]
    public async Task A_bank_without_names_sends_no_persisting_step_even_on_a_firmware_that_stores_them()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        EightScenes();
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();

        Json(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = Other(Amp, CodeOf(original, Amp)).Name }));

        Assert.DoesNotContain(scenes.Calls, c => c.Contains("persist", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_name_persisting_step_is_checked_before_anything_is_sent()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        var old = EightScenes([0, 4, 0, 0, 0, 0, 0, 0]);
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        scenes.ActiveHasUnsavedEdits = true;

        var result = await h.Call("set_block_model", new { slot = 2, module = "AMP", model = Other(Amp, CodeOf(original, Amp)).Name });

        Assert.True(result.IsError);
        Assert.Contains("cambios sin guardar", result.Text);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.DoesNotContain("write 2", scenes.Calls);
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.Same(old, scenes.Banks[2]);
        Assert.Equal(WriteJournal.Cancelled, WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single()).Status);
    }

    [Fact]
    public async Task Undo_restores_the_previous_preset_and_its_bank()
    {
        var scenes = h.Link.Scenes!;
        var old = EightScenes();
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        Json(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = Other(Amp, CodeOf(original, Amp)).Name }));

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        var view = scenes.Banks[2].View;
        Assert.Equal(0, scenes.Rejected);
        Assert.Equal(0b111, view.Owned[Amp]);
        for (int s = 0; s < 8; s++)
            for (int m = 0; m < 11; m++)
            {
                Assert.Equal(old.View.Scenes[s][m].Enabled, view.Scenes[s][m].Enabled);
                foreach (int i in Enumerable.Range(0, 15).Where(i => old.View.Owns(m, i)))
                    Assert.Equal(old.View.Scenes[s][m].Values[i], view.Scenes[s][m].Values[i]);
            }
    }

    [Fact]
    public async Task Undo_also_brings_back_the_scene_names()
    {
        Firmware085();
        var scenes = h.Link.Scenes!;
        byte[] names = [0, 4, 0, 9, 0, 0, 0, 0];
        EightScenes(names);
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        Json(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = Other(Amp, CodeOf(original, Amp)).Name }));

        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.Equal(names, (await scenes.ReadAsync(2)).View.NameIds);
    }

    [Fact]
    public async Task If_the_bank_cannot_be_imported_after_the_preset_was_written_it_is_reported_exactly_and_undo_restores_preset_and_bank()
    {
        var scenes = h.Link.Scenes!;
        var old = EightScenes();
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var target = Other(Amp, CodeOf(original, Amp));
        scenes.FailWrite = new IOException("USB sin respuesta");

        var result = await h.Call("set_block_model", new { slot = 2, module = "AMP", model = target.Name });

        Assert.True(result.IsError);
        Assert.Contains("preset escrito, escenas no: USB sin respuesta", result.Text);
        Assert.DoesNotContain("No se escribió nada", result.Text); // false once the preset is on the pedal
        Assert.Contains("undo_last_write", result.Text);
        Assert.Equal(target.Code, CodeOf(h.Link.Bank.Slots[2], Amp)); // phase 1 stayed
        Assert.False(scenes.Banks.ContainsKey(2));
        var entry = WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single());
        Assert.Equal(WriteJournal.Mismatch, entry.Status);
        Assert.Contains("USB sin respuesta", entry.Error);

        scenes.FailWrite = null;
        var undo = await h.Call("undo_last_write");

        Assert.False(undo.IsError, undo.Text);
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.Equal(8, scenes.Banks[2].View.Count);
        Assert.Equal(old.View.Scenes.Select(s => s[Dly].Values[0]), scenes.Banks[2].View.Scenes.Select(s => s[Dly].Values[0]));
        Assert.Equal(0, scenes.Rejected);
    }

    [Fact]
    public async Task A_word_an_unchanged_block_owned_and_the_pedal_no_longer_offers_is_reported_after_the_preset_was_written()
    {
        var scenes = h.Link.Scenes!;
        EightScenes();
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var owned = NewOwned();
        owned[Dly] = 0; // what the pedal reports once the new preset is stored
        scenes.EmptyOwned = owned;

        var result = await h.Call("set_block_model", new { slot = 2, module = "AMP", model = Other(Amp, CodeOf(original, Amp)).Name });

        Assert.True(result.IsError);
        Assert.Contains("preset escrito, escenas no: Escena A: la pedalera ya no deja guardar en las escenas", result.Text);
        Assert.DoesNotContain("No se escribió nada", result.Text); // the preset is already on the pedal: undo_last_write restores it
        Assert.Equal(WriteJournal.Mismatch, WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single()).Status);
        Assert.Equal(0, scenes.Rejected);
        Json(await h.Call("undo_last_write"));
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.Equal(0, scenes.Rejected);
    }

    [Fact]
    public async Task Set_block_resource_keeps_the_scenes_the_same_way()
    {
        var scenes = h.Link.Scenes!;
        var old = EightScenes();
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();

        var json = Json(await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 1 }));

        Assert.Equal(0x0a100000u, CodeOf(h.Link.Bank.Slots[2], Cab));
        Assert.Equal(0, scenes.Rejected);
        Assert.False(json["scenesCleared"]!.GetValue<bool>());
        SameExcept(old.View, scenes.Banks[2].View, except: Cab);
        Assert.Contains("Escenas: se conservan las 8 escenas", Assert.Single(h.Approver.Requests).Message);

        Json(await h.Call("undo_last_write"));
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.Equal(0, scenes.Rejected);
        SameExcept(old.View, scenes.Banks[2].View, except: -1);
    }

    [Fact]
    public async Task A_preset_without_scenes_is_written_plainly_as_before()
    {
        var scenes = h.Link.Scenes!;
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();

        var json = Json(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = Other(Amp, CodeOf(original, Amp)).Name }));

        Assert.Equal(0, json["scenes"]!.GetValue<int>());
        Assert.DoesNotContain(scenes.Calls, c => c.StartsWith("create", StringComparison.Ordinal) || c.StartsWith("write", StringComparison.Ordinal));
        Assert.DoesNotContain("Escenas:", Assert.Single(h.Approver.Requests).Message);
    }
}
