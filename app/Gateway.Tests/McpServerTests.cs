using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>S1 and S6: MCP over stdio (JSON-RPC 2.0) and the closed tool list.</summary>
public sealed class McpServerTests : IDisposable
{
    readonly Harness harness = new();
    public void Dispose() => harness.Dispose();

    McpServer Server => new(harness.Tools);

    static JsonObject Request(int id, string method, object? parameters = null) =>
        JsonSerializer.SerializeToNode(new { jsonrpc = "2.0", id, method, @params = parameters ?? new { } })!.AsObject();

    [Fact]
    public async Task Initialize_answers_the_protocol_version_the_tools_capability_and_the_server_name()
    {
        var response = await Server.HandleAsync(Request(1, "initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "t", version = "1" } }));
        Assert.Equal("2.0", (string?)response!["jsonrpc"]);
        Assert.Equal(1, (int)response["id"]!);
        var result = response["result"]!;
        Assert.Equal("2025-06-18", (string?)result["protocolVersion"]);
        Assert.NotNull(result["capabilities"]!["tools"]);
        Assert.Equal("gp200-gateway", (string?)result["serverInfo"]!["name"]);
    }

    [Fact]
    public async Task An_unknown_protocol_version_gets_the_latest_supported_one()
    {
        var response = await Server.HandleAsync(Request(1, "initialize", new { protocolVersion = "1999-01-01" }));
        Assert.Equal(McpServer.LatestProtocol, (string?)response!["result"]!["protocolVersion"]);
    }

    [Fact]
    public async Task Tools_list_offers_exactly_the_guarded_tools_and_nothing_raw()
    {
        var response = await Server.HandleAsync(Request(2, "tools/list"));
        var tools = response!["result"]!["tools"]!.AsArray();
        var names = tools.Select(t => (string)t!["name"]!).Order().ToArray();
        Assert.Equal(["audition_drums", "backup_full", "build_drum_pattern", "create_scenes", "drums_revert", "edit_preset", "inventory", "list_concerts", "list_drum_library", "list_slots", "live_revert", "live_set", "load_concert", "load_setlist", "load_song", "move_preset", "pedal_status", "read_concert", "read_drums", "read_footswitch", "read_preset", "read_scenes", "read_settings", "read_slot", "rename_preset", "reorder_chain", "save_drum_pattern", "set_block_model", "set_block_resource", "set_footswitch", "set_setting", "swap_presets", "undo_last_write", "upload_ir", "upload_nam", "upload_snaptone", "write_preset", "write_scene"], names);
        foreach (var tool in tools)
        {
            Assert.Equal("object", (string?)tool!["inputSchema"]!["type"]);
            Assert.False(string.IsNullOrWhiteSpace((string?)tool["description"]));
        }
        // S6: no raw MIDI, firmware flashing or FX Lab in this version.
        Assert.DoesNotContain(names, n => n.Contains("midi", StringComparison.OrdinalIgnoreCase) || n.Contains("firmware", StringComparison.OrdinalIgnoreCase)
            || n.Contains("fx", StringComparison.OrdinalIgnoreCase) || n.Contains("sysex", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Tools_call_wraps_the_result_as_text_content()
    {
        var response = await Server.HandleAsync(Request(3, "tools/call", new { name = "list_slots", arguments = new { } }));
        var result = response!["result"]!;
        Assert.False((bool)result["isError"]!);
        var text = (string)result["content"]![0]!["text"]!;
        Assert.Equal(256, JsonNode.Parse(text)!["slots"]!.AsArray().Count);
    }

    [Fact]
    public async Task A_refusal_is_a_tool_error_with_its_reason_not_a_protocol_error()
    {
        harness.AppHoldsThePedal();
        var response = await Server.HandleAsync(Request(4, "tools/call", new { name = "list_slots", arguments = new { } }));
        var result = response!["result"]!;
        Assert.True((bool)result["isError"]!);
        Assert.Contains("app", (string)result["content"]![0]!["text"]!);
        Assert.Equal(0, harness.Link.Opened);
    }

    [Fact]
    public async Task Unknown_tool_unknown_method_and_notifications()
    {
        var unknownTool = await Server.HandleAsync(Request(5, "tools/call", new { name = "send_midi", arguments = new { } }));
        Assert.Equal(-32602, (int)unknownTool!["error"]!["code"]!);
        var unknownMethod = await Server.HandleAsync(Request(6, "resources/list"));
        Assert.Equal(-32601, (int)unknownMethod!["error"]!["code"]!);
        var notification = JsonSerializer.SerializeToNode(new { jsonrpc = "2.0", method = "notifications/initialized" })!.AsObject();
        Assert.Null(await Server.HandleAsync(notification));
        Assert.Equal(0, harness.Link.Opened);
    }

    [Fact]
    public async Task A_tools_call_without_id_is_ignored_and_runs_nothing()
    {
        var call = JsonSerializer.SerializeToNode(new { jsonrpc = "2.0", method = "tools/call", @params = new { name = "list_slots", arguments = new { } } })!.AsObject();
        Assert.Null(await Server.HandleAsync(call));
        Assert.Equal(0, harness.Link.Opened);
    }

    [Fact]
    public async Task Run_honors_notifications_cancelled_while_the_human_is_still_deciding()
    {
        var input = new BlockingInput();
        harness.Approver.During = async cancel =>
        {
            input.Add("""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":7,"reason":"timeout"}}""");
            try { await Task.Delay(TimeSpan.FromSeconds(10), cancel); } catch (OperationCanceledException) { }
        };
        string prst = harness.File("n.prst", Presets.Named("Nuevo"));
        input.Add(Request(7, "tools/call", new { name = "write_preset", arguments = new { slot = 2, prstPath = prst } }).ToJsonString());
        var output = new StringWriter();
        var run = Server.RunAsync(input, output, CancellationToken.None);
        await harness.WaitUntil(() => harness.Approver.Requests.Count == 1);
        await Task.Delay(50);
        input.End();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(harness.Link.Bank.Wrote);
        string line = Assert.Single(output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
        var result = JsonNode.Parse(line)!["result"]!;
        Assert.True((bool)result["isError"]!);
        Assert.Contains("canceló", (string)result["content"]![0]!["text"]!);
    }

    /// <summary>stdin that stays open until <see cref="End"/>, like a real MCP client.</summary>
    sealed class BlockingInput : TextReader
    {
        readonly System.Threading.Channels.Channel<string?> lines = System.Threading.Channels.Channel.CreateUnbounded<string?>();
        public void Add(string line) => lines.Writer.TryWrite(line);
        public void End() => lines.Writer.TryWrite(null);
        public override async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) => await lines.Reader.ReadAsync(cancellationToken);
        public override Task<string?> ReadLineAsync() => ReadLineAsync(CancellationToken.None).AsTask();
    }

    [Fact]
    public async Task Run_reads_one_message_per_line_and_writes_one_response_per_request()
    {
        string input = string.Join("\n",
            Request(1, "initialize").ToJsonString(),
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            "{not json",
            Request(2, "ping").ToJsonString()) + "\n";
        var output = new StringWriter();
        await Server.RunAsync(new StringReader(input), output, CancellationToken.None);
        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Equal(1, (int)JsonNode.Parse(lines[0])!["id"]!);
        Assert.Equal(-32700, (int)JsonNode.Parse(lines[1])!["error"]!["code"]!);
        Assert.Equal(2, (int)JsonNode.Parse(lines[2])!["id"]!);
        Assert.NotNull(JsonNode.Parse(lines[2])!["result"]);
    }
}
