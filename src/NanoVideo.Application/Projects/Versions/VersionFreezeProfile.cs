namespace NanoVideo.Application.Projects;

/// <summary>Per-job snapshot diagnostics. Overlapping tasks include both elapsed work and time spent waiting for it.</summary>
public sealed class VersionFreezeProfile
{
    public double RefreshMs { get; set; }
    public double EditorCompileMs { get; set; }
    public bool? EditorCacheHit { get; set; }
    public double VariantsMs { get; set; }
    public double DependenciesMs { get; internal set; }
    public double MaterializeMs { get; internal set; }
    public int ClonedFiles { get; internal set; }
    public int CopiedFiles { get; internal set; }
    public double CloneMs { get; internal set; }
    public double CopyMs { get; internal set; }
    public double SerializeMs { get; internal set; }
    public double VerifyMs { get; internal set; }
    public double RuntimeCompileMs { get; set; }
    public double RuntimeWaitMs { get; set; }
    public bool RuntimeOverlapped { get; set; }
}
