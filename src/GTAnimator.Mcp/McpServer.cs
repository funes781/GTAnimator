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
        "GTAnimator edits GTA V animations. To make a new one: " +
        "1) `load_ped` (e.g. mp_m_freemode_01, so there is a body to look at), 2) `new_animation` with the length in frames, " +
        "3) `describe_ped` for the measurements, 4) `animate` with a few key poses: say where the hands and feet go and which way the palms face, " +
        "not joint angles, 5) read the problems it reports and look at the result with `render` (several views; focus on a hand or the head for details), " +
        "6) fix the key poses and call `animate` again, 7) `save_project`. " +
        "Do not add walking unless the user asks for it: an animation about a prop or a gesture (carrying, holding, phoning, smoking) is made standing. " +
        "If it is not clear whether the player walks during it, ASK. For a player who walks on their own, animate with `only` (e.g. [\"right_arm\"]), so the game's movement keeps playing (in FiveM: TaskPlayAnim flag 49). " +
        "Never key a walk or run by hand: `load_animation` move_m@generic (clip \"walk\" or \"run\") and put your arms on it with `animate` and `only` (foot slides reported on a walk of the game are normal: leave the legs alone). " +
        "For something carried or held use `list_props` and `attach_prop` after posing the hands. " +
        "For something held from below (a TV under the arm, a tray), give the hand the shape \"hook\" with fingers down and the palm towards the object, " +
        "read the knuckles (`get_pose` with all, SKEL_R_Finger10 to 40) and place the object so its lower edge rests on them; then look at it with `render`, not only at `check_animation`. " +
        "To crouch, jump, lie down or hang, move or turn the bone \"pelvis\" in `animate` (it carries the whole body) and use `plant_feet` when the feet stay put. " +
        "Hand and foot directions are always the world's, also when the ped is turned over. " +
        "Good animation: start and end relaxed, ease in and out (the default), let the head and torso move a little with the arms, " +
        "offset the wrist and head by a few frames, keep elbows slightly out from the body, and keep feet planted when the body moves. " +
        "To change an existing animation (`load_animation` from `list_animations`, or `load_project`) use `rotate_bone` for offsets and `animate` for new poses in a frame range. " +
        "Bones can be named loosely (\"right upper arm\", \"left elbow\", \"SKEL_R_Hand\"). " +
        "Right, left and forward are always the ped's own; positions have X to the ped's left, Y to its back, Z up. Angles in degrees. " +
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
            ["serverInfo"] = new JsonObject { ["name"] = "gtanimator", ["version"] = "0.0.4" },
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
            // A picture travels as image content, so the model can look at it, not as a long text.
            string? image = null;
            if (result is JsonObject fields && fields.TryGetPropertyValue(ToolSet.ImageField, out var picture))
            {
                image = picture?.GetValue<string>();
                fields.Remove(ToolSet.ImageField);
            }
            var reply = Reply(result.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), false);
            if (image is not null)
                reply["content"]!.AsArray().Add(new JsonObject { ["type"] = "image", ["data"] = image, ["mimeType"] = "image/png" });
            return reply;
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
