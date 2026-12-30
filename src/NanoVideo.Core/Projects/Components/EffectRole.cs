namespace NanoVideo.Core.Projects;

/// <summary>Instances share one model for parameters, curves, bindings and resource references. The role determines inputs and execution stage.</summary>
public enum EffectRole
{
    Graph,
    ContentMaterial,
    PositionMotion,
    TextMotion,
    VisualEffect,
    ScriptMachine,
    Entrance,
    Exit,
    PropertyGraph,
    ShaderGraph,
    MaterialEffect
}
