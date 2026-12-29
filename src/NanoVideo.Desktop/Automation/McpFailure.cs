using System.Text.Json;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Automation;

internal sealed class McpFailure(string code, string message, object? details = null) : McpOperationException(
    code, message, details is null ? null : JsonSerializer.SerializeToElement(details, McpJson.Options));
