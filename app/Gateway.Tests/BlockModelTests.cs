using System.Buffers.Binary;
using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/gateway-presets-resources.md S3 (set_block_model) and S4 (set_block_resource) over the gateway fakes.
/// Default preset (bundled cleared preset): AMP = slot 3 "Tweedy", CAB = slot 5, DST = slot 2, DLY = slot 8. The fake pedal has
/// IR 1-2, SnapTone 1 and NAM 1 and 5 occupied. IR / SnapTone / NAM are the block's model code (0x0a100000 + n, 0x0f000000 + n,
/// 0xea0b0000 | (k-1)), not parameter words.
/// </summary>
public sealed class BlockModelTests : IDisposable
{
    const int Dst = 2, Amp = 3, Cab = 5, Dly = 8;
    readonly Harness h = new();
    readonly Catalog catalog = Presets.Mx42();
    public void Dispose() => h.Dispose();

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    static ushort[] OwnsDlyMix() { var owned = new ushort[11]; owned[Dly] = 1; return owned; }

    void Custom(uint extra = 0) => h.Link.Detected =
        DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission | extra, 1024, true, true, 7, [1, 2, 3, 4]);

    static PresetDocument Doc(byte[] bytes) => new(bytes);

    /// <summary>A model of the block other than <paramref name="current"/> that the app's picker offers (no user IR / SnapTone / NAM, no FX Lab).</summary>
    AlgorithmInfo Other(int module, uint current, int skip = 0) =>
        catalog.ForModule(module).Where(a => a.Code != current && a.ParametersKnown && !a.IsNone && a.Code >> 24 != 0xeb && GatewayTools.ResourceOf(module, a.Code) is null).Skip(skip).First();

    AlgorithmInfo Current(byte[] preset, int module) => catalog.Find(module, Doc(preset).GetEffect(module).Code)!;

    static byte[] WithCode(byte[] bytes, int module, uint code)
    {
        bytes = (byte[])bytes.Clone();
        var record = new PresetDocument(bytes).Records.Single(r => r.Type == 20 && r.Length >= 72 && bytes[r.Offset + 4] == module);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(record.Offset + 8), code);
        return Presets.Resum(bytes);
    }

    /// <summary>Nothing was asked, sent or written, and the reason is in the refusal (every refusal ends in "No se escribió nada").</summary>
    void Refused(ToolResult result, string contains, byte[]? original = null)
    {
        Assert.True(result.IsError, result.Text);
        Assert.Contains(contains, result.Text);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Empty(h.Approver.Requests);
        Assert.Empty(h.Link.Resources.Calls.Where(c => c.StartsWith("send", StringComparison.Ordinal) || c.StartsWith("load", StringComparison.Ordinal) || c.StartsWith("upload", StringComparison.Ordinal)));
        if (original is not null) Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.False(Directory.Exists(h.Paths.Journal) && Directory.GetDirectories(h.Paths.Journal).Length > 0, "a refusal leaves no journal entry");
    }

    // ---------- S3: set_block_model ----------

    [Fact]
    public async Task Set_block_model_changes_the_model_to_the_factory_defaults_after_approval_and_touches_nothing_else()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var old = Current(original, Amp);
        var target = Other(Amp, old.Code);

        var json = Json(await h.Call("set_block_model", new { slot = "01-C", module = "AMP", model = target.Name }));

        var before = Doc(original);
        var stored = Doc(h.Link.Bank.Slots[2]);
        Assert.Equal(target.Code, stored.GetEffect(Amp).Code);
        Assert.Equal(before.GetEffect(Amp).Enabled, stored.GetEffect(Amp).Enabled);
        foreach (var parameter in target.Parameters)
            Assert.Equal(Catalog.DefaultValue(parameter.Default), stored.GetEffect(Amp).Parameters[parameter.Slot]);
        for (int module = 0; module < 11; module++)
        {
            if (module == Amp) continue;
            var (a, b) = (before.GetEffect(module), stored.GetEffect(module));
            Assert.Equal((a.Code, a.Enabled), (b.Code, b.Enabled));
            Assert.Equal(a.Parameters, b.Parameters);
        }
        Assert.Equal(before.Name, stored.Name);
        Assert.True(json["verified"]!.GetValue<bool>());
        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains($"AMP {old.Name} -> {target.Name}", message);
        Assert.Contains("valores de fábrica", message);
        string folder = json["journal"]!.GetValue<string>();
        Assert.Equal("set_block_model", WriteJournal.Read(folder).Tool);
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(folder, WriteJournal.BeforeFile)));
        Assert.Equal(h.Link.Bank.Slots[2], File.ReadAllBytes(Path.Combine(folder, WriteJournal.NewFile)));
    }

    [Fact]
    public async Task Set_block_model_accepts_the_model_name_in_any_case_the_block_by_index_and_the_hex_code()
    {
        var old = Current(h.Link.Bank.Slots[2], Amp);
        var first = Other(Amp, old.Code);
        Json(await h.Call("set_block_model", new { slot = 2, module = Amp, model = first.Name.ToLowerInvariant() }));
        Assert.Equal(first.Code, Doc(h.Link.Bank.Slots[2]).GetEffect(Amp).Code);

        var second = Other(Amp, first.Code, skip: 1);
        Json(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = $"0x{second.Code:x8}" }));
        Assert.Equal(second.Code, Doc(h.Link.Bank.Slots[2]).GetEffect(Amp).Code);
    }

    [Fact]
    public async Task Set_block_model_refuses_an_unknown_model_and_lists_the_ones_the_firmware_offers()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var offered = Other(Amp, 0);
        var result = await h.Call("set_block_model", new { slot = 2, module = "AMP", model = "Marshall Imaginario" });
        Refused(result, "AMP no tiene el modelo «Marshall Imaginario»", original);
        Assert.Contains(offered.Name, result.Text);
    }

    [Fact]
    public async Task Set_block_model_refuses_the_model_the_block_already_has()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var old = Current(original, Amp);
        Refused(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = old.Name }), $"AMP ya tiene el modelo «{old.Name}»", original);
    }

    [Fact]
    public async Task Set_block_model_refuses_to_empty_a_block_and_points_to_edit_preset()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var none = catalog.ForModule(Dly).First(a => a.IsNone);
        Refused(await h.Call("set_block_model", new { slot = 2, module = "DLY", model = none.Name }), "edit_preset", original);
    }

    [Fact]
    public async Task Set_block_model_refuses_user_ir_snaptone_and_nam_models_and_points_to_set_block_resource()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var userIr = catalog.ForModule(Cab).First(a => GatewayTools.ResourceOf(Cab, a.Code) is ("userIr", 1));
        Refused(await h.Call("set_block_model", new { slot = 2, module = "CAB", model = userIr.Name }), "set_block_resource", original);
        Refused(await h.Call("set_block_model", new { slot = 2, module = "CAB", model = "0x0a100001" }), "set_block_resource", original);
        Refused(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = "NAM 05" }), "set_block_resource", original);
    }

    [Theory]
    [InlineData("XYZ", "Bloque desconocido «XYZ»")]
    [InlineData(11, "Bloque desconocido")]
    public async Task Set_block_model_refuses_an_unknown_block(object module, string expected)
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        Refused(await h.Call("set_block_model", new { slot = 2, module, model = "Tweedy" }), expected, original);
    }

    [Fact]
    public async Task Set_block_model_needs_slot_module_and_model_before_the_pedal_is_opened()
    {
        Refused(await h.Call("set_block_model", new { slot = 2, module = "AMP" }), "Falta el argumento «model»");
        Refused(await h.Call("set_block_model", new { slot = 2, model = "Tweedy" }), "Falta el argumento «module»");
        Refused(await h.Call("set_block_model", new { slot = "99-Z", module = "AMP", model = "Tweedy" }), "Posición no válida");
        Refused(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = "Tweedy", extra = 1 }), "Argumento desconocido «extra»");
        Assert.Equal(0, h.Link.Opened);
    }

    [Fact]
    public async Task Set_block_model_refuses_a_catalog_that_is_not_the_detected_firmwares()
    {
        h.Link.Detected = DetectedFirmware.NotDetected("sin respuesta", [1, 2, 3, 4]); // the MX42 catalog on a pedal that is not Custom
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var target = Other(Amp, Current(original, Amp).Code);
        var result = await h.Call("set_block_model", new { slot = 2, module = "AMP", model = target.Name });
        Assert.True(result.IsError);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Empty(h.Approver.Requests);
    }

    [Fact]
    public async Task Set_block_model_cancelled_writes_nothing_and_undo_restores_an_applied_change()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var target = Other(Amp, Current(original, Amp).Code);
        h.Approver.Answer = false;
        var cancelled = await h.Call("set_block_model", new { slot = 2, module = "AMP", model = target.Name });
        Assert.True(cancelled.IsError);
        Assert.Contains("No se escribió nada", cancelled.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(original, h.Link.Bank.Slots[2]);

        h.Approver.Answer = true;
        Json(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = target.Name }));
        Assert.NotEqual(original, h.Link.Bank.Slots[2]);
        Json(await h.Call("undo_last_write"));
        Assert.Equal(original, h.Link.Bank.Slots[2]);
    }

    [Fact]
    public async Task Set_block_model_reports_a_readback_that_differs_and_points_to_undo()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var target = Other(Amp, Current(original, Amp).Code);
        h.Link.Bank.ReadbackOverride = original; // the pedal stored something else
        var result = await h.Call("set_block_model", new { slot = 2, module = "AMP", model = target.Name });
        Assert.True(result.IsError);
        Assert.Contains("no coincide", result.Text);
        Assert.Contains("undo_last_write", result.Text);
        string folder = Directory.GetDirectories(h.Paths.Journal).Single();
        Assert.Equal(WriteJournal.Mismatch, WriteJournal.Read(folder).Status);
    }

    [Fact]
    public async Task Set_block_model_lists_the_assignments_that_restart_and_asks_the_dialog_even_under_a_grant()
    {
        var document = Doc(h.Link.Bank.Slots[2]);
        var old = Current(h.Link.Bank.Slots[2], Amp);
        var parameter = old.Parameters.First(p => p.Slot > 0);
        byte expSlot = document.Expression[0].Slot;
        document.SetDestination(false, expSlot, Amp, (ushort)parameter.Slot, catalog);
        h.Link.Bank.Slots[2] = document.ToBytes();
        var target = Other(Amp, old.Code);

        Json(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = target.Name }));

        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains("asignación", message);
        Assert.Contains($"parámetro {parameter.Slot} -> 0", message);
        Assert.Equal(0, Doc(h.Link.Bank.Slots[2]).Expression.Single(a => a.Slot == expSlot).Parameter);
    }

    [Fact]
    public async Task Set_block_model_clears_a_bank_that_cannot_be_rebuilt_because_it_has_not_the_firmwares_scene_count_and_says_so_and_undo_brings_it_back()
    {
        var scenes = h.Link.Scenes!;
        var bank = scenes.Bank(2, 4, OwnsDlyMix()); // 4 Scenes on an eight-Scene firmware: a first bank cannot be built with that count (S4 falls back to the old rule)
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var target = Other(Amp, Current(original, Amp).Code);

        var json = Json(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = target.Name }));

        Assert.Contains("las escenas se borrarán", Assert.Single(h.Approver.Requests).Message);
        Assert.False(scenes.Banks.ContainsKey(2));
        Assert.DoesNotContain("rebase", scenes.Calls);
        Assert.DoesNotContain("create 4", scenes.Calls);
        Assert.True(json["scenesCleared"]!.GetValue<bool>());
        Assert.Equal(bank.File, File.ReadAllBytes(Path.Combine(json["journal"]!.GetValue<string>(), WriteJournal.BeforeScenesFile)));

        Json(await h.Call("undo_last_write"));
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.True(scenes.Banks[2].View.HasScenes);
        Assert.Equal(4, scenes.Banks[2].View.Count);
    }

    // ---------- S4: set_block_resource ----------

    [Fact]
    public async Task Set_block_resource_assigns_an_occupied_user_ir_to_the_cab_block()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var old = Current(original, Cab);

        var json = Json(await h.Call("set_block_resource", new { slot = "01-C", module = "CAB", ir = 2 }));

        var stored = Doc(h.Link.Bank.Slots[2]);
        Assert.Equal(0x0a100001u, stored.GetEffect(Cab).Code);
        var userIr = catalog.Find(Cab, 0x0a100001)!;
        foreach (var parameter in userIr.Parameters)
            Assert.Equal(Catalog.DefaultValue(parameter.Default), stored.GetEffect(Cab).Parameters[parameter.Slot]);
        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains($"CAB {old.Name} -> USER IR 02 «Mesa 2»", message);
        Assert.Contains("valores de fábrica", message);
        Assert.Equal("set_block_resource", WriteJournal.Read(json["journal"]!.GetValue<string>()).Tool);
        Assert.Contains("read-ir", h.Link.Resources.Calls);
    }

    [Fact]
    public async Task Set_block_resource_assigns_a_snaptone_to_amp_1_to_5_and_dst_6_to_10()
    {
        Json(await h.Call("set_block_resource", new { slot = 2, module = "AMP", snaptone = 1 }));
        Assert.Equal(0x0f000000u, Doc(h.Link.Bank.Slots[2]).GetEffect(Amp).Code);
        Assert.Contains("SnapTone AMP 1 «Fender»", h.Approver.Requests[0].Message);

        h.Link.Resources.SnapTone[5] = new SnapToneSlot(5, 0, "Fuzz");
        Json(await h.Call("set_block_resource", new { slot = 2, module = "DST", snaptone = 6 }));
        Assert.Equal(0x0f000005u, Doc(h.Link.Bank.Slots[2]).GetEffect(Dst).Code);
        Assert.Contains("SnapTone DST 1 «Fuzz»", h.Approver.Requests[1].Message);
    }

    [Fact]
    public async Task Set_block_resource_assigns_a_nam_to_the_amp_block_when_the_firmware_reports_nam_names()
    {
        Custom(FirmwareFlags.NamNames);
        Json(await h.Call("set_block_resource", new { slot = 2, module = "AMP", nam = 5 }));
        Assert.Equal(0xea0b0004u, Doc(h.Link.Bank.Slots[2]).GetEffect(Amp).Code);
        Assert.Contains("NAM 05 «Fender Clean»", Assert.Single(h.Approver.Requests).Message);
        Assert.Contains("read-nam", h.Link.Resources.Calls);
    }

    [Fact]
    public async Task Set_block_resource_undo_restores_the_previous_model_and_parameters()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        Json(await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 1 }));
        Assert.NotEqual(original, h.Link.Bank.Slots[2]);
        Json(await h.Call("undo_last_write"));
        Assert.Equal(original, h.Link.Bank.Slots[2]);
    }

    [Theory]
    [InlineData(3, "USER IR 03 está vacía")]
    [InlineData(21, "«ir» es la ranura 1 … 20")]
    [InlineData(0, "«ir» es la ranura 1 … 20")]
    public async Task Set_block_resource_refuses_an_empty_or_unknown_ir_slot_with_nothing_written(int slot, string expected)
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = slot }), expected, original);
    }

    [Fact]
    public async Task Set_block_resource_refuses_empty_snaptone_slots_and_the_wrong_block()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "AMP", snaptone = 2 }), "SnapTone AMP 2 está vacía", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "AMP", snaptone = 6 }), "SnapTone 6 es de DST", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "DST", snaptone = 1 }), "SnapTone 1 es de AMP", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "AMP", snaptone = 11 }), "«snaptone» es la ranura 1 … 10", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "DLY", snaptone = 1 }), "SnapTone", original);
    }

    [Fact]
    public async Task Set_block_resource_refuses_an_ir_outside_the_cab_block_and_a_nam_outside_the_amp_block()
    {
        Custom(FirmwareFlags.NamNames);
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "AMP", ir = 1 }), "solo va en el bloque CAB", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "CAB", nam = 1 }), "solo va en el bloque AMP", original);
    }

    [Fact]
    public async Task Set_block_resource_refuses_nam_without_nam_names_empty_slots_unknown_slots_and_unreadable_names()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "AMP", nam = 1 }), "NamNames", original); // default fake firmware

        Custom(FirmwareFlags.NamNames);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "AMP", nam = 2 }), "NAM 02 está vacía", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "AMP", nam = 33 }), "«nam» es la ranura 1 … 32", original);
        h.Link.Resources.FailNam = new IOException("sin respuesta");
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "AMP", nam = 1 }), "No se pudieron leer los nombres NAM: sin respuesta", original);
    }

    [Fact]
    public async Task Set_block_resource_needs_exactly_one_resource_a_whole_number_and_known_arguments()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "CAB" }), "exactamente uno", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 1, snaptone = 1 }), "exactamente uno", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = "uno" }), "«ir» es la ranura 1 … 20", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 1.5 }), "«ir» es la ranura 1 … 20", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, ir = 1 }), "Falta el argumento «module»", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "XYZ", ir = 1 }), "Bloque desconocido «XYZ»", original);
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 1, model = "x" }), "Argumento desconocido «model»", original);
    }

    [Fact]
    public async Task Set_block_resource_refuses_a_resource_the_block_already_uses()
    {
        h.Link.Bank.Slots[2] = WithCode(h.Link.Bank.Slots[2], Cab, 0x0a100000); // the pedal already holds USER IR 01 in CAB
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        Refused(await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 1 }), "CAB ya usa USER IR 01", original);
    }

    [Fact]
    public async Task Set_block_resource_cancelled_in_the_dialog_writes_nothing()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        h.Approver.Answer = false;
        var result = await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 1 });
        Assert.True(result.IsError);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(original, h.Link.Bank.Slots[2]);
    }

    [Fact]
    public async Task Set_block_resource_clears_a_bank_that_cannot_be_rebuilt_with_the_same_warning_and_undo_brings_it_back()
    {
        var scenes = h.Link.Scenes!;
        scenes.Bank(2, 4, OwnsDlyMix());
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();

        Json(await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 1 }));
        Assert.Contains("las escenas se borrarán", Assert.Single(h.Approver.Requests).Message);
        Assert.False(scenes.Banks.ContainsKey(2));

        Json(await h.Call("undo_last_write"));
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.True(scenes.Banks[2].View.HasScenes);
    }

    [Fact]
    public async Task Set_block_resource_sees_a_slot_that_changed_while_the_dialog_was_open()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        h.Approver.During = _ =>
        {
            h.Link.Bank.Slots[2] = Presets.Named("Cambiado");
            return Task.CompletedTask;
        };
        var result = await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 1 });
        Assert.True(result.IsError);
        Assert.Contains("cambió mientras se pedía la aprobación", result.Text);
        Assert.NotEqual(original, h.Link.Bank.Slots[2]);
        Assert.Equal("Cambiado", Doc(h.Link.Bank.Slots[2]).Name);
        Assert.False(h.Link.Bank.Calls.Any(c => c.StartsWith("write", StringComparison.Ordinal)));
    }

    // ---------- the resource is read again after the approval (review R3-001) ----------

    /// <summary>What the user (or another tool) could do to the chosen slot while the dialog is open.</summary>
    public static TheoryData<string, string, int, string> ResourceChanges => new()
    {
        { "CAB", "ir", 2, "empty" },
        { "CAB", "ir", 2, "renamed" },
        { "AMP", "snaptone", 1, "empty" },
        { "AMP", "snaptone", 1, "renamed" },
        { "AMP", "nam", 5, "empty" },
        { "AMP", "nam", 5, "renamed" },
    };

    [Theory]
    [MemberData(nameof(ResourceChanges))]
    public async Task Set_block_resource_stops_with_nothing_sent_when_the_chosen_slot_became_empty_or_was_renamed_during_the_dialog(string module, string kind, int number, string change)
    {
        Custom(FirmwareFlags.NamNames);
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var resources = h.Link.Resources;
        h.Approver.During = _ =>
        {
            int i = number - 1;
            switch (kind, change)
            {
                case ("ir", "empty"): resources.Ir[i] = new IrSlot(i, 1, 0, ""); break;
                case ("ir", _): resources.Ir[i] = new IrSlot(i, 0, resources.Ir[i].Checksum, "Otro IR"); break;
                case ("snaptone", "empty"): resources.SnapTone[i] = new SnapToneSlot(i, 1, ""); break;
                case ("snaptone", _): resources.SnapTone[i] = new SnapToneSlot(i, 0, "Otro SnapTone"); break;
                case (_, "empty"): resources.Nam[i] = new NamSlotName(number, false, ""); break;
                default: resources.Nam[i] = new NamSlotName(number, true, "Otro NAM"); break;
            }
            return Task.CompletedTask;
        };
        var arguments = new Dictionary<string, object> { ["slot"] = 2, ["module"] = module, [kind] = number };

        var result = await h.Call("set_block_resource", arguments);

        Assert.True(result.IsError, result.Text);
        Assert.Contains("cambió mientras se pedía la aprobación", result.Text);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.Equal(WriteJournal.Changed, WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single()).Status);
    }

    [Fact]
    public async Task Set_block_resource_still_writes_when_the_resource_is_read_again_and_is_the_same()
    {
        h.Approver.During = _ => Task.CompletedTask;
        Json(await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 2 }));
        Assert.Equal(0x0a100001u, Doc(h.Link.Bank.Slots[2]).GetEffect(Cab).Code);
        Assert.Equal(2, h.Link.Resources.Calls.Count(c => c == "read-ir")); // planning and after the approval
    }
}
