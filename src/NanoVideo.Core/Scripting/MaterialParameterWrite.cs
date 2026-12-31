using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>A frame-local shader parameter override addressed to one mounted effect.</summary>
public readonly record struct MaterialParameterWrite(Guid EffectId, string Name, PropertyValue Value, Guid? TextureId)
{
    public bool FitsShader() => Value.IsValid && float.IsFinite((float)Value.X) && float.IsFinite((float)Value.Y) &&
        float.IsFinite((float)Value.Z) && float.IsFinite((float)Value.W);
}
