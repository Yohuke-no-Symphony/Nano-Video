namespace NanoVideo.Scripting;

internal sealed record ScriptArtifact(ScriptBuild Build, byte[] Image, byte[] Symbols)
{
    public ScriptModule[] Modules { get; init; } = [];
    public ScriptModule[] NativeLibraries { get; init; } = [];
}
