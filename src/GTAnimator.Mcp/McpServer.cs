using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GTAnimator.Automation;

namespace GTAnimator.Mcp;

/// <summary>
/// Model Context Protocol server over stdio (newline-delimited JSON-RPC 2.0). Tool calls go to the running
/// GTAnimator app when there is one, so changes show up live; otherwise they run headless on the game files.
/// </summary>
public sealed class McpServer(TextReader input, TextWriter output)
{
    private static readonly string[] SupportedVersions = ["2025-06-18", "2025-03-26", "2024-11-05"];

    private const string Instructions =
        "GTAnimator edits GTA V animations. Start with `status`. Open something with `load_animation` (a dictionary from `list_animations`, " +
        "e.g. \"anim@amb@nightclub@dancers@crowddance_groups@\") and/or `load_ped`, or begin with `new_animation`. " +
        "Bones can be named loosely (\"right upper arm\", \"left elbow\", \"SKEL_R_Hand\"). " +
        "To pose or move a limb use `rotate_bone` (a turn on top of the current pose) and then verify with `get_bone` or `get_pose`. " +
        "World space: X points to the ped's left, Y to its back, Z up (peds face -Y); with space=world you can say right, left, forward, back, up, down. Angles in degrees, right-hand rule. " +
        "Every edit can be reverted with `undo`. When the GTAnimator app is open, edits appear in it immediately.";

    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly HeadlessWorld _headless = new();
    private ToolSet? _local;
    private ControlClient? _app;

    private ToolSet Local => _local ??= new ToolSet(_headless);


    public static async Task Run()
    {
        var server = new McpServer(Console.In, new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        await server.Serve();
    }

    public async Task Serve()
    {
        var pending = new List<Task>();
        while (await input.ReadLineAsync() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            // Tool calls can take seconds (reading game archives); other requests must not wait behind them.
            var task = Task.Run(() => Handle(line));
            lock (pending)
            {
                pending.RemoveAll(t => t.IsCompleted);
                pending.Add(task);
            }
        }
        Task[] rest;
        lock (pending) rest = pending.ToArray();
        await Task.WhenAll(rest);
    }

    private async Task Handle(string line)
    {
        JsonNode? id = null;
        try
        {
            var message = JsonNode.Parse(line) as JsonObject ?? throw new JsonException("Not an object.");
            id = message["id"]?.DeepClone();
            var method = message["method"]?.GetValue<string>();
            // A message without an id is a notification: nothing is sent back.
            if (method is null || id is null) return;

            var result = method switch
            {
                "initialize" => Initialize(message["params"] as JsonObject),
                "ping" => new JsonObject(),
                "tools/list" => ListTools(),
                "tools/call" => await CallTool(message["params"] as JsonObject),
                _ => throw new RpcException(-32601, $"Method not found: {method}"),
            };
            await Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result });
        }
        catch (JsonException)
        {
            await Send(Error(id, -32700, "Parse error"));
        }
        catch (RpcException e)
        {
            await Send(Error(id, e.Code, e.Message));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            await Send(Error(id, -32603, e.Message));
        }
    }

    private JsonObject Initialize(JsonObject? parameters)
    {
        var requested = parameters?["protocolVersion"]?.GetValue<string>();
        _headless.Preload();
        return new JsonObject
        {
            ["protocolVersion"] = requested is not null && SupportedVersions.Contains(requested) ? requested : SupportedVersions[0],
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = "gtanimator", ["version"] = "0.0.3" },
            ["instructions"] = Instructions,
        };
    }

    private JsonObject ListTools()
    {
        var tools = new JsonArray();
        foreach (var tool in Local.Tools)
            tools.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["inputSchema"] = tool.InputSchema.DeepClone(),
                ["annotations"] = new JsonObject { ["readOnlyHint"] = tool.ReadOnly },
            });
        return new JsonObject { ["tools"] = tools };
    }

    private async Task<JsonObject> CallTool(JsonObject? parameters)
    {
        var name = parameters?["name"]?.GetValue<string>() ?? throw new RpcException(-32602, "Missing tool name.");
        var arguments = parameters["arguments"] as JsonObject;
        try
        {
            // Prefer the running app so the user watches the edit happen; fall back to headless when it is closed.
            _app ??= await ControlClient.Connect();
            JsonNode result;
            try
            {
                result = _app is not null ? await _app.Call(name, arguments) : await Local.Call(name, arguments);
            }
            catch (HttpRequestException) when (_app is not null)
            {
                _app = null;
                result = await Local.Call(name, arguments);
            }
            return Reply(result.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), false);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or InvalidDataException
                                      or FileNotFoundException or KeyNotFoundException or IOException or FormatException)
        {
            return Reply(e.Message, true);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return Reply($"Internal error: {e.Message}", true);
        }
    }

    private static JsonObject Reply(string text, bool isError) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = isError,
    };

    private static JsonObject Error(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    private async Task Send(JsonObject message)
    {
        await _write.WaitAsync();
        try
        {
            await output.WriteLineAsync(message.ToJsonString());
        }
        finally
        {
            _write.Release();
        }
    }

    private sealed class RpcException(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }
}
