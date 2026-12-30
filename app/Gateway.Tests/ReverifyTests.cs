using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// Residual defects of the second independent verification (odd/tasks/agent-gateway-reverify.md N1-N11): a write
/// interrupted mid-way stays undoable, cancellation is honored up to the write and reported as the agent's, undo checks
/// models, protocol edge cases, real paths, and journal order independent of the local clock.
/// </summary>
public sealed class ReverifyTests : IDisposable
{
    readonly Harness h = new();
    public void Dispose() => h.Dispose();

    static JsonNode Entry(string folder) => JsonNode.Parse(File.ReadAllText(Path.Combine(folder, WriteJournal.EntryFile)))!;
    string Journal => Assert.Single(Directory.GetDirectories(h.Paths.Journal));

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    Task<ToolResult> Write(int slot, string name, CancellationToken cancel = default) =>
        h.Tools.CallAsync("write_preset", JsonSerializer.SerializeToElement(new { slot, prstPath = h.File($"{name}.prst", Presets.Named(name)) }), cancel);

    // ---------- N1 ----------

    [Fact]
    public async Task N1_the_entry_says_escribiendo_while_the_write_runs()
    {
        string? during = null;
        h.Link.Bank.OnWrite = () => during = (string?)Entry(Journal)["Status"];
        Json(await Write(2, "Nuevo"));
        Assert.Equal(WriteJournal.Writing, during);
        Assert.Equal(WriteJournal.Applied, (string?)Entry(Journal)["Status"]);
    }

    [Fact]
    public void N1_a_write_interrupted_while_escribiendo_is_undoable_and_a_pending_one_is_not()
    {
        var journal = new WriteJournal(h.Paths.Journal);
        string pending = journal.Begin(WriteJournal.Write, 2, Presets.Named("A"), Presets.Named("B"), "x.prst", new DateTime(2026, 12, 29, 10, 0, 0));
        Assert.Null(journal.LastUndoable());
        string killed = journal.Begin(WriteJournal.Write, 1, Presets.Named("C"), Presets.Named("D"), "y.prst", new DateTime(2026, 12, 29, 10, 0, 1));
        journal.MarkWriting(killed);
        Assert.Equal(WriteJournal.Writing, (string?)Entry(killed)["Status"]);
        Assert.Equal(killed, journal.LastUndoable());
        Assert.Equal(WriteJournal.Pending, (string?)Entry(pending)["Status"]);
    }

    [Fact]
    public async Task N1_undo_restores_a_write_the_gateway_never_finished()
    {
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();
        var journal = new WriteJournal(h.Paths.Journal);
        string killed = journal.Begin(WriteJournal.Write, 2, original, Presets.Named("Medio"), "x.prst", new DateTime(2026, 12, 29, 9, 0, 0));
        journal.MarkWriting(killed);
        h.Link.Bank.Slots[2] = Presets.Named("Medio"); // the pedal got the write before the process died

        Json(await h.Call("undo_last_write"));
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.True((bool)Entry(killed)["Undone"]!);
    }

    // ---------- N2 ----------

