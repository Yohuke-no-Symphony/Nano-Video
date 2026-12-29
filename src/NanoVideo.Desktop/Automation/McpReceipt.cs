using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Automation;

internal sealed record McpReceipt(string Digest, Task<McpToolResult>? Reply, DateTimeOffset CreatedAt);
