using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Graph;

/// <summary>未编译的声明与编译后的效果输入使用相同的标识和默认值。</summary>
public static class GraphInputDefaults
{
    public static bool IsDeclaration(VisualNode node) =>
        node.Kind is "GraphInput" or "EffectInput" && !node.Settings.ContainsKey("Role");

    public static bool TryGet(VisualNode node, out PropertyValue value)
    {
        value = default;
        if (!IsDeclaration(node) || node.Ports is not [{ Id: "value", IsOutput: true } port])
        {
            return false;
        }
        switch (port.Type)
        {
            case "Number":
                value = port.DefaultValue ?? 0;
                break;
            case "Vector2":
                value = port.VectorDefaultValue ?? default;
                break;
            default:
                return false;
        }
        return value.IsValid;
    }
}
