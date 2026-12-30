// Our own (odd/tasks/agent-gateway.md S1): a minimal Model Context Protocol server over stdio. JSON-RPC 2.0, one message
// per line: initialize, ping, tools/list and tools/call. Nothing else is offered (no resources, prompts or sampling).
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
        while (!cancel.IsCancellationRequested && await input.ReadLineAsync(cancel) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonObject? response;
            try
            {
                response = JsonNode.Parse(line) is JsonObject request ? await HandleAsync(request) : Error(null, -32600, "Invalid Request");
            }
            catch (JsonException) { response = Error(null, -32700, "Parse error"); }
            if (response is null) continue;
            await output.WriteLineAsync(response.ToJsonString());
            await output.FlushAsync(cancel);
        }
    }

    /// <summary>The response to one message, or null for a notification (no id).</summary>
    internal async Task<JsonObject?> HandleAsync(JsonObject request)
    {
        JsonNode? id = request["id"]?.DeepClone();
        bool notification = !request.ContainsKey("id");
        string? method = request["method"] is JsonValue m && m.TryGetValue(out string? text) ? text : null;
        if (method is null) return notification ? null : Error(id, -32600, "Invalid Request");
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
                        + "Mientras la app GP200 esté conectada, la pasarela rechaza las llamadas: pide a la persona que la desconecte.",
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
                string? name = parameters["name"] is JsonValue n && n.TryGetValue(out string? tool) ? tool : null;
                if (name is null || GatewayTools.Definitions.All(d => d.Name != name))
                    return notification ? null : Error(id, -32602, $"Unknown tool: {name}");
                var arguments = parameters["arguments"] is JsonObject a ? JsonSerializer.SerializeToElement(a) : JsonSerializer.SerializeToElement(new { });
                var result = await tools.CallAsync(name, arguments);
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
