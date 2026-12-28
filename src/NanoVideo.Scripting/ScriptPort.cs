using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

public sealed record ScriptPort(string Id, string Name, string Type, bool IsOutput, string Member, double DefaultValue = 0,
    double? Minimum = null, double? Maximum = null)
{
    public bool IsNumericInput => !IsOutput && Type == "Number";
    public bool IsVectorInput => !IsOutput && Type == "Vector2";
    public Vector2? VectorDefaultValue { get; init; }

    public NodePort ToNodePort() => new(Id, Name, Type, IsOutput)
    {
        VectorDefaultValue = VectorDefaultValue, Minimum = Minimum, Maximum = Maximum
    };
}
