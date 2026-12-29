using System.Text.Json;

namespace NanoVideo.Mcp.Protocol;

public sealed record McpToolResult(JsonElement Data, McpImage[]? Images = null)
{
    public static McpToolResult From<T>(T value) => new(JsonSerializer.SerializeToElement(value, McpJson.Options));
}
