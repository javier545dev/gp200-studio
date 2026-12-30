using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/gateway-presets-resources.md S5 (upload_nam) over the gateway fakes. The file is checked with the app's own NAM
/// validation (A2LiteModel: WaveNet A2 Lite, 48 kHz, 1871 finite weights, head_scale = last weight) before anything is asked or sent;
/// the upload itself is the app's Mx42NamService.Upload (its own preflight, recovery folder and physical readback), so these tests
/// only see what the gateway puts around it. The fake pedal has NAM 01 and NAM 05 occupied.
/// </summary>
public sealed class NamUploadTests : IDisposable
{
    readonly Harness h = new();
    public void Dispose() => h.Dispose();

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    const uint Loader = FirmwareFlags.NamNames | FirmwareFlags.NamUpload | FirmwareFlags.NamRecovery;

    void Custom(uint extra = Loader) => h.Link.Detected =
        DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission | extra, 1024, true, true, 7, [1, 2, 3, 4]);

    public NamUploadTests() => Custom();

    /// <summary>A model the app accepts: the canonical A2 Lite config of the app's data, 1871 weights, head_scale equal to the last one.</summary>
    internal static byte[] ValidNam(Action<JsonObject>? change = null)
    {
        using var canonical = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "nam-a2-lite-config.json")));
        var config = new JsonObject();
        foreach (var property in canonical.RootElement.EnumerateObject()) config[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        config["head_scale"] = 0.5;
        var weights = new JsonArray();
        for (int i = 0; i < 1871; i++) weights.Add(i == 1870 ? 0.5 : 0.001 * (i % 13));
        var root = new JsonObject { ["version"] = "0.5.4", ["architecture"] = "WaveNet", ["config"] = config, ["sample_rate"] = 48000, ["weights"] = weights };
        change?.Invoke(root);
        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }

    string Nam(string name = "amp.nam", byte[]? bytes = null) => h.File(name, bytes ?? ValidNam());

    static IEnumerable<string> Sent(FakeResources resources) => resources.Calls.Where(c => c.StartsWith("upload-nam", StringComparison.Ordinal));

    /// <summary>Nothing was asked, uploaded or journaled; the refusal says why and that nothing was written.</summary>
    void Refused(ToolResult result, string contains)
    {
        Assert.True(result.IsError, result.Text);
        Assert.Contains(contains, result.Text);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.Empty(Sent(h.Link.Resources));
        Assert.Empty(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
        Assert.False(Directory.Exists(h.Paths.Journal) && Directory.GetDirectories(h.Paths.Journal).Length > 0, "a refusal leaves no journal entry");
    }

    // ---------- the upload ----------

    [Fact]
    public async Task Upload_nam_into_an_empty_slot_asks_then_uploads_a_private_copy_of_the_validated_bytes_and_confirms_the_inventory()
    {
        byte[] bytes = ValidNam();
        string path = Nam("Mi Amp.nam", bytes);

        var json = Json(await h.Call("upload_nam", new { slot = 2, file = path }));

        var resources = h.Link.Resources;
        Assert.Equal("upload-nam 1 Mi Amp", Assert.Single(Sent(resources)));
        Assert.Equal(bytes, resources.UploadedNam);
        Assert.NotEqual(path, resources.UploadedNamPath); // the copy the validation saw, never the user's file again
        Assert.False(File.Exists(resources.UploadedNamPath));
        Assert.Equal(new NamSlotName(2, true, "Mi Amp"), resources.Nam[1]);
        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains("NAM 02: vacía -> «Mi Amp»", message);
        Assert.DoesNotContain("sobrescribe", message);
        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.Equal(2, json["slot"]!.GetValue<int>());
        Assert.Equal("/tmp/gp200-fake-nam-recovery", json["recovery"]!.GetValue<string>());
        string folder = json["journal"]!.GetValue<string>();
        var entry = WriteJournal.Read(folder);
        Assert.Equal("upload_nam", entry.Tool);
        Assert.Equal("nam", entry.Target);
        Assert.NotNull(entry.NoUndo);
        Assert.Equal(WriteJournal.Applied, entry.Status);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(folder, "nuevo.nam")));
        Assert.True(File.Exists(Path.Combine(folder, "inventario-antes.json")));
        Assert.True(File.Exists(Path.Combine(folder, "inventario-despues.json")));
        Assert.Contains("no se puede deshacer", json["undo"]!.GetValue<string>());
    }

    [Fact]
    public async Task Upload_nam_takes_the_name_from_the_argument_or_the_file_name()
    {
        Json(await h.Call("upload_nam", new { slot = 3, file = Nam("some-file.nam"), name = "Mi_Plexi 2" }));
        Assert.Equal("Mi_Plexi 2", h.Link.Resources.Nam[2].Name);
        Json(await h.Call("upload_nam", new { slot = 4, file = Nam("some-file.nam") }));
        Assert.Equal("some-file", h.Link.Resources.Nam[3].Name);
    }

    [Fact]
    public async Task Upload_nam_over_an_occupied_slot_always_warns_and_says_it_cannot_be_undone()
    {
        var json = Json(await h.Call("upload_nam", new { slot = 1, file = Nam(), name = "Nuevo" }));

        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains("NAM 01: «Plexi Crunch» -> «Nuevo»", message);
        Assert.Contains("ATENCIÓN: sobrescribe «Plexi Crunch»", message);
        Assert.Equal("Nuevo", h.Link.Resources.Nam[0].Name);
        Assert.Contains("no se puede deshacer", WriteJournal.Read(json["journal"]!.GetValue<string>()).NoUndo);
    }

    [Fact]
    public async Task Upload_nam_cancelled_in_the_dialog_sends_nothing()
    {
        h.Approver.Answer = false;
        var result = await h.Call("upload_nam", new { slot = 2, file = Nam() });
        Assert.True(result.IsError);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.Empty(Sent(h.Link.Resources));
        Assert.False(h.Link.Resources.Nam[1].Occupied);
        string folder = Directory.GetDirectories(h.Paths.Journal).Single();
        Assert.Equal(WriteJournal.Cancelled, WriteJournal.Read(folder).Status);
    }

    [Fact]
    public async Task Upload_nam_is_refused_when_the_inventory_changed_while_the_dialog_was_open()
    {
        h.Approver.During = _ =>
        {
            h.Link.Resources.Nam[2] = new NamSlotName(3, true, "Otro");
            return Task.CompletedTask;
        };
        var result = await h.Call("upload_nam", new { slot = 2, file = Nam() });
        Assert.True(result.IsError);
        Assert.Contains("cambió mientras se pedía la aprobación", result.Text);
        Assert.Empty(Sent(h.Link.Resources));
    }

    [Fact]
    public async Task Upload_nam_that_fails_is_journaled_and_reported_with_the_app_recovery_message()
    {
        h.Link.Resources.FailNamUpload = new IOException("NAM write was not applied; the previous complete record remains on the device.");
        var result = await h.Call("upload_nam", new { slot = 2, file = Nam() });
        Assert.True(result.IsError);
        Assert.Contains("falló", result.Text);
        Assert.Contains("the previous complete record remains", result.Text);
        Assert.Equal(WriteJournal.Failed, WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single()).Status);
    }

    [Fact]
    public async Task Upload_nam_whose_inventory_does_not_confirm_the_name_is_reported_as_a_mismatch()
    {
        h.Link.Resources.IgnoreNam = true;
        var result = await h.Call("upload_nam", new { slot = 2, file = Nam() });
        Assert.True(result.IsError);
        Assert.Contains("no coincide", result.Text);
        Assert.Equal(WriteJournal.Mismatch, WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single()).Status);
    }

    [Fact]
    public async Task Undo_last_write_after_a_nam_upload_refuses_and_sends_nothing()
    {
        Json(await h.Call("upload_nam", new { slot = 2, file = Nam() }));
        h.Approver.Requests.Clear();
        var undo = await h.Call("undo_last_write");
        Assert.True(undo.IsError);
        Assert.Contains("upload_nam", undo.Text);
        Assert.Contains("no se puede deshacer", undo.Text);
        Assert.Empty(h.Approver.Requests);
        Assert.Equal(new NamSlotName(2, true, "amp"), h.Link.Resources.Nam[1]);
    }

    // ---------- validation before anything is sent ----------

    const string NotAModel = "not a NAM JSON model";
    const string NotA2Lite = "Native NAM requires exactly one WaveNet A2 Lite at 48 kHz, 1871 finite weights and matching head_scale";

    /// <summary>The refusal carries the upstream validation's own reason, not just the gateway's wrapper text.</summary>
    [Theory]
    [InlineData("not json at all", NotAModel)]
    [InlineData("[1,2,3]", NotAModel)]
    [InlineData("{}", NotA2Lite)]
    [InlineData("{\"architecture\":\"WaveNet\",\"sample_rate\":48000,\"config\":{},\"weights\":[]}", NotA2Lite)]
    public async Task Upload_nam_refuses_a_file_that_is_not_an_a2_lite_model(string content, string expected)
    {
        var result = await h.Call("upload_nam", new { slot = 2, file = Nam("bad.nam", Encoding.UTF8.GetBytes(content)) });
        Refused(result, "no es un modelo NAM que la pedalera pueda cargar");
        Assert.Contains(expected, result.Text);
    }

    [Theory]
    [InlineData("sample_rate")]
    [InlineData("weights")]
    [InlineData("head_scale")]
    [InlineData("architecture")]
    public async Task Upload_nam_refuses_a_model_the_app_validation_rejects(string broken)
    {
        byte[] bytes = ValidNam(root =>
        {
            switch (broken)
            {
                case "sample_rate": root["sample_rate"] = 44100; break;
                case "weights": root["weights"]!.AsArray().RemoveAt(0); break; // 1870 weights
                case "head_scale": root["config"]!["head_scale"] = 0.25; break; // not the last weight
                default: root["architecture"] = "LSTM"; break;
            }
        });
        var result = await h.Call("upload_nam", new { slot = 2, file = Nam("bad.nam", bytes) });
        Refused(result, "A2 Lite");
        Assert.Contains(NotA2Lite, result.Text);
    }

    [Fact]
    public async Task Upload_nam_refuses_the_wrong_extension_an_empty_file_and_a_missing_file()
    {
        Refused(await h.Call("upload_nam", new { slot = 2, file = h.File("amp.json", ValidNam()) }), "Solo se aceptan archivos .nam");
        Refused(await h.Call("upload_nam", new { slot = 2, file = h.File("empty.nam", []) }), "Tamaño no válido");
        Refused(await h.Call("upload_nam", new { slot = 2, file = Path.Combine(h.Folder, "nope.nam") }), "No existe el archivo");
    }

    [Fact]
    public async Task Upload_nam_only_reads_files_inside_the_home_folder_after_resolving_links()
    {
        string outside = Path.Combine(TestIsolation.Root, $"outside-{Guid.NewGuid():N}.nam");
        File.WriteAllBytes(outside, ValidNam());
        try
        {
            Refused(await h.Call("upload_nam", new { slot = 2, file = outside }), "carpeta personal");
            string link = Path.Combine(h.Folder, "link.nam");
            File.CreateSymbolicLink(link, outside);
            Refused(await h.Call("upload_nam", new { slot = 2, file = link }), "carpeta personal");
        }
        finally { File.Delete(outside); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(33)]
    [InlineData(-1)]
    public async Task Upload_nam_refuses_an_unknown_slot(int slot)
    {
        Refused(await h.Call("upload_nam", new { slot, file = Nam() }), "«slot» es la ranura 1 … 32");
    }

    [Fact]
    public async Task Upload_nam_refuses_a_slot_that_is_not_a_whole_number_and_missing_or_unknown_arguments()
    {
        Refused(await h.Call("upload_nam", new { slot = "2", file = Nam() }), "«slot» es la ranura 1 … 32");
        Refused(await h.Call("upload_nam", new { slot = 2.5, file = Nam() }), "«slot» es la ranura 1 … 32");
        Refused(await h.Call("upload_nam", new { slot = 2 }), "Falta el argumento «file»");
        Refused(await h.Call("upload_nam", new { slot = 2, file = Nam(), extra = 1 }), "Argumento desconocido «extra»");
        Assert.Equal(0, h.Link.Opened);
    }

    [Theory]
    [InlineData("Mi/Amp")]
    [InlineData("ñandú")]
    [InlineData("   ")]
    [InlineData("Un nombre demasiado largo")]
    public async Task Upload_nam_refuses_a_name_the_pedal_record_cannot_hold(string name)
    {
        Refused(await h.Call("upload_nam", new { slot = 2, file = Nam(), name }), "nombre NAM");
    }

    [Fact]
    public async Task Upload_nam_asks_for_a_name_when_the_file_name_cannot_be_one()
    {
        Refused(await h.Call("upload_nam", new { slot = 2, file = Nam("amp.v2.nam") }), "indica «name»");
    }

    [Theory]
    [InlineData(FirmwareFlags.NamNames | FirmwareFlags.NamRecovery, "NamUpload")]
    [InlineData(FirmwareFlags.NamNames | FirmwareFlags.NamUpload, "NamRecovery")]
    [InlineData(FirmwareFlags.NamUpload | FirmwareFlags.NamRecovery, "NamNames")]
    [InlineData(0u, "NamUpload")]
    public async Task Upload_nam_needs_the_loader_the_recovery_extension_and_the_nam_names(uint flags, string missing)
    {
        Custom(flags);
        Refused(await h.Call("upload_nam", new { slot = 2, file = Nam() }), missing);
    }

    [Fact]
    public async Task Upload_nam_refuses_a_pedal_that_does_not_answer_as_custom()
    {
        h.Link.Detected = DetectedFirmware.NotDetected("sin respuesta", [1, 2, 3, 4]);
        var result = await h.Call("upload_nam", new { slot = 2, file = Nam() });
        Assert.True(result.IsError);
        Assert.Empty(Sent(h.Link.Resources));
        Assert.Empty(h.Approver.Requests);
    }

    [Fact]
    public async Task Upload_nam_refuses_an_inventory_it_cannot_read()
    {
        h.Link.Resources.FailNam = new IOException("sin respuesta");
        Refused(await h.Call("upload_nam", new { slot = 2, file = Nam() }), "No se pudieron leer los nombres NAM: sin respuesta");
    }

    /// <summary>The active preset holds NAM 02 in its AMP block (bypassed or not), as if the user picked it on the pedal.</summary>
    void ActivePresetUsesNam02()
    {
        var active = new PresetDocument(h.Link.Bank.Slots[h.Link.ActiveSlot]);
        byte[] bytes = active.ToBytes();
        var record = new PresetDocument(bytes).Records.Single(r => r.Type == 20 && r.Length >= 72 && bytes[r.Offset + 4] == 3);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(record.Offset + 8), 0xea0b0001u);
        h.Link.Bank.Slots[h.Link.ActiveSlot] = Presets.Resum(bytes);
        h.Link.Live.Reset();
    }

    [Fact]
    public async Task Upload_nam_refuses_a_slot_the_active_preset_is_using()
    {
        ActivePresetUsesNam02();

        Refused(await h.Call("upload_nam", new { slot = 2, file = Nam() }), "NAM 02 está en uso por el preset activo");
    }

    [Fact]
    public async Task Upload_nam_checks_the_active_preset_again_after_the_approval_and_sends_nothing()
    {
        h.Approver.During = _ =>
        {
            ActivePresetUsesNam02(); // the user picked NAM 02 on the pedal while the dialog was open
            return Task.CompletedTask;
        };

        var result = await h.Call("upload_nam", new { slot = 2, file = Nam() });

        Assert.True(result.IsError, result.Text);
        Assert.Contains("NAM 02 está en uso por el preset activo", result.Text);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.Empty(Sent(h.Link.Resources));
        Assert.False(h.Link.Bank.Wrote);
        Assert.False(h.Link.Resources.Nam[1].Occupied);
        Assert.Equal(WriteJournal.Cancelled, WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single()).Status);
    }

    // ---------- inventory edge cases (review R3-003, R4-001) ----------

    [Fact]
    public async Task Upload_nam_refuses_an_inventory_that_has_no_entry_for_the_slot_with_nothing_asked()
    {
        h.Link.Resources.Nam[1] = new NamSlotName(40, false, ""); // 32 entries, but none is NAM 02
        Refused(await h.Call("upload_nam", new { slot = 2, file = Nam() }), "NAM 02 no está en el inventario NAM");
    }

    [Fact]
    public async Task Upload_nam_reports_a_mismatch_when_the_inventory_after_the_upload_has_no_entry_for_the_slot()
    {
        h.Link.Resources.IgnoreNam = true;
        h.Link.Resources.OnSend = () => h.Link.Resources.Nam[1] = new NamSlotName(40, true, "amp"); // the pedal now lists no NAM 02

        var result = await h.Call("upload_nam", new { slot = 2, file = Nam() });

        Assert.True(result.IsError, result.Text);
        Assert.Contains("no coincide", result.Text);
        Assert.Contains("NAM 02", result.Text);
        Assert.DoesNotContain("Sequence contains", result.Text);
        Assert.Equal(WriteJournal.Mismatch, WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single()).Status);
    }

    [Fact]
    public async Task Upload_nam_whose_inventory_cannot_be_read_back_says_it_was_sent_and_is_unverified()
    {
        h.Link.Resources.OnSend = () => h.Link.Resources.FailNam = new IOException("sin respuesta"); // the upload goes through, the next read fails

        var result = await h.Call("upload_nam", new { slot = 2, file = Nam() });

        Assert.True(result.IsError, result.Text);
        Assert.Contains("NAM 02", result.Text);
        Assert.Contains("no se pudo verificar", result.Text);
        Assert.Contains("sin respuesta", result.Text);
        Assert.DoesNotContain("No se escribió nada", result.Text); // something WAS sent
        var entry = WriteJournal.Read(Directory.GetDirectories(h.Paths.Journal).Single());
        Assert.Equal(WriteJournal.Unverified, entry.Status);
        Assert.Single(Sent(h.Link.Resources));
    }
}
