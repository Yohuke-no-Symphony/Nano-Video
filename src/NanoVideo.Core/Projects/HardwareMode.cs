namespace NanoVideo.Core.Projects;

/// <summary>Selects the processor for a media operation. Only automatic mode allows fallback during initialization.</summary>
public enum HardwareMode
{
    Auto,
    Cpu,
    Gpu
}
