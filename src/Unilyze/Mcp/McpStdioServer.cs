using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Unilyze.Mcp;

internal static class McpStdioServer
{
    public static void Run()
    {
        var handlers = new McpToolHandlers();
        var stdin = Console.OpenStandardInput();
        using var reader = new StreamReader(stdin);
        var stdout = Console.Out;

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            JsonNode? root;
            try
            {
                root = JsonNode.Parse(line);
            }
            catch (JsonException ex)
            {
                McpJsonRpc.WriteError(stdout, id: null, -32700, $"Parse error: {ex.Message}");
                continue;
            }

            if (root is not JsonObject obj)
            {
                McpJsonRpc.WriteError(stdout, id: null, -32600, "Invalid Request");
                continue;
            }

            HandleMessage(obj, handlers, stdout);
        }
    }

    static void HandleMessage(JsonObject message, McpToolHandlers handlers, TextWriter stdout)
    {
        var id = message["id"];
        if (!TryGetString(message["method"], out var method))
        {
            McpJsonRpc.WriteError(stdout, id, -32600, "Invalid Request: method must be a string");
            return;
        }

        // A message without an id is a notification, which must not be answered.
        if (!message.ContainsKey("id"))
            return;

        switch (method)
        {
            case "initialize":
                HandleInitialize(message, id, stdout);
                break;
            case "ping":
                McpJsonRpc.WriteResponse(stdout, id, new JsonObject());
                break;
            case "tools/list":
                McpJsonRpc.WriteResponse(stdout, id, McpToolSchemas.BuildToolsList());
                break;
            case "tools/call":
                HandleToolCall(message, handlers, id, stdout);
                break;
            default:
                McpJsonRpc.WriteError(stdout, id, -32601, $"Method not found: {method}");
                break;
        }
    }

    static bool TryGetString(JsonNode? node, [NotNullWhen(true)] out string? value)
    {
        value = null;
        return node is JsonValue json && json.TryGetValue(out value);
    }

    static void HandleInitialize(JsonObject message, JsonNode? id, TextWriter stdout)
    {
        if (id is null)
        {
            McpJsonRpc.WriteError(stdout, null, -32600, "Invalid Request: initialize requires id");
            return;
        }

        McpJsonRpc.WriteResponse(stdout, id, McpJsonRpc.BuildInitializeResult());
    }

    static void HandleToolCall(JsonObject message, McpToolHandlers handlers, JsonNode? id, TextWriter stdout)
    {
        if (id is null)
        {
            McpJsonRpc.WriteError(stdout, null, -32600, "Invalid Request: tools/call requires id");
            return;
        }

        var @params = message["params"] as JsonObject;
        if (!TryGetString(@params?["name"], out var name) || name.Length == 0)
        {
            McpJsonRpc.WriteError(stdout, id, -32602, "Invalid params: missing tool name");
            return;
        }

        JsonElement? arguments = null;
        if (@params?["arguments"] is JsonObject argsObject)
            arguments = JsonDocument.Parse(argsObject.ToJsonString()).RootElement;

        var toolArgs = McpToolArgs.From(arguments);
        var result = handlers.Call(name, toolArgs);
        McpJsonRpc.WriteResponse(stdout, id, McpJsonRpc.BuildToolCallResult(result));
    }
}
