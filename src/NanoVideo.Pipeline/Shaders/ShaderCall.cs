namespace NanoVideo.Pipeline;

internal readonly record struct ShaderCall(Guid Effect, Guid Node, Guid Material, int Invocation = 0);
