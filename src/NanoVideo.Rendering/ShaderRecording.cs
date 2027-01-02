namespace NanoVideo.Rendering;

internal sealed record ShaderRecording(ShaderBatch Batch, ShaderBackend Backend, int Index, bool Readback,
    ShaderResources Resources, IReadOnlyDictionary<string, int>? Targets = null, bool Terminal = true)
{
    // Both modes are nonzero so older native libraries still deliver the output via a copy.
    private const int OUTPUT = 1;
    private const int TERMINAL_OUTPUT = 2;

    internal int OutputMode => !Readback ? 0 :
        OperatingSystem.IsWindows() && Terminal ? TERMINAL_OUTPUT : OUTPUT;
}
