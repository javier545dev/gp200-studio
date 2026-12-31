using System.Buffers.Binary;
using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/gateway-presets-resources.md S1 (read_preset) and S2 (NAM slots in inventory), over the gateway fakes.
/// Default preset (bundled cleared preset): AMP = slot 3 "Tweedy", CAB = slot 5 "SUP ZEP", DLY = slot 8 "BBD Delay S"
/// (Mix word 0 = 20 in 0…100, Trail word 7 a selector), chain 0…10, no Dual Chain.
/// </summary>
public sealed class ReadPresetTests : IDisposable
{
    const int Amp = 3, Cab = 5, Dly = 8, Mix = 0;
    readonly Harness h = new();
    public void Dispose() => h.Dispose();

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    /// <summary>The preset with a block's model code replaced (what the pedal stores when a user IR, NAM or SnapTone is picked).</summary>
    static byte[] WithCode(byte[] bytes, int module, uint code)
    {
        bytes = (byte[])bytes.Clone();
        var record = new PresetDocument(bytes).Records.Single(r => r.Type == 20 && r.Length >= 72 && bytes[r.Offset + 4] == module);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(record.Offset + 8), code);
        return Presets.Resum(bytes);
    }

    static JsonNode Block(JsonNode preset, string module) => preset["blocks"]!.AsArray().Single(b => (string?)b!["module"] == module)!;

    static JsonNode Parameter(JsonNode block, string name) => block["parameters"]!.AsArray().Single(p => (string?)p!["name"] == name)!;

    static void Custom(Harness harness, uint extra = 0) => harness.Link.Detected =
        DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission | extra, 1024, true, true, 7, [1, 2, 3, 4]);

    // ---------- S1: name, chain, blocks, models, parameters ----------

    [Fact]
    public async Task Read_preset_lists_name_chain_and_the_eleven_blocks_with_model_names_and_parameters()
    {
        var preset = Json(await h.Call("read_preset", new { slot = "01-C" }));

        Assert.Equal(2, (int)preset["slot"]!);
        Assert.Equal("01-C", (string?)preset["position"]);
        Assert.Equal("Preset 2", (string?)preset["name"]);
        Assert.Equal("MX42", (string?)preset["catalog"]);
        Assert.Equal(PresetDocument.Modules, preset["chain"]!.AsArray().Select(m => (string)m!).ToArray());
        Assert.False((bool)preset["routing"]!["dualChain"]!);
        var blocks = preset["blocks"]!.AsArray();
        Assert.Equal(11, blocks.Count);
        Assert.Equal(PresetDocument.Modules, blocks.Select(b => (string)b!["module"]!).ToArray());
        var amp = Block(preset, "AMP");
        Assert.Equal(3, (int)amp["index"]!);
        Assert.Equal("Tweedy", (string?)amp["model"]);
        Assert.False((bool)amp["enabled"]!);
        var dly = Block(preset, "DLY");
        Assert.Equal("BBD Delay S", (string?)dly["model"]);
        var mix = Parameter(dly, "Mix");
        Assert.Equal(20, (double)mix["value"]!);
        Assert.Equal(0, (double)mix["min"]!);
        Assert.Equal(100, (double)mix["max"]!);
        var trail = Parameter(dly, "Trail"); // a selector: the option name, not only the raw value
        Assert.False(string.IsNullOrEmpty((string?)trail["option"]));
        Assert.True((bool)Block(preset, "VOL")["enabled"]!);
        Assert.Equal(0, h.Link.Bank.Calls.Count(c => c.StartsWith("write", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Read_preset_shows_the_values_stored_on_the_pedal_not_the_defaults()
    {
        var pedal = new PresetDocument(h.Link.Bank.Slots[2]);
        var dly = pedal.GetEffect(Dly);
        dly.Parameters[Mix] = 25;
        pedal.SetEffect(Dly, true, dly.Parameters);
        h.Link.Bank.Slots[2] = pedal.ToBytes();

        var block = Block(Json(await h.Call("read_preset", new { slot = 2 })), "DLY");

        Assert.True((bool)block["enabled"]!);
        Assert.Equal(25, (double)Parameter(block, "Mix")["value"]!);
    }

    [Fact]
    public async Task Read_preset_reports_a_model_the_catalog_does_not_know_by_its_code_without_failing()
    {
        h.Link.Bank.Slots[2] = Presets.WithUnknownModel("Preset 2", Dly);

        var block = Block(Json(await h.Call("read_preset", new { slot = 2 })), "DLY");

        Assert.Equal("0x7eadbeef", (string?)block["code"]);
        Assert.Null(block["model"]);
        Assert.Empty(block["parameters"]!.AsArray());
    }

    [Fact]
    public async Task Read_preset_reports_dual_chain_branches_and_send_return()
    {
        var pedal = new PresetDocument(h.Link.Bank.Slots[2]);
        byte[] groupsPre = [0, 1], a = [2, 3, 4], b = [5, 6, 7], post = [8, 9, 10];
        h.Link.Bank.Slots[2] = ChainEdits.WithDual(pedal, [groupsPre, a, b, post]).ToBytes();

        var routing = Json(await h.Call("read_preset", new { slot = 2 }))["routing"]!;

        Assert.True((bool)routing["dualChain"]!);
        Assert.Equal(["PRE", "WAH"], routing["branches"]!["pre"]!.AsArray().Select(m => (string)m!).ToArray());
        Assert.Equal(["DST", "AMP", "NR"], routing["branches"]!["a"]!.AsArray().Select(m => (string)m!).ToArray());
        Assert.Equal(["CAB", "EQ", "MOD"], routing["branches"]!["b"]!.AsArray().Select(m => (string)m!).ToArray());
        Assert.Equal(["DLY", "RVB", "VOL"], routing["branches"]!["post"]!.AsArray().Select(m => (string)m!).ToArray());
        Assert.Equal(2, (int)routing["send"]!);
        Assert.Equal(8, (int)routing["return"]!);
    }

    // ---------- S1: CAB IR, AMP NAM / SnapTone ----------

    [Fact]
    public async Task Read_preset_maps_a_user_ir_in_the_cab_block_to_its_slot_and_name()
    {
        h.Link.Bank.Slots[2] = WithCode(h.Link.Bank.Slots[2], Cab, 0x0a100001); // USER IR 02 (slot 2 of 20)

        var preset = Json(await h.Call("read_preset", new { slot = 2 }));

        var cab = Block(preset, "CAB");
        Assert.Equal("User IR", (string?)cab["model"]);
        Assert.Equal(2, (int)cab["userIr"]!["slot"]!);
        Assert.True((bool)cab["userIr"]!["occupied"]!);
        Assert.Equal("Mesa 2", (string?)cab["userIr"]!["name"]);
        Assert.Null(cab["nam"]);
        Assert.Null(Block(preset, "AMP")["userIr"]);
        Assert.Equal(["read-ir"], h.Link.Resources.Calls); // only what the preset uses is read from the pedal
    }

    // roadmap-songs-live L11: on the real pedal read_preset showed `model: "User IR"` with no IR number or name. A resource is identified by the
    // block's wire code, which is the native one (0x0a100000 + n) or the universal one the catalog resolves by family and ordinal
    // (0xe9 | family << 16 | ordinal): user IR n = family 5 ordinal 69 + n, SnapTone 1-5 = family 3 ordinal 70 + n, 6-10 = family 2 ordinal 32 + n.

    [Theory]
    [InlineData(0x0a100001u, 2, "Mesa 2")]  // native code
    [InlineData(0xe9050047u, 2, "Mesa 2")]  // universal code, family 5 ordinal 71
    [InlineData(0xe9050046u, 1, "Mesa 1")]  // universal code, family 5 ordinal 70
    public async Task Read_preset_gives_the_user_ir_number_and_name_whatever_wire_code_form_the_block_holds(uint code, int slot, string name)
    {
        h.Link.Bank.Slots[2] = WithCode(h.Link.Bank.Slots[2], Cab, code);

        var cab = Block(Json(await h.Call("read_preset", new { slot = 2 })), "CAB");

        Assert.Equal("User IR", (string?)cab["model"]);
        Assert.Equal(slot, (int)cab["userIr"]!["slot"]!);
        Assert.True((bool)cab["userIr"]!["occupied"]!);
        Assert.Equal(name, (string?)cab["userIr"]!["name"]);
    }

    [Theory]
    [InlineData(Amp, 0x0f000000u, 1, "Fender")]  // native AMP SnapTone 1
    [InlineData(Amp, 0xe9030047u, 1, "Fender")]  // universal, family 3 ordinal 71
    [InlineData(2, 0xe9020026u, 6, "")]          // universal DST SnapTone 6 (family 2 ordinal 38), empty in the fake
    public async Task Read_preset_gives_the_snaptone_number_and_name_whatever_wire_code_form_the_block_holds(int module, uint code, int slot, string name)
    {
        h.Link.Bank.Slots[2] = WithCode(h.Link.Bank.Slots[2], module, code);

        var block = Block(Json(await h.Call("read_preset", new { slot = 2 })), PresetDocument.Modules[module]);

        Assert.Equal(slot, (int)block["snapTone"]!["slot"]!);
        Assert.Equal(name, (string?)block["snapTone"]!["name"]);
    }

    [Fact]
    public async Task Read_preset_after_set_block_resource_shows_the_resource_it_just_assigned()
    {
        Json(await h.Call("set_block_resource", new { slot = "01-C", module = "CAB", ir = 2 }));

        var cab = Block(Json(await h.Call("read_preset", new { slot = 2 })), "CAB");

        Assert.Equal(2, (int)cab["userIr"]!["slot"]!);
        Assert.Equal("Mesa 2", (string?)cab["userIr"]!["name"]);
    }

    [Fact]
    public async Task A_block_with_an_ordinary_model_has_no_resource_key_in_any_wire_code_form()
    {
        // "Tweedy" (AMP) and "SUP ZEP" (CAB) are stock models; family 5 ordinal 5 is a stock cab in universal form.
        h.Link.Bank.Slots[2] = WithCode(h.Link.Bank.Slots[2], 0, 0xe9050005);

        var preset = Json(await h.Call("read_preset", new { slot = 2 }));

        foreach (var block in preset["blocks"]!.AsArray())
        {
            Assert.Null(block!["userIr"]);
            Assert.Null(block["snapTone"]);
            Assert.Null(block["nam"]);
        }
    }

    [Fact]
    public async Task Read_preset_says_so_when_the_user_ir_slot_is_empty()
    {
        h.Link.Bank.Slots[2] = WithCode(h.Link.Bank.Slots[2], Cab, 0x0a100005); // USER IR 06: empty in the fake

        var ir = Block(Json(await h.Call("read_preset", new { slot = 2 })), "CAB")["userIr"]!;

        Assert.Equal(6, (int)ir["slot"]!);
        Assert.False((bool)ir["occupied"]!);
    }

    [Fact]
    public async Task Read_preset_maps_a_nam_model_in_the_amp_block_to_its_slot_and_installed_name()
    {
        Custom(h, FirmwareFlags.NamNames);
        h.Link.Bank.Slots[2] = WithCode(h.Link.Bank.Slots[2], Amp, 0xea0b0004); // NAM 05 (ordinal 4)

        var preset = Json(await h.Call("read_preset", new { slot = 2 }));

        var amp = Block(preset, "AMP");
        Assert.Equal(5, (int)amp["nam"]!["slot"]!);
        Assert.True((bool)amp["nam"]!["occupied"]!);
        Assert.Equal("Fender Clean", (string?)amp["nam"]!["name"]);
        Assert.Null(amp["snapTone"]);
        Assert.Equal(["read-nam"], h.Link.Resources.Calls);
    }

    [Fact]
    public async Task Read_preset_keeps_the_nam_slot_when_the_firmware_does_not_report_nam_names()
    {
        h.Link.Bank.Slots[2] = WithCode(h.Link.Bank.Slots[2], Amp, 0xea0b0004);

        var nam = Block(Json(await h.Call("read_preset", new { slot = 2 })), "AMP")["nam"]!;

        Assert.Equal(5, (int)nam["slot"]!);
        Assert.Null(nam["name"]);
        Assert.Contains("NamNames", (string?)nam["note"]);
        Assert.DoesNotContain("read-nam", h.Link.Resources.Calls);
    }

    [Fact]
    public async Task Read_preset_maps_a_snaptone_in_the_amp_block_to_its_slot_and_name()
    {
        h.Link.Bank.Slots[2] = WithCode(h.Link.Bank.Slots[2], Amp, 0x0f000000); // SnapTone slot 1 (AMP 1-5)

        var amp = Block(Json(await h.Call("read_preset", new { slot = 2 })), "AMP");

        Assert.Equal(1, (int)amp["snapTone"]!["slot"]!);
        Assert.True((bool)amp["snapTone"]!["occupied"]!);
        Assert.Equal("Fender", (string?)amp["snapTone"]!["name"]);
        Assert.Equal(["read-snaptone"], h.Link.Resources.Calls);
    }

    [Fact]
    public async Task Read_preset_still_answers_when_the_resource_names_cannot_be_read()
    {
        h.Link.Bank.Slots[2] = WithCode(h.Link.Bank.Slots[2], Cab, 0x0a100001);
        h.Link.Resources.Ir.RemoveAt(0); // an incomplete IR catalog

        var preset = Json(await h.Call("read_preset", new { slot = 2 }));

        var ir = Block(preset, "CAB")["userIr"]!;
        Assert.Equal(2, (int)ir["slot"]!);
        Assert.Null(ir["name"]);
        Assert.False(string.IsNullOrEmpty((string?)ir["note"]));
        Assert.Equal("Preset 2", (string?)preset["name"]);
    }

    // ---------- S1: scenes summary ----------

    [Fact]
    public async Task Read_preset_summarizes_what_each_scene_changes_from_base()
    {
        var owned = new ushort[11];
        owned[Dly] = 1 << Mix;
        var bank = h.Link.Scenes!.Bank(2, 2, owned);
        bank.View.Scenes[0][Dly].Values[Mix] = 40; // Scene A: DLY Mix 20 -> 40
        bank.View.Scenes[1][Dly] = bank.View.Scenes[1][Dly] with { Enabled = true }; // Scene B: DLY on

        var scenes = Json(await h.Call("read_preset", new { slot = 2 }))["scenes"]!;

        Assert.True((bool)scenes["available"]!);
        Assert.Equal(2, (int)scenes["count"]!);
        Assert.Equal("BASE", (string?)scenes["active"]);
        var list = scenes["scenes"]!.AsArray();
        Assert.Equal(["A", "B"], list.Select(s => (string)s!["scene"]!).ToArray());
        var a = Assert.Single(list[0]!["changes"]!.AsArray())!;
        Assert.Equal("DLY", (string?)a["module"]);
        Assert.Equal("Mix", (string?)a["parameter"]);
        Assert.Equal(20, (double)a["base"]!);
        Assert.Equal(40, (double)a["value"]!);
        var b = Assert.Single(list[1]!["changes"]!.AsArray())!;
        Assert.Equal("DLY", (string?)b["module"]);
        Assert.True((bool)b["enabled"]!); // the shape write_scene takes: {module, enabled}
        Assert.Null(b["parameter"]);
        Assert.Equal("Mix", (string?)scenes["owned"]!.AsArray().Single()!["parameters"]!.AsArray().Single());
    }

    [Fact]
    public async Task Read_preset_on_a_preset_without_scenes_says_count_zero()
    {
        var scenes = Json(await h.Call("read_preset", new { slot = 2 }))["scenes"]!;

        Assert.True((bool)scenes["available"]!);
        Assert.Equal(0, (int)scenes["count"]!);
        Assert.Empty(scenes["scenes"]!.AsArray());
    }

    [Fact]
    public async Task Read_preset_uses_the_same_transactional_scene_read_as_read_scenes_and_writes_nothing()
    {
        await h.Call("read_preset", new { slot = 2 });

        Assert.Equal(["read 2"], h.Link.Scenes!.Calls); // one export round trip for that slot, like read_scenes
        Assert.False(h.Link.Bank.Wrote);
        Assert.False(Directory.Exists(Path.Combine(h.Paths.AgentBackups, "escenas"))); // unlike read_scenes, no .gpscene file
        Assert.Empty(h.Approver.Requests);
    }

    [Fact]
    public async Task Read_preset_without_scene_support_skips_the_scene_read_and_says_why()
    {
        h.Link.Scenes = null;

        var preset = Json(await h.Call("read_preset", new { slot = 2 }));

        Assert.False((bool)preset["scenes"]!["available"]!);
        Assert.Contains("escenas", (string?)preset["scenes"]!["note"]);
        Assert.Equal("Preset 2", (string?)preset["name"]);
    }

    [Fact]
    public async Task Read_preset_names_the_active_preset_to_check_when_the_scene_read_fails()
    {
        h.Link.Scenes!.FailRead = new IOException("sin respuesta");

        var result = await h.Call("read_preset", new { slot = 2 });

        Assert.True(result.IsError);
        Assert.Contains("preset activo", result.Text);
        Assert.False(h.Link.Bank.Wrote);
    }

    // ---------- S1: refusals ----------

    [Theory]
    [InlineData("65-A")]
    [InlineData("01-E")]
    [InlineData("256")]
    [InlineData("")]
    public async Task Read_preset_refuses_an_invalid_slot_before_touching_the_pedal(string slot)
    {
        var result = await h.Call("read_preset", new { slot });

        Assert.True(result.IsError);
        Assert.Contains("Posición no válida", result.Text);
        Assert.Equal(0, h.Link.Opened);
    }

    [Fact]
    public async Task Read_preset_requires_a_slot_and_refuses_unknown_arguments()
    {
        Assert.True((await h.Call("read_preset")).IsError);
        var extra = await h.Call("read_preset", new { slot = 2, folder = "x" });
        Assert.True(extra.IsError);
        Assert.Contains("Argumento desconocido", extra.Text);
        Assert.Equal(0, h.Link.Opened);
    }

    [Fact]
    public async Task Read_preset_is_refused_while_the_app_holds_the_pedal()
    {
        h.AppHoldsThePedal();

        var result = await h.Call("read_preset", new { slot = 2 });

        Assert.True(result.IsError);
        Assert.Contains("La app GP200 está conectada", result.Text);
        Assert.Equal(0, h.Link.Opened);
        Assert.Empty(h.Link.Bank.Calls);
    }

    [Fact]
    public async Task Read_preset_without_a_pedal_refuses_clearly()
    {
        h.Link.Available = false;

        var result = await h.Call("read_preset", new { slot = 2 });

        Assert.True(result.IsError);
        Assert.Contains("No hay ninguna GP-200 conectada", result.Text);
    }

    [Fact]
    public async Task Read_preset_warns_when_the_catalog_and_the_detected_firmware_disagree()
    {
        h.Link.Detected = DetectedFirmware.NotDetected("La pedalera no respondió a HELLO.", []); // MX42 catalog, no Custom

        var preset = Json(await h.Call("read_preset", new { slot = 2 }));

        Assert.Contains("catálogo", (string?)preset["warning"]);
        Assert.Equal(11, preset["blocks"]!.AsArray().Count);
    }

    [Fact]
    public async Task Read_preset_releases_the_pedal_lock_and_closes_the_session()
    {
        await h.Call("read_preset", new { slot = 2 });

        Assert.Equal(1, h.Link.Closed);
        Assert.False(h.Lock.IsHeld);
    }

    // ---------- S2: NAM slots in inventory ----------

    [Fact]
    public async Task Inventory_lists_the_nam_slots_when_the_firmware_reports_nam_names()
    {
        Custom(h, FirmwareFlags.NamNames);

        var inventory = Json(await h.Call("inventory"));

        var nam = inventory["nam"]!;
        Assert.True((bool)nam["available"]!);
        var slots = nam["slots"]!.AsArray();
        Assert.Equal(32, slots.Count);
        Assert.Equal(1, (int)slots[0]!["slot"]!);
        Assert.True((bool)slots[0]!["occupied"]!);
        Assert.Equal("Plexi Crunch", (string?)slots[0]!["name"]);
        Assert.False((bool)slots[1]!["occupied"]!);
        Assert.Equal("Fender Clean", (string?)slots[4]!["name"]);
        // IR and SnapTone stay as they were
        Assert.NotNull(inventory["ir"]);
        Assert.NotNull(inventory["snapTone"]);
        Assert.Contains("audio", (string?)inventory["note"]);
    }

    [Fact]
    public async Task Inventory_says_nam_is_not_available_without_the_capability_and_does_not_ask_the_pedal()
    {
        var inventory = Json(await h.Call("inventory")); // default Custom flags: no NamNames

        Assert.False((bool)inventory["nam"]!["available"]!);
        Assert.Contains("NamNames", (string?)inventory["nam"]!["note"]);
        Assert.Null(inventory["nam"]!["slots"]);
        Assert.DoesNotContain("read-nam", h.Link.Resources.Calls);
        Assert.NotNull(inventory["ir"]);
        Assert.NotNull(inventory["snapTone"]);
    }

    [Fact]
    public async Task Inventory_reports_why_the_nam_names_could_not_be_read_and_keeps_ir_and_snaptone()
    {
        Custom(h, FirmwareFlags.NamNames);
        h.Link.Resources.FailNam = new InvalidDataException("Invalid NAM device inventory reply.");
        h.Link.Parts = new([1], null, null, [], null, [], null);

        var inventory = Json(await h.Call("inventory"));

        Assert.Contains("Invalid NAM", (string?)inventory["nam"]!["error"]);
        Assert.NotNull(inventory["ir"]);
    }

    // ---------- NamInventory.Row (the real reader's parsing, no MIDI) ----------

    static byte[] NamReply(int slot, uint occupied, string name, uint tag = 0x41324c31)
    {
        var payload = new byte[48];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)slot);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), occupied);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(12), tag);
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(payload, 16);
        return payload;
    }

    [Fact]
    public void Nam_row_keeps_the_occupied_flag_so_a_nam_named_empty_is_not_an_empty_slot()
    {
        Assert.Equal(new NamSlotName(5, true, "empty"), NamInventory.Row(4, 0, NamReply(4, 1, "empty")));
        Assert.Equal(new NamSlotName(1, false, ""), NamInventory.Row(0, 0, NamReply(0, 0, "", tag: 0)));
    }

    [Theory]
    [InlineData(1, 0u, 1u, "Ok", 0x41324c31u)]  // rejected by the pedal
    [InlineData(0, 3u, 1u, "Ok", 0x41324c31u)]  // another slot's reply
    [InlineData(0, 0u, 2u, "Ok", 0x41324c31u)]  // occupied flag out of range
    [InlineData(0, 0u, 1u, "Ok", 0x12345678u)]  // not an A2 Lite model
    [InlineData(0, 0u, 1u, "", 0x41324c31u)]    // occupied without a name
    [InlineData(0, 0u, 1u, "Bad/Name", 0x41324c31u)]
    public void Nam_row_rejects_what_upstream_rejects(ushort status, uint slotInReply, uint occupied, string name, uint tag)
    {
        var payload = NamReply((int)slotInReply, occupied, name, tag);
        Assert.Throws<InvalidDataException>(() => NamInventory.Row(0, status, payload));
    }

    [Fact]
    public void Nam_row_rejects_a_payload_of_the_wrong_size()
    {
        Assert.Throws<InvalidDataException>(() => NamInventory.Row(0, 0, new byte[47]));
    }
}
