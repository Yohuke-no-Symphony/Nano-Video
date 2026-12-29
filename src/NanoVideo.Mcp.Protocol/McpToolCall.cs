using System.Text.Json;

namespace NanoVideo.Mcp.Protocol;

public sealed record McpToolCall(string ClientId, string Name, JsonElement Arguments);
