using GTAnimator.Mcp;

// MCP uses stdout for protocol messages only; anything else must go to stderr.
await McpServer.Run();
