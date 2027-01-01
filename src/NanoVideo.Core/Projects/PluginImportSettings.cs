namespace NanoVideo.Core.Projects;

/// <summary>User-selected compatibility constraints and the format read from the binary header.</summary>
public sealed record PluginImportSettings
{
    public bool AutoReference { get; init; } = true;
    public string OperatingSystem { get; init; } = "Any";
    public string Cpu { get; init; } = "Any";
    public bool Managed { get; init; } = true;
    public string BinaryCpu { get; init; } = "Any";
    public string BinarySystem { get; init; } = "Any";
    public string? AssemblyName { get; init; }
    public string? Version { get; init; }
    public string? ContentHash { get; init; }
}
