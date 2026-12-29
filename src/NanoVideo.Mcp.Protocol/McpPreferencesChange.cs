namespace NanoVideo.Mcp.Protocol;

public sealed record McpPreferencesChange(McpPreferences Expected, McpPreferences Value);
