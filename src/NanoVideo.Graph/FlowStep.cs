using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

/// <summary>Inputs and outputs of the current node for one evaluation. Stable IDs identify ports.</summary>
public sealed class FlowStep
{
    internal FlowStep(VisualNode node)
    {
        Node = node;
    }

    public VisualNode Node { get; }
    internal Dictionary<string, object?> Inputs { get; } = [];
    internal Dictionary<string, object?> Outputs { get; } = [];

    public bool Connected(string port) => Inputs.ContainsKey(port);

    public T Input<T>(string port, T fallback) => Inputs.GetValueOrDefault(port) is T value ? value : fallback;

    public MaterialInstance Material() => Input<MaterialInstance?>("material", null)
        ?? throw new InvalidDataException(LanguageCatalog.Format("GraphMaterialConnection", NodeLabels.Title(Node)));

    public double Number(string port)
    {
        if (!Inputs.TryGetValue(port, out var value))
        {
            return NodeInputs.Value(Node, port);
        }
        return value is double number ? number :
            throw new InvalidDataException(LanguageCatalog.Format("GraphMissingNumericInput", NodeLabels.Title(Node), port));
    }

    public bool HasVector(string port)
    {
        var (x, y) = VectorPorts.Components(Node.Kind, port);
        return Connected(port) || Connected(x) || Connected(y) || Node.Settings.ContainsKey(x) || Node.Settings.ContainsKey(y);
    }

    public Vector2 Vector(string port, Vector2 fallback = default)
    {
        if (Inputs.TryGetValue(port, out var value))
        {
            return value is Vector2 result ? result :
                throw new InvalidDataException(LanguageCatalog.Format("GraphMissingNumericInput", NodeLabels.Title(Node), port));
        }
        var (x, y) = VectorPorts.Components(Node.Kind, port);
        var literal = NodeInputs.Vector(Node, port, fallback);
        return new(Connected(x) ? Number(x) : literal.X, Connected(y) ? Number(y) : literal.Y);
    }

    public PropertyValue Channels(NodePort port)
    {
        if (!Inputs.TryGetValue(port.Id, out var input))
        {
            return NodeInputs.Channels(Node, port);
        }
        return input is PropertyValue { IsValid: true } value && value.Count == LogicGraphs.Width(port.Type) ? value :
            throw new InvalidDataException(LanguageCatalog.Format("GraphMissingNumericInput", NodeLabels.Title(Node), port.Id));
    }

    public void Set(string port, object? value)
    {
        if (value is VideoTime time)
        {
            value = time.TotalSeconds;
        }
        if (value is double number && !double.IsFinite(number) || value is Vector2 { IsFinite: false } or PropertyValue { IsValid: false })
        {
            throw new InvalidDataException(LanguageCatalog.Format("GraphNonFiniteResult", NodeLabels.Title(Node)));
        }
        Outputs[port] = value;
        if (value is Vector2 vector)
        {
            var (x, y) = VectorPorts.Components(Node.Kind, port);
            Outputs[x] = vector.X;
            Outputs[y] = vector.Y;
        }
    }
}
