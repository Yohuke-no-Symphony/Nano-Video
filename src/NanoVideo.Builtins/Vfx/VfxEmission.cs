using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Vfx;

/// <summary>Samples local content at particle birth and maps normalized coordinates to emitter space.</summary>
public readonly record struct VfxEmission(VfxMask Mask, Func<Vector2, Vector2>? Transform = null);
