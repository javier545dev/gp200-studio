using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// S3, S4, S6 edge cases from the independent verification (odd/tasks/agent-gateway-verify.md D2-D5, D10): readback
/// failures, undo of unverified writes, the full readback comparison, approval with the pedal closed, cancellation.
/// </summary>
public sealed class WriteSafetyTests : IDisposable
{
    readonly Harness h = new();
    public void Dispose() => h.Dispose();

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    static JsonNode Entry(string folder) => JsonNode.Parse(File.ReadAllText(Path.Combine(folder, WriteJournal.EntryFile)))!;
    string Journal => Assert.Single(Directory.GetDirectories(h.Paths.Journal));

    Task<ToolResult> Write(int slot, string name) =>
        h.Call("write_preset", new { slot, prstPath = h.File($"{name}.prst", Presets.Named(name)) });

    [Fact]
    public async Task A_readback_that_throws_after_the_write_is_journaled_unverified_and_can_be_undone()
    {
        byte[] original = h.Link.Bank.Slots[2];
        h.Link.Bank.FailReadback = new IOException("USB caído");
        var result = await Write(2, "Nuevo");
        Assert.True(result.IsError);
        Assert.Contains("no se pudo verificar", result.Text);
        Assert.Contains(Journal, result.Text);
        Assert.Equal(WriteJournal.Unverified, (string?)Entry(Journal)["Status"]);
        Assert.Contains("USB caído", (string?)Entry(Journal)["Error"]);
        Assert.False(h.Lock.IsHeld);

        h.Link.Bank.FailReadback = null;
        var undo = Json(await h.Call("undo_last_write"));
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.Equal(2, (int)undo["slot"]!);
    }

    [Fact]
    public async Task Undo_after_a_mismatched_readback_restores_that_write_and_warns_when_the_slot_differs()
    {
        byte[] original = h.Link.Bank.Slots[2];
        h.Link.Bank.ReadbackOverride = Presets.Named("Otro");
        Assert.True((await Write(2, "Nuevo")).IsError);
        h.Link.Bank.ReadbackOverride = null;
        h.Link.Bank.Slots[2] = Presets.Named("Otro"); // what the pedal really kept

        Json(await h.Call("undo_last_write"));
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.Contains("la posición cambió después de la escritura del agente", h.Approver.Requests[^1].Message);
    }

    [Fact]
    public async Task Undo_after_a_failed_write_targets_that_write_not_an_older_one()
    {
        Json(await Write(1, "Primero"));
        byte[] slotOne = h.Link.Bank.Slots[1];
        h.Link.Bank.FailWrite = new IOException("USB caído");
        Assert.True((await Write(2, "Segundo")).IsError);
        h.Link.Bank.FailWrite = null;

        var undo = Json(await h.Call("undo_last_write"));
        Assert.Equal(2, (int)undo["slot"]!);
        Assert.Equal(slotOne, h.Link.Bank.Slots[1]);
    }

    [Fact]
    public async Task Cancelled_writes_are_never_undone()
    {
        h.Approver.Answer = false;
        Assert.True((await Write(2, "Nuevo")).IsError);
        h.Approver.Answer = true;
        var undo = await h.Call("undo_last_write");
        Assert.True(undo.IsError);
        Assert.Contains("No hay escrituras del agente para deshacer", undo.Text);
    }

    [Fact]
    public async Task The_readback_compares_every_record_not_only_name_and_effects()
    {
        byte[] incoming = Presets.Named("Nuevo"), stored = (byte[])incoming.Clone();
        var control = new PresetDocument(stored).Records.First(r => r.Type == 15);
        stored[control.Offset + 8] ^= 1; // the CTRL assignment mask
        h.Link.Bank.ReadbackOverride = Presets.Resum(stored);

        var result = await h.Call("write_preset", new { slot = 2, prstPath = h.File("n.prst", incoming) });
        Assert.True(result.IsError);
        Assert.Contains("no coincide", result.Text);
        Assert.Equal(WriteJournal.Mismatch, (string?)Entry(Journal)["Status"]);
    }

