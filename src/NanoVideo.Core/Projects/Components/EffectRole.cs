namespace NanoVideo.Core.Projects;

/// <summary>同一个实例模型保留参数、曲线、绑定及资源引用，角色决定输入与执行阶段。</summary>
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
