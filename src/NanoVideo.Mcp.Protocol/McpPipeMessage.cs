using System.Text.Json;

namespace NanoVideo.Mcp.Protocol;

internal sealed record McpPipeMessage(Guid Id, string? Method, JsonElement? Data = null, McpError? Error = null);
