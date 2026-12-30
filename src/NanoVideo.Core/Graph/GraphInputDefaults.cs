using System.Globalization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Graph;

/// <summary>Uncompiled declarations and compiled effect inputs share IDs and defaults.</summary>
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
            case "Vector3":
            case "Vector4":
                var width = port.Type == "Vector3" ? 3 : 4;
                return TryParse(node.Settings.GetValueOrDefault("Default", width == 3 ? "0,0,0" : "0,0,0,1"), width, out value);
            default:
                return false;
        }
        return value.IsValid;
    }

    public static bool TryParse(string text, int width, out PropertyValue value)
    {
        value = default;
        var parts = text.Trim().Trim('(', ')').Split(',');
        if (parts.Length != width || width is not (3 or 4))
        {
            return false;
        }
        Span<double> channels = stackalloc double[4];
        for (var i = 0; i < width; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out channels[i]) ||
                !float.IsFinite((float)channels[i]))
            {
                return false;
            }
        }
        value = width == 3 ? new(channels[0], channels[1], channels[2]) : new(channels[0], channels[1], channels[2], channels[3]);
        return true;
    }

    public static string Format(PropertyValue value) =>
        string.Join(",", Enumerable.Range(0, value.Count).Select(i => value[i].ToString("R", CultureInfo.InvariantCulture)));
}
