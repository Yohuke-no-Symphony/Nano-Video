using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Automation;

internal sealed record McpDesktopTool(McpToolDefinition Definition, McpAccess Access, Func<McpCall, Task<object>> Handler);
