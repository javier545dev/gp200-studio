using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>S3, S4, S6: guarded writes with validation, journal, human approval, readback and undo.</summary>
public sealed class WriteToolsTests : IDisposable
{
    readonly Harness h = new();
    public void Dispose() => h.Dispose();

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    static JsonNode Entry(string folder) => JsonNode.Parse(File.ReadAllText(Path.Combine(folder, WriteJournal.EntryFile)))!;
    string Log => File.Exists(ConnectionLog.Path) ? File.ReadAllText(ConnectionLog.Path) : "";

    [Fact]
    public async Task An_approved_write_backs_up_asks_writes_reads_back_and_records_the_journal()
    {
        byte[] before = h.Link.Bank.Slots[2], incoming = Presets.Named("Nuevo");
        var result = Json(await h.Call("write_preset", new { slot = "01-C", prstPath = h.File("nuevo.prst", incoming) }));

        var request = Assert.Single(h.Approver.Requests);
        string journal = (string)result["journal"]!;
        Assert.Contains("01-C", request.Message);
        Assert.Contains("«Preset 2» -> «Nuevo»", request.Message);
        Assert.Contains(journal, request.Message);
        Assert.Equal(incoming, h.Link.Bank.Slots[2]);
        Assert.True((bool)result["verified"]!);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(journal, WriteJournal.BeforeFile)));
        Assert.Equal(incoming, File.ReadAllBytes(Path.Combine(journal, WriteJournal.NewFile)));
        Assert.Equal(incoming, File.ReadAllBytes(Path.Combine(journal, WriteJournal.AfterFile)));
        Assert.StartsWith(h.Paths.Journal, journal);
        Assert.Equal(WriteJournal.Applied, (string?)Entry(journal)["Status"]);
        Assert.Equal(["read 2", "read 2", "write 2", "read 2"], h.Link.Bank.Calls); // read, ask with the pedal closed, re-read, write, read back
        Assert.Contains($"gateway write_preset 01-C: {WriteJournal.Applied}", Log);
        Assert.False(h.Lock.IsHeld);
    }

    [Fact]
    public async Task Cancel_or_no_answer_writes_nothing_and_says_so()
    {
        h.Approver.Answer = false;
        byte[] before = h.Link.Bank.Slots[2];
        var result = await h.Call("write_preset", new { slot = 2, prstPath = h.File("nuevo.prst", Presets.Named("Nuevo")) });
        Assert.True(result.IsError);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(before, h.Link.Bank.Slots[2]);
        string journal = Assert.Single(Directory.GetDirectories(h.Paths.Journal));
        Assert.Equal(WriteJournal.Cancelled, (string?)Entry(journal)["Status"]);
        Assert.Contains("gateway write_preset: refused: La persona no aprobó la escritura en 01-C", Log);
    }

    public static TheoryData<string, byte[], string> BadFiles()
    {
        byte[] good = Presets.Named("Nuevo");
        byte[] badSum = (byte[])good.Clone(); badSum[^1] ^= 0xff;
        byte[] notPrst = (byte[])good.Clone(); notPrst[0] = (byte)'X'; Presets.Resum(notPrst);
        return new()
        {
            { "checksum.prst", badSum, "Checksum PRST incorrecto" },
            { "tiny.prst", [1, 2, 3], "Tamaño" },
            { "huge.prst", new byte[PresetValidator.MaxBytes + 1], "Tamaño" },
            { "other.prst", notPrst, "no reconocido" },
            { "unknown-model.prst", Presets.WithUnknownModel("Nuevo", 3), "AMP" },
        };
    }

    [Theory]
    [MemberData(nameof(BadFiles))]
    public async Task An_invalid_prst_is_refused_with_its_reason_and_nothing_is_asked_or_written(string name, byte[] bytes, string reason)
    {
        var result = await h.Call("write_preset", new { slot = 2, prstPath = h.File(name, bytes) });
        Assert.True(result.IsError);
        Assert.Contains(reason, result.Text);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.Empty(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
        Assert.False(Directory.Exists(h.Paths.Journal) && Directory.GetDirectories(h.Paths.Journal).Length > 0);
    }

    [Fact]
    public async Task A_missing_file_or_another_extension_is_refused_before_the_pedal()
    {
        var missing = await h.Call("write_preset", new { slot = 2, prstPath = Path.Combine(h.Folder, "nope.prst") });
        Assert.True(missing.IsError);
        Assert.Contains("No existe", missing.Text);
        var wav = await h.Call("write_preset", new { slot = 2, prstPath = h.File("x.wav", Presets.Named("Nuevo")) });
        Assert.True(wav.IsError);
        Assert.Contains(".prst", wav.Text);
        Assert.Equal(0, h.Link.Opened);
    }

    [Fact]
    public async Task The_custom_catalog_on_a_pedal_that_does_not_answer_custom_is_refused()
    {
        h.Link.Detected = DetectedFirmware.NotDetected("La pedalera no respondió a HELLO.", []);
        var result = await h.Call("write_preset", new { slot = 2, prstPath = h.File("n.prst", Presets.Named("Nuevo")) });
        Assert.True(result.IsError);
        Assert.Contains("no responde como Custom", result.Text);
        Assert.Empty(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
    }

    [Fact]
    public async Task A_custom_pedal_on_the_stock_catalog_is_refused()
    {
        h.Link.Catalog = Presets.Stock();
        var result = await h.Call("write_preset", new { slot = 2, prstPath = h.File("n.prst", Presets.Named("Nuevo")) });
        Assert.True(result.IsError);
        Assert.Contains("catálogo Stock", result.Text);
        Assert.False(h.Link.Bank.Wrote);
    }

    [Fact]
    public async Task A_stock_pedal_on_the_stock_catalog_can_be_written()
    {
        h.Link.Catalog = Presets.Stock();
        h.Link.Detected = DetectedFirmware.NotDetected("La pedalera no respondió a HELLO.", []);
        Json(await h.Call("write_preset", new { slot = 2, prstPath = h.File("n.prst", Presets.Named("Nuevo")) }));
        Assert.True(h.Link.Bank.Wrote);
    }

    [Fact]
    public async Task A_failed_write_is_reported_and_journaled()
    {
        h.Link.Bank.FailWrite = new IOException("USB caído");
        var result = await h.Call("write_preset", new { slot = 2, prstPath = h.File("n.prst", Presets.Named("Nuevo")) });
        Assert.True(result.IsError);
        Assert.Contains("USB caído", result.Text);
        string journal = Assert.Single(Directory.GetDirectories(h.Paths.Journal));
        Assert.Equal(WriteJournal.Failed, (string?)Entry(journal)["Status"]);
        Assert.Contains(journal, result.Text);
        Assert.False(h.Lock.IsHeld); // released even when the write threw
        Assert.Equal(2, h.Link.Closed); // the read session and the write session
    }

    [Fact]
    public async Task A_readback_that_differs_is_an_error_and_journaled()
    {
        h.Link.Bank.ReadbackOverride = Presets.Named("Otro");
        var result = await h.Call("write_preset", new { slot = 2, prstPath = h.File("n.prst", Presets.Named("Nuevo")) });
        Assert.True(result.IsError);
        Assert.Contains("no coincide", result.Text);
        string journal = Assert.Single(Directory.GetDirectories(h.Paths.Journal));
        Assert.Equal(WriteJournal.Mismatch, (string?)Entry(journal)["Status"]);
    }

    [Fact]
    public async Task While_the_app_is_connected_the_write_is_refused_and_the_pedal_untouched()
    {
        h.AppHoldsThePedal();
        string lockBefore = File.ReadAllText(h.Lock.OwnerPath);
        var result = await h.Call("write_preset", new { slot = 2, prstPath = h.File("n.prst", Presets.Named("Nuevo")) });
        Assert.True(result.IsError);
        Assert.Contains("La app GP200 está conectada", result.Text);
        Assert.Equal(0, h.Link.Opened);
        Assert.Empty(h.Approver.Requests);
        Assert.Equal(lockBefore, File.ReadAllText(h.Lock.OwnerPath));
        Assert.True(h.App!.IsHeld);
        Assert.Contains("gateway write_preset: refused", Log);
    }

    [Fact]
    public async Task Undo_restores_the_slot_from_the_journal_after_approval_and_reads_it_back()
    {
        byte[] original = h.Link.Bank.Slots[2];
        Json(await h.Call("write_preset", new { slot = 2, prstPath = h.File("n.prst", Presets.Named("Nuevo")) }));
        h.Link.Bank.Calls.Clear();

        var undo = Json(await h.Call("undo_last_write"));
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.True((bool)undo["verified"]!);
        var request = h.Approver.Requests[^1];
        Assert.Contains("Deshacer", request.Title + request.Message);
        Assert.Contains("«Nuevo» -> «Preset 2»", request.Message);
        Assert.Contains((string)undo["journal"]!, request.Message);
        Assert.Equal(["read 2", "read 2", "write 2", "read 2"], h.Link.Bank.Calls); // read, ask with the pedal closed, re-read, write, read back
        Assert.Equal(WriteJournal.Applied, (string?)Entry((string)undo["journal"]!)["Status"]);

        var again = await h.Call("undo_last_write");
        Assert.True(again.IsError);
        Assert.Contains("No hay escrituras del agente para deshacer", again.Text);
    }

    [Fact]
    public async Task A_cancelled_undo_writes_nothing_and_stays_undoable()
    {
        Json(await h.Call("write_preset", new { slot = 2, prstPath = h.File("n.prst", Presets.Named("Nuevo")) }));
        byte[] written = h.Link.Bank.Slots[2];
        h.Approver.Answer = false;
        var undo = await h.Call("undo_last_write");
        Assert.True(undo.IsError);
        Assert.Contains("No se escribió nada", undo.Text);
        Assert.Equal(written, h.Link.Bank.Slots[2]);
        h.Approver.Answer = true;
        Json(await h.Call("undo_last_write"));
    }

    [Fact]
    public async Task Undo_with_an_empty_journal_refuses_without_opening_the_pedal()
    {
        var undo = await h.Call("undo_last_write");
        Assert.True(undo.IsError);
        Assert.Equal(0, h.Link.Opened);
    }
}
