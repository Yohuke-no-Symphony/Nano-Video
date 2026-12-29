namespace NanoVideo.Mcp.Protocol;

public sealed record McpRegistration(int Version, Guid InstanceId, int ProcessId, IReadOnlyList<McpWindow> Windows);
