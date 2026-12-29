using System.Text.Json.Serialization;

namespace NanoVideo.Mcp.Protocol;

public sealed record McpPreferences(int Port = McpPreferences.DEFAULT_PORT, string CreationRequirements = "")
{
    public const int DEFAULT_PORT = 17866;

    public bool Enabled { get; init; } = true;
    public long Revision { get; init; }
    public long RequirementsRevision { get; init; }

    [JsonIgnore]
    public string Endpoint => $"http://127.0.0.1:{Port}/mcp";

    public void Validate()
    {
        if (Port is < 1 or > 65535)
        {
            throw new McpOperationException("invalid_port", "The port must be between 1 and 65535.");
        }
        if (CreationRequirements is null || Revision < 0 || RequirementsRevision < 0)
        {
            throw new McpOperationException("invalid_settings", "The local MCP settings are invalid.");
        }
    }
}
