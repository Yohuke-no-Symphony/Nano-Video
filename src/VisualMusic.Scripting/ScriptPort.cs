using VisualMusic.Core.Graph;

namespace VisualMusic.Scripting;

public sealed record ScriptPort(string Id, string Name, string Type, bool IsOutput, string Member, double DefaultValue = 0,
    double? Minimum = null, double? Maximum = null)
{
    public bool IsNumericInput => !IsOutput && Type == "Number";

    public NodePort ToNodePort() => new(Id, Name, Type, IsOutput);
}