    [Fact]
    public async Task The_readback_ignores_the_slot_index_the_pedal_stores()
    {
        byte[] incoming = Presets.Named("Nuevo"), stored = (byte[])incoming.Clone();
        var document = new PresetDocument(stored);
        foreach (var record in document.Records.Where(r => r.Type is 2 or 8))
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(stored.AsSpan(record.Offset + 4), 2);
        h.Link.Bank.ReadbackOverride = Presets.Resum(stored);

        var result = Json(await h.Call("write_preset", new { slot = 2, prstPath = h.File("n.prst", incoming) }));
        Assert.True((bool)result["verified"]!);
    }

    [Fact]
    public async Task The_human_is_asked_with_no_pedal_session_open_while_the_lock_stays_held()
    {
        int openDuringDialog = -1;
        bool heldDuringDialog = false;
        h.Approver.During = _ =>
        {
            openDuringDialog = h.Link.Opened - h.Link.Closed;
            heldDuringDialog = h.Lock.IsHeld;
            return Task.CompletedTask;
        };
        Json(await Write(2, "Nuevo"));
        Assert.Equal(0, openDuringDialog);
        Assert.True(heldDuringDialog);
        Assert.Equal(["read 2", "read 2", "write 2", "read 2"], h.Link.Bank.Calls);
        Assert.Equal(2, h.Link.Opened);
        Assert.Equal(2, h.Link.Closed);
    }

    [Fact]
    public async Task A_slot_changed_on_the_pedal_during_the_dialog_is_refused_and_nothing_is_written()
    {
        byte[] changed = Presets.Named("Tocado");
        h.Approver.During = _ => { h.Link.Bank.Slots[2] = changed; return Task.CompletedTask; };
        var result = await Write(2, "Nuevo");
        Assert.True(result.IsError);
        Assert.Contains("cambió mientras", result.Text);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(changed, h.Link.Bank.Slots[2]);
        Assert.Equal(WriteJournal.Changed, (string?)Entry(Journal)["Status"]);
    }

    [Fact]
    public async Task A_call_cancelled_by_the_agent_during_the_dialog_writes_nothing_even_if_approved()
    {
        using var cancel = new CancellationTokenSource();
        h.Approver.During = _ => { cancel.Cancel(); return Task.CompletedTask; };
        var result = await h.Tools.CallAsync("write_preset",
            System.Text.Json.JsonSerializer.SerializeToElement(new { slot = 2, prstPath = h.File("n.prst", Presets.Named("Nuevo")) }), cancel.Token);
        Assert.True(result.IsError);
        Assert.Contains("canceló", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(WriteJournal.Cancelled, (string?)Entry(Journal)["Status"]);
    }

    [Fact]
    public async Task When_osascript_cannot_start_write_preset_writes_nothing()
    {
        using var harness = new Harness(new OsascriptApprover((_, _, _) => throw new System.ComponentModel.Win32Exception("osascript no existe")));
        var result = await harness.Call("write_preset", new { slot = 2, prstPath = harness.File("n.prst", Presets.Named("Nuevo")) });
        Assert.True(result.IsError);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.False(harness.Link.Bank.Wrote);
        string journal = Assert.Single(Directory.GetDirectories(harness.Paths.Journal));
        Assert.Equal(WriteJournal.Cancelled, (string?)Entry(journal)["Status"]);
    }

    [Fact]
    public async Task Unknown_arguments_are_rejected_before_anything_is_opened()
    {
        var result = await h.Call("write_preset", new { slot = 2, prstPath = h.File("n.prst", Presets.Named("Nuevo")), force = true });
        Assert.True(result.IsError);
        Assert.Contains("«force»", result.Text);
        Assert.Equal(0, h.Link.Opened);
        Assert.Empty(h.Approver.Requests);

        var status = await h.Call("pedal_status", new { verbose = 1 });
        Assert.True(status.IsError);
        Assert.Equal(0, h.Link.Opened);
    }
}
