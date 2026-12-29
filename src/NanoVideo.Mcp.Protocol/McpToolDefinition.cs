using System.Text.Json;

namespace NanoVideo.Mcp.Protocol;

public sealed record McpToolDefinition(string Name, string Description, JsonElement InputSchema, bool ReadOnly,
    bool Destructive = false, bool LongRunning = false, bool SessionOptional = false);
