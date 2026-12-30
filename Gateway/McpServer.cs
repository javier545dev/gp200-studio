// Our own (odd/tasks/agent-gateway.md S1): a minimal Model Context Protocol server over stdio. JSON-RPC 2.0, one message
// per line: initialize, ping, tools/list and tools/call. Nothing else is offered (no resources, prompts or sampling).
// A tools/call runs while the loop keeps reading, so notifications/cancelled can stop a write the human has not
// approved yet (the call still answers, as an error), and closing stdin cancels every call still running. A tools/call
// without id is ignored and one with a null or already running id is rejected: nothing runs.
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

internal sealed class McpServer(GatewayTools tools)
{
    internal const string LatestProtocol = "2025-06-18";
    static readonly string[] Protocols = [LatestProtocol, "2025-03-26", "2024-11-05"];
    internal const string Name = "gp200-gateway", Version = "0.1.0";

    internal async Task RunAsync(TextReader input, TextWriter output, CancellationToken cancel)
    {
        var running = new ConcurrentDictionary<string, CancellationTokenSource>();
        var calls = new List<Task>();
        using var writing = new SemaphoreSlim(1, 1);

        async Task Send(JsonObject? response)
        {
            if (response is null) return;
            await writing.WaitAsync(CancellationToken.None);
            try
            {
                await output.WriteLineAsync(response.ToJsonString());
                await output.FlushAsync(CancellationToken.None);
            }
            finally { writing.Release(); }
        }

        while (!cancel.IsCancellationRequested && await input.ReadLineAsync(cancel) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonObject request;
            try
            {
                if (JsonNode.Parse(line) is not JsonObject parsed) { await Send(Error(null, -32600, "Invalid Request")); continue; }
                request = parsed;
            }
            catch (JsonException) { await Send(Error(null, -32700, "Parse error")); continue; }

            string? method = request["method"] is JsonValue m && m.TryGetValue(out string? text) ? text : null;
            if (method == "notifications/cancelled")
            {
                if (request["params"]?["requestId"] is { } target && running.TryGetValue(target.ToJsonString(), out var call)) call.Cancel();
                continue;
            }
            if (method == "tools/call" && request["id"] is { } id)
            {
                string key = id.ToJsonString();
                var call = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                if (!running.TryAdd(key, call))
                {
                    call.Dispose();
                    await Send(Error(id.DeepClone(), -32600, "Invalid Request: a request with this id is still running"));
                    continue;
                }
                calls.RemoveAll(t => t.IsCompleted);
                calls.Add(Task.Run(async () =>
                {
                    try { await Send(await HandleAsync(request, call.Token)); }
                    finally
                    {
                        running.TryRemove(key, out _);
                        call.Dispose();
                    }
                }, CancellationToken.None));
                continue;
            }
            await Send(await HandleAsync(request));
        }
        // The client is gone (stdin closed): nobody can receive these answers, so a dialog still open closes as a no.
        foreach (var call in running.Values)
        {
            try { call.Cancel(); } catch (ObjectDisposedException) { }
        }
        await Task.WhenAll(calls);
    }

    /// <summary>The response to one message, or null for a notification (no id).</summary>
    internal async Task<JsonObject?> HandleAsync(JsonObject request, CancellationToken cancel = default)
    {
        JsonNode? id = request["id"]?.DeepClone();
        bool notification = !request.ContainsKey("id");
        string? method = request["method"] is JsonValue m && m.TryGetValue(out string? text) ? text : null;
        if (method is null) return notification ? null : Error(id, -32600, "Invalid Request");
        // JSON-RPC ids are strings or numbers; a null id cannot be cancelled nor told apart, so nothing runs.
        if (!notification && id is null) return Error(null, -32600, "Invalid Request: id must be a string or a number");
        var parameters = request["params"] as JsonObject ?? [];

        JsonObject? Reply(JsonNode result) => notification ? null : new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

        switch (method)
        {
            case "initialize":
                string asked = parameters["protocolVersion"] is JsonValue v && v.TryGetValue(out string? version) ? version : LatestProtocol;
                return Reply(new JsonObject
                {
                    ["protocolVersion"] = Protocols.Contains(asked) ? asked : LatestProtocol,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = Name, ["version"] = Version },
                    ["instructions"] = "GP-200 en el escritorio de la persona. Lee con pedal_status, list_slots, read_slot, inventory y backup_full. "
                        + "write_preset y undo_last_write piden aprobación humana en un diálogo de macOS y pueden ser rechazadas. "
                        + "Mientras la app GP200 esté conectada, la pasarela rechaza las llamadas: pide a la persona que cierre la app mientras trabajas.",
                });
            case "ping":
                return Reply(new JsonObject());
            case "tools/list":
                return Reply(new JsonObject
                {
                    ["tools"] = new JsonArray([.. GatewayTools.Definitions.Select(d => (JsonNode)new JsonObject
                    {
                        ["name"] = d.Name,
                        ["description"] = d.Description,
                        ["inputSchema"] = d.InputSchema.DeepClone(),
                    })]),
                });
            case "tools/call":
                if (notification) return null; // a call nobody can receive the answer of runs nothing
                string? name = parameters["name"] is JsonValue n && n.TryGetValue(out string? tool) ? tool : null;
                if (name is null || GatewayTools.Definitions.All(d => d.Name != name))
                    return Error(id, -32602, $"Unknown tool: {name}");
                var arguments = parameters["arguments"] is JsonObject a ? JsonSerializer.SerializeToElement(a) : JsonSerializer.SerializeToElement(new { });
                var result = await tools.CallAsync(name, arguments, cancel);
                return Reply(new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = result.Text }),
                    ["isError"] = result.IsError,
                });
            default:
                return notification ? null : Error(id, -32601, $"Method not found: {method}");
        }
    }

    static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };
}
