using System.Text.Json;

namespace NanoVideo.Mcp.Protocol;

public class McpOperationException(string code, string message, JsonElement? details = null) : Exception(message)
{
    public JsonElement? Details { get; } = details;
    public string Code { get; } = code;
}