    [Fact]
    public async Task N2_stdin_closing_cancels_a_call_waiting_for_the_human_and_nothing_is_written()
    {
        h.Approver.During = async cancel =>
        {
            try { await Task.Delay(TimeSpan.FromSeconds(10), cancel); } catch (OperationCanceledException) { }
        };
        string prst = h.File("n.prst", Presets.Named("Nuevo"));
        string input = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 3, method = "tools/call", @params = new { name = "write_preset", arguments = new { slot = 2, prstPath = prst } } }) + "\n";
        var output = new StringWriter();
        var watch = Stopwatch.StartNew();
        await new McpServer(h.Tools).RunAsync(new StringReader(input), output, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.False(h.Link.Bank.Wrote);
        string line = Assert.Single(output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("canceló", (string)JsonNode.Parse(line)!["result"]!["content"]![0]!["text"]!);
    }

    // ---------- N3 ----------

    [Fact]
    public async Task N3_a_cancel_during_the_reconnect_after_approval_writes_nothing()
    {
        using var cancel = new CancellationTokenSource();
        h.Link.OnOpen = n => { if (n == 2) cancel.Cancel(); };
        var result = await Write(2, "Nuevo", cancel.Token);
        Assert.True(result.IsError);
        Assert.Contains("El agente canceló", result.Text);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(WriteJournal.Cancelled, (string?)Entry(Journal)["Status"]);
    }

    // ---------- N4 ----------

    [Fact]
    public async Task N4_a_cancel_that_closes_the_dialog_is_reported_as_the_agents_not_a_human_no()
    {
        using var cancel = new CancellationTokenSource();
        h.Approver.Answer = false;
        h.Approver.During = _ => { cancel.Cancel(); return Task.CompletedTask; };
        var result = await Write(2, "Nuevo", cancel.Token);
        Assert.True(result.IsError);
        Assert.Contains("El agente canceló", result.Text);
        Assert.DoesNotContain("La persona no aprobó", result.Text);
        Assert.Equal("cancelada por el agente", (string?)Entry(Journal)["Error"]);
        Assert.False(h.Link.Bank.Wrote);
    }

    // ---------- N5 ----------

    [Fact]
    public async Task N5_undo_refuses_a_backup_with_models_the_current_catalog_lacks()
    {
        h.Link.Bank.Slots[2] = Presets.WithUnknownModel("Raro", 3);
        Json(await Write(2, "Nuevo"));
        var undo = await h.Call("undo_last_write");
        Assert.True(undo.IsError);
        Assert.Contains("catálogo", undo.Text);
        Assert.Contains("No se escribió nada", undo.Text);
        Assert.Single(h.Approver.Requests);
        Assert.Single(h.Link.Bank.Calls, c => c.StartsWith("write", StringComparison.Ordinal));
    }

    // ---------- N6 ----------

    [Fact]
    public async Task N6_a_lock_that_cannot_be_taken_refuses_with_a_clear_message_and_opens_nothing()
    {
        string file = h.File("no-es-carpeta", [1]);
        using var broken = new PedalLock(Path.Combine(file, "pedal.lock"));
        var tools = new GatewayTools(h.Link, broken, h.Approver, h.Paths, () => h.Now);
        var result = await tools.CallAsync("list_slots", JsonSerializer.SerializeToElement(new { }));
        Assert.True(result.IsError);
        Assert.Contains("No se puede bloquear la pedalera", result.Text);
        Assert.Equal(0, h.Link.Opened);
    }

    // ---------- N8 ----------

    [Fact]
    public async Task N8_a_tools_call_with_a_null_id_is_rejected_and_runs_nothing()
    {
        var call = JsonNode.Parse("""{"jsonrpc":"2.0","id":null,"method":"tools/call","params":{"name":"list_slots","arguments":{}}}""")!.AsObject();
        var response = await new McpServer(h.Tools).HandleAsync(call);
        Assert.Equal(-32600, (int)response!["error"]!["code"]!);
        Assert.Equal(0, h.Link.Opened);
    }

    [Fact]
    public async Task N8_a_duplicate_in_flight_id_is_rejected_and_runs_nothing()
    {
        var input = new LineInput();
        var started = new TaskCompletionSource();
        h.Approver.During = async cancel =>
        {
            started.TrySetResult();
            try { await Task.Delay(TimeSpan.FromSeconds(10), cancel); } catch (OperationCanceledException) { }
        };
        string prst = h.File("n.prst", Presets.Named("Nuevo"));
        input.Add(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 7, method = "tools/call", @params = new { name = "write_preset", arguments = new { slot = 2, prstPath = prst } } }));
        var output = new StringWriter();
        var run = new McpServer(h.Tools).RunAsync(input, output, CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        int opened = h.Link.Opened;
        input.Add(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 7, method = "tools/call", @params = new { name = "list_slots", arguments = new { } } }));
        await h.WaitUntil(() => output.ToString().Contains("-32600"));
        Assert.Equal(opened, h.Link.Opened);
        input.End();
        await run.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.False(h.Link.Bank.Wrote);
        Assert.DoesNotContain("read-all", h.Link.Bank.Calls);
    }

    sealed class LineInput : TextReader
    {
        readonly System.Threading.Channels.Channel<string?> lines = System.Threading.Channels.Channel.CreateUnbounded<string?>();
        public void Add(string line) => lines.Writer.TryWrite(line);
        public void End() => lines.Writer.TryWrite(null);
        public override async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) => await lines.Reader.ReadAsync(cancellationToken);
        public override Task<string?> ReadLineAsync() => ReadLineAsync(CancellationToken.None).AsTask();
    }

    // ---------- N9 ----------

    [Fact]
    public async Task N9_read_slot_refuses_a_symlink_inside_home_that_points_outside()
    {
        string outside = Path.Combine(Path.GetTempPath(), $"gp200-outside-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outside);
        try
        {
            string link = Path.Combine(h.Folder, "salida");
            Directory.CreateSymbolicLink(link, outside);
            var result = await h.Call("read_slot", new { slot = 1, folder = Path.Combine(link, "presets") });
            Assert.True(result.IsError);
            Assert.Contains("carpeta personal", result.Text);
            Assert.Empty(Directory.GetFileSystemEntries(outside));
            Assert.Equal(0, h.Link.Opened);
        }
        finally { Directory.Delete(outside, true); }
    }

    [Fact]
    public async Task N9_read_slot_still_accepts_a_symlink_that_stays_inside_home()
    {
        string inside = Path.Combine(h.Folder, "real");
        Directory.CreateDirectory(inside);
        Directory.CreateSymbolicLink(Path.Combine(h.Folder, "atajo"), inside);
        var result = Json(await h.Call("read_slot", new { slot = 1, folder = Path.Combine(h.Folder, "atajo") }));
        Assert.Single(Directory.GetFiles(inside, "*.prst"));
        Assert.NotNull(result["path"]);
    }

    [Fact]
    public async Task N9_write_preset_refuses_a_prst_that_is_not_a_regular_file()
    {
        string fifo = Path.Combine(h.Folder, "tubo.prst");
        using (var mk = Process.Start("mkfifo", fifo)) mk.WaitForExit();
        Assert.True(File.Exists(fifo));
        var call = Task.Run(() => h.Call("write_preset", new { slot = 2, prstPath = fifo }));
        var done = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(5)));
        if (done != call)
        {
            await using var unblock = new FileStream(fifo, FileMode.Open, FileAccess.Write); // let the blocked read end
        }
        Assert.Same(call, done);
        var result = await call;
        Assert.True(result.IsError);
        Assert.Contains("No se escribió nada", result.Text);
        Assert.Equal(0, h.Link.Opened);
    }

    // ---------- N10 ----------

    [Fact]
    public async Task N10_undo_targets_the_newest_write_even_when_the_local_clock_went_back()
    {
        byte[] slot1 = (byte[])h.Link.Bank.Slots[1].Clone();
        h.Now = new DateTime(2026, 11, 1, 1, 50, 0); // 01:50 before the DST fall-back
        Json(await Write(2, "Primero"));
        h.Now = new DateTime(2026, 11, 1, 1, 10, 0); // 01:10 again, one real hour later
        Json(await Write(1, "Segundo"));

        var undo = Json(await h.Call("undo_last_write"));
        Assert.Equal(1, (int)undo["slot"]!);
        Assert.Equal(slot1, h.Link.Bank.Slots[1]);
        Assert.Equal("Primero", new PresetDocument(h.Link.Bank.Slots[2]).Name);
    }
}
