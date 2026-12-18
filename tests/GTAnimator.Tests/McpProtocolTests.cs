using System.Text.Json.Nodes;
using GTAnimator.Mcp;
using Xunit;

namespace GTAnimator.Tests;

public class McpProtocolTests
{
    /// <summary>Feeds the lines to a server and returns the replies by request id.</summary>
    private static async Task<Dictionary<int, JsonObject>> Talk(params string[] lines)
    {
        var output = new StringWriter();
        await new McpServer(new StringReader(string.Join('\n', lines)), output).Serve();
        return output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonNode.Parse(l)!.AsObject()).ToDictionary(r => r["id"]?.GetValue<int>() ?? -1);
    }

    [Fact]
    public async Task HandshakeAndToolListFollowTheProtocol()
    {
        var replies = await Talk(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":3,"method":"ping"}""");

        Assert.Equal(3, replies.Count);
        Assert.Equal("2025-03-26", replies[1]["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.NotNull(replies[1]["result"]!["capabilities"]!["tools"]);
        var tools = replies[2]["result"]!["tools"]!.AsArray();
        Assert.Contains(tools, t => t!["name"]!.GetValue<string>() == "rotate_bone");
        foreach (var tool in tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(tool!["description"]!.GetValue<string>()));
            Assert.Equal("object", tool["inputSchema"]!["type"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task ToolErrorsComeBackAsResultsAndUnknownMethodsAsRpcErrors()
    {
        var replies = await Talk(
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"rotate_bone","arguments":{"bone":"right arm","axis":"x","degrees":90}}}""",
            """{"jsonrpc":"2.0","id":2,"method":"nope"}""",
            """not json""");

        Assert.True(replies[1]["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("No skeleton", replies[1]["result"]!["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(-32601, replies[2]["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32700, replies[-1]["error"]!["code"]!.GetValue<int>());
    }
}
