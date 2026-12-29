using System.Text.Json;

namespace NanoVideo.Mcp.Protocol;

public sealed record McpError(string Code, string Message, JsonElement? Details = null);
