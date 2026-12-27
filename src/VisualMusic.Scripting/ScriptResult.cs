using VisualMusic.Core.Frames;

namespace VisualMusic.Scripting;

public sealed record ScriptResult(double? Value, DrawCommand[] Commands, ScriptDiagnostic[] Diagnostics)
{
    public bool Success => !Diagnostics.Any(item => item.IsError);
    public Dictionary<string, double> Outputs { get; init; } = [];
    public Dictionary<string, DrawCommand[]> Layers { get; init; } = [];

    internal static ScriptResult Failure(string id, string message) =>
        new(null, [], [new(id, message, 0, 0, true)]);
}
