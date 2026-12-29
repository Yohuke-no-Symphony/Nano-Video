namespace NanoVideo.Scripting;

/// <summary>根据脚本声明静态生成的组件描述。读取它不需要加载工程程序集。</summary>
public sealed record ComponentSchema(Guid ScriptId, string TypeName, string MenuPath, string Path, ScriptPort[] Ports)
{
    public IEnumerable<ScriptPort> Inputs => Ports.Where(port => !port.IsOutput);
    public IEnumerable<ScriptPort> Outputs => Ports.Where(port => port.IsOutput);
    public IEnumerable<ScriptPort> InspectorInputs => Inputs.OrderBy(port => port.Order);
    public IEnumerable<ScriptPort> InspectorOutputs => Outputs.OrderBy(port => port.Order);
}
