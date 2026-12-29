namespace NanoVideo.Mcp.Protocol;

public sealed record McpDesktopHello(McpRegistration Registration, IReadOnlyList<McpToolDefinition> Tools);
