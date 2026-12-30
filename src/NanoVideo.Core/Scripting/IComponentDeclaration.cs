namespace NanoVideo.Core.Scripting;

/// <summary>编辑命令用于校验依赖和互斥的静态类型信息，查询时无需运行工程代码。</summary>
public interface IComponentDeclaration
{
    Guid ScriptId { get; }
    string TypeName { get; }
    string[] BaseTypes { get; }
    string? MultiplicityGroup { get; }
    string[] RequiredTypes { get; }
}
