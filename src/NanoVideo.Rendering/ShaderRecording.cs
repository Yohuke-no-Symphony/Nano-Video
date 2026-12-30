namespace NanoVideo.Rendering;

internal sealed record ShaderRecording(nint Batch, ShaderBackend Backend, int Index, bool Readback,
    ShaderResources Resources, IReadOnlyDictionary<string, int>? Targets = null);
